using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Openmiks.Models
{
    // One of an input's 10 layers (vMix Input > Layers / MultiView): another input drawn on top,
    // inside a rectangle given as fractions of the frame (0,0 top-left .. 1,1 bottom-right).
    public sealed class InputLayer : INotifyPropertyChanged
    {
        public const int Count = 10;

        private string _inputKey = string.Empty;
        private bool _isOn = true;
        private double _x, _y, _width = 1, _height = 1;

        public int Index { get; init; }

        // Key of the input shown on this layer; empty = layer unused.
        public string InputKey
        {
            get => _inputKey;
            set { if (_inputKey == value) return; _inputKey = value ?? string.Empty; OnPropertyChanged(); }
        }

        public bool IsOn
        {
            get => _isOn;
            set { if (_isOn == value) return; _isOn = value; OnPropertyChanged(); }
        }

        public double X { get => _x; set => Set(ref _x, Math.Clamp(value, -1, 2)); }
        public double Y { get => _y; set => Set(ref _y, Math.Clamp(value, -1, 2)); }
        public double Width { get => _width; set => Set(ref _width, Math.Clamp(value, 0, 3)); }
        public double Height { get => _height; set => Set(ref _height, Math.Clamp(value, 0, 3)); }

        public bool IsUsed => !string.IsNullOrEmpty(InputKey);

        public void SetRect(double x, double y, double w, double h)
        {
            X = x; Y = y; Width = w; Height = h;
        }

        // Layout presets offered in the layer editor and by the SetLayerPosition API.
        public static readonly IReadOnlyDictionary<string, (double X, double Y, double W, double H)> Presets =
            new Dictionary<string, (double, double, double, double)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Full"] = (0, 0, 1, 1),
                ["PipTopRight"] = (0.66, 0.04, 0.30, 0.30),
                ["PipTopLeft"] = (0.04, 0.04, 0.30, 0.30),
                ["PipBottomRight"] = (0.66, 0.66, 0.30, 0.30),
                ["PipBottomLeft"] = (0.04, 0.66, 0.30, 0.30),
                ["LeftHalf"] = (0, 0.25, 0.5, 0.5),
                ["RightHalf"] = (0.5, 0.25, 0.5, 0.5),
                ["QuadTopLeft"] = (0, 0, 0.5, 0.5),
                ["QuadTopRight"] = (0.5, 0, 0.5, 0.5),
                ["QuadBottomLeft"] = (0, 0.5, 0.5, 0.5),
                ["QuadBottomRight"] = (0.5, 0.5, 0.5, 0.5),
            };

        public bool ApplyPreset(string name)
        {
            if (!Presets.TryGetValue(name, out var r)) return false;
            SetRect(r.X, r.Y, r.W, r.H);
            return true;
        }

        private void Set(ref double field, double value, [CallerMemberName] string? name = null)
        {
            if (field.Equals(value)) return;
            field = value;
            OnPropertyChanged(name);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
