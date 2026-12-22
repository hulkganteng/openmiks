using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Openmiks.Services;

namespace Openmiks.Views
{
    public partial class MultiCorderWindow : Window
    {
        private readonly ProductionEngine _engine;
        private readonly DispatcherTimer _timer;

        public MultiCorderWindow(ProductionEngine engine)
        {
            InitializeComponent();
            _engine = engine;
            var keys = engine.Configuration.MultiCorderInputKeys;

            foreach (var input in engine.Inputs.OrderBy(i => i.Number))
            {
                bool recordable = InputFrameSource.CanRecord(input);
                var cb = new CheckBox
                {
                    Content = $"{input.Number}  {input.Title}" + (recordable ? "" : "   (no live video now)"),
                    IsChecked = keys.Contains(input.Key, StringComparer.OrdinalIgnoreCase),
                    Foreground = recordable ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Gray,
                    Margin = new Thickness(0, 0, 0, 6),
                    Tag = input.Key,
                };
                cb.Checked += (_, _) => Toggle(input.Key, true);
                cb.Unchecked += (_, _) => Toggle(input.Key, false);
                InputList.Children.Add(cb);
            }

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (_, _) => Refresh();
            _timer.Start();
            Closed += (_, _) => _timer.Stop();
            Refresh();
        }

        private void Toggle(string key, bool on)
        {
            var keys = _engine.Configuration.MultiCorderInputKeys;
            keys.RemoveAll(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (on) keys.Add(key);
            _engine.Configuration.Save();
        }

        private void Refresh()
        {
            var mc = _engine.MultiCorder;
            StartStopBtn.Content = mc.IsRecording ? "STOP MULTICORDER" : "START MULTICORDER";
            if (mc.IsRecording)
            {
                StatusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                StatusText.Text = $"Recording {mc.RecordingInputs.Count} input(s) • {mc.Duration:hh\\:mm\\:ss}\n"
                                + string.Join("\n", mc.Files.Select(Path.GetFileName));
            }
            else
            {
                StatusText.Foreground = System.Windows.Media.Brushes.Gainsboro;
                StatusText.Text = mc.Warnings.Count > 0 ? string.Join("\n", mc.Warnings) : "Stopped.";
            }
        }

        private void StartStop_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.MultiCorder.IsRecording) _engine.MultiCorder.Stop();
            else _engine.StartMultiCorder();
            Refresh();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
