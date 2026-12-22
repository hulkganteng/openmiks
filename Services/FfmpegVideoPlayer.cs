using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;

namespace Openmiks.Services
{
    /// <summary>
    /// FFmpeg-backed video decoder for formats WPF MediaElement cannot reliably play
    /// (QuickTime .mov, ProRes, ProRes 4444 / RLE with alpha channel, HEVC, MKV, WebM).
    /// Outputs premultiplied Pbgra32 frames into a shared WriteableBitmap so Preview,
    /// Program, Overlays, and Thumbnail cards stay synchronized with full alpha transparency.
    /// </summary>
    public sealed class FfmpegVideoPlayer : IDisposable
    {
        private Process? _videoProc;
        private Process? _audioProc;
        private Thread? _videoReader;
        private Thread? _audioReader;
        private WaveOutEvent? _waveOut;
        private BufferedWaveProvider? _waveBuffer;

        private volatile bool _stop;
        private volatile bool _paused;
        private volatile float _volume;
        private int _busy;

        private byte[]? _frame;
        private byte[]? _blitCopy;
        private WriteableBitmap? _bitmap;
        private DateTime _playStartUtc;
        private TimeSpan _elapsedBeforePause;

        public string FilePath { get; private set; } = string.Empty;
        public int Width { get; private set; } = 1280;
        public int Height { get; private set; } = 720;
        public TimeSpan Duration { get; private set; } = TimeSpan.Zero;
        public bool HasAudio { get; private set; }
        public string LastError { get; private set; } = string.Empty;
        public long FrameCount;

        public WriteableBitmap? Bitmap => _bitmap;
        // A network input stays "running" while it reconnects, so displays do not restart it.
        // A decoder whose process is still being launched counts as running too.
        public bool IsRunning => _launching
            || (_videoReader is { IsAlive: true } && (IsNetwork || _videoProc is { HasExited: false }));

        // Process start/kill runs off the caller's (UI) thread. Every Start/Stop bumps the
        // generation; a launch that finds it changed kills what it started instead of keeping it.
        private readonly object _launchLock = new();
        private int _generation;
        private volatile bool _launching;
        internal static TimeSpan LaunchDelayForTests = TimeSpan.Zero;
        internal Process? VideoProcessForTests => _videoProc;

        public TimeSpan Position
        {
            get
            {
                var elapsed = _paused
                    ? _elapsedBeforePause
                    : _elapsedBeforePause + (DateTime.UtcNow - _playStartUtc);
                if (Duration > TimeSpan.Zero)
                    return TimeSpan.FromTicks(elapsed.Ticks % Duration.Ticks);
                return elapsed;
            }
        }

        public static bool ShouldUseFfmpeg(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (IsNetworkUrl(path)) return true;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".mov" or ".mkv" or ".webm" or ".flv" or ".mxf" or ".ts" or ".mts" or ".m2ts";
        }

        // Live network sources (vMix "Stream / SRT" input): ffmpeg reads these URLs directly.
        public static bool IsNetworkUrl(string? path) =>
            !string.IsNullOrWhiteSpace(path) &&
            System.Text.RegularExpressions.Regex.IsMatch(path.Trim(), @"^(srt|rtmp|rtmps|rtsp|rtsps|udp|tcp|rtp|https?)://",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        public bool IsNetwork { get; private set; }
        public bool IsConnected => IsNetwork && Interlocked.Read(ref FrameCount) > 0 && _videoProc is { HasExited: false };
        public const int NetworkWidth = 1280, NetworkHeight = 720;

        // One process for a live stream: video to stdout, audio (if asked for) to stderr, so a
        // listener-mode SRT port is bound once. Logging is off because stderr carries the audio.
        public static string NetworkArgs(string url, int width, int height, bool withAudio)
        {
            string video = $"-map 0:v:0 -vf \"scale={width}:{height}:force_original_aspect_ratio=decrease,pad={width}:{height}:(ow-iw)/2:(oh-ih)/2\" " +
                           "-f rawvideo -pix_fmt bgra pipe:1";
            string audio = withAudio ? " -map 0:a:0 -f s16le -ar 48000 -ac 2 pipe:2" : string.Empty;
            // Short probe: a live input shows up in ~1 s instead of the default ~5 s analysis.
            return "-hide_banner -loglevel quiet -nostats -probesize 1000000 -analyzeduration 1000000 " +
                   $"-fflags nobuffer -flags low_delay -i \"{url}\" {video}{audio}";
        }

        private bool StartNetwork(string ffmpeg, string url, bool startPlaying)
        {
            IsNetwork = true;
            FilePath = url;
            Width = NetworkWidth;
            Height = NetworkHeight;
            Duration = TimeSpan.Zero;
            HasAudio = true;
            _paused = !startPlaying;
            _stop = false;
            _bitmap = CreateBitmap(Width, Height);
            _frame = new byte[Width * Height * 4];
            _blitCopy = new byte[Width * Height * 4];
            _videoReader = new Thread(() => NetworkLoop(ffmpeg, url)) { IsBackground = true, Name = "ffnet" };
            _videoReader.Start();
            return true;
        }

        private static WriteableBitmap CreateBitmap(int w, int h)
        {
            var app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                return app.Dispatcher.Invoke(() => new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null));
            return new WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
        }

