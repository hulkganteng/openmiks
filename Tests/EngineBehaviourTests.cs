using System.Globalization;
using System.Windows.Threading;
using Openmiks.Models;
using Openmiks.Services;

namespace Openmiks.Tests
{
    // Regression tests for switcher behaviour bugs (transition timing/target, T-bar, removed
    // inputs, API parsing). Runs as part of --test.
    public static class EngineBehaviourTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        // Lets DispatcherTimers (transition timer) tick while the test waits.
        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }

        public static void RunAll()
        {
            TransitionUsesRequestedDuration();
            TransitionLandsOnInputItStartedWith();
            PhysicalTBarReversesAfterCompleting();
            SetFaderIsAlways0To255();
            ApiNumbersIgnoreWindowsLocale();
            RemovingOnAirInputClearsIt();
            ProgramRendersAtOutputSize();
            MediaClockIsSharedAcrossDisplays();
            Console.WriteLine("[SUCCESS] Engine behaviour tests passed.");
        }

        private static void TransitionUsesRequestedDuration()
        {
            var engine = new ProductionEngine { TransitionDurationMs = 3000 };
            int incoming = engine.PreviewInput!.Number;
            engine.ExecuteApiFunction("Fade", "Duration=200");
            Pump(600);
            Check(!engine.IsTransitioning && engine.ProgramInput!.Number == incoming,
                  "API Fade with Duration=200 finishes in ~200 ms, not the UI's 3000 ms");
        }

        private static void TransitionLandsOnInputItStartedWith()
        {
            var engine = new ProductionEngine();
            int incoming = engine.PreviewInput!.Number;
            int other = engine.Inputs.First(i => i.Number != incoming && i != engine.ProgramInput).Number;
            engine.StartTransition(TransitionEffect.Fade, 200);
            engine.SetPreview(other); // operator clicks another input mid-transition
            Pump(600);
            Check(engine.ProgramInput!.Number == incoming,
                  $"transition puts its original target on air (expected {incoming}, got {engine.ProgramInput.Number})");
        }

        private static void PhysicalTBarReversesAfterCompleting()
        {
            var engine = new ProductionEngine();
            var a = engine.ProgramInput;
            var b = engine.PreviewInput;
            engine.SetTBar(1.0, physicalBar: true);
            Check(engine.ProgramInput == b && engine.TransitionProgress == 0, "T-bar at the top completes the transition");
            engine.SetTBar(0.9, physicalBar: true);
            Check(Math.Abs(engine.TransitionProgress - 0.1) < 1e-9,
                  "pulling the T-bar back down starts the next transition instead of jumping to 90%");
            engine.SetTBar(0.0, physicalBar: true);
            Check(engine.ProgramInput == a, "T-bar at the bottom completes the reverse pull");
        }

        private static void SetFaderIsAlways0To255()
        {
            var engine = new ProductionEngine();
            var program = engine.ProgramInput;
            engine.ExecuteApiFunction("SetFader", "Value=1");
            Check(engine.ProgramInput == program && engine.TransitionProgress < 0.01,
                  "SetFader Value=1 is 1/255, not a completed transition");
        }

        private static void ApiNumbersIgnoreWindowsLocale()
        {
            var saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("id-ID");
                var engine = new ProductionEngine();
                engine.ExecuteApiFunction("SetTBar", "Value=0.5");
                Check(Math.Abs(engine.TransitionProgress - 0.5) < 1e-9, "SetTBar Value=0.5 reads as 0.5 on Indonesian Windows");
                engine.ExecuteApiFunction("SetVolume", "Input=1&Volume=42.5");
                Check(Math.Abs(engine.Inputs.First(i => i.Number == 1).Volume - 42.5) < 1e-9,
                      "SetVolume Volume=42.5 reads as 42.5 on Indonesian Windows");
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        private static void MediaClockIsSharedAcrossDisplays()
        {
            var item = new InputItem { Number = 9, Title = "Clip", Type = InputType.Video, FilePath = "clip.mp4" };
            item.Clock.Attach("clip.mp4", playing: true);   // Preview loads the clip
            Thread.Sleep(400);
            item.Clock.Attach("clip.mp4", playing: true);   // Program loads it after a Cut
            var pos = item.Clock.Position(TimeSpan.FromSeconds(10), loop: true);
            Check(pos.TotalMilliseconds > 350, $"a second display joins the running clip instead of restarting it ({pos.TotalMilliseconds:0} ms)");

            item.IsPlaying = false;
            var paused = item.Clock.Position(null, false);
            Thread.Sleep(200);
            Check(Math.Abs((item.Clock.Position(null, false) - paused).TotalMilliseconds) < 5, "pausing the input freezes its timeline");

            item.IsPlaying = true;
            var wrapped = item.Clock.Position(TimeSpan.FromMilliseconds(300), loop: true);
            Check(wrapped < TimeSpan.FromMilliseconds(300), "a looping clip wraps around its duration");

            item.Clock.Attach("other.mp4", playing: true);
            Check(item.Clock.Position(null, false) < TimeSpan.FromMilliseconds(50), "loading a different file starts its timeline at 0");
        }

        private static void ProgramRendersAtOutputSize()
        {
            // A small panel placed away from the window corner (like the real Program monitor),
            // red left half / blue right half, must come out as a full, scaled, unshifted frame.
            var root = new System.Windows.Controls.Grid { Width = 700, Height = 500 };
            var panel = new System.Windows.Controls.Grid
            {
                Width = 320, Height = 180, Background = System.Windows.Media.Brushes.Blue,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                VerticalAlignment = System.Windows.VerticalAlignment.Top,
                Margin = new System.Windows.Thickness(150, 90, 0, 0)
            };
            panel.Children.Add(new System.Windows.Controls.Border
            {
                Width = 160,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Background = System.Windows.Media.Brushes.Red
            });
            root.Children.Add(panel);
            root.Measure(new System.Windows.Size(700, 500));
            root.Arrange(new System.Windows.Rect(0, 0, 700, 500));
            root.UpdateLayout();

            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080) })
            {
                byte[]? frame = ProgramSurface.GrabAt(panel, w, h);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 10; i++) frame = ProgramSurface.GrabAt(panel, w, h);
                double ms = sw.Elapsed.TotalMilliseconds / 10;
                Check(frame != null && frame.Length == w * h * 4, $"program renders at {w}x{h} regardless of panel size ({ms:0.0} ms/frame)");
                Check(ms < 15, $"{w}x{h} render is cheap enough for 30 fps on the UI thread ({ms:0.0} ms < 15 ms)");
                bool Red(int x, int y) { int o = (y * w + x) * 4; return frame![o + 2] > 200 && frame[o] < 50; }
                bool Blue(int x, int y) { int o = (y * w + x) * 4; return frame![o] > 200 && frame[o + 2] < 50; }
                Check(Red(2, 2) && Red(w / 4, h / 2) && Blue(w * 3 / 4, h / 2) && Blue(w - 3, h - 3),
                      $"{w}x{h} frame is scaled edge to edge, not cropped or shifted");
            }
        }

        private static void RemovingOnAirInputClearsIt()
        {
            var engine = new ProductionEngine();
            var onAir = engine.ProgramInput!;
            engine.SetOverlay(1, onAir);
            engine.Inputs.Remove(onAir);
            Check(engine.ProgramInput != null && engine.ProgramInput != onAir && engine.Inputs.Contains(engine.ProgramInput),
                  "closing the Program input puts another existing input on air");
            Check(engine.Overlay1 == null, "closing an input takes it off its overlay channel");

            engine.Inputs.Clear();
            engine.Inputs.Add(new InputItem { Number = 1, Title = "Bars", Type = InputType.ColorBars });
            Check(engine.ProgramInput?.Number == 1, "after New Preset (Clear + Add) Program points at the new input");
        }
    }
}
