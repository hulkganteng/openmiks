using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Openmiks.Models
{
    public enum ClockMode
    {
        TimeOfDay,
        Countdown,
        Stopwatch
    }

    // vMix features layered onto every input: colour correction, layers, audio processing and
    // routing, title text fields, Mark In/Out, and the countdown/stopwatch for clock inputs.
    public partial class InputItem
    {
        // ---------- Colour correction ----------
        private double _ccBrightness, _ccHue;
        private double _ccContrast = 1, _ccSaturation = 1, _ccGamma = 1;

        public double CcBrightness { get => _ccBrightness; set => SetField(ref _ccBrightness, Math.Clamp(value, -1, 1)); }
        public double CcContrast { get => _ccContrast; set => SetField(ref _ccContrast, Math.Clamp(value, 0, 2)); }
        public double CcSaturation { get => _ccSaturation; set => SetField(ref _ccSaturation, Math.Clamp(value, 0, 2)); }
        public double CcHue { get => _ccHue; set => SetField(ref _ccHue, Math.Clamp(value, -180, 180)); }
        public double CcGamma { get => _ccGamma; set => SetField(ref _ccGamma, Math.Clamp(value, 0.1, 3)); }

        public bool HasColourCorrection =>
            _ccBrightness != 0 || _ccContrast != 1 || _ccSaturation != 1 || _ccHue != 0 || _ccGamma != 1;

        public static bool IsColourProperty(string? name) =>
            name is nameof(CcBrightness) or nameof(CcContrast) or nameof(CcSaturation) or nameof(CcHue) or nameof(CcGamma);

        public void ResetColourCorrection()
        {
            CcBrightness = 0; CcContrast = 1; CcSaturation = 1; CcHue = 0; CcGamma = 1;
        }

        // ---------- Layers (MultiView) ----------
        private ObservableCollection<InputLayer>? _layers;

        public ObservableCollection<InputLayer> Layers
        {
            get
            {
                if (_layers != null) return _layers;
                _layers = new ObservableCollection<InputLayer>();
                for (int i = 1; i <= InputLayer.Count; i++)
                {
                    var layer = new InputLayer { Index = i };
                    layer.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Layers));
                    _layers.Add(layer);
                }
                return _layers;
            }
        }

        public InputLayer? GetLayer(int index) => index is >= 1 and <= InputLayer.Count ? Layers[index - 1] : null;

        public bool HasLayers => _layers != null && _layers.Any(l => l.IsUsed);

        // Displays resolve a layer's InputKey through this; the engine points it at its input list.
        public static Func<string, InputItem?>? LookupByKey { get; set; }

        // Re-resolve layers after the input list changed (a layer's input was added or removed).
        public void NotifyLayersChanged() => OnPropertyChanged(nameof(Layers));

        // ---------- Audio processing / routing ----------
        private double _gainDb, _audioDelayMs, _eqLowDb, _eqMidDb, _eqHighDb;
        private bool _eqEnabled, _gateEnabled, _compressorEnabled, _audioFollowsVideo;
        private double _gateThresholdDb = -45, _compThresholdDb = -18, _compRatio = 4;

        public double GainDb { get => _gainDb; set => SetField(ref _gainDb, Math.Clamp(value, 0, 24)); }
        public double AudioDelayMs { get => _audioDelayMs; set => SetField(ref _audioDelayMs, Math.Clamp(value, 0, 1000)); }
        public bool EqEnabled { get => _eqEnabled; set => SetField(ref _eqEnabled, value); }
        public double EqLowDb { get => _eqLowDb; set => SetField(ref _eqLowDb, Math.Clamp(value, -12, 12)); }
        public double EqMidDb { get => _eqMidDb; set => SetField(ref _eqMidDb, Math.Clamp(value, -12, 12)); }
        public double EqHighDb { get => _eqHighDb; set => SetField(ref _eqHighDb, Math.Clamp(value, -12, 12)); }
        public bool GateEnabled { get => _gateEnabled; set => SetField(ref _gateEnabled, value); }
        public double GateThresholdDb { get => _gateThresholdDb; set => SetField(ref _gateThresholdDb, Math.Clamp(value, -80, 0)); }
        public bool CompressorEnabled { get => _compressorEnabled; set => SetField(ref _compressorEnabled, value); }
        public double CompThresholdDb { get => _compThresholdDb; set => SetField(ref _compThresholdDb, Math.Clamp(value, -60, 0)); }
        public double CompRatio { get => _compRatio; set => SetField(ref _compRatio, Math.Clamp(value, 1, 20)); }

        // vMix "Audio Auto": the input is only heard while it is on air (Program or an overlay).
        public bool AudioFollowsVideo { get => _audioFollowsVideo; set => SetField(ref _audioFollowsVideo, value); }

        public static bool IsAudioProcessingProperty(string? name) =>
            name is nameof(GainDb) or nameof(AudioDelayMs) or nameof(EqEnabled) or nameof(EqLowDb) or nameof(EqMidDb)
                 or nameof(EqHighDb) or nameof(GateEnabled) or nameof(GateThresholdDb) or nameof(CompressorEnabled)
                 or nameof(CompThresholdDb) or nameof(CompRatio) or nameof(AudioFollowsVideo) or nameof(AudioBusses);

        // AudioBusses is vMix's bus list, e.g. "M", "M,A", "AB": M = Master, A-G = aux busses.
        public bool IsOnBus(char bus) =>
            (AudioBusses ?? string.Empty).IndexOf(char.ToUpperInvariant(bus)) >= 0;

        public void SetBus(char bus, bool on)
        {
            bus = char.ToUpperInvariant(bus);
            var set = new SortedSet<char>((AudioBusses ?? string.Empty).ToUpperInvariant().Where(c => c is 'M' or (>= 'A' and <= 'G')));
            if (on) set.Add(bus); else set.Remove(bus);
            // Master first, then A-G, comma separated like vMix's API XML.
            var ordered = set.OrderBy(c => c == 'M' ? 0 : 1).ThenBy(c => c);
            AudioBusses = string.Join(",", ordered);
        }

        // Linear gain the program mix applies: volume, mute, gain, Master routing and Audio Auto.
        public float MixGain()
        {
            if (IsMuted || !IsOnBus('M')) return 0f;
            if (AudioFollowsVideo && !IsOnAir) return 0f;
            return (float)(Volume / 100.0 * Math.Pow(10, GainDb / 20.0));
        }

        // Drawn exactly as decoded: no zoom/pan/rotation/crop, colour correction, key or layers.
        // Program can then take the decoder's frame as is instead of rendering the UI.
        public bool IsPlainPicture =>
            Math.Abs(ZoomX - 1) < 1e-6 && Math.Abs(ZoomY - 1) < 1e-6 && Math.Abs(Rotation) < 1e-6
            && Math.Abs(PanX) < 1e-6 && Math.Abs(PanY) < 1e-6
            && CropLeft <= 0 && CropRight <= 0 && CropTop <= 0 && CropBottom <= 0
            && !HasColourCorrection && !EnableChromaKey && !HasLayers;

        // Set by ProductionEngine: whether some input shows this one in a layer.
        public static Func<InputItem, bool>? IsLayerSource { get; set; }

        // Its picture is on Program, Preview, an overlay or a layer, so on-screen updates run at
        // the full frame rate; otherwise it only feeds thumbnails (see FfmpegVideoPlayer.ThumbnailFps).
        public bool NeedsFullRateVideo() => IsOnAir || IsPreview || IsLayerSource?.Invoke(this) == true;

        public bool IsOnAir =>IsProgram || IsOverlay1 || IsOverlay2 || IsOverlay3 || IsOverlay4
                            || IsOverlay5 || IsOverlay6 || IsOverlay7 || IsOverlay8;

        // ---------- Title fields (vMix SetText) ----------
        private readonly Dictionary<string, string> _titleTexts = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, string> TitleTexts => _titleTexts;

        // SelectedName is the template field, e.g. "Headline.Text" or "Headline"; the ".Text"
        // suffix vMix uses is dropped. Headline/Subtitle also drive the built-in lower third.
        public void SetTitleText(string? selectedName, string value)
        {
            string field = string.IsNullOrWhiteSpace(selectedName) ? "Headline" : selectedName.Trim();
            if (field.EndsWith(".Text", StringComparison.OrdinalIgnoreCase)) field = field[..^5];
            _titleTexts[field] = value;
            if (field.Equals("Headline", StringComparison.OrdinalIgnoreCase) || field.Equals("Title", StringComparison.OrdinalIgnoreCase))
                Headline = value;
            else if (field.Equals("Subtitle", StringComparison.OrdinalIgnoreCase) || field.Equals("Description", StringComparison.OrdinalIgnoreCase))
                Subtitle = value;
            OnPropertyChanged(nameof(TitleTexts));
        }

        // ---------- Mark In / Out ----------
        private TimeSpan? _markIn, _markOut;

        public TimeSpan? MarkIn { get => _markIn; set { _markIn = value; OnPropertyChanged(); } }
        public TimeSpan? MarkOut { get => _markOut; set { _markOut = value; OnPropertyChanged(); } }

        public TimeSpan CurrentMediaPosition() =>
            Clock.Position(MediaDuration > TimeSpan.Zero ? MediaDuration : null, IsLoop, MarkIn, MarkOut);

        // Back to Mark In (or 0:00), as vMix's Restart does.
        public void RestartMedia() => Clock.Seek(MarkIn ?? TimeSpan.Zero);

        // ---------- Clock input: time of day / countdown / stopwatch ----------
        private ClockMode _clockMode = ClockMode.TimeOfDay;
        private TimeSpan _countdownDuration = TimeSpan.FromMinutes(5);
        private readonly Stopwatch _timer = new();
        private TimeSpan _timerOffset;

        public ClockMode ClockMode { get => _clockMode; set { _clockMode = value; OnPropertyChanged(); } }

        public TimeSpan CountdownDuration
        {
            get => _countdownDuration;
            set { _countdownDuration = value < TimeSpan.Zero ? TimeSpan.Zero : value; OnPropertyChanged(); }
        }

        public bool IsTimerRunning => _timer.IsRunning;
        public TimeSpan TimerElapsed => _timerOffset + _timer.Elapsed;

        public void StartTimer() { _timer.Start(); OnPropertyChanged(nameof(IsTimerRunning)); }
        public void PauseTimer() { _timer.Stop(); OnPropertyChanged(nameof(IsTimerRunning)); }

        public void StopTimer()
        {
            _timer.Reset();
            _timerOffset = TimeSpan.Zero;
            OnPropertyChanged(nameof(IsTimerRunning));
        }

        // Test hook and "jump the clock" support: pretend this much time already ran.
        public void AdvanceTimer(TimeSpan by) => _timerOffset += by;

        public static string FormatClock(ClockMode mode, DateTime now, TimeSpan countdown, TimeSpan elapsed) => mode switch
        {
            ClockMode.Countdown => FormatSpan(countdown - elapsed < TimeSpan.Zero ? TimeSpan.Zero : countdown - elapsed),
            ClockMode.Stopwatch => FormatSpan(elapsed),
            _ => now.ToString("HH:mm:ss"),
        };

        public string ClockText(DateTime now) => FormatClock(ClockMode, now, CountdownDuration, TimerElapsed);

        private static string FormatSpan(TimeSpan t) =>
            $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";

        private void SetField<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            OnPropertyChanged(name);
        }
    }
}
