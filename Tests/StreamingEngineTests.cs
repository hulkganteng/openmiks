using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using NAudio.Wave.SampleProviders;
using Openmiks.Services;

namespace Openmiks.Tests
{
    // End-to-end streaming checks against a local RTMP listener (ffmpeg -listen 1).
    // Run with: Openmiks.exe --test-stream
    public static class StreamingEngineTests
    {
        private const string Url = "rtmp://127.0.0.1:19350/live";

        private sealed class ResizingFrameSource : IFrameSource
        {
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            public int ResizeAfterMs { get; init; } = int.MaxValue;

            public bool TryGetFrame(out byte[] buffer, out int width, out int height)
            {
                bool big = _clock.ElapsedMilliseconds > ResizeAfterMs;
                width = big ? 322 : 320;
                height = big ? 182 : 180;
                buffer = new byte[width * height * 4];
                for (int i = 3; i < buffer.Length; i += 4) buffer[i] = 255;
                return true;
            }
        }

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        // Lets DispatcherTimers (stream poll/reconnect timer) run while the test waits.
        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        private static bool WaitFor(Func<bool> condition, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (!condition() && sw.ElapsedMilliseconds < timeoutMs) Pump(100);
            return condition();
        }

        private static ProgramAudioMixer ToneMixer() =>
            new(Array.Empty<AudioSourceSpec>(), () => 1f,
                new[] { ("tone", (NAudio.Wave.ISampleProvider)new SignalGenerator(ProgramAudioMixer.SampleRate, ProgramAudioMixer.Channels)
                { Type = SignalGeneratorType.Sin, Frequency = 440, Gain = 0.3 }) });

        public static void RunAll()
        {
            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg == null)
            {
                Console.WriteLine("[INFO] ffmpeg not found; streaming tests skipped.");
                return;
            }

            YouTubeInputHandling();
            StreamsAudioAndVideoInSync(ffmpeg);
            foreach (var kind in new[] { VideoEncoderKind.X264, VideoEncoderKind.Qsv })
            {
                if (StreamEncoder.Works(ffmpeg, kind)) MeetsYouTubeEncoderSpec(ffmpeg, kind);
                else Console.WriteLine($"[INFO] {StreamEncoder.Describe(kind)} not available here; spec test skipped.");
            }
            if (!StreamEncoder.Works(ffmpeg, VideoEncoderKind.Nvenc)) BrokenGpuEncoderFallsBackToCpu(ffmpeg);
            KeyNeverLeaks();
            BadTargetReportsError();
            ReconnectsAfterServerDrop(ffmpeg);
            RecordingHasPictureAndSound(ffmpeg);
            Console.WriteLine("[SUCCESS] Streaming tests passed.");
        }