        // Connect, play until the stream drops, wait, reconnect, for as long as the input lives.
        private void NetworkLoop(string ffmpeg, string url)
        {
            bool withAudio = true;
            while (!_stop)
            {
                long framesBefore = Interlocked.Read(ref FrameCount);
                var started = DateTime.UtcNow;
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = NetworkArgs(url, Width, Height, withAudio),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    _videoProc = Process.Start(psi);
                    if (_videoProc == null) { LastError = "Failed to start ffmpeg."; break; }
                    ChildProcessJob.Add(_videoProc);
                    LastError = "Connecting...";

                    if (withAudio) StartNetworkAudio(_videoProc.StandardError.BaseStream);
                    VideoReadLoop(); // returns when the stream ends or Stop() is called
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                }
                finally
                {
                    try { if (_videoProc is { HasExited: false }) _videoProc.Kill(true); } catch { }
                    try { _waveOut?.Stop(); _waveOut?.Dispose(); } catch { }
                    _waveOut = null;
                    _waveBuffer = null;
                }
                if (_stop) break;

                // A quick exit with no picture while asking for audio usually means the stream has
                // no audio track: retry video-only.
                bool noPicture = Interlocked.Read(ref FrameCount) == framesBefore;
                if (noPicture && withAudio && DateTime.UtcNow - started < TimeSpan.FromSeconds(8))
                {
                    withAudio = false;
                    HasAudio = false;
                    continue;
                }
                LastError = "Stream disconnected, reconnecting...";
                for (int i = 0; i < 20 && !_stop; i++) Thread.Sleep(100);
            }
        }

        private void StartNetworkAudio(Stream audio)
        {
            var format = new WaveFormat(48000, 16, 2);
            _waveBuffer = new BufferedWaveProvider(format) { DiscardOnBufferOverflow = true, BufferDuration = TimeSpan.FromMilliseconds(500) };
            _waveOut = new WaveOutEvent { Volume = _volume };
            _waveOut.Init(_waveBuffer);
            if (!_paused) _waveOut.Play();
            _audioReader = new Thread(() => AudioReadLoop(audio)) { IsBackground = true, Name = "ffnet-audio" };
            _audioReader.Start();
        }

