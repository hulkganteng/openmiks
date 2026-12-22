using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using System.Windows.Threading;
using Openmiks.Models;

namespace Openmiks.Services
{
    public class ProductionEngine : INotifyPropertyChanged
    {
        private InputItem? _previewInput;
        private InputItem? _programInput;
        private InputItem? _transitionTargetInput;
        private InputItem? _overlay1;
        private InputItem? _overlay2;
        private InputItem? _overlay3;
        private InputItem? _overlay4;
        private InputItem? _overlay5;
        private InputItem? _overlay6;
        private InputItem? _overlay7;
        private InputItem? _overlay8;

        private bool _isTransitioning = false;
        private double _transitionProgress = 0.0;
        private TransitionEffect _currentTransition = TransitionEffect.Fade;
        private int _transitionDurationMs = 500;

        private double _masterVolume = 85.0;
        private bool _masterMuted = false;
        private double _masterLevelL = 0.75;
        private double _masterLevelR = 0.75;

        private double _busAVolume = 80.0;
        private bool _busAMuted = false;
        private double _busALevelL = 0.6;
        private double _busALevelR = 0.6;

        private bool _isRecording = false;
        private TimeSpan _recordDuration = TimeSpan.Zero;
        private bool _isStreaming = false;
        private TimeSpan _streamDuration = TimeSpan.Zero;
        private double _renderFps = 59.94;
        private bool _isFTB = false;

        private InputCategory _selectedCategory = InputCategory.All;

        public VMixConfiguration Configuration { get; set; } = VMixConfiguration.Load();
        public RecordingEngine Recording { get; } = new();
        public StreamingEngine Streaming { get; } = new();

        // Raised with ffmpeg's reason when a stream cannot start or drops while live.
        public event Action<string>? StreamFailed;
        public event Action<string>? RecordFailed;
        public InstantReplayEngine Replay { get; } = new();
        public MultiCorderEngine MultiCorder { get; }
        public NdiOutput NdiOut { get; } = new();

        // Starts or stops NDI output to match Settings; call after ProgramFrames is set or
        // the settings change. Returns the reason when it cannot run.
        public string? ApplyNdiOutput()
        {
            if (!Configuration.EnableNdi || ProgramFrames == null)
            {
                NdiOut.Stop();
                return null;
            }
            if (NdiOut.IsRunning && NdiOut.SourceName == Configuration.NdiOutputName.Trim()) return null;
            return NdiOut.Start(Configuration.NdiOutputName, ProgramFrames, OutputFps) ? null : NdiOut.LastError;
        }
        public event Action<string>? MultiCorderFailed;

        public string RecordFileSize => Recording.FileSizeFormatted;
        public int StreamBitrateKbps => (int)Streaming.CurrentBitrateKbps;
        public string StreamDataSent => Streaming.DataSentFormatted;

        private readonly DispatcherTimer _clockTimer;
        private readonly DispatcherTimer _transitionTimer;
        private readonly DispatcherTimer _desktopCaptureTimer;
        private readonly List<CameraCaptureService> _startedCameras = new();
        private readonly List<FfmpegVideoPlayer> _startedVideoDecoders = new();
        private readonly List<AudioMeterService> _startedAudioInputs = new();
        private DateTime _transitionStartTime;

        public ObservableCollection<InputItem> Inputs { get; } = new();
        public ICollectionView FilteredInputs { get; }

        // Playlist / photo slideshow playout with real files and real advance timing.
        public PlayoutEngine Playout { get; } = new();
        public DataSourceManager DataSources { get; } = new();
        public IvMixAPI Api { get; }
        public StreamDeckAndTallyService StreamDeckTally { get; }

        // Loads a playout input's folder into the engine and starts advancing it. Called when a
        // Playlist/PhotoSlideshow input is added so its files are only read once per folder.
        public bool PreparePlayout(InputItem item)
        {
            if (item.Type is not (InputType.Playlist or InputType.PhotoSlideshow)) return false;
            if (string.IsNullOrWhiteSpace(item.PlayoutFolder) || !Directory.Exists(item.PlayoutFolder))
            {
                System.Diagnostics.Debug.WriteLine($"[playout] folder missing: '{item.PlayoutFolder}'");
                return false;
            }

            Playout.IncludeSubfolders = false;
            Playout.Shuffle = item.ShufflePlayout;
            Playout.Slideshow.SlideDurationSeconds = item.SlideshowIntervalSeconds;
            int loaded = Playout.LoadFolder(item.PlayoutFolder);
            if (loaded == 0)
            {
                System.Diagnostics.Debug.WriteLine($"[playout] no media in '{item.PlayoutFolder}'");
                return false;
            }

            Playout.Mode = item.Type == InputType.PhotoSlideshow ? PlayoutMode.Slideshow : PlayoutMode.VideoList;
            Playout.Start();
            return true;
        }

        public InputItem? PreviewInput
        {
            get => _previewInput;
            private set
            {
                if (_previewInput != value)
                {
                    if (_previewInput != null) _previewInput.IsPreview = false;
                    _previewInput = value;
                    if (_previewInput != null) _previewInput.IsPreview = true;
                    OnPropertyChanged();
                }
            }
        }

        public InputItem? ProgramInput
        {
            get => _programInput;
            private set
            {
                if (_programInput != value)
                {
                    if (_programInput != null) _programInput.IsProgram = false;
                    _programInput = value;
                    if (_programInput != null) _programInput.IsProgram = true;
                    OnPropertyChanged();
                }
            }
        }

        public InputItem? TransitionTargetInput
        {
            get => _transitionTargetInput;
            private set { _transitionTargetInput = value; OnPropertyChanged(); }
        }

