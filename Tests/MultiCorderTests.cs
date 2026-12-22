using System.IO;
using Openmiks.Models;
using Openmiks.Services;
using InputType = Openmiks.Models.InputType;

namespace Openmiks.Tests
{
    // MultiCorder input selection and ISO files. Runs as part of --test.
    public static class MultiCorderTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        public static void RunAll()
        {
            SkipsInputsWithoutVideo();
            RecordsRealIsoFile();
            Console.WriteLine("[SUCCESS] MultiCorder tests passed.");
        }

        private sealed class SolidFrames : IFrameSource
        {
            private readonly bool _live;
            public SolidFrames(bool live) => _live = live;
            public bool TryGetFrame(out byte[] buffer, out int width, out int height)
            {
                width = 320;
                height = 180;
                buffer = new byte[width * height * 4];
                for (int i = 0; i < buffer.Length; i += 4) { buffer[i + 1] = 200; buffer[i + 3] = 255; }
                return _live;
            }
        }

        private sealed class FakeRecorder : IIsoRecorder
        {
            public static readonly List<string> Started = new();
            public static int Stopped;
            private string _tag = "";
            public bool Start(IFrameSource frames, string tag) { _tag = tag; Started.Add(tag); return true; }
            public void Stop() => Stopped++;
            public string LastError => "";
            public string CurrentFilePath => $"Openmiks_ISO_{_tag}.mp4";
        }

        private static void SkipsInputsWithoutVideo()
        {
            var cam = new InputItem { Number = 1, Title = "Cam 1 (wide)", Type = InputType.Camera };
            var dead = new InputItem { Number = 2, Title = "Cam 2", Type = InputType.Camera };
            var logo = new InputItem { Number = 3, Title = "Logo", Type = InputType.Image };
            var mc = new MultiCorderEngine(() => new FakeRecorder(),
                i => i == cam ? new SolidFrames(true) : i == dead ? new SolidFrames(false) : null);

            int n = mc.Start(new[] { cam, dead, logo });
            Check(n == 1 && mc.IsRecording && FakeRecorder.Started.Single() == "01_Cam_1__wide",
                  "only inputs with live video start, each named after its number and title");
            Check(mc.Warnings.Count == 2 && mc.Warnings.Any(w => w.Contains("Cam 2")) && mc.Warnings.Any(w => w.Contains("Logo")),
                  "inputs without video are reported, not silently dropped");
            Check(mc.Start(new[] { cam }) == 1 && FakeRecorder.Started.Count == 1, "starting again while recording does nothing");
            mc.Stop();
            Check(!mc.IsRecording && FakeRecorder.Stopped == 1, "Stop ends every ISO recording");

            var engine = new ProductionEngine();
            engine.Inputs.Clear();
            engine.Inputs.Add(cam);
            engine.Inputs.Add(logo);
            engine.Configuration.MultiCorderInputKeys = new List<string> { logo.Key };
            Check(engine.MultiCorderInputs().Single() == logo, "the ticked inputs are the ones MultiCorder records");
        }

        private static void RecordsRealIsoFile()
        {
            if (RecordingEngine.FindFFmpeg() == null)
            {
                Console.WriteLine("[SKIP] ffmpeg not found: real ISO recording not tested");
                return;
            }
            string folder = Path.Combine(Path.GetTempPath(), $"openmiks_iso_{Guid.NewGuid():N}");
            var cfg = new VMixConfiguration { RecordingFolder = folder, RecordingFormat = "MP4", RecordingBitrateKbps = 1000, StreamingEncoder = "x264" };
            var input = new InputItem { Number = 4, Title = "Guest Cam", Type = InputType.Camera };
            var mc = new MultiCorderEngine(() => new FfmpegIsoRecorder(() => cfg, () => 25), _ => new SolidFrames(true));
            try
            {
                Check(mc.Start(new[] { input }) == 1, "an ISO recording starts through ffmpeg");
                Thread.Sleep(2000);
                string file = mc.Files.Single();
                mc.Stop();
                // Stop returns at once; ffmpeg closes the file in the background.
                Check(RecordingEngine.WaitForPendingFiles(TimeSpan.FromSeconds(30)), "the stopped ISO file is finished");
                var info = new FileInfo(file);
                Check(info.Exists && info.Length > 2000 && info.Name.StartsWith("Openmiks_ISO_04_Guest_Cam_"),
                      $"the ISO file is written with the input's name ({info.Name}, {info.Length} bytes)");
            }
            finally
            {
                mc.Stop();
                try { Directory.Delete(folder, true); } catch { }
            }
        }
    }
}