        private static Process Listen(string ffmpeg, string outFile)
        {
            var p = Process.Start(new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = $"-hide_banner -loglevel warning -listen 1 -i {Url}/test -c copy -f flv \"{outFile}\"",
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            })!;
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) Console.WriteLine($"[listener] {e.Data}"); };
            p.BeginErrorReadLine();
            return p;
        }

        private static void StreamsAudioAndVideoInSync(string ffmpeg)
        {
            string outFile = Path.Combine(Path.GetTempPath(), $"openmiks_stream_{Guid.NewGuid():N}.flv");
            using var listener = Listen(ffmpeg, outFile);
            Thread.Sleep(800);

            var engine = new StreamingEngine();
            engine.Start(Url, "test", 1500, new ResizingFrameSource { ResizeAfterMs = 2000 }, 30, ToneMixer);
            Check(engine.ReportedLive && engine.HasAudio, "stream starts with an encoder and a program-audio mixer");
            Check(WaitFor(() => engine.IsLive, 5000), $"status turns LIVE once the server accepts data (status {engine.Status})");

            const int seconds = 6;
            Pump(seconds * 1000);
            Check(engine.Status == StreamStatus.Live, $"stream still live after {seconds}s (status {engine.Status}, {engine.LastError})");
            engine.Stop();
            listener.WaitForExit(5000);
            if (!listener.HasExited) listener.Kill();

            double video = Probe(ffmpeg, outFile, "v:0");
            double audio = Probe(ffmpeg, outFile, "a:0");
            Check(video > seconds - 1.5 && video < seconds + 2, $"video runs at wall-clock speed (got {video:0.00}s)");
            Check(Math.Abs(video - audio) < 0.35, $"audio and video timelines match: lip-sync (video {video:0.00}s, audio {audio:0.00}s)");
            double meanDb = MeanVolume(ffmpeg, outFile);
            Check(meanDb > -30, $"audio track carries the program mix, not silence (mean {meanDb:0.0} dB)");
            File.Delete(outFile);
        }

        private static void YouTubeInputHandling()
        {
            const string url = "rtmps://a.rtmps.youtube.com:443/live2";
            const string key = "abcd-efgh-ijkl-mnop-qrst";
            Check(StreamingEngine.BuildTarget(url, key) == $"{url}/{key}", "URL + key are joined once");
            Check(StreamingEngine.BuildTarget(url + "/", " abcd-efgh-ijkl-mnop-qrst\u200B\r\n") == $"{url}/{key}",
                  "pasted key with spaces, line break or zero-width char is cleaned");
            Check(StreamingEngine.BuildTarget($"{url}/{key}", key) == $"{url}/{key}", "key already in the URL is not appended twice");
            Check(StreamingEngine.BuildTarget("", $"{url}/{key}") == $"{url}/{key}", "full ingest URL pasted into the key box still works");

            string rejected = StreamErrorExplainer.Explain($"{url}/****",
                new[] { $"[out#0/flv] Error opening output {url}/****: I/O error" }, wasLive: false, "Error opening output files: I/O error");
            Check(rejected.Contains("Stream key salah") && rejected.Contains("24 jam"),
                  "YouTube rejecting the key explains key / live-activation causes in Indonesian");
            string blocked = StreamErrorExplainer.Explain($"{url}/****", new[] { "Connection to tcp://a.rtmps.youtube.com:443 failed: Connection timed out" }, false, "timed out");
            Check(blocked.Contains("rtmp://a.rtmp.youtube.com/live2"), "a blocked port suggests the other YouTube ingest URL");

            Check(Services.ProductionEngine.YouTubeMinimumKbps(1080) == 5000 && Services.ProductionEngine.YouTubeMinimumKbps(720) == 3000,
                  "YouTube minimum bitrates match the published table (1080p 5 Mbps, 720p 3 Mbps)");
        }

        private static void MeetsYouTubeEncoderSpec(string ffmpeg, VideoEncoderKind kind)
        {
            string outFile = Path.Combine(Path.GetTempPath(), $"openmiks_yt_{Guid.NewGuid():N}.flv");
            using var listener = Listen(ffmpeg, outFile);
            Thread.Sleep(800);
            var engine = new StreamingEngine();
            engine.Start(Url, "test", 3000, new ResizingFrameSource(), 30, ToneMixer, kind);
            Check(WaitFor(() => engine.IsLive, 8000), $"{StreamEncoder.Describe(kind)}: goes LIVE");
            Pump(7000);
            Check(engine.Encoder == kind && engine.EncoderSpeed > 0.9, $"{StreamEncoder.Describe(kind)}: keeps real time (speed {engine.EncoderSpeed:0.00}x)");
            engine.Stop();
            listener.WaitForExit(5000);
            if (!listener.HasExited) listener.Kill();

            string ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
            string v = Run(ffprobe, $"-v error -select_streams v:0 -show_entries stream=codec_name,profile,pix_fmt,color_space,has_b_frames -of compact \"{outFile}\"", false);
            string a = Run(ffprobe, $"-v error -select_streams a:0 -show_entries stream=codec_name,sample_rate,channels -of compact \"{outFile}\"", false);
            string packets = Run(ffprobe, $"-v error -select_streams v:0 -show_entries packet=pts_time,size,flags -of csv=p=0 \"{outFile}\"", false);
            var rows = packets.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(',')).Where(r => r.Length >= 3).ToList();
            var keyTimes = rows.Where(r => r[2].Contains('K')).Select(r => double.Parse(r[0], CultureInfo.InvariantCulture)).ToList();
            var gaps = keyTimes.Zip(keyTimes.Skip(1), (x, y) => y - x).ToList();
            double seconds = rows.Count / 30.0;
            double kbps = rows.Sum(r => double.Parse(r[1], CultureInfo.InvariantCulture)) * 8 / 1000 / Math.Max(1, seconds);

            string name = StreamEncoder.Describe(kind);
            Check(v.Contains("codec_name=h264") && v.Contains("profile=High") && v.Contains("pix_fmt=yuv420p"), $"{name}: H.264 High 4:2:0 ({v.Trim()})");
            Check(v.Contains("color_space=bt709"), $"{name}: Rec.709 colour, as YouTube expects for SDR");
            Check(!v.Contains("has_b_frames=0"), $"{name}: uses B-frames");
            Check(gaps.Count >= 2 && gaps.All(g => Math.Abs(g - 2.0) < 0.05), $"{name}: keyframe every 2 s ({string.Join(", ", gaps.Select(g => g.ToString("0.00", CultureInfo.InvariantCulture)))})");
            Check(kbps > 3000 * 0.75 && kbps < 3000 * 1.25, $"{name}: constant bitrate even on a still picture ({kbps:0} kbps for 3000)");
            Check(a.Contains("codec_name=aac") && a.Contains("sample_rate=44100") && a.Contains("channels=2"), $"{name}: AAC stereo 44.1 kHz audio");
            File.Delete(outFile);
        }

        private static void BrokenGpuEncoderFallsBackToCpu(string ffmpeg)
        {
            string outFile = Path.Combine(Path.GetTempPath(), $"openmiks_fb_{Guid.NewGuid():N}.flv");
            // A real ingest accepts a new connection after a failed one; "-listen 1" serves only one,
            // so bring the test server back whenever it exits.
            var listener = Listen(ffmpeg, outFile);
            Thread.Sleep(800);
            var engine = new StreamingEngine();
            engine.Start(Url, "test", 1500, new ResizingFrameSource(), 30, ToneMixer, VideoEncoderKind.Nvenc); // no NVIDIA GPU here
            bool live = WaitFor(() =>
            {
                if (listener.HasExited) { listener.Dispose(); listener = Listen(ffmpeg, outFile); }
                return engine.IsLive;
            }, 15000);
            Check(live && engine.Encoder == VideoEncoderKind.X264,
                  $"an unusable GPU encoder falls back to x264 and still goes LIVE (status {engine.Status}, encoder {engine.Encoder})");
            engine.Stop();
            listener.WaitForExit(5000);
            if (!listener.HasExited) listener.Kill();
            listener.Dispose();
            try { File.Delete(outFile); } catch { }
        }

        private static void KeyNeverLeaks()
        {
            const string secret = "zzzz-9999-yyyy-8888-xxxx";
            var engine = new StreamingEngine();
            engine.Start("rtmp://127.0.0.1:19351/live2", secret, 1000, new ResizingFrameSource(), 30);
            WaitFor(() => engine.Status == StreamStatus.Error, 8000);
            engine.Stop();
            string log = File.Exists(StreamingEngine.LogPath) ? File.ReadAllText(StreamingEngine.LogPath) : string.Empty;
            Check(!engine.LastError.Contains(secret) && !engine.FriendlyError.Contains(secret) && !log.Contains(secret),
                  "the stream key never appears in error messages or the log");
        }

        private static void BadTargetReportsError()
        {
            var engine = new StreamingEngine();
            // Nothing listens on this port: ffmpeg must fail and the engine must say so.
            engine.Start("rtmp://127.0.0.1:19351/live", "nobody", 1000, new ResizingFrameSource(), 30);
            Check(WaitFor(() => engine.Status == StreamStatus.Error, 8000) && !engine.IsActive,
                  $"unreachable server reports Error without retrying (status {engine.Status})");
            Check(!string.IsNullOrEmpty(engine.LastError), $"error carries ffmpeg's reason: {engine.LastError}");
            engine.Stop();
        }

        private static void ReconnectsAfterServerDrop(string ffmpeg)
        {
            string first = Path.Combine(Path.GetTempPath(), $"openmiks_drop_{Guid.NewGuid():N}.flv");
            string second = Path.Combine(Path.GetTempPath(), $"openmiks_back_{Guid.NewGuid():N}.flv");
            var listener = Listen(ffmpeg, first);
            Thread.Sleep(800);

            var engine = new StreamingEngine();
            engine.Start(Url, "test", 1000, new ResizingFrameSource(), 30, ToneMixer);
            Check(WaitFor(() => engine.IsLive, 5000), "live before the network drop");
            Pump(2000);

            listener.Kill(); // server / network goes away mid-show
            listener.Dispose();
            Check(WaitFor(() => engine.Status == StreamStatus.Reconnecting, 8000),
                  $"a drop after being live switches to RECONNECTING, not OFF (status {engine.Status})");

            using var back = Listen(ffmpeg, second);
            Check(WaitFor(() => engine.IsLive, 20000), $"stream comes back LIVE by itself when the server returns (status {engine.Status})");
            engine.Stop();
            back.WaitForExit(5000);
            if (!back.HasExited) back.Kill();
            try { File.Delete(first); File.Delete(second); } catch { }
        }

        private static void RecordingHasPictureAndSound(string ffmpeg)
        {
            string folder = Path.Combine(Path.GetTempPath(), $"openmiks_rec_{Guid.NewGuid():N}");
            var rec = new RecordingEngine();
            Check(rec.Start(folder, "MP4", 2000, new ResizingFrameSource(), 30, ToneMixer), "recording starts with program audio");
            Pump(4000);
            string file = rec.Stop();
            Check(rec.Finishing.Wait(TimeSpan.FromSeconds(30)), "the stopped recording closes its file"); // Stop returns at once
            double video = Probe(ffmpeg, file, "v:0");
            double audio = Probe(ffmpeg, file, "a:0");
            Check(video > 3 && video < 5.5, $"recording runs at real speed (video {video:0.00}s for 4s)");
            Check(Math.Abs(video - audio) < 0.35, $"recording audio matches video (video {video:0.00}s, audio {audio:0.00}s)");
            Check(MeanVolume(ffmpeg, file) > -30, "recording has sound, not silence");
            try { Directory.Delete(folder, true); } catch { }
        }

        private static string Run(string exe, string args, bool stderr)
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = !stderr,
                RedirectStandardError = stderr,
                CreateNoWindow = true
            })!;
            string output = stderr ? p.StandardError.ReadToEnd() : p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return output;
        }

        // Duration of one stream from the timestamps the server actually received.
        private static double Probe(string ffmpeg, string file, string stream)
        {
            string ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, "ffprobe.exe");
            if (!File.Exists(ffprobe)) ffprobe = "ffprobe";
            string output = Run(ffprobe, $"-v error -select_streams {stream} -show_entries packet=pts_time -of csv=p=0 \"{file}\"", false);
            var times = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                              .Select(l => double.TryParse(l.Trim().TrimEnd(','), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) ? t : double.NaN)
                              .Where(t => !double.IsNaN(t)).ToList();
            return times.Count == 0 ? -1 : times.Max() - times.Min();
        }

        private static double MeanVolume(string ffmpeg, string file)
        {
            string output = Run(ffmpeg, $"-hide_banner -i \"{file}\" -map 0:a:0 -af volumedetect -f null -", true);
            var m = Regex.Match(output, @"mean_volume:\s*(-?[0-9.]+|-inf)");
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double db) ? db : -999;
        }
    }
}
