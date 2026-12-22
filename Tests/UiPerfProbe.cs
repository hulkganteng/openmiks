using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Openmiks.Models;
using Openmiks.Services;
using InputType = Openmiks.Models.InputType;

namespace Openmiks.Tests
{
    // Openmiks.exe --perf <video> [count]: opens the real main window, adds <count> video inputs,
    // puts one on Program and one on Preview, then measures how late the UI thread answers
    // (what the operator feels as lag). Prints a report and exits.
    public static class UiPerfProbe
    {
        // How long ProgramSurface.GrabAt takes for a full-frame 1080p picture shown in a small
        // on-screen monitor, per bitmap scaling mode.
        public static void BenchGrab()
        {
            var wb = new System.Windows.Media.Imaging.WriteableBitmap(1920, 1080, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            var px = new byte[1920 * 1080 * 4];
            new Random(1).NextBytes(px);
            wb.WritePixels(new Int32Rect(0, 0, 1920, 1080), px, 1920 * 4, 0);
            foreach (var mode in new[] { System.Windows.Media.BitmapScalingMode.Unspecified, System.Windows.Media.BitmapScalingMode.LowQuality,
                                         System.Windows.Media.BitmapScalingMode.NearestNeighbor, System.Windows.Media.BitmapScalingMode.HighQuality })
            {
                var img = new System.Windows.Controls.Image { Source = wb, Stretch = System.Windows.Media.Stretch.Uniform };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, mode);
                var host = new System.Windows.Controls.Grid { Width = 680, Height = 382.5 };
                host.Children.Add(img);
                host.Measure(new Size(680, 382.5));
                host.Arrange(new Rect(0, 0, 680, 382.5));
                host.UpdateLayout();
                ProgramSurface.GrabAt(host, 1920, 1080);
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < 10; i++) ProgramSurface.GrabAt(host, 1920, 1080);
                Console.WriteLine($"[BENCH] grab 1080p picture, {mode}: {sw.Elapsed.TotalMilliseconds / 10:0.0} ms");
            }
        }

