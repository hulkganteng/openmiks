using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Openmiks.Models;

namespace Openmiks.Views
{
    // vMix input settings beyond the basics: colour correction, layers, audio processing and
    // routing, Mark In/Out and the clock's countdown/stopwatch. Every control edits the input
    // live (bound straight to it), as vMix does; there is nothing to save or cancel.
    public partial class InputAdvancedWindow : Window
    {
        public sealed record LayerChoice(string Key, string Label);

        private readonly InputItem _item;
        private readonly DispatcherTimer _refresh;

        public IReadOnlyList<LayerChoice> LayerChoices { get; }
        public IReadOnlyList<string> LayerPresets { get; } = InputLayer.Presets.Keys.ToList();

        public InputAdvancedWindow(InputItem item, IEnumerable<InputItem> allInputs)
        {
            InitializeComponent();
            _item = item;
            DataContext = item;
            Title = $"Input {item.Number}: {item.Title} - Colour, Layers, Audio, Media";

            LayerChoices = new[] { new LayerChoice(string.Empty, "(none)") }
                .Concat(allInputs.Where(i => !ReferenceEquals(i, item)).OrderBy(i => i.Number)
                                 .Select(i => new LayerChoice(i.Key, $"{i.Number}  {i.Title}")))
                .ToList();
            LayerList.ItemsSource = item.Layers;

            foreach (char bus in "MABCDEFG")
            {
                var cb = new CheckBox { Content = bus == 'M' ? "Master" : $"Bus {bus}", IsChecked = item.IsOnBus(bus), Tag = bus };
                cb.Checked += (_, _) => _item.SetBus(bus, true);
                cb.Unchecked += (_, _) => _item.SetBus(bus, false);
                BusPanel.Children.Add(cb);
            }

            ClockModeCombo.ItemsSource = Enum.GetValues<ClockMode>();
            ClockModeCombo.SelectedItem = item.ClockMode;
            CountdownBox.Text = item.CountdownDuration.ToString(@"hh\:mm\:ss");

            _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _refresh.Tick += (_, _) => RefreshReadouts();
            _refresh.Start();
            Closed += (_, _) => _refresh.Stop();
            RefreshReadouts();
        }

        private void RefreshReadouts()
        {
            string Fmt(TimeSpan? t) => t is { } v ? v.ToString(@"hh\:mm\:ss\.ff") : "--:--:--.--";
            MarksText.Text = $"Position {Fmt(_item.CurrentMediaPosition())}   In {Fmt(_item.MarkIn)}   Out {Fmt(_item.MarkOut)}";
            ClockPreviewText.Text = _item.ClockText(DateTime.Now);
        }

        private void ResetColour_Click(object sender, RoutedEventArgs e) => _item.ResetColourCorrection();

        private void LayerPreset_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (sender is ComboBox { Tag: InputLayer layer, SelectedItem: string preset } combo)
            {
                layer.ApplyPreset(preset);
                combo.SelectedItem = null; // a preset is an action, not a state
            }
        }

        private void MarkIn_Click(object sender, RoutedEventArgs e) => _item.MarkIn = _item.CurrentMediaPosition();
        private void MarkOut_Click(object sender, RoutedEventArgs e) => _item.MarkOut = _item.CurrentMediaPosition();

        private void MarkReset_Click(object sender, RoutedEventArgs e)
        {
            _item.MarkIn = null;
            _item.MarkOut = null;
        }

        private void Restart_Click(object sender, RoutedEventArgs e) => _item.RestartMedia();

        private void ClockMode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (ClockModeCombo.SelectedItem is ClockMode mode) _item.ClockMode = mode;
        }

        private void Countdown_LostFocus(object sender, RoutedEventArgs e)
        {
            if (TimeSpan.TryParse(CountdownBox.Text, System.Globalization.CultureInfo.InvariantCulture, out var span) && span >= TimeSpan.Zero)
                _item.CountdownDuration = span;
            CountdownBox.Text = _item.CountdownDuration.ToString(@"hh\:mm\:ss");
        }

        private void TimerStart_Click(object sender, RoutedEventArgs e) => _item.StartTimer();
        private void TimerPause_Click(object sender, RoutedEventArgs e) => _item.PauseTimer();
        private void TimerStop_Click(object sender, RoutedEventArgs e) => _item.StopTimer();
        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
