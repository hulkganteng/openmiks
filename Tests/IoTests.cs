using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Openmiks.Models;
using Openmiks.Services;
using InputType = Openmiks.Models.InputType;

namespace Openmiks.Tests
{
    // PTZ (VISCA), SRT/UDP stream inputs and NDI output plumbing. Runs as part of --test.
    public static class IoTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        public static void RunAll()
        {
            PtzAddressAndFraming();
            PtzPacketsReachTheCamera();
            StreamUrlsAreRecognised();
            SrtStreamInputReceivesVideo();
            NdiPlumbing();
            Console.WriteLine("[SUCCESS] I/O tests passed.");
        }

        private static void PtzAddressAndFraming()
        {
            var sony = PtzControllerService.ParseAddress("192.168.1.20");
            Check(sony is { Host: "192.168.1.20", Port: 52381, Tcp: false, SonyHeader: true }, "a bare IP is Sony VISCA over IP on UDP 52381");
            var raw = PtzControllerService.ParseAddress("10.0.0.5:1259");
            Check(raw is { Port: 1259, SonyHeader: false, Tcp: false }, "ip:1259 is raw VISCA over UDP (PTZOptics)");
            var tcp = PtzControllerService.ParseAddress("tcp://10.0.0.5");
            Check(tcp is { Port: 5678, Tcp: true, SonyHeader: false }, "tcp:// is raw VISCA over TCP, port 5678 by default");

            byte[] cmd = { 0x81, 0x01, 0x04, 0x07, 0x00, 0xFF };
            byte[] p = PtzControllerService.BuildPacket(cmd, true, 0x01020304);
            Check(p.Length == 14 && p[0] == 0x01 && p[1] == 0x00 && p[3] == 6 && p[4] == 1 && p[7] == 4 && p[8] == 0x81,
                  "Sony framing: 01 00, payload length, 4-byte sequence, then the command");
            Check(PtzControllerService.BuildPacket(cmd, false, 9).SequenceEqual(cmd), "raw VISCA is the command alone");
        }

        private static byte[] Receive(UdpClient udp)
        {
            var task = udp.ReceiveAsync();
            if (!task.Wait(2000)) throw new Exception("no VISCA packet arrived");
            return task.Result.Buffer;
        }