        public bool Start(string filePath, bool startPlaying = true)
        {
            Stop();
            LastError = string.Empty;
            IsNetwork = false;

            if (IsNetworkUrl(filePath))
            {
                string? ff = RecordingEngine.FindFFmpeg();
                if (ff == null) { LastError = "ffmpeg.exe not found."; return false; }
                return StartNetwork(ff, filePath.Trim(), startPlaying);
            }

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                LastError = "Video file not found.";
                return false;
            }

            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg == null)
            {
                LastError = "ffmpeg.exe not found.";
                return false;
            }

            var (srcW, srcH, duration, hasAudio) = Probe(ffmpeg, filePath);
            if (srcW <= 0 || srcH <= 0)
            {
                srcW = 1280;
                srcH = 720;
            }

            // Cap at 1920x1080 preserving aspect ratio and even dimensions for smooth real-time WPF blitting
            int outW = srcW;
            int outH = srcH;
            if (outW > 1920 || outH > 1080)
            {
                double scale = Math.Min(1920.0 / outW, 1080.0 / outH);
                outW = Math.Max(2, ((int)(outW * scale)) & ~1);
                outH = Math.Max(2, ((int)(outH * scale)) & ~1);
            }
            else
            {
                outW = Math.Max(2, outW & ~1);
                outH = Math.Max(2, outH & ~1);
            }

            FilePath = filePath;
            Width = outW;
            Height = outH;
            Duration = duration;
            HasAudio = hasAudio;
            _paused = !startPlaying;
            _elapsedBeforePause = TimeSpan.Zero;
            _playStartUtc = DateTime.UtcNow;
            _stop = false;

            try
            {
                var app = Application.Current;
                if (app != null && !app.Dispatcher.CheckAccess())
                {
                    app.Dispatcher.Invoke(() =>
                        _bitmap = new WriteableBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32, null));
                }
                else
                {
                    _bitmap = new WriteableBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32, null);
                }

                int frameBytes = outW * outH * 4;
                _frame = new byte[frameBytes];
                _blitCopy = new byte[frameBytes];

                string vf = (outW != srcW || outH != srcH) ? $"-vf \"scale={outW}:{outH}\"" : string.Empty;
                int gen;
                lock (_launchLock) { gen = ++_generation; _launching = true; }
                new Thread(() => Launch(gen, ffmpeg, filePath, vf, hasAudio))
                    { IsBackground = true, Name = $"ffvid-launch:{Path.GetFileName(filePath)}" }.Start();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Stop();
                return false;
            }
        }

        // Runs on the launcher thread: spawning ffmpeg costs 0.1-1.4 s when the CPU is busy.
        private void Launch(int gen, string ffmpeg, string filePath, string vf, bool hasAudio)
        {
            try
            {
                if (LaunchDelayForTests > TimeSpan.Zero) Thread.Sleep(LaunchDelayForTests);
                if (gen != Volatile.Read(ref _generation)) return;

                var vPsi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-hide_banner -loglevel error -re -stream_loop -1 -i \"{filePath}\" -an {vf} -f rawvideo -pix_fmt bgra -",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                var proc = Process.Start(vPsi);
                if (proc == null)
                {
                    LastError = "Failed to start ffmpeg video decoder.";
                    return;
                }
                ChildProcessJob.Add(proc);
                lock (_launchLock)
                {
                    if (gen != _generation) { KillQuietly(proc); return; }
                    _videoProc = proc;
                }
                ProcessStderr.Pump(proc, line => { if (!string.IsNullOrWhiteSpace(line)) LastError = line; }, "ffvid");

                var reader = new Thread(VideoReadLoop) { IsBackground = true, Name = $"ffvid:{Path.GetFileName(filePath)}" };
                lock (_launchLock)
                {
                    if (gen != _generation) return;      // Stop already took (and kills) the process
                    _videoReader = reader;
                    reader.Start();
                }

                if (hasAudio)
                {
                    StartAudioPipe(ffmpeg, filePath, gen);
                }
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
            finally
            {
                lock (_launchLock) { if (gen == _generation) _launching = false; }
            }
        }

        private static void KillQuietly(Process? proc)
        {
            try { if (proc is { HasExited: false }) proc.Kill(true); } catch { }
            try { proc?.Dispose(); } catch { }
        }

        public void SetPlaying(bool playing)
        {
            if (playing && _paused)
            {
                _playStartUtc = DateTime.UtcNow;
                _paused = false;
                try { _waveOut?.Play(); } catch { }
            }
            else if (!playing && !_paused)
            {
                _elapsedBeforePause += DateTime.UtcNow - _playStartUtc;
                _paused = true;
                try { _waveOut?.Pause(); } catch { }
            }
        }

        public void SetVolume(double volume01)
        {
            float v = (float)Math.Clamp(volume01, 0.0, 1.0);
            _volume = v;
            try
            {
                if (_waveOut != null) _waveOut.Volume = v;
            }
            catch { }
        }

        private void StartAudioPipe(string ffmpeg, string filePath, int gen)
        {
            try
            {
                var format = new WaveFormat(48000, 16, 2);
                var buffer = new BufferedWaveProvider(format)
                {
                    DiscardOnBufferOverflow = true,
                    BufferDuration = TimeSpan.FromMilliseconds(500)
                };
                var waveOut = new WaveOutEvent { Volume = _volume };
                waveOut.Init(buffer);
                lock (_launchLock)
                {
                    if (gen != _generation) { waveOut.Dispose(); return; }
                    _waveBuffer = buffer;
                    _waveOut = waveOut;
                    if (!_paused) waveOut.Play();
                }

                var aPsi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-hide_banner -loglevel error -re -stream_loop -1 -i \"{filePath}\" -vn -f s16le -ar 48000 -ac 2 -",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                var proc = Process.Start(aPsi);
                if (proc != null)
                {
                    ChildProcessJob.Add(proc);
                    lock (_launchLock)
                    {
                        if (gen != _generation) { KillQuietly(proc); return; }
                        _audioProc = proc;
                        _audioReader = new Thread(AudioReadLoop) { IsBackground = true, Name = $"ffaud:{Path.GetFileName(filePath)}" };
                        _audioReader.Start();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FfmpegVideoPlayer audio init failed: {ex.Message}");
            }
        }

        private void VideoReadLoop()
        {
            var stream = _videoProc?.StandardOutput.BaseStream;
            var buf = _frame;
            if (stream == null || buf == null) return;
            int gen = Volatile.Read(ref _generation);

            try
            {
                while (!_stop && gen == Volatile.Read(ref _generation))
                {
                    int read = 0;
                    while (read < buf.Length)
                    {
                        int n = stream.Read(buf, read, buf.Length - read);
                        if (n <= 0) return;
                        read += n;
                    }

                    if (_paused) continue;

                    HasTransparency = PremultiplyBgraInPlace(buf);
                    Interlocked.Increment(ref FrameCount);
                    PushFrame();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FfmpegVideoPlayer video read: {ex.Message}");
            }
        }

        private void AudioReadLoop()
        {
            var stream = _audioProc?.StandardOutput.BaseStream;
            if (stream != null) AudioReadLoop(stream);
        }

        private void AudioReadLoop(Stream stream)
        {

            byte[] chunk = new byte[7680]; // ~40ms at 48kHz 16-bit stereo
            try
            {
                while (!_stop)
                {
                    int n = stream.Read(chunk, 0, chunk.Length);
                    if (n <= 0) return;
                    if (!_paused && _waveBuffer != null)
                    {
                        _waveBuffer.AddSamples(chunk, 0, n);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FfmpegVideoPlayer audio read: {ex.Message}");
            }
        }

        // True when the last decoded frame is not fully opaque (alpha clips): Program then has
        // to composite it over the background instead of copying it as the output frame.
        public volatile bool HasTransparency;

        private static bool PremultiplyBgraInPlace(byte[] buf)
        {
            bool any = false;
            for (int i = 0; i < buf.Length; i += 4)
            {
                byte a = buf[i + 3];
                if (a == 255) continue;
                any = true;
                if (a == 0)
                {
                    buf[i] = 0;
                    buf[i + 1] = 0;
                    buf[i + 2] = 0;
                }
                else
                {
                    buf[i] = (byte)((buf[i] * a + 127) / 255);
                    buf[i + 1] = (byte)((buf[i + 1] * a + 127) / 255);
                    buf[i + 2] = (byte)((buf[i + 2] * a + 127) / 255);
                }
            }
            return any;
        }

        // Latest decoded frame as BGRA for MultiCorder; false until the first frame arrives.
        public bool TryCopyFrame(ref byte[] bgra, out int width, out int height)
        {
            width = Width;
            height = Height;
            var src = _frame;
            if (src == null || Interlocked.Read(ref FrameCount) == 0) return false;
            if (bgra.Length != src.Length) bgra = new byte[src.Length];
            Buffer.BlockCopy(src, 0, bgra, 0, src.Length);
            return true;
        }

        // Asked on the UI thread before each on-screen update: true while the input is on
        // Program, Preview, an overlay or a layer. Otherwise it only feeds thumbnails, which
        // get ThumbnailFps; recording/MultiCorder read the decoded frame and are unaffected.
        public Func<bool>? NeedsFullRate { get; set; }
        public const int ThumbnailFps = 12;
        private long _lastBlitTicks;

        public static bool ThumbnailBlitDue(ref long lastTicks, Func<bool>? needsFullRate)
        {
            long now = Stopwatch.GetTimestamp();
            if (needsFullRate == null || needsFullRate() || now - lastTicks >= Stopwatch.Frequency / ThumbnailFps)
            {
                lastTicks = now;
                return true;
            }
            return false;
        }

        private void PushFrame()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;

            var bmp = _bitmap;
            var src = _frame;
            var dst = _blitCopy;
            if (bmp == null || src == null || dst == null)
            {
                Interlocked.Exchange(ref _busy, 0);
                return;
            }

            Buffer.BlockCopy(src, 0, dst, 0, src.Length);
            int w = Width;
            int h = Height;

            try
            {
                // Input priority, not Normal: a frame copy must never jump ahead of the
                // operator's clicks and keys (Normal outranks Input in WPF's dispatcher).
                bmp.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    try
                    {
                        if (!ThumbnailBlitDue(ref _lastBlitTicks, NeedsFullRate)) return;
                        bmp.Lock();
                        bmp.WritePixels(new Int32Rect(0, 0, w, h), dst, w * 4, 0);
                        bmp.Unlock();
                    }
                    catch (Exception ex) { Debug.WriteLine($"FfmpegVideoPlayer blit: {ex.Message}"); }
                    finally { Interlocked.Exchange(ref _busy, 0); }
                });
            }
            catch
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }

        // Probe results per file (path + size + write time). Start() runs on the UI thread on
        // every add, restart, seek and loop; probing each time froze the UI for 0.3-2.5 s.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int, int, TimeSpan, bool)> ProbeCache = new();

        private static string ProbeKey(string filePath)
        {
            var info = new FileInfo(filePath);
            return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        }

        public static bool IsProbed(string filePath)
        {
            try { return ProbeCache.ContainsKey(ProbeKey(filePath)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }

        // Probes on a worker thread so the caller (UI) can start the player once this completes.
        public static Task ProbeInBackground(string filePath) => Task.Run(() =>
        {
            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg != null) Probe(ffmpeg, filePath);
        });

        private static (int width, int height, TimeSpan duration, bool hasAudio) Probe(string ffmpeg, string filePath)
        {
            string key;
            try { key = ProbeKey(filePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return ProbeUncached(ffmpeg, filePath); }
            if (ProbeCache.TryGetValue(key, out var cached)) return cached;
            var result = ProbeUncached(ffmpeg, filePath);
            if (result.width > 0 && result.height > 0) ProbeCache[key] = result; // a failed probe is retried next time
            return result;
        }

        private static (int width, int height, TimeSpan duration, bool hasAudio) ProbeUncached(string ffmpeg, string filePath)
        {
            int w = 0, h = 0;
            TimeSpan dur = TimeSpan.Zero;
            bool hasAudio = false;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-hide_banner -i \"{filePath}\"",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null) return (0, 0, TimeSpan.Zero, false);
                string stderr = proc.StandardError.ReadToEnd();
                proc.WaitForExit(3000);

                // Parse Duration: HH:MM:SS.ff
                var durMatch = Regex.Match(stderr, @"Duration:\s*(\d{2}):(\d{2}):(\d{2})\.(\d{1,3})");
                if (durMatch.Success)
                {
                    int hh = int.Parse(durMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                    int mm = int.Parse(durMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                    int ss = int.Parse(durMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                    int frac = int.Parse(durMatch.Groups[4].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
                    dur = new TimeSpan(0, hh, mm, ss, frac);
                }

                // Parse Video stream line for WxH
                foreach (var line in stderr.Split('\n'))
                {
                    if (line.Contains("Stream #") && line.Contains("Video:"))
                    {
                        var dimMatch = Regex.Match(line, @",\s*(\d{2,5})x(\d{2,5})(?:[\s,\[]|$)");
                        if (dimMatch.Success)
                        {
                            w = int.Parse(dimMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                            h = int.Parse(dimMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                        }
                    }
                    else if (line.Contains("Stream #") && line.Contains("Audio:"))
                    {
                        hasAudio = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"FfmpegVideoPlayer probe: {ex.Message}");
            }

            return (w, h, dur, hasAudio);
        }

        public void Stop()
        {
            Process? video, audio;
            WaveOutEvent? waveOut;
            lock (_launchLock)
            {
                _generation++;          // a launch still in flight kills what it starts
                _launching = false;
                _stop = true;
                video = _videoProc; audio = _audioProc; waveOut = _waveOut;
                _videoProc = null; _audioProc = null; _waveOut = null; _waveBuffer = null;
                _videoReader = null; _audioReader = null;
            }
            if (video == null && audio == null && waveOut == null) return;

            // Killing a process tree and closing the wave device can take hundreds of ms on a
            // busy machine; the reader threads end by themselves once their pipe closes.
            new Thread(() =>
            {
                try { waveOut?.Stop(); waveOut?.Dispose(); } catch { }
                KillQuietly(video);
                KillQuietly(audio);
            }) { IsBackground = true, Name = "ffvid-stop" }.Start();
        }

        public void Dispose() => Stop();
    }
}
