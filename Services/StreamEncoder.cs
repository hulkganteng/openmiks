using System.Diagnostics;

namespace Openmiks.Services
{
    public enum VideoEncoderKind
    {
        X264,  // CPU (libx264)
        Qsv,   // Intel Quick Sync
        Nvenc, // NVIDIA
        Amf    // AMD
    }

    // H.264 settings that follow YouTube's live encoder guide
    // (https://support.google.com/youtube/answer/2853702): CBR, keyframe every 2 s, closed GOP,
    // 2 B-frames, High profile, 4:2:0 Rec.709 SDR, AAC 128 kbps stereo.
    public static class StreamEncoder
    {
        public const string AudioArgs = "-c:a aac -b:a 128k -ar 44100 -ac 2";

        // Rec.709 conversion from the BGRA program surface (swscale defaults to Rec.601, which
        // shifts colours on YouTube) plus the matching stream tags.
        private static string ColorArgs(string pixFmt) =>
            $"-vf \"scale=out_color_matrix=bt709:out_range=tv,format={pixFmt}\" " +
            "-colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv";

        public static string VideoArgs(VideoEncoderKind kind, int fps, int kbps)
        {
            int gop = Math.Max(1, fps * 2);
            string rate = $"-b:v {kbps}k -maxrate {kbps}k -bufsize {kbps * 2}k";
            return kind switch
            {
                VideoEncoderKind.Qsv =>
                    $"{ColorArgs("nv12")} -c:v h264_qsv -preset veryfast -profile:v high {rate} " +
                    $"-g {gop} -bf 2 -idr_interval 0 -look_ahead 0",
                VideoEncoderKind.Nvenc =>
                    $"{ColorArgs("yuv420p")} -c:v h264_nvenc -preset p4 -tune hq -profile:v high -rc cbr {rate} " +
                    $"-g {gop} -bf 2 -strict_gop 1 -no-scenecut 1",
                VideoEncoderKind.Amf =>
                    $"{ColorArgs("nv12")} -c:v h264_amf -usage transcoding -quality balanced -profile:v high -rc cbr {rate} " +
                    $"-g {gop} -bf 2",
                _ =>
                    // nal-hrd=cbr pads quiet scenes so YouTube never sees the bitrate collapse.
                    $"{ColorArgs("yuv420p")} -c:v libx264 -preset veryfast -profile:v high {rate} -minrate {kbps}k " +
                    $"-g {gop} -keyint_min {gop} -sc_threshold 0 -bf 2 -flags +cgop -x264-params nal-hrd=cbr:force-cfr=1"
            };
        }

        public static string Describe(VideoEncoderKind kind) => kind switch
        {
            VideoEncoderKind.Qsv => "Intel QuickSync (GPU)",
            VideoEncoderKind.Nvenc => "NVIDIA NVENC (GPU)",
            VideoEncoderKind.Amf => "AMD AMF (GPU)",
            _ => "x264 (CPU)"
        };

        public static string ConfigName(VideoEncoderKind kind) => kind.ToString().ToLowerInvariant();

        // Settings value: "auto" picks the first working hardware encoder, else x264.
        public static VideoEncoderKind Resolve(string? setting)
        {
            string s = (setting ?? "auto").Trim().ToLowerInvariant();
            foreach (VideoEncoderKind k in Enum.GetValues<VideoEncoderKind>())
                if (s == ConfigName(k)) return k;
            return DetectedHardware ?? VideoEncoderKind.X264;
        }

        private static readonly object ProbeLock = new();
        private static Task? _probe;
        private static VideoEncoderKind? _detected;
        public static VideoEncoderKind? DetectedHardware
        {
            get
            {
                // Wait a little for a probe in flight; never block a Go Live for long.
                try { _probe?.Wait(4000); } catch { }
                return _detected;
            }
        }

        // Tries each GPU encoder with a short real encode (an encoder listed by ffmpeg can still
        // fail without the driver), once per app run, in the background.
        public static void StartHardwareProbe()
        {
            lock (ProbeLock)
            {
                if (_probe != null) return;
                _probe = Task.Run(() =>
                {
                    string? ffmpeg = RecordingEngine.FindFFmpeg();
                    if (ffmpeg == null) return;
                    foreach (var kind in new[] { VideoEncoderKind.Nvenc, VideoEncoderKind.Qsv, VideoEncoderKind.Amf })
                    {
                        if (Works(ffmpeg, kind))
                        {
                            _detected = kind;
                            StreamingEngine.Log($"[encoder] hardware encoder available: {Describe(kind)}");
                            return;
                        }
                    }
                    StreamingEngine.Log("[encoder] no hardware encoder; using x264 (CPU)");
                });
            }
        }

        public static bool Works(string ffmpeg, VideoEncoderKind kind)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-hide_banner -loglevel error -f lavfi -i color=s=1280x720:r=30 -frames:v 30 " +
                                $"{VideoArgs(kind, 30, 3000)} -f null -",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                });
                if (p == null) return false;
                ChildProcessJob.Add(p);
                p.StandardError.ReadToEnd();
                if (!p.WaitForExit(15000)) { p.Kill(); return false; }
                return p.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
