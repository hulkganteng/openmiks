using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Openmiks.Services
{
    // One audio source for the program mix: a capture device (mic, interface) or the desktop
    // loopback (what Program's video/audio files play through the speakers).
    // Processing: the input's EQ/gate/compressor/delay chain; null = none (desktop, aux mics).
    public sealed record AudioSourceSpec(string Name, bool IsDesktopLoopback, Func<float> Gain,
                                         Func<AudioProcessingSettings>? Processing = null);

    // Mixes the sources into 48 kHz stereo float32 and streams it to ffmpeg through a named
    // pipe, paced by the clock so ffmpeg's audio timeline matches wall time like the video.
    public sealed class ProgramAudioMixer : IDisposable
    {
        public const int SampleRate = 48000;
        public const int Channels = 2;
        private const int ChunkFrames = 480; // 10 ms

        private sealed class Source
        {
            public required string Name;
            public IWaveIn? Capture;
            public BufferedWaveProvider? Buffer;
            public required ISampleProvider Output;
            public required Func<float> Gain;
        }

        private readonly List<Source> _sources = new();
        private readonly Func<float> _masterGain;
        private NamedPipeServerStream? _pipe;
        private Thread? _thread;
        private volatile bool _run;

        public string PipeName { get; }
        public string PipePath => $@"\\.\pipe\{PipeName}";
        public IReadOnlyList<string> ActiveSources => _sources.Select(s => s.Name).ToList();
        public List<string> Warnings { get; } = new();
        public double LevelL { get; private set; }
        public double LevelR { get; private set; }

        // Set once ffmpeg has opened the pipe; video waits on it so both timelines start together.
        public ManualResetEventSlim Started { get; } = new(false);

        public string FfmpegInputArgs =>
            $"-thread_queue_size 1024 -probesize 32 -analyzeduration 0 -f f32le -ar {SampleRate} -ac {Channels} -i \"{PipePath}\"";

        // generated: already-48 kHz-stereo providers (tests, tone generator); mixed at unity gain.
        public ProgramAudioMixer(IEnumerable<AudioSourceSpec> specs, Func<float> masterGain,
                                 IEnumerable<(string Name, ISampleProvider Provider)>? generated = null)
        {
            _masterGain = masterGain;
            PipeName = $"openmiks_audio_{Guid.NewGuid():N}";
            foreach (var (name, provider) in generated ?? Enumerable.Empty<(string, ISampleProvider)>())
            {
                _sources.Add(new Source { Name = name, Output = provider, Gain = () => 1f });
            }
            foreach (var spec in specs)
            {
                try
                {
                    var src = Open(spec);
                    if (src != null) _sources.Add(src);
                }
                catch (Exception ex)
                {
                    Warnings.Add($"{spec.Name}: {ex.Message}");
                }
            }
        }

        // Windows' default recording device ("the mic"), or null when there is none.
        public static string? DefaultCaptureDeviceName()
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                if (!en.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) return null;
                return en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console).FriendlyName;
            }
            catch
            {
                return null;
            }
        }

        public static IReadOnlyList<string> CaptureDeviceNames()
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                return en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => d.FriendlyName).ToList();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        private Source? Open(AudioSourceSpec spec)
        {
            IWaveIn capture;
            if (spec.IsDesktopLoopback)
            {
                capture = new WasapiLoopbackCapture();
            }
            else
            {
                using var en = new MMDeviceEnumerator();
                var devices = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
                // DirectShow and WASAPI usually share the friendly name; fall back to a contains match.
                var device = devices.FirstOrDefault(d => d.FriendlyName.Equals(spec.Name, StringComparison.OrdinalIgnoreCase))
                          ?? devices.FirstOrDefault(d => d.FriendlyName.Contains(spec.Name, StringComparison.OrdinalIgnoreCase)
                                                      || spec.Name.Contains(d.FriendlyName, StringComparison.OrdinalIgnoreCase));
                if (device == null)
                {
                    Warnings.Add($"{spec.Name}: device not found");
                    return null;
                }
                capture = new WasapiCapture(device, true, 20);
            }

            var buffer = new BufferedWaveProvider(capture.WaveFormat)
            {
                BufferDuration = TimeSpan.FromSeconds(2),
                DiscardOnBufferOverflow = true,
                ReadFully = true // underrun -> silence (loopback sends nothing while nothing plays)
            };
            capture.DataAvailable += (_, e) => buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);

            ISampleProvider output = buffer.ToSampleProvider();
            if (output.WaveFormat.Channels != Channels)
                output = new MultiplexingSampleProvider(new[] { output }, Channels); // mono -> both, 5.1 -> front L/R
            if (output.WaveFormat.SampleRate != SampleRate)
                output = new WdlResamplingSampleProvider(output, SampleRate);
            if (spec.Processing != null)
                output = new InputAudioProcessor(output, spec.Processing);

            capture.StartRecording();
            return new Source { Name = spec.Name, Capture = capture, Buffer = buffer, Output = output, Gain = spec.Gain };
        }

        // 10 ms chunks handed to ffmpeg since start (diagnostics).
        public static long ChunksWritten;

        // Creates the pipe and starts mixing as soon as ffmpeg connects.
        public void Start()
        {
            // Synchronous pipe. With PipeOptions.Asynchronous every Write waits for a thread-pool
            // completion; with the pool starved (each ffmpeg's redirected stderr pins a pool
            // thread) audio stalled within 2 s, ffmpeg then stopped reading video too, and a
            // 20 s recording came out 1.7 s long.
            _pipe = new NamedPipeServerStream(PipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
                                              PipeOptions.None, 0, 1 << 20);
            _run = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "program-audio", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        private void Run()
        {
            var pipe = _pipe!;
            try
            {
                // Blocking wait on this dedicated thread; Dispose closes the pipe, which ends it.
                pipe.WaitForConnection();
                if (!_run) return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[audio] pipe connect failed: {ex.Message}");
                return;
            }

            // Drop whatever was captured while ffmpeg was starting so audio is not late.
            foreach (var s in _sources) s.Buffer?.ClearBuffer();
            Started.Set();

            int samples = ChunkFrames * Channels;
            var mix = new float[samples];
            var tmp = new float[samples];
            var bytes = new byte[samples * 4];
            var clock = Stopwatch.StartNew();
            long chunk = 0;

            while (_run)
            {
                double due = chunk * 10.0;
                double now = clock.Elapsed.TotalMilliseconds;
                if (now < due)
                {
                    Thread.Sleep(Math.Max(1, (int)(due - now)));
                    continue;
                }

                Array.Clear(mix);
                foreach (var s in _sources)
                {
                    // Capture and wall clocks drift apart; trim a backlog over 200 ms back to 80 ms.
                    var buf = s.Buffer;
                    if (buf != null && buf.BufferedBytes > buf.WaveFormat.AverageBytesPerSecond / 1000 * 200)
                    {
                        int drop = buf.BufferedBytes - buf.WaveFormat.AverageBytesPerSecond / 1000 * 80;
                        drop -= drop % buf.WaveFormat.BlockAlign;
                        if (drop > 0) buf.Read(new byte[drop], 0, drop);
                    }

                    int read = s.Output.Read(tmp, 0, samples);
                    if (read < samples) Array.Clear(tmp, read, samples - read);
                    read = samples;
                    float gain = Math.Clamp(s.Gain(), 0f, 16f); // +24 dB input gain is ~15.8x
                    if (gain <= 0f) continue;
                    for (int i = 0; i < read; i++) mix[i] += tmp[i] * gain;
                }

                float master = Math.Clamp(_masterGain(), 0f, 2f);
                float peakL = 0, peakR = 0;
                for (int i = 0; i < samples; i += 2)
                {
                    float l = Math.Clamp(mix[i] * master, -1f, 1f);
                    float r = Math.Clamp(mix[i + 1] * master, -1f, 1f);
                    mix[i] = l;
                    mix[i + 1] = r;
                    peakL = Math.Max(peakL, Math.Abs(l));
                    peakR = Math.Max(peakR, Math.Abs(r));
                }
                LevelL = Math.Max(peakL, LevelL * 0.85);
                LevelR = Math.Max(peakR, LevelR * 0.85);

                Buffer.BlockCopy(mix, 0, bytes, 0, bytes.Length);
                try
                {
                    pipe.Write(bytes, 0, bytes.Length);
                    Interlocked.Increment(ref ChunksWritten);
                }
                // ffmpeg closed its end, or Dispose closed the pipe while this write was blocked
                // (the pipe then throws OperationCanceledException). Either way the recording or
                // stream is ending; uncaught on this thread it took the whole app down on Stop.
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    return;
                }
                chunk++;
            }
        }

        public void Dispose()
        {
            _run = false;
            // A synchronous WaitForConnection is not ended by closing the handle: if ffmpeg
            // never connected, connect a throwaway client so Run wakes up and returns.
            if (_pipe is { IsConnected: false })
            {
                try
                {
                    using var wake = new NamedPipeClientStream(".", PipeName, PipeDirection.In);
                    wake.Connect(200);
                }
                catch { }
            }
            try { _thread?.Join(500); } catch { }
            foreach (var s in _sources)
            {
                try { s.Capture?.StopRecording(); } catch { }
                try { s.Capture?.Dispose(); } catch { }
            }
            _sources.Clear();
            try { _pipe?.Dispose(); } catch { }
            Started.Set(); // never leave a video pump waiting
        }
    }
}
