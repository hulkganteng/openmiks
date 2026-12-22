using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Openmiks.Models;

namespace Openmiks.Views
{
    // vMix Settings > Shortcuts: edit the key -> API function table; Save writes it to the config.
    public partial class ShortcutsWindow : Window
    {
        public static IReadOnlyList<string> FunctionNames => Shortcuts.KnownFunctions;

        private readonly VMixConfiguration _config;
        private readonly ObservableCollection<ShortcutBinding> _rows;
        private ShortcutBinding? _capturing;

        // MainWindow hands MIDI / gamepad presses here while a row waits for its key.
        public Action<Action<string>?>? SurfaceCaptureChanged { get; set; }

        public ShortcutsWindow(VMixConfiguration config)
        {
            InitializeComponent();
            _config = config;
            _rows = new ObservableCollection<ShortcutBinding>(config.Shortcuts.Select(s => s.Clone()));
            ShortcutGrid.ItemsSource = _rows;
        }

        private void BeginCapture(ShortcutBinding row)
        {
            ShortcutGrid.CommitEdit();
            ShortcutGrid.CommitEdit();
            _capturing = row;
            ShortcutGrid.SelectedItem = row;
            ShortcutGrid.ScrollIntoView(row);
            StatusText.Foreground = System.Windows.Media.Brushes.Gold;
            StatusText.Text = "Press a key, a MIDI pad/note/knob or a gamepad button (Esc to cancel)...";
            SurfaceCaptureChanged?.Invoke(AssignGesture);
            Focus();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_capturing == null) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            e.Handled = true;
            if (key == Key.Escape)
            {
                _capturing = null;
                SurfaceCaptureChanged?.Invoke(null);
                StatusText.Text = string.Empty;
                return;
            }
            string? gesture = Shortcuts.Gesture(key, Keyboard.Modifiers);
            if (gesture == null) return; // a modifier alone: wait for the real key
            AssignGesture(gesture);
        }

        private void AssignGesture(string gesture)
        {
            if (_capturing == null) return;
            SurfaceCaptureChanged?.Invoke(null);
            var other = _rows.FirstOrDefault(r => r != _capturing && string.Equals(r.Key, gesture, StringComparison.OrdinalIgnoreCase));
            _capturing.Key = gesture;
            _capturing = null;
            ShortcutGrid.Items.Refresh();
            StatusText.Text = other != null ? $"{gesture} is also bound to {other.Function}. Change one of them before saving." : string.Empty;
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var row = new ShortcutBinding { Function = "Cut" };
            _rows.Add(row);
            BeginCapture(row);
        }

        private void SetKey_Click(object sender, RoutedEventArgs e)
        {
            if (ShortcutGrid.SelectedItem is ShortcutBinding row) BeginCapture(row);
            else StatusText.Text = "Pick a row first.";
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (ShortcutGrid.SelectedItem is ShortcutBinding row)
            {
                ShortcutGrid.CancelEdit();
                _rows.Remove(row);
            }
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Replace every shortcut with the defaults?", "Shortcuts",
                                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _rows.Clear();
            foreach (var s in Shortcuts.Defaults()) _rows.Add(s);
            StatusText.Text = string.Empty;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            ShortcutGrid.CommitEdit();
            ShortcutGrid.CommitEdit();
            var dup = Shortcuts.DuplicateKeys(_rows);
            if (dup.Count > 0)
            {
                StatusText.Foreground = System.Windows.Media.Brushes.OrangeRed;
                StatusText.Text = "Bound more than once: " + string.Join(", ", dup);
                return;
            }
            _config.Shortcuts = _rows.Where(r => !string.IsNullOrWhiteSpace(r.Key) && !string.IsNullOrWhiteSpace(r.Function))
                                     .Select(r => r.Clone()).ToList();
            _config.Save();
            DialogResult = true;
        }
    }
}