        public InputItem? Overlay1
        {
            get => _overlay1;
            set
            {
                if (_overlay1 != null) _overlay1.IsOverlay1 = false;
                _overlay1 = value;
                if (_overlay1 != null) _overlay1.IsOverlay1 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay2
        {
            get => _overlay2;
            set
            {
                if (_overlay2 != null) _overlay2.IsOverlay2 = false;
                _overlay2 = value;
                if (_overlay2 != null) _overlay2.IsOverlay2 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay3
        {
            get => _overlay3;
            set
            {
                if (_overlay3 != null) _overlay3.IsOverlay3 = false;
                _overlay3 = value;
                if (_overlay3 != null) _overlay3.IsOverlay3 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay4
        {
            get => _overlay4;
            set
            {
                if (_overlay4 != null) _overlay4.IsOverlay4 = false;
                _overlay4 = value;
                if (_overlay4 != null) _overlay4.IsOverlay4 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay5
        {
            get => _overlay5;
            set
            {
                if (_overlay5 != null) _overlay5.IsOverlay5 = false;
                _overlay5 = value;
                if (_overlay5 != null) _overlay5.IsOverlay5 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay6
        {
            get => _overlay6;
            set
            {
                if (_overlay6 != null) _overlay6.IsOverlay6 = false;
                _overlay6 = value;
                if (_overlay6 != null) _overlay6.IsOverlay6 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay7
        {
            get => _overlay7;
            set
            {
                if (_overlay7 != null) _overlay7.IsOverlay7 = false;
                _overlay7 = value;
                if (_overlay7 != null) _overlay7.IsOverlay7 = true;
                OnPropertyChanged();
            }
        }

        public InputItem? Overlay8
        {
            get => _overlay8;
            set
            {
                if (_overlay8 != null) _overlay8.IsOverlay8 = false;
                _overlay8 = value;
                if (_overlay8 != null) _overlay8.IsOverlay8 = true;
                OnPropertyChanged();
            }
        }

        public AudioMixerEngine AudioMixer { get; } = new();
        public ScriptingAndTriggersEngine Automation { get; } = new();
        public NdiSrtService NdiSrt { get; } = new();
        public AudioMeterService AudioMeter { get; } = new();
        public NdiDiscoveryService NdiDiscovery { get; } = new();

        // Program output surface supplied by the shell; when null, record/stream fall back to
        // grabbing the desktop.
        public IFrameSource? ProgramFrames { get; set; }

        // Grabs a fresh Program frame now (the UI only grabs continuously while live).
        public Action? RefreshProgramFrame { get; set; }
        public ObservableCollection<StingerTransition> Stingers { get; } = new();

        public bool IsTransitioning
        {
            get => _isTransitioning;
            private set { _isTransitioning = value; OnPropertyChanged(); }
        }

        public double TransitionProgress
        {
            get => _transitionProgress;
            set
            {
                _transitionProgress = Math.Clamp(value, 0.0, 1.0);
                OnPropertyChanged();
            }
        }

        public TransitionEffect CurrentTransition
        {
            get => _currentTransition;
            set { _currentTransition = value; OnPropertyChanged(); }
        }

        public int TransitionDurationMs
        {
            get => _transitionDurationMs;
            set { _transitionDurationMs = Math.Max(50, value); OnPropertyChanged(); }
        }

        public double MasterVolume
        {
            get => _masterVolume;
            set { _masterVolume = Math.Clamp(value, 0.0, 100.0); OnPropertyChanged(); }
        }

        public bool MasterMuted
        {
            get => _masterMuted;
            set { _masterMuted = value; OnPropertyChanged(); }
        }

        public double MasterLevelL
        {
            get => _masterLevelL;
            set { _masterLevelL = value; OnPropertyChanged(); }
        }

        public double MasterLevelR
        {
            get => _masterLevelR;
            set { _masterLevelR = value; OnPropertyChanged(); }
        }

        public double BusAVolume
        {
            get => _busAVolume;
            set { _busAVolume = Math.Clamp(value, 0.0, 100.0); OnPropertyChanged(); }
        }

        public bool BusAMuted
        {
            get => _busAMuted;
            set { _busAMuted = value; OnPropertyChanged(); }
        }

        public double BusALevelL
        {
            get => _busALevelL;
            set { _busALevelL = value; OnPropertyChanged(); }
        }

        public double BusALevelR
        {
            get => _busALevelR;
            set { _busALevelR = value; OnPropertyChanged(); }
        }

        public bool IsRecording
        {
            get => _isRecording;
            set { _isRecording = value; OnPropertyChanged(); }
        }

        public TimeSpan RecordDuration
        {
            get => _recordDuration;
            private set { _recordDuration = value; OnPropertyChanged(); }
        }

        public bool IsStreaming
        {
            get => _isStreaming;
            set { _isStreaming = value; OnPropertyChanged(); }
        }

        public TimeSpan StreamDuration
        {
            get => _streamDuration;
            private set { _streamDuration = value; OnPropertyChanged(); }
        }

        public double RenderFps
        {
            get => _renderFps;
            set { _renderFps = value; OnPropertyChanged(); }
        }

        public bool IsFTB
        {
            get => _isFTB;
            set { _isFTB = value; OnPropertyChanged(); }
        }

        public InputCategory SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (_selectedCategory != value)
                {
                    _selectedCategory = value;
                    FilteredInputs.Refresh();
                    OnPropertyChanged();
                }
            }
        }

        // ponytail: Software mixing and simulated audio meters in DispatcherTimer; upgrade to hardware capture (DeckLink/DirectShow) and WASAPI native buffer when physical SDI/HDMI cards are attached.
        public ProductionEngine()
        {
            Api = new VMixApiService(this);
            MultiCorder = new MultiCorderEngine(() => new FfmpegIsoRecorder(() => Configuration, () => OutputFps));
            StreamDeckTally = new StreamDeckAndTallyService(this, Api);
            FilteredInputs = CollectionViewSource.GetDefaultView(Inputs);
            FilteredInputs.Filter = FilterByCategory;

            _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _clockTimer.Tick += OnClockTick;
            _clockTimer.Start();

            _transitionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _transitionTimer.Tick += OnTransitionTick;

            _desktopCaptureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(66) };
            _desktopCaptureTimer.Tick += OnDesktopCaptureTick;
            _desktopCaptureTimer.Start();

            InitDefaultInputs();

            Inputs.CollectionChanged += (_, e) =>
            {
                foreach (var added in e.NewItems?.Cast<InputItem>() ?? Enumerable.Empty<InputItem>())
                {
                    PreparePlayout(added);
                }
                DropReferencesToRemovedInputs();
                SyncCameraCaptures();
                // A layer's input may have just appeared or gone: let displays re-resolve.
                foreach (var withLayers in Inputs.Where(i => i.HasLayers)) withLayers.NotifyLayersChanged();
            };
            SyncCameraCaptures();
            InputItem.LookupByKey = key => Inputs.FirstOrDefault(i => string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));
            InputItem.IsLayerSource = item => Inputs.Any(host => host.HasLayers && host.Layers.Any(l =>
                l.IsUsed && string.Equals(l.InputKey, item.Key, StringComparison.OrdinalIgnoreCase)));
        }

        // Closing an input (or New Preset's Clear) must not leave it on air: Program, Preview,
        // the transition target and overlays would keep showing and playing a deleted input.
        private void DropReferencesToRemovedInputs()
        {
            bool Gone(InputItem? x) => x != null && !Inputs.Contains(x);

            if (Gone(TransitionTargetInput) || (IsTransitioning && (Gone(ProgramInput) || Gone(PreviewInput))))
            {
                _transitionTimer.Stop();
                IsTransitioning = false;
                TransitionTargetInput = null;
                TransitionProgress = 0.0;
            }
            if (ProgramInput == null || Gone(ProgramInput)) ProgramInput = Inputs.FirstOrDefault(x => x != PreviewInput) ?? Inputs.FirstOrDefault();
            if (PreviewInput == null || Gone(PreviewInput)) PreviewInput = Inputs.FirstOrDefault(x => x != ProgramInput) ?? Inputs.FirstOrDefault();
            for (int ch = 1; ch <= 8; ch++)
            {
                if (Gone(GetOverlay(ch))) SetOverlay(ch, null);
            }
        }

        // Opens a real DirectShow graph per camera input through ffmpeg and closes the ones
        // whose input was removed; the audio meter follows the first available capture device.
        public void SyncCameraCaptures()
        {
            foreach (var inp in Inputs)
            {
                if (inp.Type != InputType.Camera) continue;
                if (inp.Capture is { IsRunning: true } running && running.DeviceName == inp.CameraDeviceName) continue;

                inp.Capture?.Dispose();
                inp.Capture = null;

                var svc = new CameraCaptureService { NeedsFullRate = inp.NeedsFullRateVideo };
                var (w, h) = ParseResolution(inp.CameraResolution);
                if (svc.Start(inp.CameraDeviceName, w, h, ParseFps(inp.CameraFps)))
                {
                    inp.Capture = svc;
                    _startedCameras.Add(svc);
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[camera] {inp.CameraDeviceName}: {svc.LastError}");
                }
            }

            for (int i = _startedCameras.Count - 1; i >= 0; i--)
            {
                if (!Inputs.Any(x => ReferenceEquals(x.Capture, _startedCameras[i])))
                {
                    _startedCameras[i].Dispose();
                    _startedCameras.RemoveAt(i);
                }
            }

            // Sync per-input live DirectShow Audio Devices (soundcards, mic, audio interfaces)
            foreach (var inp in Inputs)
            {
                if (inp.Type != InputType.AudioDevice) continue;
                if (string.IsNullOrWhiteSpace(inp.AudioDeviceName)) continue;
                if (inp.AudioCapture is { IsRunning: true } running && running.DeviceName == inp.AudioDeviceName) continue;

                inp.AudioCapture?.Dispose();
                inp.AudioCapture = null;

                var meter = new AudioMeterService();
                if (meter.Start(inp.AudioDeviceName))
                {
                    inp.AudioCapture = meter;
                    _startedAudioInputs.Add(meter);
                }
                else
                {
                    System.Diagnostics.Debug.WriteLine($"[audio-input] {inp.AudioDeviceName}: {meter.LastError}");
                }
            }

            for (int i = _startedAudioInputs.Count - 1; i >= 0; i--)
            {
                if (!Inputs.Any(x => ReferenceEquals(x.AudioCapture, _startedAudioInputs[i])))
                {
                    _startedAudioInputs[i].Dispose();
                    _startedAudioInputs.RemoveAt(i);
                }
            }

            // Dispose FFmpeg video decoders for any removed inputs
            for (int i = _startedVideoDecoders.Count - 1; i >= 0; i--)
            {
                if (!Inputs.Any(x => ReferenceEquals(x.VideoDecoder, _startedVideoDecoders[i])))
                {
                    _startedVideoDecoders[i].Dispose();
                    _startedVideoDecoders.RemoveAt(i);
                }
            }
            foreach (var inp in Inputs)
            {
                if (inp.VideoDecoder != null && !_startedVideoDecoders.Contains(inp.VideoDecoder))
                {
                    _startedVideoDecoders.Add(inp.VideoDecoder);
                }
            }

            bool anyCapture = Inputs.Any(x => x.Capture is { IsRunning: true });
            // Master Audio Meter: use configured MicAuxDevice1 from Settings if specified,
            // otherwise fallback to auto-detected default Realtek/Microphone.
            // "auto" follows Windows' default mic, the same device the stream mix uses.
            string preferredMic = Configuration.MicAuxDevice1 == VMixConfiguration.AutoMic
                ? ProgramAudioMixer.DefaultCaptureDeviceName() ?? string.Empty
                : Configuration.MicAuxDevice1 ?? string.Empty;

            // Restart only for a device DirectShow can actually open, or this would retry forever.
            if (!string.IsNullOrEmpty(preferredMic) && !CameraDeviceService.AudioDevices.Contains(preferredMic)) preferredMic = string.Empty;
            if (!AudioMeter.IsRunning || (!string.IsNullOrEmpty(preferredMic) && AudioMeter.DeviceName != preferredMic))
            {
                var audioDevs = CameraDeviceService.AudioDevices;
                var device = (!string.IsNullOrEmpty(preferredMic) && audioDevs.Contains(preferredMic))
                             ? preferredMic
                             : audioDevs.FirstOrDefault(d => d.Contains("Realtek", StringComparison.OrdinalIgnoreCase))
                               ?? audioDevs.FirstOrDefault(d => d.StartsWith("Microphone", StringComparison.OrdinalIgnoreCase))
                               ?? audioDevs.FirstOrDefault(d => d.Contains("vMix Audio", StringComparison.OrdinalIgnoreCase))
                               ?? audioDevs.FirstOrDefault();

                if (device != null && !AudioMeter.Start(device))
                {
                    System.Diagnostics.Debug.WriteLine($"[audio] {device}: {AudioMeter.LastError}");
                }
            }
        }

        private static (int Width, int Height) ParseResolution(string? resolution)
        {
            var parts = (resolution ?? "1280x720").Split('x');
            int w = 1280, h = 720;
            if (parts.Length == 2)
            {
                int.TryParse(parts[0].Trim(), out w);
                int.TryParse(parts[1].Trim(), out h);
            }
            if (w <= 0) w = 1280;
            if (h <= 0) h = 720;
            return (w, h);
        }

        private static int ParseFps(string? fps)
        {
            string digits = new string((fps ?? "30").TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
            return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 0
                ? (int)Math.Round(v)
                : 30;
        }

        private bool FilterByCategory(object item)
        {
            if (_selectedCategory == InputCategory.All) return true;
            if (item is InputItem input)
            {
                return input.Category == _selectedCategory;
            }
            return true;
        }

        private void InitDefaultInputs()
        {
            Inputs.Add(new InputItem
            {
                Number = 1,
                Title = "Color Bars",
                Type = InputType.ColorBars,
                Category = InputCategory.All,
                AudioLevelL = 0.65,
                AudioLevelR = 0.65
            });

            Inputs.Add(new InputItem
            {
                Number = 2,
                Title = "Studio Clock",
                Type = InputType.Clock,
                Category = InputCategory.Orange,
                AudioLevelL = 0.4,
                AudioLevelR = 0.4
            });

            Inputs.Add(new InputItem
            {
                Number = 3,
                Title = "Lower Third Title",
                Type = InputType.Title,
                Category = InputCategory.Green,
                Headline = "BREAKING NEWS",
                Subtitle = "vMix 29 Studio Production Online",
                AudioLevelL = 0.0,
                AudioLevelR = 0.0,
                IsMuted = true
            });

            Inputs.Add(new InputItem
            {
                Number = 4,
                Title = "Camera 1",
                Type = InputType.Camera,
                CameraDeviceName = CameraDeviceService.VideoDevices.FirstOrDefault() ?? string.Empty,
                CameraResolution = "1280x720",
                CameraFps = "30p",
                Category = InputCategory.Red,
                AudioLevelL = 0.8,
                AudioLevelR = 0.85
            });

            Inputs.Add(new InputItem
            {
                Number = 5,
                Title = "Desktop Display",
                Type = InputType.DesktopCapture,
                Category = InputCategory.Green,
                AudioLevelL = 0.5,
                AudioLevelR = 0.5
            });

            Inputs.Add(new InputItem
            {
                Number = 6,
                Title = "Video Player",
                Type = InputType.Video,
                Category = InputCategory.Blue,
                AudioLevelL = 0.75,
                AudioLevelR = 0.75
            });

            Inputs.Add(new InputItem
            {
                Number = 7,
                Title = "Channel Logo Bug",
                Type = InputType.Title,
                Category = InputCategory.Purple,
                Headline = "LIVE HD",
                Subtitle = "vMix Studio Network",
                AudioLevelL = 0.0,
                AudioLevelR = 0.0,
                IsMuted = true
            });

            // Virtual Set Input
            string vsPath = @"C:\Program Files (x86)\vMix\VirtualSets\NewsStudio";
            var vs = VirtualSet.LoadFromFolder(Directory.Exists(vsPath) ? vsPath : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VirtualSets", "NewsStudio"));
            var talentL = vs.Layers.FirstOrDefault(l => l.PlaceholderType == "Talent");
            if (talentL != null) talentL.AssignedInputNumber = 4; // Map Camera 1
            var screenL = vs.Layers.FirstOrDefault(l => l.PlaceholderType == "Screen");
            if (screenL != null) screenL.AssignedInputNumber = 6; // Map Video Player

            Inputs.Add(new InputItem
            {
                Number = 8,
                Title = $"VS - {vs.Name}",
                Type = InputType.VirtualSet,
                Category = InputCategory.Aqua,
                VirtualSet = vs
            });

            PreviewInput = Inputs[1];
            ProgramInput = Inputs[0];
            Overlay1 = null;
        }

        private readonly Random _rnd = new();

        private void OnDesktopCaptureTick(object? sender, EventArgs e)
        {
            var desktopInput = Inputs.FirstOrDefault(x => x.Type == InputType.DesktopCapture);
            if (desktopInput != null && desktopInput.IsVisible)
            {
                var bmp = ScreenCaptureService.CapturePrimaryScreen();
                if (bmp != null)
                {
                    desktopInput.DesktopCaptureSource = bmp;
                }
            }
        }

        private void OnClockTick(object? sender, EventArgs e)
        {
            if (IsRecording) RecordDuration = Recording.Duration;
            if (IsStreaming) StreamDuration = Streaming.Duration;
            // ffmpeg died (server refused key, network dropped): drop the ON AIR state.
            if (IsStreaming && Streaming.Status == StreamStatus.Error)
            {
                Streaming.Stop();
                IsStreaming = false;
                StreamDuration = TimeSpan.Zero;
                StreamFailed?.Invoke(Streaming.FriendlyError);
            }

            // Real capture levels when a DirectShow audio device is attached, jitter metrics otherwise.
            // ponytail: jitter fallback only for demo inputs (colour bars/clock) with no audio device; drop it once every bus has a real meter.
            bool liveMeters = AudioMeter.IsRunning;
            double baseMaster = MasterMuted ? 0.0 : (MasterVolume / 100.0);
            if (Streaming.HasAudio && Streaming.IsActive)
            {
                // The exact mix being sent (already includes the Master fader).
                MasterLevelL = Math.Clamp(Streaming.AudioLevelL, 0.0, 1.0);
                MasterLevelR = Math.Clamp(Streaming.AudioLevelR, 0.0, 1.0);
            }
            else if (liveMeters)
            {
                MasterLevelL = Math.Clamp(AudioMeter.LevelL * baseMaster, 0.0, 1.0);
                MasterLevelR = Math.Clamp(AudioMeter.LevelR * baseMaster, 0.0, 1.0);
            }
            else if (ProgramInput != null && !ProgramInput.IsMuted)
            {
                double inputScale = ProgramInput.Volume / 100.0;
                double jitterL = (_rnd.NextDouble() * 0.14 - 0.07);
                double jitterR = (_rnd.NextDouble() * 0.14 - 0.07);
                MasterLevelL = Math.Clamp(baseMaster * (0.7 + jitterL) * inputScale, 0.0, 1.0);
                MasterLevelR = Math.Clamp(baseMaster * (0.7 + jitterR) * inputScale, 0.0, 1.0);
            }
            else
            {
                MasterLevelL = 0.0;
                MasterLevelR = 0.0;
            }

            double baseBusA = BusAMuted ? 0.0 : (BusAVolume / 100.0);
            if (liveMeters)
            {
                BusALevelL = Math.Clamp(AudioMeter.LevelL * baseBusA, 0.0, 1.0);
                BusALevelR = Math.Clamp(AudioMeter.LevelR * baseBusA, 0.0, 1.0);
            }
            else
            {
                BusALevelL = Math.Clamp(baseBusA * (0.6 + (_rnd.NextDouble() * 0.1 - 0.05)), 0.0, 1.0);
                BusALevelR = Math.Clamp(baseBusA * (0.6 + (_rnd.NextDouble() * 0.1 - 0.05)), 0.0, 1.0);
            }

            foreach (var inp in Inputs)
            {
                if (inp.Type == InputType.AudioDevice && inp.AudioCapture is { IsRunning: true } devCapture)
                {
                    if (!inp.IsMuted && inp.Volume > 0)
                    {
                        double scale = inp.Volume / 100.0;
                        inp.AudioLevelL = Math.Clamp(devCapture.LevelL * scale, 0.0, 1.0);
                        inp.AudioLevelR = Math.Clamp(devCapture.LevelR * scale, 0.0, 1.0);
                    }
                    else
                    {
                        inp.AudioLevelL = 0.0;
                        inp.AudioLevelR = 0.0;
                    }
                }
                else if (!inp.IsMuted && inp.Volume > 0)
                {
                    double jL = (_rnd.NextDouble() * 0.1 - 0.05);
                    double jR = (_rnd.NextDouble() * 0.1 - 0.05);
                    inp.AudioLevelL = Math.Clamp((inp.Volume / 100.0) * (0.65 + jL), 0.0, 1.0);
                    inp.AudioLevelR = Math.Clamp((inp.Volume / 100.0) * (0.65 + jR), 0.0, 1.0);
                }
                else
                {
                    inp.AudioLevelL = 0.0;
                    inp.AudioLevelR = 0.0;
                }
            }
        }

        public void Cut()
        {
            if (PreviewInput == null || ProgramInput == null) return;
            if (IsTransitioning)
            {
                _transitionTimer.Stop();
                IsTransitioning = false;
            }

            var temp = ProgramInput;
            ProgramInput = PreviewInput;
            PreviewInput = temp;
            TransitionProgress = 0.0;
            Automation.FireTrigger("OnTransitionComplete", ExecuteApiFunction);
        }

        public void StartTransition(TransitionEffect effect, int durationMs = -1)
        {
            if (PreviewInput == null || ProgramInput == null || IsTransitioning) return;

            CurrentTransition = effect;
            // The API's Duration= (and stingers/scripts) must not be overridden by the UI value.
            _activeTransitionMs = Math.Max(1, durationMs > 0 ? durationMs : TransitionDurationMs);
            TransitionTargetInput = PreviewInput;
            TransitionProgress = 0.0;
            IsTransitioning = true;
            _transitionStartTime = DateTime.UtcNow;
            _transitionTimer.Start();
        }

        private int _activeTransitionMs = 1000;

        private void OnTransitionTick(object? sender, EventArgs e)
        {
            double elapsed = (DateTime.UtcNow - _transitionStartTime).TotalMilliseconds;
            double progress = elapsed / _activeTransitionMs;

            if (progress >= 1.0)
            {
                _transitionTimer.Stop();
                TransitionProgress = 1.0;
                IsTransitioning = false;

                // Swap to the input the transition started with, even if Preview was changed
                // mid-transition (clicking another input must not change what goes on air).
                var incoming = TransitionTargetInput ?? PreviewInput;
                var outgoing = ProgramInput;
                ProgramInput = incoming;
                PreviewInput = outgoing;
                TransitionProgress = 0.0;
                TransitionTargetInput = null;
                Automation.FireTrigger("OnTransitionComplete", ExecuteApiFunction);
            }
            else
            {
                TransitionProgress = progress;
            }
        }

        // After a T-bar completes at the top, the bar stays there; like vMix, the next pull goes
        // top -> bottom, so the raw value is read inverted until it completes again.
        private bool _tbarInverted;

        // physicalBar: the on-screen slider, which stays where it was left. API callers
        // (SetFader 0-255) always pull 0 -> max, so they are never inverted.
        public void SetTBar(double progress, bool physicalBar = false)
        {
            if (IsTransitioning)
            {
                _transitionTimer.Stop();
                IsTransitioning = false;
                TransitionTargetInput = null;
            }

            double raw = Math.Clamp(progress, 0.0, 1.0);
            bool inverted = physicalBar && _tbarInverted;
            double effective = inverted ? 1.0 - raw : raw;
            TransitionProgress = effective;
            if (effective >= 1.0)
            {
                var temp = ProgramInput;
                ProgramInput = PreviewInput;
                PreviewInput = temp;
                TransitionProgress = 0.0;
                if (physicalBar) _tbarInverted = !_tbarInverted;
                Automation.FireTrigger("OnTransitionComplete", ExecuteApiFunction);
            }
        }

        public void SetPreview(int number)
        {
            var target = Inputs.FirstOrDefault(x => x.Number == number);
            if (target != null && target != PreviewInput)
            {
                PreviewInput = target;
            }
        }

        public void SetProgram(int number)
        {
            var target = Inputs.FirstOrDefault(x => x.Number == number);
            if (target != null && target != ProgramInput)
            {
                ProgramInput = target;
            }
        }

        public void QuickPlay(int number)
        {
            SetPreview(number);
            Cut();
        }

        // PTZ: the camera is the Input's PTZ address (vMix style, Value = speed 0..1), or, for
        // older callers, Value itself is the address. Preset number comes from Preset= or Value.
        private void RunPtz(string fn, InputItem? input, string value, Dictionary<string, string> args)
        {
            bool valueIsAddress = !string.IsNullOrWhiteSpace(value) && !TryNumber(value, out _);
            string address = valueIsAddress ? value : input?.PtzIpAddress ?? string.Empty;
            if (string.IsNullOrWhiteSpace(address)) return;
            double speed01 = !valueIsAddress && TryNumber(value, out double v) ? Math.Clamp(v, 0, 1) : 0.5;
            int panSpeed = Math.Max(1, (int)Math.Round(speed01 * 24));
            int zoomSpeed = (int)Math.Round(speed01 * 7);
            int preset = int.TryParse(args.GetValueOrDefault("Preset"), out int p) ? p
                       : !valueIsAddress && int.TryParse(value, out int pv) ? pv : 1;

            _ = fn switch
            {
                "ptzleft" or "ptzmoveleft" => PtzControllerService.PanLeftAsync(address, panSpeed),
                "ptzright" or "ptzmoveright" => PtzControllerService.PanRightAsync(address, panSpeed),
                "ptzup" or "ptzmoveup" => PtzControllerService.TiltUpAsync(address, panSpeed),
                "ptzdown" or "ptzmovedown" => PtzControllerService.TiltDownAsync(address, panSpeed),
                "ptzstop" or "ptzmovestop" => PtzControllerService.StopPanTiltAsync(address),
                "ptzzoomin" => PtzControllerService.ZoomInAsync(address, zoomSpeed),
                "ptzzoomout" => PtzControllerService.ZoomOutAsync(address, zoomSpeed),
                "ptzzoomstop" => PtzControllerService.ZoomStopAsync(address),
                "ptzfocusauto" => PtzControllerService.FocusAutoAsync(address),
                "ptzfocusmanual" => PtzControllerService.FocusManualAsync(address),
                "ptzfocusnear" => PtzControllerService.FocusNearAsync(address),
                "ptzfocusfar" => PtzControllerService.FocusFarAsync(address),
                "ptzfocusstop" => PtzControllerService.FocusStopAsync(address),
                "ptzrecallpreset" or "ptzmovetopreset" => PtzControllerService.RecallPresetAsync(address, preset),
                "ptzstorepreset" => PtzControllerService.StorePresetAsync(address, preset),
                _ => Task.CompletedTask,
            };
        }

        private static bool TryNumber(string s, out double d) =>
            double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d);

        private static int FirstInt(string s) =>
            int.TryParse(s.Split(',')[0].Trim(), out int i) ? i : 0;

        // "A", "M,A", "AB" -> bus letters.
        private static IEnumerable<char> Busses(string s) =>
            s.ToUpperInvariant().Where(c => c is 'M' or (>= 'A' and <= 'G')).Distinct();

        private static bool TryDuration(string s, out TimeSpan span)
        {
            if (TimeSpan.TryParseExact(s.Trim(), new[] { @"hh\:mm\:ss", @"h\:mm\:ss", @"mm\:ss", @"m\:ss" },
                                       System.Globalization.CultureInfo.InvariantCulture, out span)) return true;
            if (TryNumber(s, out double seconds) && seconds >= 0) { span = TimeSpan.FromSeconds(seconds); return true; }
            span = TimeSpan.Zero;
            return false;
        }

        // vMix SetLayer: "index,input" puts an input on that layer; "index" alone clears it.
        public bool SetLayer(InputItem host, string value)
        {
            var parts = value.Split(',', 2);
            var layer = host.GetLayer(FirstInt(parts[0]));
            if (layer == null) return false;
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
            {
                layer.InputKey = string.Empty;
                return true;
            }
            var source = ResolveInput(parts[1]);
            if (source == null || ReferenceEquals(source, host)) return false;
            layer.InputKey = source.Key;
            layer.IsOn = true;
            return true;
        }

        public bool SetLayerPosition(InputItem host, string value)
        {
            var parts = value.Split(',');
            var layer = host.GetLayer(FirstInt(parts[0]));
            if (layer == null || parts.Length < 2) return false;
            if (parts.Length == 2) return layer.ApplyPreset(parts[1].Trim());
            if (parts.Length == 5 && TryNumber(parts[1], out double x) && TryNumber(parts[2], out double y)
                && TryNumber(parts[3], out double w) && TryNumber(parts[4], out double h))
            {
                layer.SetRect(x, y, w, h);
                return true;
            }
            return false;
        }

        // vMix's Input= parameter: input number, then key, then title (case-insensitive).
        public InputItem? ResolveInput(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return null;
            string r = reference.Trim();
            if (int.TryParse(r, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number))
            {
                var byNumber = Inputs.FirstOrDefault(x => x.Number == number);
                if (byNumber != null) return byNumber;
            }
            return Inputs.FirstOrDefault(x => string.Equals(x.Key, r, StringComparison.OrdinalIgnoreCase))
                ?? Inputs.FirstOrDefault(x => string.Equals(x.Title, r, StringComparison.OrdinalIgnoreCase));
        }

        // PreviewInputNext / PreviewInputPrevious, in input-number order, wrapping at the ends.
        private void StepPreview(int direction)
        {
            var ordered = Inputs.OrderBy(x => x.Number).ToList();
            if (ordered.Count == 0) return;
            int i = PreviewInput == null ? -1 : ordered.IndexOf(PreviewInput);
            int next = i < 0 ? (direction > 0 ? 0 : ordered.Count - 1)
                             : ((i + direction) % ordered.Count + ordered.Count) % ordered.Count;
            PreviewInput = ordered[next];
        }

        // Inputs ticked in the MultiCorder window, or every input with live video when none are.
        public IReadOnlyList<InputItem> MultiCorderInputs()
        {
            var keys = Configuration.MultiCorderInputKeys;
            return keys.Count > 0
                ? Inputs.Where(i => keys.Contains(i.Key, StringComparer.OrdinalIgnoreCase)).ToList()
                : Inputs.Where(InputFrameSource.CanRecord).ToList();
        }

        public int StartMultiCorder()
        {
            int started = MultiCorder.Start(MultiCorderInputs());
            if (MultiCorder.Warnings.Count > 0) MultiCorderFailed?.Invoke(string.Join("\n", MultiCorder.Warnings));
            return started;
        }

        public static string SnapshotFileName(DateTime when) =>
            $"Snapshot {when:yyyy-MM-dd HH-mm-ss-fff}.png";

        public event Action<string>? SnapshotSaved;

        // vMix Snapshot: the current Program frame as a PNG. Returns the file written, or null
        // when there is no frame yet or the file cannot be written.
        public string? SaveSnapshot(string? path = null)
        {
            try { RefreshProgramFrame?.Invoke(); } catch { /* fall back to the last frame */ }
            if (ProgramFrames == null || !ProgramFrames.TryGetFrame(out byte[] buffer, out int w, out int h)
                || w <= 0 || h <= 0 || buffer.Length < w * h * 4)
            {
                return null;
            }
            try
            {
                path ??= Path.Combine(Configuration.ResolveSnapshotFolder(), SnapshotFileName(DateTime.Now));
                string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var bmp = System.Windows.Media.Imaging.BitmapSource.Create(
                    w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, buffer, w * 4);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var fs = File.Create(path)) encoder.Save(fs);
                SnapshotSaved?.Invoke(path);
                return path;
            }
            catch
            {
                return null;
            }
        }

        // Single entry point every surface (UI, HTTP, TCP, scripts, triggers) routes through, so
        // automation added here works identically for Stream Deck/Companion callers.
        public void ExecuteApiFunction(string function, string parameters = "")
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in parameters.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = kv.IndexOf('=');
                if (eq > 0) args[Uri.UnescapeDataString(kv[..eq])] = Uri.UnescapeDataString(kv[(eq + 1)..]);
            }

            // vMix accepts Input as a number, the input's key or its title.
            int input = 0;
            if (args.TryGetValue("Input", out string? inStr) && !string.IsNullOrWhiteSpace(inStr))
            {
                var resolved = ResolveInput(inStr);
                if (resolved != null) input = resolved.Number;
                else if (int.TryParse(inStr, out int n)) input = n;
                else return; // named an input that does not exist: do nothing rather than act on "no input"
            }
            InputItem? inputItem = input > 0 ? Inputs.FirstOrDefault(x => x.Number == input) : null;
            int duration = args.TryGetValue("Duration", out string? dStr) && int.TryParse(dStr, out int d) ? d : 0;
            string value = args.TryGetValue("Value", out string? v) ? v
                         : args.TryGetValue("Name", out string? nm) ? nm : string.Empty;

            switch (function.ToLowerInvariant())
            {
                case "cut": Cut(); break;
                case "fade": StartTransition(TransitionEffect.Fade, duration > 0 ? duration : TransitionDurationMs); break;
                case "zoom": StartTransition(TransitionEffect.Zoom, duration > 0 ? duration : TransitionDurationMs); break;
                case "wipe": StartTransition(TransitionEffect.Wipe, duration > 0 ? duration : TransitionDurationMs); break;
                case "slide": StartTransition(TransitionEffect.Slide, duration > 0 ? duration : TransitionDurationMs); break;
                case "merge": StartTransition(TransitionEffect.Merge, duration > 0 ? duration : TransitionDurationMs); break;
                case "fly": StartTransition(TransitionEffect.Fly, duration > 0 ? duration : TransitionDurationMs); break;
                case "verticalwipe": StartTransition(TransitionEffect.VerticalWipe, duration > 0 ? duration : TransitionDurationMs); break;
                case "barndoor": StartTransition(TransitionEffect.BarnDoor, duration > 0 ? duration : TransitionDurationMs); break;
                case "cubezoom": StartTransition(TransitionEffect.CubeZoom, duration > 0 ? duration : TransitionDurationMs); break;
                case "activeinput": if (input > 0) SetProgram(input); break;
                case "previewinput": if (input > 0) SetPreview(input); break;
                case "quickplay": if (input > 0) QuickPlay(input); break;
                case "overlayinput1": ToggleOverlay(1, input > 0 ? input : null); break;
                case "overlayinput2": ToggleOverlay(2, input > 0 ? input : null); break;
                case "overlayinput3": ToggleOverlay(3, input > 0 ? input : null); break;
                case "overlayinput4": ToggleOverlay(4, input > 0 ? input : null); break;
                case "overlayinput5": ToggleOverlay(5, input > 0 ? input : null); break;
                case "overlayinput6": ToggleOverlay(6, input > 0 ? input : null); break;
                case "overlayinput7": ToggleOverlay(7, input > 0 ? input : null); break;
                case "overlayinput8": ToggleOverlay(8, input > 0 ? input : null); break;
                case "overlayinput1in": OverlayIn(1, input > 0 ? input : null); break;
                case "overlayinput2in": OverlayIn(2, input > 0 ? input : null); break;
                case "overlayinput3in": OverlayIn(3, input > 0 ? input : null); break;
                case "overlayinput4in": OverlayIn(4, input > 0 ? input : null); break;
                case "overlayinput1out":
                case "overlayinput1off": OverlayOut(1); break;
                case "overlayinput2out":
                case "overlayinput2off": OverlayOut(2); break;
                case "overlayinput3out":
                case "overlayinput3off": OverlayOut(3); break;
                case "overlayinput4out":
                case "overlayinput4off": OverlayOut(4); break;
                case "overlayalloff":
                case "overlayinputalloff": OverlayAllOff(); break;
                case "stinger1": _ = PlayStingerAsync(1); break;
                case "stinger2": _ = PlayStingerAsync(2); break;
                case "stinger3": _ = PlayStingerAsync(3); break;
                case "stinger4": _ = PlayStingerAsync(4); break;
                case "startstoprecord": ToggleRecord(); break;
                case "startstopstreaming": ToggleStream(); break;
                case "fadetoblack": ToggleFTB(); break;
                case "overlayinput5in": OverlayIn(5, input > 0 ? input : null); break;
                case "overlayinput6in": OverlayIn(6, input > 0 ? input : null); break;
                case "overlayinput7in": OverlayIn(7, input > 0 ? input : null); break;
                case "overlayinput8in": OverlayIn(8, input > 0 ? input : null); break;
                case "overlayinput5out":
                case "overlayinput5off": OverlayOut(5); break;
                case "overlayinput6out":
                case "overlayinput6off": OverlayOut(6); break;
                case "overlayinput7out":
                case "overlayinput7off": OverlayOut(7); break;
                case "overlayinput8out":
                case "overlayinput8off": OverlayOut(8); break;
                case "previewinputnext": StepPreview(+1); break;
                case "previewinputprevious": StepPreview(-1); break;
                case "play": if (inputItem != null) inputItem.IsPlaying = true; break;
                case "pause": if (inputItem != null) inputItem.IsPlaying = false; break;
                case "playpause": if (inputItem != null) inputItem.IsPlaying = !inputItem.IsPlaying; break;
                case "restart": inputItem?.RestartMedia(); break;
                case "loopon": if (inputItem != null) inputItem.IsLoop = true; break;
                case "loopoff": if (inputItem != null) inputItem.IsLoop = false; break;
                case "audio": if (inputItem != null) inputItem.IsMuted = !inputItem.IsMuted; break;
                case "masteraudio": MasterMuted = !MasterMuted; break;
                case "masteraudioon": MasterMuted = false; break;
                case "masteraudiooff": MasterMuted = true; break;
                case "startrecording": if (!IsRecording) ToggleRecord(); break;
                case "stoprecording": if (IsRecording) ToggleRecord(); break;
                case "startstoprecording": ToggleRecord(); break;
                case "startstreaming": if (!IsStreaming) ToggleStream(); break;
                case "stopstreaming": if (IsStreaming) ToggleStream(); break;
                case "snapshot": SaveSnapshot(string.IsNullOrWhiteSpace(value) ? null : value); break;
                case "startmulticorder": if (!MultiCorder.IsRecording) StartMultiCorder(); break;
                case "stopmulticorder": MultiCorder.Stop(); break;
                case "startstopmulticorder": if (MultiCorder.IsRecording) MultiCorder.Stop(); else StartMultiCorder(); break;

                // Layers (vMix MultiView overlays). Value = "index" or "index,input".
                case "setlayer":
                case "setmultiviewoverlay":
                    if (inputItem != null) SetLayer(inputItem, value);
                    break;
                case "layeron":
                case "multiviewoverlayon":
                    if (inputItem?.GetLayer(FirstInt(value)) is { } lOn) lOn.IsOn = true;
                    break;
                case "layeroff":
                case "multiviewoverlayoff":
                    if (inputItem?.GetLayer(FirstInt(value)) is { } lOff) lOff.IsOn = false;
                    break;
                case "layer":
                case "multiviewoverlay":
                    if (inputItem?.GetLayer(FirstInt(value)) is { } lT) lT.IsOn = !lT.IsOn;
                    break;
                case "setlayerposition": // Openmiks: Value = "index,PresetName" or "index,x,y,w,h" (fractions)
                    if (inputItem != null) SetLayerPosition(inputItem, value);
                    break;

                // Colour correction. Value is a number (invariant culture).
                case "setccbrightness": if (inputItem != null && TryNumber(value, out double cb)) inputItem.CcBrightness = cb; break;
                case "setcccontrast": if (inputItem != null && TryNumber(value, out double cc)) inputItem.CcContrast = cc; break;
                case "setccsaturation": if (inputItem != null && TryNumber(value, out double cs)) inputItem.CcSaturation = cs; break;
                case "setcchue": if (inputItem != null && TryNumber(value, out double ch)) inputItem.CcHue = ch; break;
                case "setccgamma": if (inputItem != null && TryNumber(value, out double cg)) inputItem.CcGamma = cg; break;
                case "resetcc": inputItem?.ResetColourCorrection(); break;

                // Audio processing and routing.
                case "setgain": if (inputItem != null && TryNumber(value, out double gain)) inputItem.GainDb = gain; break;
                case "setaudiodelay": if (inputItem != null && TryNumber(value, out double delay)) inputItem.AudioDelayMs = delay; break;
                case "audiobuson": if (inputItem != null) foreach (char bus in Busses(value)) inputItem.SetBus(bus, true); break;
                case "audiobusoff": if (inputItem != null) foreach (char bus in Busses(value)) inputItem.SetBus(bus, false); break;
                case "audioauto": if (inputItem != null) inputItem.AudioFollowsVideo = !inputItem.AudioFollowsVideo; break;
                case "audioautoon": if (inputItem != null) inputItem.AudioFollowsVideo = true; break;
                case "audioautooff": if (inputItem != null) inputItem.AudioFollowsVideo = false; break;

                // Titles.
                case "settext":
                    inputItem?.SetTitleText(args.GetValueOrDefault("SelectedName"), args.GetValueOrDefault("Value") ?? string.Empty);
                    break;

                // Media position and marks. SetPosition Value is milliseconds.
                case "setposition":
                    if (inputItem != null && TryNumber(value, out double ms)) inputItem.Clock.Seek(TimeSpan.FromMilliseconds(ms));
                    break;
                case "markin": if (inputItem != null) inputItem.MarkIn = inputItem.CurrentMediaPosition(); break;
                case "markout": if (inputItem != null) inputItem.MarkOut = inputItem.CurrentMediaPosition(); break;
                case "markreset": if (inputItem != null) { inputItem.MarkIn = null; inputItem.MarkOut = null; } break;

                // Countdown / stopwatch on Clock inputs. SetCountdown Value = "hh:mm:ss" or seconds.
                case "startcountdown": inputItem?.StartTimer(); break;
                case "pausecountdown": inputItem?.PauseTimer(); break;
                case "stopcountdown": inputItem?.StopTimer(); break;
                case "setcountdown":
                    if (inputItem != null && TryDuration(value, out TimeSpan span))
                    {
                        inputItem.CountdownDuration = span;
                        if (inputItem.ClockMode == ClockMode.TimeOfDay) inputItem.ClockMode = ClockMode.Countdown;
                    }
                    break;
                case "setfader":
                case "settbar":
                    // Invariant: on an Indonesian Windows "0.5" would otherwise parse as 5.
                    if (args.TryGetValue("Value", out string? tbarStr)
                        && double.TryParse(tbarStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double tbar))
                    {
                        // vMix SetFader is always 0-255 (Value=1 is not "complete").
                        if (tbar > 1.0 || function.Equals("setfader", StringComparison.OrdinalIgnoreCase)) tbar /= 255.0;
                        SetTBar(tbar);
                    }
                    break;
                case "setvolume":
                    // vMix sends Value=0..100; Volume= is kept for older Openmiks callers.
                    if (input > 0 && (args.TryGetValue("Value", out string? volStr) || args.TryGetValue("Volume", out volStr))
                        && double.TryParse(volStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double vol))
                    {
                        var target = Inputs.FirstOrDefault(x => x.Number == input);
                        if (target != null) target.Volume = vol;
                    }
                    break;
                case "audioon":
                case "audiooff":
                    if (input > 0)
                    {
                        var target = Inputs.FirstOrDefault(x => x.Number == input);
                        if (target != null) target.IsMuted = function.Equals("audiooff", StringComparison.OrdinalIgnoreCase);
                    }
                    break;
                case "setvirtualsetcamerapreset":
                case "virtualsetcamerapreset":
                    var vs = ProgramInput?.VirtualSet ?? PreviewInput?.VirtualSet;
                    var preset = vs?.CameraPresets.FirstOrDefault(p => p.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
                    if (vs != null && preset != null) vs.CurrentPreset = preset;
                    break;
                case "ptzleft": case "ptzright": case "ptzup": case "ptzdown": case "ptzstop":
                case "ptzmoveleft": case "ptzmoveright": case "ptzmoveup": case "ptzmovedown": case "ptzmovestop":
                case "ptzzoomin": case "ptzzoomout": case "ptzzoomstop":
                case "ptzfocusauto": case "ptzfocusmanual": case "ptzfocusnear": case "ptzfocusfar": case "ptzfocusstop":
                case "ptzrecallpreset": case "ptzmovetopreset": case "ptzstorepreset":
                    RunPtz(function.ToLowerInvariant(), inputItem, value, args);
                    break;
            }
        }

        public InputItem? GetOverlay(int channel) => channel switch
        {
            1 => Overlay1,
            2 => Overlay2,
            3 => Overlay3,
            4 => Overlay4,
            5 => Overlay5,
            6 => Overlay6,
            7 => Overlay7,
            8 => Overlay8,
            _ => null
        };

        public void SetOverlay(int channel, InputItem? item)
        {
            switch (channel)
            {
                case 1: Overlay1 = item; break;
                case 2: Overlay2 = item; break;
                case 3: Overlay3 = item; break;
                case 4: Overlay4 = item; break;
                case 5: Overlay5 = item; break;
                case 6: Overlay6 = item; break;
                case 7: Overlay7 = item; break;
                case 8: Overlay8 = item; break;
            }
        }

        public void ToggleOverlay(int channel, int? inputNumber = null)
        {
            InputItem? current = GetOverlay(channel);

            if (inputNumber.HasValue)
            {
                var target = Inputs.FirstOrDefault(x => x.Number == inputNumber.Value);
                if (target == null) return;

                // In vMix: if this specific input is already on this channel, take it off.
                // If another input is on this channel, or channel is empty, switch to this input.
                SetOverlay(channel, current == target ? null : target);
            }
            else
            {
                // Toggle channel directly from Main Bar or Shortcut (e.g. F1-F8):
                // In vMix: if channel is active, take it off regardless of which input it was.
                // If channel is inactive, overlay PreviewInput (or last assigned).
                if (current != null)
                {
                    SetOverlay(channel, null);
                }
                else if (PreviewInput != null)
                {
                    SetOverlay(channel, PreviewInput);
                }
            }
        }

        public void OverlayIn(int channel, int? inputNumber = null)
        {
            var target = inputNumber.HasValue
                ? Inputs.FirstOrDefault(x => x.Number == inputNumber.Value)
                : PreviewInput;
            if (target != null) SetOverlay(channel, target);
        }

        public void OverlayOut(int channel)
        {
            SetOverlay(channel, null);
        }

        public void OverlayAllOff()
        {
            Overlay1 = null;
            Overlay2 = null;
            Overlay3 = null;
            Overlay4 = null;
            Overlay5 = null;
            Overlay6 = null;
            Overlay7 = null;
            Overlay8 = null;
        }

        public async Task PlayStingerAsync(int stingerNumber)
        {
            var stinger = Stingers.FirstOrDefault(s => s.StingerNumber == stingerNumber);
            if (stinger == null) return;

            var stingerInput = Inputs.FirstOrDefault(i => i.Number == stinger.AssignedInputNumber);
            if (stingerInput == null) return;

            // vMix standard: Stinger uses Overlay 4 (or configured channel)
            SetOverlay(4, stingerInput);
            stingerInput.IsPlaying = true;

            // Wait until Cut Point (when animation covers the screen)
            int cutPoint = Math.Max(50, stinger.CutPointMs);
            await Task.Delay(cutPoint);
            Cut();

            // Wait until Stinger animation finishes
            int remaining = Math.Max(50, stinger.DurationMs - cutPoint);
            await Task.Delay(remaining);

            if (Overlay4 == stingerInput)
            {
                SetOverlay(4, null);
            }
        }

        public void ToggleRecord()
        {
            if (Recording.IsRecording)
            {
                Recording.Stop();
                IsRecording = false;
                RecordDuration = TimeSpan.Zero;
            }
            else
            {
                RecordingEngine.PreferredFfmpegPath = Configuration.FfmpegPath;
                bool started = Recording.Start(Configuration.RecordingFolder, Configuration.RecordingFormat, Configuration.RecordingBitrateKbps,
                                              ProgramFrames, OutputFps, BuildProgramAudio, StreamEncoder.Resolve(Configuration.StreamingEncoder));
                IsRecording = started;
                if (!started) { RecordDuration = TimeSpan.Zero; RecordFailed?.Invoke(Recording.LastError); }
                else Automation.FireTrigger("OnRecordingStart", ExecuteApiFunction);
            }
        }

        public void ToggleStream()
        {
            if (Streaming.IsActive)
            {
                Streaming.Stop();
                IsStreaming = false;
                StreamDuration = TimeSpan.Zero;
                return;
            }

            string? problem = PreflightStream();
            if (problem != null)
            {
                StreamFailed?.Invoke(problem);
                return;
            }

            RecordingEngine.PreferredFfmpegPath = Configuration.FfmpegPath;
            Streaming.Start(Configuration.StreamingUrl, Configuration.StreamingKey, Configuration.StreamingBitrateKbps,
                            ProgramFrames, OutputFps, BuildProgramAudio, StreamEncoder.Resolve(Configuration.StreamingEncoder));
            IsStreaming = Streaming.IsActive;
            if (Streaming.IsActive) Automation.FireTrigger("OnStreamStart", ExecuteApiFunction);
            else StreamFailed?.Invoke(Streaming.FriendlyError);
        }

        // Catches the mistakes that would otherwise only show up as a refused connection.
        public string? PreflightStream()
        {
            string url = Configuration.StreamingUrl?.Trim() ?? string.Empty;
            if (url.Length == 0) return "URL server streaming masih kosong (Settings > Streaming).";
            if (!url.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("srt://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("udp://", StringComparison.OrdinalIgnoreCase))
                return "URL server harus diawali rtmp:// atau rtmps:// (untuk YouTube: rtmps://a.rtmps.youtube.com:443/live2).";
            if (url.Contains("youtube.com/watch", StringComparison.OrdinalIgnoreCase) || url.Contains("studio.youtube.com", StringComparison.OrdinalIgnoreCase))
                return "Yang diisi adalah link halaman YouTube, bukan URL server. Pakai rtmps://a.rtmps.youtube.com:443/live2 dan isi Kunci streaming di kolom Stream Key.";
            bool knownService = url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase)
                             || url.Contains("facebook.com", StringComparison.OrdinalIgnoreCase)
                             || url.Contains("twitch.tv", StringComparison.OrdinalIgnoreCase)
                             || url.Contains("restream.io", StringComparison.OrdinalIgnoreCase);
            if (knownService && string.IsNullOrWhiteSpace(Configuration.StreamingKey))
                return "Stream key masih kosong. Salin stream key dari YouTube Studio / Facebook / Twitch ke Settings > Streaming.";
            if (ProgramFrames == null) return "Program output belum siap.";
            return null;
        }

        public bool IsYouTubeTarget =>
            (Configuration.StreamingUrl ?? string.Empty).Contains("youtube.com", StringComparison.OrdinalIgnoreCase);

        // YouTube's minimum H.264 bitrate per resolution at 30 fps (support.google.com/youtube/answer/2853702).
        public static int YouTubeMinimumKbps(int height) => height switch
        {
            >= 2160 => 11000,
            >= 1440 => 7000,
            >= 1080 => 5000,
            >= 720 => 3000,
            _ => 400
        };

        // Things that will not stop the stream but will hurt it on YouTube; the UI asks before going live.
        public IReadOnlyList<string> StreamWarnings()
        {
            var warnings = new List<string>();
            if (!IsYouTubeTarget) return warnings;

            int height = 1080;
            var parts = (Configuration.OutputResolution ?? "1920x1080").Split('x');
            if (parts.Length == 2 && int.TryParse(parts[1], out int h)) height = Math.Min(h, int.TryParse(parts[0], out int w) ? w : h);
            int min = YouTubeMinimumKbps(height);
            if (Configuration.StreamingBitrateKbps < min)
                warnings.Add($"Bitrate {Configuration.StreamingBitrateKbps} kbps di bawah minimum YouTube untuk {height}p ({min} kbps). " +
                             "Gambar akan pecah dan YouTube Studio menampilkan peringatan. Naikkan bitrate atau turunkan resolusi.");

            string key = StreamingEngine.CleanKey(Configuration.StreamingKey);
            if (key.Length > 0 && !key.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase)
                && !System.Text.RegularExpressions.Regex.IsMatch(key, "^[A-Za-z0-9]{4}(-[A-Za-z0-9]{4}){4}$"))
                warnings.Add("Format stream key tidak seperti key YouTube (xxxx-xxxx-xxxx-xxxx-xxxx). Pastikan yang disalin adalah \"Kunci streaming\", bukan URL atau ID siaran.");

            return warnings;
        }

        // Stream/record frame rate: the configured rate, capped at 30 so a software encoder and the
        // WPF frame grab keep up on an ordinary PC.
        public int OutputFps => Math.Clamp(ParseFps(Configuration.FrameRate), 1, 30);

        // Program audio for stream/record: desktop playback (video/audio inputs on Program), every
        // Audio Device input with its own fader/mute, and the Mic/Aux devices from Settings; all
        // through the Master fader. Null when there is nothing to capture.
        public ProgramAudioMixer? BuildProgramAudio()
        {
            var specs = new List<AudioSourceSpec>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (Configuration.IncludeDesktopAudio)
                specs.Add(new AudioSourceSpec("Desktop Audio", true, () => 1f));

            foreach (var inp in Inputs.Where(i => i.Type == InputType.AudioDevice && !string.IsNullOrWhiteSpace(i.AudioDeviceName)))
            {
                var item = inp;
                if (names.Add(item.AudioDeviceName))
                    specs.Add(new AudioSourceSpec(item.AudioDeviceName, false, item.MixGain,
                        () => AudioProcessingSettings.From(item)));
            }
            foreach (var configured in new[] { Configuration.MicAuxDevice1, Configuration.MicAuxDevice2 })
            {
                string? mic = configured == VMixConfiguration.AutoMic ? ProgramAudioMixer.DefaultCaptureDeviceName() : configured;
                if (!string.IsNullOrWhiteSpace(mic) && names.Add(mic))
                    specs.Add(new AudioSourceSpec(mic, false, () => 1f));
            }

            if (specs.Count == 0) return null;
            var mixer = new ProgramAudioMixer(specs, () => MasterMuted ? 0f : (float)(MasterVolume / 100.0));
            foreach (var w in mixer.Warnings) System.Diagnostics.Debug.WriteLine($"[program-audio] {w}");
            return mixer;
        }

        public void ToggleFTB()
        {
            IsFTB = !IsFTB;
        }

        // Closes the capture graphs and meters this engine opened; call before the app exits so
        // no ffmpeg child is left holding a camera.
        public void Shutdown()
        {
            // Stop outputs cleanly first: the recording gets finalized, the server sees a proper end.
            if (Streaming.IsActive) Streaming.Stop();
            if (Recording.IsRecording) Recording.Stop();
            if (MultiCorder.IsRecording) MultiCorder.Stop();
            // Let ffmpeg close the files before the app (and with it the job object) ends.
            RecordingEngine.WaitForPendingFiles(TimeSpan.FromSeconds(30));
            NdiOut.Stop();
            IsStreaming = false;
            IsRecording = false;
            _clockTimer.Stop();
            _transitionTimer.Stop();
            _desktopCaptureTimer.Stop();
            foreach (var cam in _startedCameras) cam.Dispose();
            _startedCameras.Clear();
            foreach (var a in _startedAudioInputs) a.Dispose();
            _startedAudioInputs.Clear();
            foreach (var v in _startedVideoDecoders) v.Dispose();
            _startedVideoDecoders.Clear();
            foreach (var inp in Inputs) { inp.VideoDecoder?.Dispose(); inp.VideoDecoder = null; }
            AudioMeter.Dispose();
            Playout.Dispose();
            StreamDeckTally.Dispose();
            DataSources.Dispose();
            if (Api is IDisposable dApi) dApi.Dispose();
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
