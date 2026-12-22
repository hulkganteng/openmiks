using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;

namespace Openmiks.Services
{
    // Frame source for the encoders: supplies BGRA frames the caller renders when it uses the
    // program-surface input, or nothing when the recorder falls back to desktop grabbing.
    public interface IFrameSource
    {
        bool TryGetFrame(out byte[] buffer, out int width, out int height);
    }

    public class RecordingEngine
    {
        private Process? _ffmpegProcess;
        private ProgramAudioMixer? _audio;
        private string _currentFilePath = string.Empty;
        private bool _isRecording = false;
        private DateTime _startTime;
        private long _totalBytesWritten = 0;
        private readonly DispatcherTimer _pollTimer;
        private Thread? _writer;
        private volatile bool _pump;
        private IFrameSource? _source;
        private bool _usesProgramSurface;

        public bool IsRecording => _isRecording;
        public string CurrentFilePath => _currentFilePath;
        public TimeSpan Duration => _isRecording ? (DateTime.UtcNow - _startTime) : TimeSpan.Zero;
        public long TotalBytesWritten => _totalBytesWritten;

        // True when this recording writes the rendered program surface rather than the desktop.
        public bool UsesProgramSurface => _usesProgramSurface;

        public string FileSizeFormatted
        {
            get
            {
                if (_totalBytesWritten < 1024 * 1024)
                    return $"{(_totalBytesWritten / 1024.0):0.0} KB";
                return $"{(_totalBytesWritten / (1024.0 * 1024.0)):0.0} MB";
            }
        }

        public RecordingEngine()
        {
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _pollTimer.Tick += OnPollTick;
        }

        // Settings > FfmpegPath; empty means auto-detect.
        public static string? PreferredFfmpegPath { get; set; }

        // Why the last Start() failed, for the UI.
        public string LastError { get; private set; } = string.Empty;

        public static string? FindFFmpeg()
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(PreferredFfmpegPath)) candidates.Add(PreferredFfmpegPath!);
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"));
            candidates.Add(@"C:\Program Files (x86)\vMix\streaming\ffmpeg6.exe");
            candidates.Add(@"C:\Program Files (x86)\vMix\streaming\ffmpeg2.exe");
            candidates.Add(@"C:\Program Files\vMix\streaming\ffmpeg6.exe");
            // File.Exists("ffmpeg.exe") only looks in the working directory, so walk PATH explicitly.
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
            {
                if (!string.IsNullOrWhiteSpace(dir)) candidates.Add(Path.Combine(dir.Trim('"'), "ffmpeg.exe"));
            }