        public static void Run(MainWindow window, string video, int count, string? recordFolder = null)
        {
            var engine = window.Engine;
            int first = engine.Inputs.Count > 0 ? engine.Inputs.Max(i => i.Number) + 1 : 1;
            for (int i = 0; i < count; i++)
                engine.Inputs.Add(new InputItem { Number = first + i, Title = $"Clip {i + 1}", Type = InputType.Video, FilePath = video, IsLoop = true });
            engine.SetPreview(first);
            engine.ExecuteApiFunction("Cut", "");
            if (count > 1) engine.SetPreview(first + 1);
            string savedFolder = engine.Configuration.RecordingFolder;
            if (recordFolder != null)
            {
                engine.Configuration.RecordingFolder = recordFolder;
                if (Environment.GetEnvironmentVariable("OM_ENCODER") is { Length: > 0 } enc)
                    engine.Configuration.StreamingEncoder = enc;
                engine.ExecuteApiFunction("StartRecording", "");
            }

            // Which UI-thread operations cost the time: total ms and count per delegate.
            var opTotals = new Dictionary<string, (double Ms, int Count, double Max)>();
            var opStart = new Dictionary<DispatcherOperation, long>();
            var opClock = Stopwatch.StartNew();
            var methodField = typeof(DispatcherOperation).GetField("_method", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            window.Dispatcher.Hooks.OperationStarted += (_, e) => opStart[e.Operation] = Stopwatch.GetTimestamp();
            window.Dispatcher.Hooks.OperationCompleted += (_, e) =>
            {
                if (!opStart.Remove(e.Operation, out long t0)) return;
                double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                var del = methodField?.GetValue(e.Operation) as Delegate;
                string key = $"{e.Operation.Priority} {del?.Method.DeclaringType?.Name}.{del?.Method.Name}";
                if (ms > 200)
                {
                    // A DispatcherTimer tick shows up as an anonymous WPF callback: name its handlers.
                    string who = "";
                    if (e.Operation.GetType().GetField("_args", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(e.Operation) is DispatcherTimer t
                        && typeof(DispatcherTimer).GetField("Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(t) is Delegate tick)
                        who = " -> " + string.Join(", ", tick.GetInvocationList().Select(h => $"{h.Method.DeclaringType?.Name}.{h.Method.Name}")) + $" every {t.Interval.TotalMilliseconds} ms";
                    Console.WriteLine($"[SLOWOP] {ms:0} ms at t={opClock.Elapsed.TotalSeconds:0.0}s {key}{who}");
                }
                var cur = opTotals.GetValueOrDefault(key);
                opTotals[key] = (cur.Ms + ms, cur.Count + 1, Math.Max(cur.Max, ms));
            };
            void PrintOps()
            {
                foreach (var (k, v) in opTotals.OrderByDescending(kv => kv.Value.Ms).Take(8))
                    Console.WriteLine($"[OPS] {v.Ms,8:0} ms total, {v.Count,6} ops, max {v.Max,6:0} ms  {k}");
            }

            var lateness = new List<double>();
            var sw = Stopwatch.StartNew();
            double expected = 0;
            const double period = 10;
            var probe = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(period) };
            var warmup = Stopwatch.StartNew();
            System.Threading.Timer? guard = null;
            System.Threading.Timer? progress = null;
            long grabsAtStart = 0;
            double grabClockStart = 0;
            bool done = false;
            probe.Tick += (_, _) =>
            {
                double now = sw.Elapsed.TotalMilliseconds;
                if (warmup.ElapsedMilliseconds < 4000) { expected = now + period; return; }
                double late = Math.Max(0, now - expected);
                if (late > 200) Console.WriteLine($"[LATE] {late:0} ms at t={now / 1000:0.0}s");
                lateness.Add(late);
                expected = now + period;
                if (lateness.Count < 1000) return;
                Finish();
            };
            // A UI so busy that the probe never ticks must still end the run (Send outranks all).
            var progressClock = Stopwatch.StartNew();
            progress = new System.Threading.Timer(_ => Console.WriteLine(
                $"[PROG] t={progressClock.Elapsed.TotalSeconds:0}s video frames written {Interlocked.Read(ref FramePump.FramesWritten)} (longest write {FramePump.LongestWriteMs:0} ms), " +
                $"audio chunks {Interlocked.Read(ref ProgramAudioMixer.ChunksWritten)}, gen2 GCs {GC.CollectionCount(2)}, GC pause total {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms, allocated {GC.GetTotalAllocatedBytes() / 1048576} MB"), null, 1000, 2000);
            guard = new System.Threading.Timer(_ => window.Dispatcher.BeginInvoke(DispatcherPriority.Send, Finish), null, 20000, Timeout.Infinite);
            window.Dispatcher.BeginInvoke(DispatcherPriority.Send, () => { grabsAtStart = window.GrabCount; grabClockStart = sw.Elapsed.TotalSeconds; });
            void Finish()
            {
                if (done) return;
                done = true;
                guard?.Dispose();
                progress?.Dispose(); // also keeps the timer alive until here (an unreferenced Timer is collected)
                probe.Stop();
                if (lateness.Count == 0) lateness.Add(double.NaN);
                PrintOps();
                Console.WriteLine($"[PERF] slowest grab {window.MaxGrabMs:0} ms (direct={window.MaxGrabWasDirect}); slowest video load {Openmiks.Controls.InputDisplay.MaxVideoLoadMs:0} ms");
                double grabsPerSec = (window.GrabCount - grabsAtStart) / Math.Max(0.001, sw.Elapsed.TotalSeconds - grabClockStart);
                Console.WriteLine($"[PERF] probe samples {lateness.Count} in {sw.Elapsed.TotalSeconds:0.0} s, Program grabs {grabsPerSec:0.0}/s, direct={window.LastGrabWasDirect} {window.DirectMissReason}");
                lateness.Sort();
                double P(double q) => lateness[(int)Math.Min(lateness.Count - 1, q * lateness.Count)];
                var proc = Process.GetCurrentProcess();
                Console.WriteLine($"[PERF] {count} video inputs: UI lateness median {P(0.5):0.0} ms, p95 {P(0.95):0.0} ms, " +
                                  $"p99 {P(0.99):0.0} ms, max {lateness[^1]:0.0} ms; >50 ms: {lateness.Count(l => l > 50)} of {lateness.Count}; " +
                                  $"threads {proc.Threads.Count}, grab {window.LastGrabMs:0.0} ms");
                Console.WriteLine($"[PERF] recording={engine.IsRecording}");
                Console.WriteLine($"[REC] args: {engine.Recording.LastCommandLine}");
                foreach (var line in engine.Recording.RecentLog) Console.WriteLine($"[REC] {line}");
                foreach (var (name, el) in window.GrabParts())
                {
                    ProgramSurface.GrabAt(el, 1920, 1080);
                    var t = Stopwatch.StartNew();
                    for (int i = 0; i < 5; i++) ProgramSurface.GrabAt(el, 1920, 1080);
                    Console.WriteLine($"[PERF] grab {name}: {t.Elapsed.TotalMilliseconds / 5:0.0} ms");
                }
                if (recordFolder != null)
                {
                    engine.ExecuteApiFunction("StopRecording", "");
                    engine.Configuration.RecordingFolder = savedFolder;
                }
                window.Close();
                Environment.Exit(0);
            }
            probe.Start();
        }
    }
}
