using System.Windows;
using Openmiks.Tests;

namespace Openmiks
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            if (e.Args.Length > 0 && e.Args[0] == "--bench-grab")
            {
                UiPerfProbe.BenchGrab();
                Environment.Exit(0);
                return;
            }

            // UI responsiveness probe: --perf <video file> [number of video inputs]
            if (e.Args.Length > 1 && e.Args[0] == "--perf")
            {
                base.OnStartup(e);
                int count = e.Args.Length > 2 && int.TryParse(e.Args[2], out int n) ? n : 4;
                string video = e.Args[1];
                // StartupUri builds MainWindow after this returns; attach once it is up.
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    () => UiPerfProbe.Run((MainWindow)MainWindow, video, count, e.Args.Length > 3 ? e.Args[3] : null));
                return;
            }

            if (e.Args.Length > 0 && e.Args[0] == "--test-stream")
            {
                try
                {
                    StreamingEngineTests.RunAll();
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FAIL] {ex.Message}");
                    Environment.Exit(1);
                }
                return;
            }

            // The vMix feature suites alone (shortcuts/API, layers, colour, audio, MultiCorder, I/O).
            if (e.Args.Length > 0 && e.Args[0] == "--test-features")
            {
                try
                {
                    ShortcutAndApiTests.RunAll();
                    VmixFeatureTests.RunAll();
                    MultiCorderTests.RunAll();
                    IoTests.RunAll();
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FAIL] Test failure: {ex}");
                    Environment.Exit(1);
                }
                return;
            }

            if (e.Args.Length > 0 && (e.Args[0] == "--test" || e.Args[0] == "-t"))
            {
                try
                {
                    ProductionEngineTests.RunAll();
                    EngineBehaviourTests.RunAll();
                    ShortcutAndApiTests.RunAll();
                    VmixFeatureTests.RunAll();
                    MultiCorderTests.RunAll();
                    IoTests.RunAll();
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[FAIL] Test failure: {ex}");
                    Environment.Exit(1);
                }
                return;
            }

            base.OnStartup(e);
        }
    }
}