            foreach (var path in candidates)
            {
                try
                {
                    if (File.Exists(path)) return ResolveScoopShim(path);
                }
                catch { }
            }
            return null;
        }

        // An encoder feeding a file or stream must get the CPU ahead of the per-input decoders.
        // At normal priority a busy machine (4 decoders + WPF) left the encoder's threads
        // waiting in Ready for seconds: it stopped reading stdin and the audio pipe, and a
        // 20 s recording came out 2-6 s long.
        public static void PrioritiseEncoder(Process? process)
        {
            if (process == null) return;
            try { process.PriorityClass = ProcessPriorityClass.AboveNormal; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }

        // Scoop puts a launcher in shims\; use the real binary so Kill() and stdin reach ffmpeg itself.
        private static string ResolveScoopShim(string exe)
        {
            string shim = Path.ChangeExtension(exe, ".shim");
            if (!File.Exists(shim)) return exe;
            foreach (var line in File.ReadAllLines(shim))
            {
                var parts = line.Split('=', 2);
                if (parts.Length == 2 && parts[0].Trim() == "path")
                {
                    string real = parts[1].Trim().Trim('"');
                    if (File.Exists(real)) return real;
                }
            }
            return exe;
        }

        // frameSource: program output surface. Pass null to record the desktop instead.
        // audioFactory: program-audio mixer for the soundtrack; null records a silent file.
        public bool Start(string folder, string format, int bitrateKbps, IFrameSource? frameSource = null, int fps = 30,
                          Func<ProgramAudioMixer?>? audioFactory = null, VideoEncoderKind encoder = VideoEncoderKind.X264,
                          string? fileTag = null)
        {
            if (_isRecording) return false;
            LastError = string.Empty;

            try
            {
                if (string.IsNullOrWhiteSpace(folder))
                {
                    folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Openmiks Recordings");
                }

                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string ext = format.ToLowerInvariant() switch
                {
                    "avi" => ".avi",
                    "mkv" => ".mkv",
                    "wmv" => ".wmv",
                    _ => ".mp4"
                };

                // fileTag: MultiCorder names each ISO file after its input so they never collide.
                string fileName = fileTag == null
                    ? $"Openmiks_Record_{DateTime.Now:yyyyMMdd_HHmmss}{ext}"
                    : $"Openmiks_ISO_{fileTag}_{DateTime.Now:yyyyMMdd_HHmmss}{ext}";
                _currentFilePath = Path.Combine(folder, fileName);
                _totalBytesWritten = 0;
                _source = frameSource;
                _usesProgramSurface = frameSource != null;

                string? ffmpegPath = FindFFmpeg();
                if (ffmpegPath != null)
                {
                    // Program surface when a frame source exists (records the mix, not the desktop),
                    // otherwise gdigrab as the documented fallback.
                    int w = 0, h = 0;
                    bool haveSurfaceFrame = _usesProgramSurface && _source!.TryGetFrame(out _, out w, out h) && w > 0;
                    string input = haveSurfaceFrame
                        ? ProgramSurface.FfmpegInputArgs(w, h, fps)
                        : $"-f gdigrab -framerate {fps} -i desktop";

                    _audio = audioFactory?.Invoke();
                    string audioIn = _audio != null ? " " + _audio.FfmpegInputArgs : string.Empty;
                    string audioOut = _audio != null ? "-map 1:v:0 -map 0:a:0 -c:a aac -b:a 192k -ar 48000 -ac 2 " : "-map 0:v:0 ";
                    // Fragmented MP4: a crash or power cut mid-show still leaves a playable file.
                    string mp4Flags = ext == ".mp4" ? "-movflags +frag_keyframe+empty_moov+default_base_moof " : string.Empty;
                    // Audio first: the video pump waits for the audio pipe, so video-first input order deadlocks.
                    string args = $"-hide_banner -loglevel error -y{audioIn} {(haveSurfaceFrame ? "-thread_queue_size 64 " : "")}{input} " +
                                  $"{audioOut}{StreamEncoder.VideoArgs(encoder, fps, bitrateKbps)} {mp4Flags}\"{_currentFilePath}\"";
                    LastCommandLine = args;
                    lock (_log) _log.Clear();
                    _audio?.Start();
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpegPath,
                        Arguments = args,
                        UseShellExecute = false,
                        RedirectStandardInput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    _ffmpegProcess = Process.Start(psi);
                    ChildProcessJob.Add(_ffmpegProcess);
                    PrioritiseEncoder(_ffmpegProcess);
                    if (_ffmpegProcess == null)
                    {
                        _usesProgramSurface = false;
                        return false;
                    }

                    ProcessStderr.Pump(_ffmpegProcess, line =>
                    {
                        if (!string.IsNullOrWhiteSpace(line) && !line.Contains("frame=", StringComparison.Ordinal))
                        {
                            Debug.WriteLine($"[record] {line}");
                            lock (_log) { _log.Enqueue(line); while (_log.Count > 20) _log.Dequeue(); }
                        }
                    }, "record");

                    if (haveSurfaceFrame)
                    {
                        _pump = true;
                        var stdin = _ffmpegProcess.StandardInput.BaseStream;
                        var source = _source!;
                        var gate = _audio?.Started;
                        _writer = new Thread(() => FramePump.Run(source, stdin, w, h, fps, () => _pump, null, "record", gate))
                        { IsBackground = true, Name = "record-pump", Priority = ThreadPriority.AboveNormal };
                        _writer.Start();
                    }
                }
                else
                {
                    // No encoder: refuse instead of writing a fake .mp4 and showing REC.
                    LastError = "ffmpeg.exe not found. Install ffmpeg (on PATH) or set its path in Settings.";
                    _usesProgramSurface = false;
                    return false;
                }

                _startTime = DateTime.UtcNow;
                _isRecording = true;
                _pollTimer.Start();
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Recording start error: {ex.Message}");
                LastError = ex.Message;
                _isRecording = false;
                _audio?.Dispose();
                _audio = null;
                _usesProgramSurface = false;
                return false;
            }
        }

        // Completes when the last stopped recording's file is closed (ffmpeg exited). Shutdown
        // waits on it: the job object kills ffmpeg with the app, which would cut the file.
        // Last lines ffmpeg printed (errors/warnings), to explain a failed or broken recording.
        private readonly Queue<string> _log = new();
        public string[] RecentLog { get { lock (_log) return _log.ToArray(); } }
        public string LastCommandLine { get; private set; } = string.Empty;

        public Task Finishing { get; private set; } = Task.CompletedTask;

        // Every recorder's (Record and MultiCorder ISO) unfinished files, for app shutdown.
        private static readonly List<Task> Pending = new();

        public static bool WaitForPendingFiles(TimeSpan timeout)
        {
            Task[] tasks;
            lock (Pending) { Pending.RemoveAll(t => t.IsCompleted); tasks = Pending.ToArray(); }
            return tasks.Length == 0 || Task.WaitAll(tasks, timeout);
        }

        // How long ffmpeg may take to encode what is still queued and close the MP4. It was 3 s,
        // after which ffmpeg was killed: on a busy machine the encoder lags, so a stop cut off
        // the end of the file or left it empty ("moov atom not found").
        public static TimeSpan FinalizeTimeout { get; set; } = TimeSpan.FromSeconds(60);

        public string Stop()
        {
            if (!_isRecording) return string.Empty;

            _pollTimer.Stop();
            _isRecording = false;
            _pump = false;

            var writer = _writer;
            var process = _ffmpegProcess;
            var audio = _audio;
            string path = _currentFilePath;
            bool piped = writer != null;
            _writer = null;
            _ffmpegProcess = null;
            _audio = null;
            _source = null;
            _usesProgramSurface = false;

            // Off the UI thread: the pump may sit in a blocked pipe write and ffmpeg may need
            // seconds to drain its queue; Stop returns at once and the file finishes behind it.
            Finishing = Task.Run(() =>
            {
                try { writer?.Join(2000); } catch { }
                // Audio pipe EOF first, so ffmpeg can finish both tracks and write a clean file.
                try { audio?.Dispose(); } catch { }
                try
                {
                    if (process != null && !process.HasExited)
                    {
                        // With a rawvideo pipe, closing stdin is end-of-input (a typed "q" would be
                        // read as pixels); ffmpeg then finalizes the MP4. gdigrab reads "q". Closing
                        // also unblocks a pump still stuck in Write.
                        if (piped) process.StandardInput.Close();
                        else process.StandardInput.WriteLine("q");
                        if (!process.WaitForExit((int)FinalizeTimeout.TotalMilliseconds))
                        {
                            LastError = $"ffmpeg did not finish the file within {FinalizeTimeout.TotalSeconds:0} s and was stopped.";
                            process.Kill();
                        }
                    }
                }
                catch (Exception ex) { Debug.WriteLine($"[record] stop: {ex.Message}"); }
                finally { try { process?.Dispose(); } catch { } }

                try
                {
                    if (File.Exists(path)) _totalBytesWritten = new FileInfo(path).Length;
                }
                catch { }
            });

            lock (Pending) Pending.Add(Finishing);
            return path;
        }
        private void OnPollTick(object? sender, EventArgs e)
        {
            if (!_isRecording) return;

            try
            {
                if (File.Exists(_currentFilePath))
                {
                    _totalBytesWritten = new FileInfo(_currentFilePath).Length;
                }
            }
            catch { }
        }
    }
}
