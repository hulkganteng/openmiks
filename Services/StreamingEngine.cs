using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Openmiks.Services
{
    public enum StreamStatus
    {
        Offline,
        Connecting,   // ffmpeg started, server has not accepted data yet
        Live,         // ffmpeg is reporting encoded output going to the server
        Reconnecting, // connection dropped after being live; retrying
        Error
    }

    public class StreamingEngine
    {
        public const int MaxReconnectAttempts = 10;
        private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(3);

        private Process? _ffmpegProcess;
        private ProgramAudioMixer? _audio;
        private volatile StreamStatus _status = StreamStatus.Offline;
        private DateTime _startTime;
        private double _currentBitrateKbps;
        private long _totalBytesSent;
        private int _droppedFrames;
        private readonly DispatcherTimer _pollTimer;
        private Thread? _writer;
        private volatile bool _pump;
        private volatile bool _stopping;
        private volatile bool _everConnected;
        private DateTime _nextReconnectUtc;

        // Saved so a dropped connection can be re-opened with the same settings.
        private string _target = string.Empty;
        private int _bitrateKbps;
        private int _fps = 30;
        private IFrameSource? _source;
        private Func<ProgramAudioMixer?>? _audioFactory;
        private string _key = string.Empty;
        private volatile bool _relaunchPending;
        private readonly List<string> _recentErrors = new();
        private DateTime? _slowSinceUtc;

        private List<string> Snapshot()
        {
            lock (_recentErrors) return _recentErrors.ToList();
        }

        public VideoEncoderKind Encoder { get; private set; } = VideoEncoderKind.X264;

        // ffmpeg's speed= (1.0 = real time). Below 1 the PC or the upload cannot keep up.
        public double EncoderSpeed { get; private set; }

        // Speed under 0.97x for more than 10 s while live: viewers will see buffering.
        public bool IsStruggling => _status == StreamStatus.Live && _slowSinceUtc is { } since && DateTime.UtcNow - since > TimeSpan.FromSeconds(10);

        // What went wrong, in words the operator can act on (key masked).
        public string FriendlyError
        {
            get
            {
                List<string> lines;
                lock (_recentErrors) lines = _recentErrors.ToList();
                return StreamErrorExplainer.Explain(MaskKey(_target), lines, _everConnected, LastError);
            }
        }

        public StreamStatus Status => _status;
        public bool IsLive => _status == StreamStatus.Live;

        // Connecting, live or reconnecting: the operator's "stream is on" state.
        public bool IsActive => _status is StreamStatus.Connecting or StreamStatus.Live or StreamStatus.Reconnecting;

        // True once an encoder process took the job; false means nothing can go out.
        public bool ReportedLive { get; private set; }
        public double CurrentBitrateKbps => _currentBitrateKbps;
        public TimeSpan Duration => IsActive ? (DateTime.UtcNow - _startTime) : TimeSpan.Zero;
        public int DroppedFrames => _droppedFrames;
        public int ReconnectAttempt { get; private set; }
        public bool HasAudio { get; private set; }
        public IReadOnlyList<string> AudioSources { get; private set; } = Array.Empty<string>();
        public double AudioLevelL => _audio?.LevelL ?? 0;
        public double AudioLevelR => _audio?.LevelR ?? 0;

        // Last meaningful ffmpeg error line, so the UI can say why a stream failed.
        public string LastError { get; private set; } = string.Empty;

        public string DataSentFormatted
        {
            get
            {
                if (_totalBytesSent < 1024 * 1024)
                    return $"{(_totalBytesSent / 1024.0):0.0} KB";
                return $"{(_totalBytesSent / (1024.0 * 1024.0)):0.0} MB";
            }
        }

        public StreamingEngine()
        {
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _pollTimer.Tick += OnPollTick;
        }

        // Never write the stream key into logs or error text.
        public static string MaskKey(string target)
        {
            int slash = target.LastIndexOf('/');
            return slash > 8 && slash < target.Length - 1 ? target[..(slash + 1)] + "****" : target;
        }

        // Copy-paste from YouTube Studio brings spaces, line breaks or zero-width characters.
        public static string CleanKey(string? key) =>
            new string((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '\u200B' && c != '\uFEFF').ToArray());

        // Accepts the usual mistakes: the full "rtmp://.../KEY" pasted into the key box, or the
        // key already at the end of the URL; never appends the key twice.
        public static string BuildTarget(string url, string key)
        {
            string cleanUrl = CleanKey(url);
            string cleanKey = CleanKey(key);
            if (cleanKey.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase) || cleanKey.StartsWith("srt://", StringComparison.OrdinalIgnoreCase))
                return cleanKey;
            if (cleanKey.Length == 0) return cleanUrl;
            if (cleanUrl.EndsWith("/" + cleanKey, StringComparison.Ordinal)) return cleanUrl;
            return $"{cleanUrl.TrimEnd('/')}/{cleanKey}";
        }

        // frameSource: program output surface. Pass null to stream the desktop instead.
        // audioFactory: builds a fresh program-audio mixer per connection; null = silent track.
        public void Start(string url, string key, int targetBitrateKbps, IFrameSource? frameSource = null, int fps = 30,
                          Func<ProgramAudioMixer?>? audioFactory = null, VideoEncoderKind encoder = VideoEncoderKind.X264)
        {
            if (IsActive) return;
            Encoder = encoder;
            _relaunchPending = false;
            lock (_recentErrors) _recentErrors.Clear();
            EncoderSpeed = 0;
            _slowSinceUtc = null;
            lock (_speedSamples) _speedSamples.Clear();

            _totalBytesSent = 0;
            _measuredSeconds = 0;
            _droppedFrames = 0;
            _currentBitrateKbps = 0;
            ReportedLive = false;
            LastError = string.Empty;
            ReconnectAttempt = 0;
            _everConnected = false;
            _stopping = false;
            _source = frameSource;
            _audioFactory = audioFactory;
            _bitrateKbps = targetBitrateKbps;
            _fps = Math.Clamp(fps, 1, 60);

            if (string.IsNullOrWhiteSpace(url))
            {
                Fail("Streaming URL is empty (Settings > Streaming).");
                return;
            }

            _key = CleanKey(key);
            _target = BuildTarget(url, key);
            bool isRtmp = _target.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase);
            bool isSrt = _target.StartsWith("srt://", StringComparison.OrdinalIgnoreCase)
                      || _target.StartsWith("udp://", StringComparison.OrdinalIgnoreCase);
            if (!isRtmp && !isSrt)
            {
                Fail("Unsupported target: URL must start with rtmp://, rtmps://, srt:// or udp://.");
                return;
            }
            if (RecordingEngine.FindFFmpeg() == null)
            {
                Fail("ffmpeg.exe not found. Install ffmpeg (on PATH) or set its path in Settings.");
                return;
            }

            _startTime = DateTime.UtcNow;
            if (Launch())
            {
                ReportedLive = true;
                _pollTimer.Start();
            }
        }

        private void Fail(string reason)
        {
            LastError = reason;
            _status = StreamStatus.Error;
            ReportedLive = false;
        }

        // Starts one ffmpeg connection with the saved settings. Used by Start and by reconnects.
        private bool Launch()
        {
            string? ffmpegPath = RecordingEngine.FindFFmpeg();
            if (ffmpegPath == null)
            {
                Fail("ffmpeg.exe not found.");
                return false;
            }

            try
            {
                int w = 0, h = 0;
                bool haveSurfaceFrame = _source != null && _source.TryGetFrame(out _, out w, out h) && w > 0;
                string videoInput = haveSurfaceFrame
                    ? "-thread_queue_size 64 " + ProgramSurface.FfmpegInputArgs(w, h, _fps)
                    : $"-f gdigrab -framerate {_fps} -i desktop";

                _audio = _audioFactory?.Invoke();
                HasAudio = _audio != null;
                AudioSources = _audio?.ActiveSources ?? Array.Empty<string>();
                string audioInput = _audio != null
                    ? _audio.FfmpegInputArgs
                    // RTMP ingests (YouTube/Facebook/Twitch) drop streams without an audio track.
                    : "-f lavfi -i anullsrc=channel_layout=stereo:sample_rate=48000";

                bool isSrt = !_target.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase);
                string mux = isSrt ? "-f mpegts" : "-f flv -flvflags no_duration_filesize";
                int kbps = Math.Max(300, _bitrateKbps);
                // -loglevel error -stats: stderr carries only errors and progress, so the last
                // non-progress line is the real failure reason and progress means "connected".
                // Audio is input 0: ffmpeg opens inputs in order and probes each one, and the video
                // pump only starts once the audio pipe is connected, so video-first would deadlock.
                string args = $"-hide_banner -loglevel error -stats -y {audioInput} {videoInput} " +
                              $"-map 1:v:0 -map 0:a:0 " +
                              $"{StreamEncoder.VideoArgs(Encoder, _fps, kbps)} {StreamEncoder.AudioArgs} {mux} \"{_target}\"";

                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                _audio?.Start(); // pipe must exist before ffmpeg opens it
                var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                process.Exited += OnFfmpegExited;
                string videoDesc = haveSurfaceFrame ? $"program {w}x{h}@{_fps}" : "desktop";
                Log($"[start] target={MaskKey(_target)} encoder={StreamEncoder.Describe(Encoder)} {kbps} kbps audio={string.Join('+', AudioSources)} video={videoDesc} attempt={ReconnectAttempt}");
                process.Start();
                ChildProcessJob.Add(process);
                RecordingEngine.PrioritiseEncoder(process);
                ProcessStderr.Pump(process, OnFfmpegLine, "stream");
                _ffmpegProcess = process;
                _status = StreamStatus.Connecting;

                if (haveSurfaceFrame)
                {
                    _pump = true;
                    var stdin = process.StandardInput.BaseStream;
                    var source = _source!;
                    int fw = w, fh = h, fps = _fps;
                    var gate = _audio?.Started;
                    _writer = new Thread(() => FramePump.Run(source, stdin, fw, fh, fps, () => _pump,
                                                             () => Interlocked.Increment(ref _droppedFrames), "stream", gate))
                    { IsBackground = true, Name = "stream-pump", Priority = ThreadPriority.AboveNormal };
                    _writer.Start();
                }
                return true;
            }
            catch (Exception ex)
            {
                CleanupProcess();
                Fail($"Could not start ffmpeg: {ex.Message}");
                return false;
            }
        }

        // ffmpeg exiting on its own (bad key, server refused, network lost) means the stream is down.
        private void OnFfmpegExited(object? sender, EventArgs e)
        {
            if (_stopping || !ReferenceEquals(sender, _ffmpegProcess)) return;
            try { (sender as Process)?.WaitForExit(); } catch { } // flush remaining stderr lines
            _pump = false;

            // A GPU encoder that cannot open (driver, another app holding it) must not cost the
            // show: fall back to x264 once and go again straight away.
            if (!_everConnected && Encoder != VideoEncoderKind.X264 && StreamErrorExplainer.IsEncoderFailure(Snapshot()))
            {
                Log($"[encoder] {StreamEncoder.Describe(Encoder)} failed; falling back to x264 (CPU)");
                Encoder = VideoEncoderKind.X264;
                lock (_recentErrors) _recentErrors.Clear();
                LastError = string.Empty;
                _relaunchPending = true;
                return;
            }

            // Only retry a stream that has been accepted before: a wrong key or URL fails the
            // same way every time and should be reported at once.
            if (_everConnected && ReconnectAttempt < MaxReconnectAttempts)
            {
                ReconnectAttempt++;
                _nextReconnectUtc = DateTime.UtcNow + ReconnectDelay;
                _status = StreamStatus.Reconnecting;
                return;
            }

            ReportedLive = false;
            if (string.IsNullOrEmpty(LastError)) LastError = "ffmpeg stopped unexpectedly.";
            Log($"[error] {FriendlyError.Replace(Environment.NewLine, " ")}");
            _status = StreamStatus.Error;
        }

        private void CleanupProcess()
        {
            _pump = false;
            try { _writer?.Join(1000); } catch { }
            _writer = null;

            // Both inputs must reach end-of-file for ffmpeg to flush and exit cleanly:
            // close the audio pipe first, then stdin (video) below.
            _audio?.Dispose();
            _audio = null;

            var process = _ffmpegProcess;
            _ffmpegProcess = null;
            if (process != null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        // stdin carries raw video, so a typed "q" would be read as pixels; closing
                        // the pipe is end-of-input and lets ffmpeg flush and close the connection.
                        try { process.StandardInput.Close(); } catch { }
                        if (!process.WaitForExit(3000)) process.Kill();
                    }
                }
                catch { }
                finally
                {
                    process.Dispose();
                }
            }
        }

        public void Stop()
        {
            _stopping = true;
            _pollTimer.Stop();
            _status = StreamStatus.Offline;
            _currentBitrateKbps = 0;
            ReportedLive = false;
            CleanupProcess();
            _source = null;
        }

        private static readonly Regex BitrateRegex = new(@"bitrate=\s*([0-9\.]+)\s*kbits/s", RegexOptions.Compiled);
        private static readonly Regex FrameRegex = new(@"frame=\s*(\d+)", RegexOptions.Compiled);
        private readonly Queue<(DateTime Wall, double Media)> _speedSamples = new();

        // ffmpeg's own speed= is an average since start (a 1 s startup delay still reads 0.9x after
        // 10 s), so measure media time against wall time over the last 5 seconds instead.
        private void UpdateSpeed(string line)
        {
            var t = OutTimeRegex.Match(line);
            if (!t.Success) return;
            double media = double.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
                         + double.Parse(t.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                         + double.Parse(t.Groups[3].Value, CultureInfo.InvariantCulture);
            var now = DateTime.UtcNow;
            lock (_speedSamples)
            {
                _speedSamples.Enqueue((now, media));
                while (_speedSamples.Count > 2 && now - _speedSamples.Peek().Wall > TimeSpan.FromSeconds(5)) _speedSamples.Dequeue();
                var first = _speedSamples.Peek();
                double wall = (now - first.Wall).TotalSeconds;
                if (wall < 2) return;
                EncoderSpeed = (media - first.Media) / wall;
            }
            if (EncoderSpeed < 0.97) _slowSinceUtc ??= now;
            else _slowSinceUtc = null;
        }
        private static readonly Regex OutTimeRegex = new(@"time=(\d+):(\d+):(\d+\.?\d*)", RegexOptions.Compiled);
        private long _measuredSeconds;

        // Everything ffmpeg says, so a failed show can be diagnosed afterwards.
        public static string LogPath { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Openmiks", "logs", "stream.log");
        private static readonly object LogLock = new();
        private DateTime _lastProgressLog;

        public static void Log(string line)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                    var info = new FileInfo(LogPath);
                    if (info.Exists && info.Length > 5_000_000) info.Delete();
                    File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
                }
            }
            catch { }
        }

        private void OnFfmpegLine(string? data)
        {
            if (string.IsNullOrEmpty(data)) return;
            // ffmpeg repeats the output URL in its errors; the key must never reach the UI or log.
            string line = _key.Length > 0 ? data.Replace(_key, "****") : data;

            bool progress = line.Contains("frame=", StringComparison.Ordinal) || line.Contains("size=", StringComparison.Ordinal);
            if (!progress || DateTime.UtcNow - _lastProgressLog > TimeSpan.FromSeconds(10))
            {
                if (progress) _lastProgressLog = DateTime.UtcNow;
                Log($"[ffmpeg] {line.Trim()}");
            }
            if (!progress)
            {
                LastError = line.Trim();
                lock (_recentErrors)
                {
                    _recentErrors.Add(LastError);
                    if (_recentErrors.Count > 20) _recentErrors.RemoveAt(0);
                }
                Debug.WriteLine($"[stream] {LastError}");
                return;
            }

            UpdateSpeed(line);

            // Progress with frames out means the server accepted us. ffmpeg also prints a final
            // "frame=0" line when it fails, which must not count as connected.
            var frames = FrameRegex.Match(line);
            bool framesOut = frames.Success && long.TryParse(frames.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long fcount) && fcount > 0;
            if (!_stopping && framesOut && _status is StreamStatus.Connecting)
            {
                _status = StreamStatus.Live;
                _everConnected = true;
                ReconnectAttempt = 0;
                LastError = string.Empty;
            }

            // ffmpeg prints "2500.3"; the current culture (e.g. id-ID) would read that as 25003.
            var match = BitrateRegex.Match(line);
            if (match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double br))
            {
                _currentBitrateKbps = br;
            }

            // Total sent is measured from ffmpeg's own output clock, not recomputed from bitrate.
            var time = OutTimeRegex.Match(line);
            if (time.Success)
            {
                _measuredSeconds = (long.Parse(time.Groups[1].Value, CultureInfo.InvariantCulture) * 3600)
                                 + (long.Parse(time.Groups[2].Value, CultureInfo.InvariantCulture) * 60)
                                 + (long)double.Parse(time.Groups[3].Value, CultureInfo.InvariantCulture);
            }
        }

        private void OnPollTick(object? sender, EventArgs e)
        {
            if (_relaunchPending)
            {
                _relaunchPending = false;
                CleanupProcess();
                if (!_stopping) Launch();
                return;
            }

            if (_status == StreamStatus.Reconnecting && DateTime.UtcNow >= _nextReconnectUtc)
            {
                CleanupProcess();
                if (!_stopping) Launch();
                return;
            }

            if (_status != StreamStatus.Live) return;
            long bytes = (long)(_measuredSeconds * _currentBitrateKbps * 1000.0 / 8.0);
            if (bytes > _totalBytesSent) _totalBytesSent = bytes;
        }
    }
}