        private static void PtzPacketsReachTheCamera()
        {
            using var camera = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)camera.Client.LocalEndPoint!).Port;

            var engine = new ProductionEngine();
            engine.Inputs.Clear();
            engine.Inputs.Add(new InputItem { Number = 1, Title = "PTZ Cam", Type = InputType.Camera, PtzIpAddress = $"127.0.0.1:{port}" });

            engine.ExecuteApiFunction("PTZMoveLeft", "Input=1&Value=1");
            byte[] left = Receive(camera);
            // VISCA's top speeds: pan 0x18 (24), tilt 0x14 (20).
            Check(left.SequenceEqual(new byte[] { 0x81, 0x01, 0x06, 0x01, 24, 20, 0x01, 0x03, 0xFF }),
                  "PTZMoveLeft with Input= reaches the input's camera at full speed (Value=1)");

            engine.ExecuteApiFunction("PTZMoveToPreset", "Input=PTZ%20Cam&Value=3");
            byte[] preset = Receive(camera);
            Check(preset.SequenceEqual(new byte[] { 0x81, 0x01, 0x04, 0x3F, 0x02, 3, 0xFF }), "PTZMoveToPreset recalls preset 3");

            engine.ExecuteApiFunction("PTZStop", $"Value=127.0.0.1:{port}");
            Check(Receive(camera)[2] == 0x06, "the old form (Value = camera address) still works");

            uint seq = BitConverter.ToUInt32(PtzControllerService.BuildPacket(new byte[] { 1 }, true, 5).Skip(4).Take(4).Reverse().ToArray());
            Check(seq == 5, "sequence numbers are written big-endian");
        }

        private static void StreamUrlsAreRecognised()
        {
            foreach (var url in new[] { "srt://0.0.0.0:9000?mode=listener", "rtmp://host/live/key", "RTSP://cam/stream", "udp://@:1234", "https://x/live.m3u8" })
                Check(FfmpegVideoPlayer.IsNetworkUrl(url) && FfmpegVideoPlayer.ShouldUseFfmpeg(url), $"{url} is a stream input decoded by ffmpeg");
            Check(!FfmpegVideoPlayer.IsNetworkUrl(@"C:\clips\a.mp4"), "a file path is not a stream");
            string args = FfmpegVideoPlayer.NetworkArgs("srt://h:1", 1280, 720, withAudio: false);
            Check(!args.Contains("-stream_loop") && !args.Contains(" -re ") && !args.Contains("pipe:2"),
                  "live streams are read as they come (no -re, no loop) and video-only when asked");
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static void SrtStreamInputReceivesVideo()
        {
            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg == null)
            {
                Console.WriteLine("[SKIP] ffmpeg not found: SRT input not tested");
                return;
            }
            int port = FreePort();
            var player = new FfmpegVideoPlayer();
            Process? sender = null;
            try
            {
                Check(player.Start($"srt://127.0.0.1:{port}?mode=listener", startPlaying: true), "an SRT listener input starts");
                Thread.Sleep(800);
                sender = Process.Start(new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-hide_banner -loglevel error -re -f lavfi -i testsrc=size=640x360:rate=25 -f lavfi -i sine=frequency=440 " +
                                $"-t 8 -c:v libx264 -preset ultrafast -tune zerolatency -g 25 -c:a aac -f mpegts \"srt://127.0.0.1:{port}?mode=caller\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                });
                var sw = Stopwatch.StartNew();
                while (Interlocked.Read(ref player.FrameCount) < 10 && sw.ElapsedMilliseconds < 10000) Thread.Sleep(100);
                long frames = Interlocked.Read(ref player.FrameCount);
                Check(frames >= 10, $"video arrives over SRT from a caller ({frames} frames in {sw.ElapsedMilliseconds} ms)");
                Check(player.IsConnected && player.Width == FfmpegVideoPlayer.NetworkWidth, "the stream shows as connected, scaled to 1280x720");

                byte[] buf = Array.Empty<byte>();
                Check(player.TryCopyFrame(ref buf, out int w, out int h) && w * h * 4 == buf.Length && buf.Any(b => b != 0),
                      "its frames can be ISO-recorded by MultiCorder");
            }
            finally
            {
                player.Stop();
                try { if (sender is { HasExited: false }) sender.Kill(true); } catch { }
            }
        }

        private sealed class NoFrames : IFrameSource
        {
            public bool TryGetFrame(out byte[] buffer, out int width, out int height)
            {
                buffer = Array.Empty<byte>();
                width = height = 0;
                return false;
            }
        }

        private static void NdiPlumbing()
        {
            Check(NdiOutput.StructSize == 72, "NDIlib_video_frame_v2_t marshals to the SDK's 72 bytes on x64");
            Check(NdiOutput.FourCcBgrx == 0x58524742, "BGRX FourCC matches NDI_LIB_FOURCC('B','G','R','X')");
            if (NdiRuntime.FindLibrary() == null)
            {
                var ndi = new NdiOutput();
                Check(!ndi.Start("Test", new NoFrames(), 30) && ndi.LastError.Contains("not installed") && !ndi.IsRunning,
                      "without the NDI runtime, NDI output refuses cleanly with a reason");
                var engine = new ProductionEngine();
                engine.Configuration.EnableNdi = true;
                engine.ProgramFrames = new NoFrames();
                Check(engine.ApplyNdiOutput()?.Contains("not installed") == true, "the engine reports why NDI output cannot start");
                Console.WriteLine("[SKIP] NDI runtime not installed: sending to a real NDI receiver not tested");
            }
            else
            {
                var ndi = new NdiOutput();
                Check(ndi.Start("Openmiks Test", new NoFrames(), 30) && ndi.IsRunning, "NDI output starts with the runtime present");
                ndi.Stop();
            }
        }
    }
}
