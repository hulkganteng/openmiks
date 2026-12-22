using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Openmiks.Controls;
using Openmiks.Models;
using Openmiks.Services;
using InputType = Openmiks.Models.InputType;

namespace Openmiks.Tests
{
    // Layers, colour correction, audio processing/routing, SetText, Mark In/Out, countdown and
    // preset round-trip. Runs as part of --test.
    public static class VmixFeatureTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        // Play time, "DIRECTSHOW LIVE" and the bars label belong on the input thumbnails only:
        // drawn on Program/Preview/overlays/layers they ended up in the stream and recording.
        private static void OutputsCarryNoOperatorInfo()
        {
            foreach (var type in new[] { InputType.Video, InputType.Camera, InputType.ColorBars, InputType.DesktopCapture,
                                         InputType.Colour, InputType.AudioFile, InputType.AudioDevice })
            {
                var output = new InputDisplay { Item = new InputItem { Number = 1, Title = "x", Type = type } };
                Check(output.VideoInfo.Visibility != Visibility.Visible && output.CameraInfo.Visibility != Visibility.Visible
                      && output.DesktopInfo.Visibility != Visibility.Visible && output.BarsInfo.Visibility != Visibility.Visible
                      && output.ColourInfo.Visibility != Visibility.Visible && output.AudioInfo.Visibility != Visibility.Visible
                      && output.NoSignalInfo.Visibility != Visibility.Visible
                      && (type != InputType.Camera || output.CameraPlaceholder.Visibility != Visibility.Visible),
                      $"{type} on an output display draws no time, badge or placeholder text");
            }
            var thumb = new InputDisplay { ShowInfo = true, Item = new InputItem { Number = 1, Title = "v", Type = InputType.Video } };
            Check(thumb.VideoInfo.Visibility == Visibility.Visible, "the input thumbnail still shows the play time");
        }

        // Start() probed the file on the UI thread every time (add, restart, seek, loop): up to
        // 2.5 s of frozen UI under load. The probe now runs once per file, off the UI thread.
        private static void VideoProbeIsCachedAndOffThread()
        {
            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg == null) { Console.WriteLine("[SKIP] video probe cache (no ffmpeg)"); return; }
            string clip = Path.Combine(Path.GetTempPath(), $"om_probe_{Guid.NewGuid():N}.mp4");
            using (var make = Process.Start(new ProcessStartInfo(ffmpeg,
                       $"-hide_banner -loglevel error -y -f lavfi -i testsrc=size=320x240:rate=25 -t 1 \"{clip}\"")
                   { UseShellExecute = false, CreateNoWindow = true })!)
                make.WaitForExit(15000);
            try
            {
                Check(!FfmpegVideoPlayer.IsProbed(clip), "a new file is not probed yet");
                var task = FfmpegVideoPlayer.ProbeInBackground(clip);
                Check(task.Wait(10000) && FfmpegVideoPlayer.IsProbed(clip), "the background probe fills the cache");
                var player = new FfmpegVideoPlayer();
                var sw = Stopwatch.StartNew();
                bool started = player.Start(clip, startPlaying: false);
                double ms = sw.Elapsed.TotalMilliseconds;
                player.Dispose();
                Check(started && player.Width == 320 && player.Height == 240, "Start uses the cached size (320x240)");
                Check(ms < 250, $"Start of a probed file does not wait on a probe ({ms:0} ms)");
            }
            finally { try { File.Delete(clip); } catch { } }
        }

        // Spawning (and killing) the ffmpeg decoder took up to ~1.4 s on the UI thread when
        // several videos loaded at once. Start and Stop now return at once and the process
        // work happens on a launcher thread; a Stop during the launch must not leak a process.
        private static void VideoDecoderLaunchesOffThread()
        {
            string? ffmpeg = RecordingEngine.FindFFmpeg();
            if (ffmpeg == null) { Console.WriteLine("[SKIP] decoder launch (no ffmpeg)"); return; }
            string clip = Path.Combine(Path.GetTempPath(), $"om_launch_{Guid.NewGuid():N}.mp4");
            using (var make = Process.Start(new ProcessStartInfo(ffmpeg,
                       $"-hide_banner -loglevel error -y -f lavfi -i testsrc=size=320x240:rate=25 -t 2 \"{clip}\"")
                   { UseShellExecute = false, CreateNoWindow = true })!)
                make.WaitForExit(15000);
            try
            {
                FfmpegVideoPlayer.ProbeInBackground(clip).Wait(10000);
                FfmpegVideoPlayer.LaunchDelayForTests = TimeSpan.FromMilliseconds(800);

                var player = new FfmpegVideoPlayer();
                var sw = Stopwatch.StartNew();
                bool started = player.Start(clip);
                double startMs = sw.Elapsed.TotalMilliseconds;
                Check(started && startMs < 250, $"Start returns before the decoder process is launched ({startMs:0} ms)");
                Check(player.IsRunning, "a launching decoder already counts as running (no double restart)");
                var until = DateTime.UtcNow.AddSeconds(10);
                while (Interlocked.Read(ref player.FrameCount) == 0 && DateTime.UtcNow < until) Thread.Sleep(50);
                Check(Interlocked.Read(ref player.FrameCount) > 0, "the launched decoder delivers frames");
                int pid = player.VideoProcessForTests?.Id ?? -1;
                sw.Restart();
                player.Dispose();
                double stopMs = sw.Elapsed.TotalMilliseconds;
                Check(stopMs < 150, $"Stop does not wait for the process to die ({stopMs:0} ms)");
                bool gone = false;
                for (int i = 0; i < 50 && !gone && pid > 0; i++)
                {
                    try { using var p = Process.GetProcessById(pid); gone = p.HasExited; }
                    catch (ArgumentException) { gone = true; }
                    if (!gone) Thread.Sleep(100);
                }
                Check(gone, "the stopped decoder process is killed");

                var aborted = new FfmpegVideoPlayer();
                aborted.Start(clip);
                aborted.Dispose();                               // while still launching
                Thread.Sleep(1500);
                Check(!aborted.IsRunning && aborted.VideoProcessForTests == null,
                      "a decoder stopped during its launch leaves no process behind");
            }
            finally
            {
                FfmpegVideoPlayer.LaunchDelayForTests = TimeSpan.Zero;
                try { File.Delete(clip); } catch { }
            }
        }

        // A logo bug on air forced a 30-100 ms software render of Program for every recorded
        // frame (recordings ran at ~10 fps). The overlay is now rendered alone, cached, and
        // blended onto the decoder's frame; these are the two pieces that do the blending.
        private static void OverlayBlendOnDirectFrame()
        {
            const int w = 4, h = 3;
            var layer = new byte[w * h * 4];             // transparent everywhere...
            void Px(byte[] b, int x, int y, byte bl, byte g, byte r, byte a)
            { int i = (y * w + x) * 4; b[i] = bl; b[i + 1] = g; b[i + 2] = r; b[i + 3] = a; }
            Px(layer, 1, 1, 0, 0, 255, 255);              // ...an opaque red pixel
            Px(layer, 2, 1, 0, 64, 0, 128);               // ...a half-transparent green (premultiplied 128 -> 64)

            var bounds = ProgramSurface.OpaqueBounds(layer, w, h);
            Check(bounds == (1, 1, 3, 2), $"the overlay bounds cover only its visible pixels ({bounds})");
            Check(ProgramSurface.OpaqueBounds(new byte[w * h * 4], w, h) == (0, 0, 0, 0), "an empty overlay has empty bounds");

            var frame = new byte[w * h * 4];
            for (int i = 0; i < frame.Length; i += 4) { frame[i] = 200; frame[i + 1] = 200; frame[i + 2] = 200; frame[i + 3] = 255; }
            ProgramSurface.BlendPremultipliedOver(layer, frame, w, bounds);
            int at(int x, int y) => (y * w + x) * 4;
            Check(frame[at(1, 1)] == 0 && frame[at(1, 1) + 2] == 255 && frame[at(1, 1) + 3] == 255, "an opaque overlay pixel replaces the video");
            int gi = at(2, 1);
            Check(Math.Abs(frame[gi] - 100) <= 1 && Math.Abs(frame[gi + 1] - 164) <= 1 && frame[gi + 3] == 255,
                  $"a half-transparent overlay pixel mixes with the video ({frame[gi]},{frame[gi + 1]},{frame[gi + 2]})");
            Check(frame[at(0, 0)] == 200 && frame[at(3, 2)] == 200, "video outside the overlay is untouched");
        }

        public static void RunAll()
        {
            OverlayBlendOnDirectFrame();
            VideoProbeIsCachedAndOffThread();
            VideoDecoderLaunchesOffThread();
            OutputsCarryNoOperatorInfo();
            LayerApi();
            LayersRenderOnTop();
            ColourCorrectionApiAndRender();
            AudioRoutingAndAuto();
            AudioDelay();
            NoiseGate();
            Compressor();
            Equaliser();
            SetTextFields();
            MarksBoundPlayback();
            CountdownAndStopwatch();
            PresetKeepsEverything();
            AdvancedWindowLoads();
            Console.WriteLine("[SUCCESS] vMix feature tests passed.");
        }

        private static ProductionEngine EngineWith(params (string Title, Color Colour)[] inputs)
        {
            var engine = new ProductionEngine();
            engine.Inputs.Clear();
            for (int i = 0; i < inputs.Length; i++)
                engine.Inputs.Add(new InputItem { Number = i + 1, Title = inputs[i].Title, Type = InputType.Colour, SolidColor = inputs[i].Colour });
            return engine;
        }

        private static readonly Color Red = Color.FromRgb(255, 0, 0);
        private static readonly Color Blue = Color.FromRgb(0, 0, 255);

        private static void LayerApi()
        {
            var engine = EngineWith(("Main", Red), ("Guest", Blue));
            var main = engine.Inputs[0];
            engine.ExecuteApiFunction("SetLayer", "Input=1&Value=2,Guest");
            Check(main.GetLayer(2)!.InputKey == engine.Inputs[1].Key && main.HasLayers, "SetLayer puts an input (by title) on a layer");
            engine.ExecuteApiFunction("SetLayerPosition", "Input=1&Value=2,PipTopRight");
            Check(Math.Abs(main.GetLayer(2)!.X - 0.66) < 1e-9 && Math.Abs(main.GetLayer(2)!.Width - 0.30) < 1e-9, "SetLayerPosition applies a preset");
            engine.ExecuteApiFunction("SetLayerPosition", "Input=1&Value=2,0.1,0.2,0.3,0.4");
            var l2 = main.GetLayer(2)!;
            Check(l2.X == 0.1 && l2.Y == 0.2 && l2.Width == 0.3 && l2.Height == 0.4, "SetLayerPosition takes an explicit rectangle");
            engine.ExecuteApiFunction("LayerOff", "Input=1&Value=2");
            Check(!l2.IsOn, "LayerOff hides the layer");
            engine.ExecuteApiFunction("MultiViewOverlay", "Input=1&Value=2");
            Check(l2.IsOn, "MultiViewOverlay toggles it back on");
            engine.ExecuteApiFunction("SetLayer", "Input=1&Value=2,1");
            Check(l2.InputKey == engine.Inputs[1].Key, "an input cannot be put on its own layer");
            engine.ExecuteApiFunction("SetLayer", "Input=1&Value=2");
            Check(!l2.IsUsed && !main.HasLayers, "SetLayer with no input clears the layer");
        }

        private static (byte B, byte G, byte R) Pixel(byte[] frame, int w, int x, int y)
        {
            int o = (y * w + x) * 4;
            return (frame[o], frame[o + 1], frame[o + 2]);
        }

        private static byte[] Render(FrameworkElement element, int w, int h)
        {
            element.Width = w;
            element.Height = h;
            element.Measure(new Size(w, h));
            element.Arrange(new Rect(0, 0, w, h));
            element.UpdateLayout();
            element.Measure(new Size(w, h));
            element.Arrange(new Rect(0, 0, w, h));
            element.UpdateLayout();
            return ProgramSurface.GrabAt(element, w, h) ?? throw new Exception("render failed: " + ProgramSurface.LastError);
        }

        private static void LayersRenderOnTop()
        {
            var engine = EngineWith(("Main", Red), ("Guest", Blue));
            var main = engine.Inputs[0];
            engine.SetLayer(main, "1,Guest");
            main.GetLayer(1)!.ApplyPreset("PipTopRight");

            var display = new InputDisplay { Item = main };
            const int w = 320, h = 180;
            byte[] frame = Render(display, w, h);
            var inLayer = Pixel(frame, w, (int)(w * 0.68), (int)(h * 0.07));
            var outside = Pixel(frame, w, (int)(w * 0.05), (int)(h * 0.9));
            Check(inLayer.B > 200 && inLayer.R < 60, $"the layer input is drawn inside its rectangle (got R{inLayer.R} B{inLayer.B})");
            Check(outside.R > 200 && outside.B < 60, $"the main input shows outside the layer (got R{outside.R} B{outside.B})");

            main.GetLayer(1)!.IsOn = false;
            frame = Render(display, w, h);
            inLayer = Pixel(frame, w, (int)(w * 0.68), (int)(h * 0.07));
            Check(inLayer.R > 200 && inLayer.B < 60, "a layer switched off is not drawn");
        }

        private static void ColourCorrectionApiAndRender()
        {
            var engine = EngineWith(("Main", Red));
            var main = engine.Inputs[0];
            Check(!main.HasColourCorrection, "a new input has neutral colour correction");
            engine.ExecuteApiFunction("SetCCSaturation", "Input=1&Value=0");
            Check(main.CcSaturation == 0 && main.HasColourCorrection, "SetCCSaturation sets the input's saturation");

            var display = new InputDisplay { Item = main };
            const int w = 160, h = 90;
            byte[] frame = Render(display, w, h);
            var p = Pixel(frame, w, 4, 4);
            Check(Math.Abs(p.R - p.G) < 12 && Math.Abs(p.R - p.B) < 12 && p.R is > 40 and < 120,
                  $"saturation 0 turns red into grey on screen (got R{p.R} G{p.G} B{p.B})");

            engine.ExecuteApiFunction("ResetCC", "Input=1");
            frame = Render(display, w, h);
            p = Pixel(frame, w, 4, 4);
            Check(!main.HasColourCorrection && p.R > 200 && p.G < 40, "ResetCC brings the original colour back");
        }

        private static void AudioRoutingAndAuto()
        {
            var engine = EngineWith(("Mic", Red), ("Cam", Blue));
            var mic = engine.Inputs[0];
            mic.Volume = 50;
            Check(Math.Abs(mic.MixGain() - 0.5f) < 1e-6, "MixGain follows volume");
            engine.ExecuteApiFunction("SetGain", "Input=1&Value=6");
            Check(Math.Abs(mic.MixGain() - 0.5 * Math.Pow(10, 6 / 20.0)) < 1e-4, "SetGain adds dB of gain");
            engine.ExecuteApiFunction("AudioBusOn", "Input=1&Value=A");
            Check(mic.AudioBusses == "M,A" && mic.IsOnBus('a'), "AudioBusOn routes to bus A (bus list stays M,A)");
            engine.ExecuteApiFunction("AudioBusOff", "Input=1&Value=M");
            Check(mic.MixGain() == 0 && mic.AudioBusses == "A", "taking an input off Master removes it from the program mix");
            engine.ExecuteApiFunction("AudioBusOn", "Input=1&Value=M");

            engine.ExecuteApiFunction("AudioAutoOn", "Input=1");
            engine.SetProgram(2);
            Check(mic.MixGain() == 0, "Audio Auto: silent while the input is off air");
            engine.SetProgram(1);
            Check(mic.MixGain() > 0, "Audio Auto: heard once the input is on Program");
        }

        // 0.001, 0.002, ... so a sample's value says where it came from.
        private sealed class RampProvider : ISampleProvider
        {
            private int _n;
            public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
            public int Read(float[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++) buffer[offset + i] = ++_n * 0.001f;
                return count;
            }
        }

        private static float[] Run(ISampleProvider p, int samples)
        {
            var buf = new float[samples];
            int done = 0;
            while (done < samples) done += p.Read(buf, done, Math.Min(960, samples - done));
            return buf;
        }

        private static float Peak(float[] s, int from) => s.Skip(from).Max(Math.Abs);

        private static void AudioDelay()
        {
            var settings = AudioProcessingSettings.None with { DelayMs = 10 };
            var proc = new InputAudioProcessor(new RampProvider(), () => settings);
            var outp = Run(proc, 4000);
            Check(outp[959] == 0 && Math.Abs(outp[960] - 0.001f) < 1e-6, "a 10 ms delay holds the first sample back exactly 480 frames");
        }

        private static ISampleProvider Sine(double freq, double gain) =>
            new SignalGenerator(48000, 2) { Frequency = freq, Gain = gain, Type = SignalGeneratorType.Sin };

        private static void NoiseGate()
        {
            var closed = AudioProcessingSettings.None with { GateEnabled = true, GateThresholdDb = -30 };
            var quiet = Run(new InputAudioProcessor(Sine(440, 0.01), () => closed), 48000 * 2);
            Check(Peak(quiet, 48000) < 0.001, "the gate silences a -40 dB signal under a -30 dB threshold");

            var open = AudioProcessingSettings.None with { GateEnabled = true, GateThresholdDb = -50 };
            var passed = Run(new InputAudioProcessor(Sine(440, 0.01), () => open), 48000 * 2);
            Check(Peak(passed, 48000) > 0.009, "the gate lets it through with a -50 dB threshold");
        }

        private static void Compressor()
        {
            var comp = AudioProcessingSettings.None with { CompressorEnabled = true, CompThresholdDb = -20, CompRatio = 4 };
            var outp = Run(new InputAudioProcessor(Sine(440, 1.0), () => comp), 48000 * 2);
            float peak = Peak(outp, 48000);
            Check(peak is > 0.12f and < 0.26f, $"4:1 above -20 dB brings a 0 dB sine down to about -15 dB (peak {peak:0.000})");
        }

        private static void Equaliser()
        {
            var eq = AudioProcessingSettings.None with { EqEnabled = true, EqLowDb = -12 };
            float low = Peak(Run(new InputAudioProcessor(Sine(50, 0.5), () => eq), 48000), 24000);
            float high = Peak(Run(new InputAudioProcessor(Sine(5000, 0.5), () => eq), 48000), 24000);
            Check(low < 0.2f, $"-12 dB low shelf cuts a 50 Hz tone (peak {low:0.000} from 0.5)");
            Check(high > 0.4f, $"and leaves a 5 kHz tone alone (peak {high:0.000})");
        }

        private static void SetTextFields()
        {
            var engine = EngineWith(("Lower Third", Red));
            var t = engine.Inputs[0];
            engine.ExecuteApiFunction("SetText", "Input=1&SelectedName=Headline.Text&Value=Budi%20Santoso");
            Check(t.Headline == "Budi Santoso" && t.TitleTexts["Headline"] == "Budi Santoso", "SetText Headline.Text fills the headline");
            engine.ExecuteApiFunction("SetText", "Input=1&SelectedName=Score.Text&Value=3");
            Check(t.TitleTexts["score"] == "3" && t.Headline == "Budi Santoso", "SetText on another field keeps it separate");
        }

        private static void MarksBoundPlayback()
        {
            var clock = new Openmiks.Models.MediaClock();
            clock.Attach("clip.mp4", playing: false);
            var dur = TimeSpan.FromSeconds(10);
            TimeSpan mi = TimeSpan.FromSeconds(2), mo = TimeSpan.FromSeconds(4);
            clock.Seek(TimeSpan.FromSeconds(5));
            Check(clock.Position(dur, true, mi, mo) == TimeSpan.FromSeconds(3), "looping wraps from Mark Out back to Mark In");
            Check(clock.Position(dur, false, mi, mo) == mo, "without loop the clip holds at Mark Out");
            clock.Seek(TimeSpan.FromSeconds(1));
            Check(clock.Position(dur, true, mi, mo) == mi, "a position before Mark In plays from Mark In");
            Check(clock.Position(dur, true) == TimeSpan.FromSeconds(1), "no marks: unchanged behaviour");

            var engine = EngineWith(("Clip", Red));
            var item = engine.Inputs[0];
            item.IsPlaying = false;
            engine.ExecuteApiFunction("SetPosition", "Input=1&Value=2500");
            engine.ExecuteApiFunction("MarkIn", "Input=1");
            Check(item.MarkIn == TimeSpan.FromMilliseconds(2500), "MarkIn takes the current position (after SetPosition)");
            engine.ExecuteApiFunction("SetPosition", "Input=1&Value=7000");
            engine.ExecuteApiFunction("Restart", "Input=1");
            Check(item.CurrentMediaPosition() == TimeSpan.FromMilliseconds(2500), "Restart goes back to Mark In");
            engine.ExecuteApiFunction("MarkReset", "Input=1");
            Check(item.MarkIn == null && item.MarkOut == null, "MarkReset clears both marks");
        }

        private static void CountdownAndStopwatch()
        {
            var now = new DateTime(2026, 12, 22, 14, 3, 9);
            Check(InputItem.FormatClock(ClockMode.TimeOfDay, now, TimeSpan.Zero, TimeSpan.Zero) == "14:03:09", "time of day");
            Check(InputItem.FormatClock(ClockMode.Countdown, now, TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(75)) == "00:08:45", "countdown counts down");
            Check(InputItem.FormatClock(ClockMode.Countdown, now, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2)) == "00:00:00", "countdown stops at zero");
            Check(InputItem.FormatClock(ClockMode.Stopwatch, now, TimeSpan.Zero, TimeSpan.FromSeconds(3725)) == "01:02:05", "stopwatch counts up");

            var engine = EngineWith(("Clock", Red));
            var c = engine.Inputs[0];
            engine.ExecuteApiFunction("SetCountdown", "Input=1&Value=00:10:00");
            Check(c.ClockMode == ClockMode.Countdown && c.CountdownDuration == TimeSpan.FromMinutes(10), "SetCountdown switches to countdown mode");
            engine.ExecuteApiFunction("StartCountdown", "Input=1");
            Check(c.IsTimerRunning, "StartCountdown runs the timer");
            engine.ExecuteApiFunction("PauseCountdown", "Input=1");
            Check(!c.IsTimerRunning, "PauseCountdown pauses it");
            c.AdvanceTimer(TimeSpan.FromSeconds(30));
            Check(c.ClockText(now).StartsWith("00:09:"), "elapsed time comes off the countdown");
            engine.ExecuteApiFunction("StopCountdown", "Input=1");
            Check(c.ClockText(now) == "00:10:00", "StopCountdown resets to the full duration");
        }

        private static void AdvancedWindowLoads()
        {
            var engine = EngineWith(("Main", Red), ("Guest", Blue));
            var win = new Views.InputAdvancedWindow(engine.Inputs[0], engine.Inputs);
            Check(win.LayerList.Items.Count == InputLayer.Count && win.BusPanel.Children.Count == 8
                  && win.LayerChoices.Count == 2, "the Colour/Layers/Audio/Media window loads with 10 layers, 8 busses, other inputs to pick");
            win.Close();
        }

        private static void PresetKeepsEverything()
        {
            var engine = EngineWith(("Main", Red), ("Guest", Blue));
            var main = engine.Inputs[0];
            main.FilePath = @"C:\clips\show open.mp4";
            main.IsLoop = false;
            main.CcHue = 45;
            main.GainDb = 3.5;
            main.EqEnabled = true;
            main.EqHighDb = -4;
            main.AudioFollowsVideo = true;
            main.SetBus('B', true);
            main.MarkOut = TimeSpan.FromSeconds(12.5);
            main.ClockMode = ClockMode.Stopwatch;
            main.SetTitleText("Name.Text", "Rina");
            main.ZoomX = 0.5;
            engine.SetLayer(main, "3,Guest");
            main.GetLayer(3)!.SetRect(0.1, 0.2, 0.3, 0.4);
            main.GetLayer(3)!.IsOn = false;

            string path = Path.Combine(Path.GetTempPath(), $"openmiks_preset_{Guid.NewGuid():N}.vmix");
            try
            {
                PresetService.SavePreset(path, engine, engine.Configuration);
                var loaded = new ProductionEngine();
                Check(PresetService.LoadPreset(path, loaded, loaded.Configuration), "preset loads");
                var m = loaded.Inputs.First(i => i.Title == "Main");
                Check(m.FilePath == @"C:\clips\show open.mp4" && !m.IsLoop, "file path and loop survive a preset");
                Check(m.CcHue == 45 && m.ZoomX == 0.5, "colour correction and transform survive");
                Check(m.GainDb == 3.5 && m.EqEnabled && m.EqHighDb == -4 && m.AudioFollowsVideo && m.AudioBusses == "M,B",
                      "audio processing and routing survive");
                Check(m.MarkOut == TimeSpan.FromSeconds(12.5) && m.MarkIn == null, "marks survive (unset stays unset)");
                Check(m.ClockMode == ClockMode.Stopwatch && m.TitleTexts["Name"] == "Rina", "clock mode and title fields survive");
                var l3 = m.GetLayer(3)!;
                var guest = loaded.Inputs.First(i => i.Title == "Guest");
                Check(l3.InputKey == guest.Key && !l3.IsOn && l3.X == 0.1 && l3.Height == 0.4, "layers survive with position and on/off");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
