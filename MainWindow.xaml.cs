using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Openmiks.Controls;
using Openmiks.Models;
using Openmiks.Services;
using Openmiks.Views;

namespace Openmiks
{
    public partial class MainWindow : Window
    {
        private readonly ProductionEngine _engine;
        private readonly ControlSurfaceInput _surfaces;
        private WebServerService _webServer;
        private TcpServerService _tcpServer;
        private bool _isFullscreen = false;
        private bool _isExternalActive = false;
        private WindowState _prevWindowState = WindowState.Normal;
        private WindowStyle _prevWindowStyle = WindowStyle.SingleBorderWindow;

        // Feeds the encoders from the rendered program canvas instead of the desktop, so
        // recording/streaming capture the actual mix (including overlays and FTB).
        private readonly ProgramFrameSource _programFrames;
        private readonly Stopwatch _grabClock = Stopwatch.StartNew();
        private readonly System.Windows.Threading.DispatcherTimer _grabBackupTimer;
        private double _nextGrabMs;
        public double LastGrabMs { get; private set; }
        private bool _idleGrabRequested;
        public long GrabCount { get; private set; }
        public double MaxGrabMs { get; private set; }
        public bool MaxGrabWasDirect { get; private set; }
        internal ProductionEngine Engine => _engine;

        // For the --perf probe: the pieces of the Program composition, to time each grab.
        internal IEnumerable<(string, FrameworkElement)> GrabParts() => new (string, FrameworkElement)[]
        {
            ("ProgramContent", ProgramContent), ("ProgramDisplay", ProgramDisplay),
            ("ProgramDisplay.VideoRoot", ProgramDisplay.VideoRoot), ("ProgramDisplay.FfmpegVideoImage", ProgramDisplay.FfmpegVideoImage),
            ("TransitionTargetDisplay", TransitionTargetDisplay),
        };

        internal sealed class ProgramFrameSource : IFrameSource
        {
            private readonly Func<(byte[]? Buffer, int Width, int Height)> _grab;
            // Front is what encoders read; the UI thread fills Back and swaps, so an encoder
            // copying a frame never sees it half-overwritten by the next one.
            private byte[] _front = Array.Empty<byte>();
            private byte[] _back = Array.Empty<byte>();
            private int _width;
            private int _height;
            private readonly object _lock = new();

            public ProgramFrameSource(Func<(byte[]? Buffer, int Width, int Height)> grab) => _grab = grab;

            public bool HasFrame { get { lock (_lock) return _front.Length > 0; } }

            public void UpdateFromUI()
            {
                var (buf, w, h) = _grab();
                if (buf == null || w <= 0 || h <= 0) return;
                if (_back.Length != buf.Length) _back = new byte[buf.Length];
                Buffer.BlockCopy(buf, 0, _back, 0, buf.Length);
                lock (_lock)
                {
                    (_front, _back) = (_back, _front);
                    _width = w;
                    _height = h;
                }
            }

            public bool TryGetFrame(out byte[] buffer, out int width, out int height)
            {
                lock (_lock)
                {
                    width = _width;
                    height = _height;
                    buffer = _front;
                    return _front.Length > 0 && width > 0 && height > 0;
                }
            }
        }

        // Preview and Program monitors take the output's shape (16:9, or 9:16 for vertical).
        private void ApplyMonitorAspect()
        {
            _idleGrabRequested = true; // output size may have changed
            var (w, h) = OutputSize();
            double ratio = h > 0 ? (double)w / h : 16.0 / 9.0;
            PreviewAspect.AspectRatio = ratio;
            ProgramAspect.AspectRatio = ratio;
        }
        private (int Width, int Height) OutputSize()
        {
            var parts = (_engine.Configuration.OutputResolution ?? "1920x1080").Split('x');
            if (parts.Length == 2 && int.TryParse(parts[0], out int w) && int.TryParse(parts[1], out int h) && w >= 320 && h >= 180)
                return (w, h);
            return (1920, 1080);
        }

        public bool LastGrabWasDirect { get; private set; }
        private double _avgGrabMs;
        private const double MaxGrabShareInverse = 2.5; // grab interval >= 2.5 x grab cost
        private byte[] _directFrame = Array.Empty<byte>();
        public string DirectMissReason { get; private set; } = string.Empty;
        private byte[]? Miss(string reason) { DirectMissReason = reason; return null; }

        // vMix-style fast path. When Program is one camera or ffmpeg-decoded clip shown full frame
        // at the output size, with nothing on top (no overlay, transition, FTB) and nothing applied
        // (see InputItem.IsPlainPicture), the output frame IS the decoded frame: copy it (~2 ms)
        // instead of software-rendering the UI tree (25-60 ms at 1080p).
        private byte[]? TryDirectProgramFrame(int w, int h)
        {
            var item = ProgramDisplay.Item;
            if (item == null) return Miss("no Program input");
            if (!item.IsPlainPicture) return Miss("input has transform/effects/layers");
            if (FtbMask.Opacity > 0.001 || TransitionTargetDisplay.Opacity > 0.001) return Miss("FTB or transition");
            if (ProgramDisplay.Opacity < 0.999 || ProgramDisplay.Visibility != Visibility.Visible
                || !(ProgramDisplay.RenderTransform?.Value.IsIdentity ?? true)) return Miss("Program display moved/faded");
            var overlays = new List<Grid>();
            foreach (var host in new[] { Overlay1Host, Overlay2Host, Overlay3Host, Overlay4Host,
                                         Overlay5Host, Overlay6Host, Overlay7Host, Overlay8Host })
            {
                if (host.Visibility == Visibility.Collapsed || host.Opacity <= 0.001) continue;
                var overlay = host.Children.Count > 0 && host.Children[0] is Openmiks.Controls.InputDisplay { Item: { } o } ? o : null;
                if (host.Opacity < 0.999) return Miss($"overlay fading ({host.Name})");
                if (overlay == null || !IsStaticOverlay(overlay)) return Miss($"moving overlay ({host.Name}: {overlay?.Title ?? "?"})");
                overlays.Add(host);
            }

            int fw = 0, fh = 0;
            bool ok = item.Type switch
            {
                Models.InputType.Video or Models.InputType.Playlist =>
                    item.VideoDecoder is { IsRunning: true, IsNetwork: false, HasTransparency: false } dec && dec.TryCopyFrame(ref _directFrame, out fw, out fh),
                Models.InputType.Camera =>
                    item.Capture is { IsRunning: true } cap && cap.TryCopyFrame(ref _directFrame, out fw, out fh),
                _ => false,
            };
            if (!ok) return Miss($"no decoded frame ({item.Type}, decoder {(item.VideoDecoder == null ? "none" : item.VideoDecoder.IsRunning ? "running" : "stopped")}, alpha {item.VideoDecoder?.HasTransparency})");
            if (fw != w || fh != h) return Miss($"source {fw}x{fh} is not the output size {w}x{h}");
            if (overlays.Count > 0)
            {
                if (!RefreshOverlayLayer(overlays, w, h)) return Miss($"overlay render failed: {ProgramSurface.LastError}");
                ProgramSurface.BlendPremultipliedOver(_overlayLayer, _directFrame, w, _overlayBounds);
            }
            DirectMissReason = string.Empty;
            return _directFrame;
        }

        // Overlays that only change now and then (logo bug, lower third, clock) are rendered on
        // their own every OverlayRefreshMs and blended onto the decoded frame (~1-3 ms for a
        // logo). A video overlay or a fade still takes the full render.
        private const double OverlayRefreshMs = 250;
        private byte[] _overlayLayer = Array.Empty<byte>();
        private (int X0, int Y0, int X1, int Y1) _overlayBounds;
        private string _overlayKey = string.Empty;
        private long _overlayStamp;

        private static bool IsStaticOverlay(InputItem item) =>
            item.Type is Models.InputType.Image or Models.InputType.Title or Models.InputType.Colour or Models.InputType.Clock;

        private bool RefreshOverlayLayer(List<Grid> hosts, int w, int h)
        {
            string key = $"{w}x{h}|{string.Join(",", hosts.Select(x => x.Name))}";
            if (key == _overlayKey && Stopwatch.GetElapsedTime(_overlayStamp).TotalMilliseconds < OverlayRefreshMs) return true;
            int size = w * h * 4;
            if (_overlayLayer.Length != size) _overlayLayer = new byte[size];
            for (int n = 0; n < hosts.Count; n++)
            {
                byte[]? layer = ProgramSurface.GrabAt(hosts[n], w, h);
                if (layer == null || layer.Length < size) { _overlayKey = string.Empty; return false; }
                if (n == 0) Buffer.BlockCopy(layer, 0, _overlayLayer, 0, size);
                else ProgramSurface.BlendPremultipliedOver(layer, _overlayLayer, w, ProgramSurface.OpaqueBounds(layer, w, h));
            }
            _overlayBounds = ProgramSurface.OpaqueBounds(_overlayLayer, w, h);
            _overlayKey = key;
            _overlayStamp = Stopwatch.GetTimestamp();
            return true;
        }

        // Runs with WPF's own frame clock (display refresh), which is far steadier than a 33 ms
        // DispatcherTimer (that one really fires every 31-47 ms). Full rate only while
        // streaming/recording; otherwise a couple of frames a second keep one ready for Start.
        private void OnRenderingGrab(object? sender, EventArgs e)
        {
            bool active = _engine.IsStreaming || _engine.IsRecording || _engine.NdiOut.IsRunning;
            // Idle: no periodic grabs. A 1080p grab with video costs tens of ms on the UI thread,
            // which the operator felt as lag twice a second. Keep one frame (Start only needs its
            // size) and refresh it on demand: Snapshot, output size change.
            if (!active)
            {
                if (_programFrames.HasFrame && !_idleGrabRequested) return;
                _idleGrabRequested = false;
            }
            // Never let grabbing eat the UI thread: at most ~40% of it goes to grabs. On an
            // overloaded machine the output repeats frames (FramePump keeps the timeline) but
            // the switcher still answers clicks. Before this, recording with 1080p video froze
            // the UI for 1-2 s at a time.
            double interval = active ? Math.Max(1000.0 / _engine.OutputFps, _avgGrabMs * MaxGrabShareInverse) : 0;
            double now = _grabClock.Elapsed.TotalMilliseconds;
            if (now < _nextGrabMs) return;
            _nextGrabMs = Math.Max(_nextGrabMs + interval, now - interval);

            double before = _grabClock.Elapsed.TotalMilliseconds;
            _programFrames.UpdateFromUI();
            LastGrabMs = _grabClock.Elapsed.TotalMilliseconds - before;
            _avgGrabMs = _avgGrabMs <= 0 ? LastGrabMs : _avgGrabMs * 0.8 + LastGrabMs * 0.2;
            if (LastGrabMs > MaxGrabMs) { MaxGrabMs = LastGrabMs; MaxGrabWasDirect = LastGrabWasDirect; }
            GrabCount++;
        }

        public MainWindow()
        {
            InitializeComponent();

            _engine = new ProductionEngine();
            _engine.PropertyChanged += Engine_PropertyChanged;
            _engine.RecordFailed += reason => Dispatcher.BeginInvoke(() =>
                MessageBox.Show(this, $"Recording gagal dimulai:\n\n{reason}", "Openmiks - Recording",
                                MessageBoxButton.OK, MessageBoxImage.Warning));
            _engine.MultiCorderFailed += reason => Dispatcher.BeginInvoke(() =>
                MessageBox.Show(this, $"MultiCorder melewati input berikut:\n\n{reason}", "Openmiks - MultiCorder",
                                MessageBoxButton.OK, MessageBoxImage.Warning));
            _engine.StreamFailed += reason => Dispatcher.BeginInvoke(() =>
                MessageBox.Show(this, reason, "Openmiks - Streaming gagal", MessageBoxButton.OK, MessageBoxImage.Warning));
            // Find a working GPU encoder now, so Go Live does not wait for it.
            StreamEncoder.StartHardwareProbe();

            // Program is rendered at the output resolution (Settings > Display), not at the size
            // of the on-screen monitor, so the stream stays sharp and fixed-size.
            _programFrames = new ProgramFrameSource(() =>
            {
                var (w, h) = OutputSize();
                w = w / 2 * 2;
                h = h / 2 * 2;
                if (TryDirectProgramFrame(w, h) is { } direct)
                {
                    LastGrabWasDirect = true;
                    return (direct, w, h);
                }
                LastGrabWasDirect = false;
                byte[]? buf = ProgramSurface.GrabAt(ProgramContent, w, h);
                return (buf, w, h);
            });
            _engine.ProgramFrames = _programFrames;
            _engine.RefreshProgramFrame = () => Dispatcher.Invoke(_programFrames.UpdateFromUI);
            if (_engine.ApplyNdiOutput() is { } ndiError) Debug.WriteLine($"[ndi] {ndiError}");
            CompositionTarget.Rendering += OnRenderingGrab;
            // Rendering stops while the window is minimized; this backup keeps frames flowing
            // (the handler is time-gated, so the two never double the frame rate).
            _grabBackupTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Render)
            { Interval = TimeSpan.FromMilliseconds(10) };
            _grabBackupTimer.Tick += OnRenderingGrab;
            _grabBackupTimer.Start();

            _webServer = new WebServerService(_engine, 8088);
            _webServer.Start();

            _tcpServer = new TcpServerService(_engine, 8099);
            _tcpServer.Start();

            WebUrlText.Text = $"http://localhost:{_webServer.Port}/controller";
            StatusLeftText.Text = $"Ready | Web API: http://localhost:{_webServer.Port}/api | TCP API: port {_tcpServer.Port} | Remote: http://localhost:{_webServer.Port}/controller";

            InputsList.ItemsSource = _engine.FilteredInputs;

            Closing += MainWindow_Closing;

            // MIDI controllers and gamepads run the same shortcut table as the keyboard.
            _surfaces = new ControlSurfaceInput(Dispatcher);
            _surfaces.GesturePressed += OnSurfaceGesture;
            _surfaces.Start();

            UpdateUI();
        }

        private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_engine.IsStreaming || _engine.IsRecording)
            {
                string what = _engine.IsStreaming && _engine.IsRecording ? "streaming dan recording"
                            : _engine.IsStreaming ? "streaming" : "recording";
                if (MessageBox.Show(this, $"Openmiks sedang {what}. Tutup aplikasi dan hentikan {what}?",
                                    "Openmiks", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            CompositionTarget.Rendering -= OnRenderingGrab;
            _grabBackupTimer.Stop();
            _webServer.Stop();
            _tcpServer.Stop();
            _surfaces.Dispose();
            _engine.Shutdown();
        }

        private void Engine_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(_engine.MasterLevelL) or nameof(_engine.MasterLevelR))
            {
                MasterMeterL.Value = _engine.MasterLevelL;
                MasterMeterR.Value = _engine.MasterLevelR;
                return;
            }
            if (e.PropertyName is nameof(_engine.BusALevelL) or nameof(_engine.BusALevelR))
            {
                BusAMeterL.Value = _engine.BusALevelL;
                BusAMeterR.Value = _engine.BusALevelR;
                return;
            }
            Dispatcher.Invoke(UpdateUI);
        }

        private void UpdateUI()
        {
            MasterClockText.Text = DateTime.Now.ToString("HH:mm:ss");
            ResolutionFpsText.Text = $"{_engine.Configuration.OutputResolution} {_engine.Configuration.FrameRate}";
            ApplyMonitorAspect();

            // Update Monitors
            if (PreviewDisplay.Item != _engine.PreviewInput)
            {
                PreviewDisplay.Item = _engine.PreviewInput;
                PreviewGizmo.Item = _engine.PreviewInput;
            }
            if (ProgramDisplay.Item != _engine.ProgramInput)
            {
                ProgramDisplay.Item = _engine.ProgramInput;
            }

            PreviewDisplay.AttachPlayout(_engine.Playout);
            ProgramDisplay.AttachPlayout(_engine.Playout);
            TransitionTargetDisplay.AttachPlayout(_engine.Playout);
            Overlay3Display.AttachPlayout(_engine.Playout);

            PreviewInputName.Text = _engine.PreviewInput != null
                ? $"{_engine.PreviewInput.Number}. {_engine.PreviewInput.Title}"
                : "-";

            ProgramInputName.Text = _engine.ProgramInput != null
                ? $"{_engine.ProgramInput.Number}. {_engine.ProgramInput.Title}"
                : "-";

            // Transitions & Blending
            if (_engine.IsTransitioning || _engine.TransitionProgress > 0)
            {
                TransitionTargetDisplay.Item = _engine.TransitionTargetInput ?? _engine.PreviewInput;

                double w = Math.Max(1, TransitionTargetDisplay.ActualWidth);
                double h = Math.Max(1, TransitionTargetDisplay.ActualHeight);

                switch (_engine.CurrentTransition)
                {
                    case TransitionEffect.Fade:
                        TransitionTargetDisplay.Opacity = _engine.TransitionProgress;
                        TransitionTargetDisplay.Clip = null;
                        TransitionTargetDisplay.RenderTransform = null;
                        break;
                    case TransitionEffect.Merge:
                        TransitionTargetDisplay.Opacity = _engine.TransitionProgress;
                        double scaleM = 0.9 + (_engine.TransitionProgress * 0.1);
                        TransitionTargetDisplay.RenderTransform = new ScaleTransform(scaleM, scaleM, w / 2, h / 2);
                        TransitionTargetDisplay.Clip = null;
                        break;
                    case TransitionEffect.Wipe:
                        TransitionTargetDisplay.Opacity = 1.0;
                        TransitionTargetDisplay.Clip = new RectangleGeometry(new Rect(0, 0, w * _engine.TransitionProgress, h));
                        TransitionTargetDisplay.RenderTransform = null;
                        break;
                    case TransitionEffect.BarnDoor:
                        TransitionTargetDisplay.Opacity = 1.0;
                        double halfW = (w / 2) * _engine.TransitionProgress;
                        TransitionTargetDisplay.Clip = new RectangleGeometry(new Rect((w / 2) - halfW, 0, halfW * 2, h));
                        TransitionTargetDisplay.RenderTransform = null;
                        break;
                    case TransitionEffect.Slide:
                        TransitionTargetDisplay.Opacity = 1.0;
                        TransitionTargetDisplay.Clip = null;
                        TransitionTargetDisplay.RenderTransform = new TranslateTransform((1.0 - _engine.TransitionProgress) * w, 0);
                        break;
                    case TransitionEffect.Zoom:
                    case TransitionEffect.CubeZoom:
                    default:
                        TransitionTargetDisplay.Opacity = _engine.TransitionProgress;
                        double scaleZ = _engine.TransitionProgress;
                        TransitionTargetDisplay.RenderTransform = new ScaleTransform(scaleZ, scaleZ, w / 2, h / 2);
                        TransitionTargetDisplay.Clip = null;
                        break;
                }

                TBarValText.Text = $"{(int)(_engine.TransitionProgress * 100)}%";
            }
            else
            {
                TransitionTargetDisplay.Opacity = 0.0;
                TransitionTargetDisplay.Clip = null;
                TransitionTargetDisplay.RenderTransform = null;
                TBarValText.Text = "0%";
            }

            // Duration
            DurationText.Text = $"{_engine.TransitionDurationMs} ms";

            // Overlays 1-8 True Real-Time Compositing with Smooth Broadcast Transitions
            UpdateOverlayChannel(1, _engine.Overlay1, Overlay1Host, Overlay1Display, Overlay1Btn);
            UpdateOverlayChannel(2, _engine.Overlay2, Overlay2Host, Overlay2Display, Overlay2Btn);
            UpdateOverlayChannel(3, _engine.Overlay3, Overlay3Host, Overlay3Display, Overlay3Btn);
            UpdateOverlayChannel(4, _engine.Overlay4, Overlay4Host, Overlay4Display, Overlay4Btn);
            UpdateOverlayChannel(5, _engine.Overlay5, Overlay5Host, Overlay5Display, Overlay5Btn);
            UpdateOverlayChannel(6, _engine.Overlay6, Overlay6Host, Overlay6Display, Overlay6Btn);
            UpdateOverlayChannel(7, _engine.Overlay7, Overlay7Host, Overlay7Display, Overlay7Btn);
            UpdateOverlayChannel(8, _engine.Overlay8, Overlay8Host, Overlay8Display, Overlay8Btn);

            // FTB
            FtbMask.Opacity = _engine.IsFTB ? 1.0 : 0.0;
            if (_engine.IsFTB)
            {
                FtbBtn.Background = new SolidColorBrush(Color.FromRgb(255, 87, 34));
                FtbText.Foreground = Brushes.White;
            }
            else
            {
                FtbBtn.Background = new SolidColorBrush(Color.FromRgb(62, 39, 35));
                FtbText.Foreground = new SolidColorBrush(Color.FromRgb(255, 138, 101));
            }

            // REC & STREAM
            if (_engine.IsRecording)
            {
                RecDot.Fill = Brushes.Red;
                RecText.Text = $"REC {_engine.RecordDuration:hh\\:mm\\:ss} ({_engine.RecordFileSize})";
                RecordBtn.Background = new SolidColorBrush(Color.FromRgb(127, 29, 29));
            }
            else
            {
                RecDot.Fill = new SolidColorBrush(Color.FromRgb(100, 100, 100));
                RecText.Text = "RECORD";
                RecordBtn.Background = new SolidColorBrush(Color.FromRgb(37, 37, 40));
            }

            if (_engine.IsStreaming)
            {
                var st = _engine.Streaming.Status;
                if (st == StreamStatus.Live)
                {
                    StreamDot.Fill = new SolidColorBrush(Color.FromRgb(0, 230, 118));
                    StreamText.Text = $"LIVE {_engine.StreamDuration:hh\\:mm\\:ss} ({_engine.StreamBitrateKbps}k)";
                    StreamBtn.Background = new SolidColorBrush(Color.FromRgb(6, 78, 59));
                }
                else
                {
                    // Amber: on, but nothing is reaching the audience yet / right now.
                    StreamDot.Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                    StreamText.Text = st == StreamStatus.Reconnecting
                        ? $"RECONNECTING {_engine.Streaming.ReconnectAttempt}/{StreamingEngine.MaxReconnectAttempts}"
                        : "CONNECTING...";
                    StreamBtn.Background = new SolidColorBrush(Color.FromRgb(120, 53, 15));
                }
            }
            else
            {
                StreamDot.Fill = new SolidColorBrush(Color.FromRgb(100, 100, 100));
                StreamText.Text = "STREAM";
                StreamBtn.Background = new SolidColorBrush(Color.FromRgb(37, 37, 40));
            }

            string streamStats = "OFF";
            if (_engine.IsStreaming)
            {
                var str = _engine.Streaming;
                string audio = str.HasAudio ? $"audio: {string.Join(" + ", str.AudioSources)}" : "audio: SILENT";
                string health = str.IsStruggling ? $" ⚠ LAMBAT {str.EncoderSpeed:0.00}x: turunkan bitrate/resolusi" : $" {str.EncoderSpeed:0.00}x";
                streamStats = $"{_engine.StreamDuration:hh\\:mm\\:ss} {str.Status} {_engine.StreamBitrateKbps} kbps{health}, " +
                              $"{StreamEncoder.Describe(str.Encoder)}, drop {str.DroppedFrames}, {audio}";
            }
            PgmStatsText.Text = $"REC: {(_engine.IsRecording ? $"{_engine.RecordDuration:hh\\:mm\\:ss} [{_engine.RecordFileSize}]" : "OFF")} • " +
                                $"STREAM: {streamStats} • {OutputSize().Width}x{OutputSize().Height}@{_engine.OutputFps} render {LastGrabMs:0} ms";

            // Audio Meters: Master
            MasterMeterL.Value = _engine.MasterLevelL;
            MasterMeterR.Value = _engine.MasterLevelR;
            if (_engine.MasterMuted)
            {
                MasterDbText.Text = "MUTED";
                MasterDbText.Foreground = Brushes.Red;
                MasterMuteBtn.Background = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                MasterMuteText.Text = "MUTED";
            }
            else
            {
                double db = (_engine.MasterVolume - 100.0) * 0.4;
                MasterDbText.Text = $"{db:0.0} dB";
                MasterDbText.Foreground = new SolidColorBrush(Color.FromRgb(0, 230, 118));
                MasterMuteBtn.Background = new SolidColorBrush(Color.FromRgb(45, 45, 50));
                MasterMuteText.Text = "MUTE";
            }

            // Audio Meters: Bus A
            BusAMeterL.Value = _engine.BusALevelL;
            BusAMeterR.Value = _engine.BusALevelR;
            if (_engine.BusAMuted)
            {
                BusADbText.Text = "MUTED";
                BusADbText.Foreground = Brushes.Red;
                BusAMuteBtn.Background = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                BusAMuteText.Text = "MUTED";
            }
            else
            {
                double dbA = (_engine.BusAVolume - 100.0) * 0.4;
                BusADbText.Text = $"{dbA:0.0} dB";
                BusADbText.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                BusAMuteBtn.Background = new SolidColorBrush(Color.FromRgb(45, 45, 50));
                BusAMuteText.Text = "MUTE A";
            }
        }

        private void Cut_Click(object sender, RoutedEventArgs e) => _engine.Cut();
        private void Fade_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.Fade);
        private void Merge_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.Merge);
        private void Zoom_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.Zoom);
        private void Wipe_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.Wipe);
        private void Slide_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.Slide);
        private void BarnDoor_Click(object sender, RoutedEventArgs e) => _engine.StartTransition(TransitionEffect.BarnDoor);

        private void DurationMinus_Click(object sender, RoutedEventArgs e) => _engine.TransitionDurationMs = Math.Max(100, _engine.TransitionDurationMs - 100);
        private void DurationPlus_Click(object sender, RoutedEventArgs e) => _engine.TransitionDurationMs = Math.Min(3000, _engine.TransitionDurationMs + 100);

        private void TBarSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (IsLoaded && !_engine.IsTransitioning)
            {
                _engine.SetTBar(e.NewValue, physicalBar: true);
            }
        }

        private void Ftb_Click(object sender, RoutedEventArgs e) => _engine.ToggleFTB();

        private void RecordBtn_Click(object sender, RoutedEventArgs e) => _engine.ToggleRecord();
        private void StreamBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_engine.IsStreaming)
            {
                var warnings = _engine.StreamWarnings();
                if (warnings.Count > 0 &&
                    MessageBox.Show(this, string.Join("\n\n", warnings) + "\n\nTetap mulai streaming?", "Openmiks - Cek sebelum live",
                                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                {
                    return;
                }
            }
            _engine.ToggleStream();
        }

        private void ExternalBtn_Click(object sender, RoutedEventArgs e)
        {
            _isExternalActive = !_isExternalActive;
            ExternalBtn.Background = _isExternalActive ? new SolidColorBrush(Color.FromRgb(16, 185, 129)) : new SolidColorBrush(Color.FromRgb(37, 37, 40));
        }

        private void FullscreenBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_isFullscreen)
            {
                _prevWindowState = WindowState;
                _prevWindowStyle = WindowStyle;
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
                _isFullscreen = true;
            }
            else
            {
                WindowStyle = _prevWindowStyle;
                WindowState = _prevWindowState;
                _isFullscreen = false;
            }
        }

        private void Overlay1_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(1);
        private void Overlay2_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(2);
        private void Overlay3_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(3);
        private void Overlay4_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(4);
        private void Overlay5_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(5);
        private void Overlay6_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(6);
        private void Overlay7_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(7);
        private void Overlay8_Click(object sender, RoutedEventArgs e) => _engine.ToggleOverlay(8);

        private void Stinger1_Click(object sender, RoutedEventArgs e) => _ = _engine.PlayStingerAsync(1);
        private void Stinger2_Click(object sender, RoutedEventArgs e) => _ = _engine.PlayStingerAsync(2);
        private void OverlayAllOff_Click(object sender, RoutedEventArgs e) => _engine.OverlayAllOff();

        private void UpdateOverlayChannel(int channel, InputItem? targetInput, Grid hostLayer, InputDisplay display, Button btn)
        {
            if (targetInput != null)
            {
                if (display.Item != targetInput)
                {
                    display.Item = targetInput;
                    display.AttachPlayout(_engine.Playout);
                }

                // Also when visible but mid fade-out (overlay re-taken within 180 ms): otherwise
                // the running fade-out ends at 0 and the overlay is on air but invisible.
                if (hostLayer.Visibility != Visibility.Visible || !Equals(hostLayer.Tag, "in"))
                {
                    double from = hostLayer.Visibility == Visibility.Visible ? hostLayer.Opacity : 0.0;
                    hostLayer.Visibility = Visibility.Visible;
                    hostLayer.Tag = "in";
                    var anim = new DoubleAnimation(from, 1.0, TimeSpan.FromMilliseconds(220))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    };
                    hostLayer.BeginAnimation(UIElement.OpacityProperty, anim);
                }

                btn.Background = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Amber active tally
                btn.Foreground = Brushes.Black;
                btn.FontWeight = FontWeights.Black;
            }
            else
            {
                // Start the fade-out once; UpdateUI runs on every engine change and restarting
                // it each time kept the fade from ever completing.
                if (hostLayer.Visibility == Visibility.Visible && !Equals(hostLayer.Tag, "out"))
                {
                    hostLayer.Tag = "out";
                    var anim = new DoubleAnimation(hostLayer.Opacity, 0.0, TimeSpan.FromMilliseconds(180))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
                    };
                    anim.Completed += (s, e) =>
                    {
                        if (_engine.GetOverlay(channel) == null)
                        {
                            hostLayer.Visibility = Visibility.Collapsed;
                            display.Item = null;
                        }
                    };
                    hostLayer.BeginAnimation(UIElement.OpacityProperty, anim);
                }
                else if (hostLayer.Opacity <= 0.05)
                {
                    hostLayer.Visibility = Visibility.Collapsed;
                    display.Item = null;
                }

                btn.Background = new SolidColorBrush(Color.FromRgb(32, 36, 45)); // Dark neutral
                btn.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
                btn.FontWeight = FontWeights.Bold;
            }
        }

        private void MasterFader_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_engine != null) _engine.MasterVolume = e.NewValue;
        }

        private void BusAFader_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_engine != null) _engine.BusAVolume = e.NewValue;
        }

        private void MasterMute_Click(object sender, RoutedEventArgs e) => _engine.MasterMuted = !_engine.MasterMuted;
        private void BusAMute_Click(object sender, RoutedEventArgs e) => _engine.BusAMuted = !_engine.BusAMuted;

        private void Category_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string catStr)
            {
                if (Enum.TryParse<InputCategory>(catStr, out var cat))
                {
                    _engine.SelectedCategory = cat;
                }
            }
        }

        private void WebControllerLink_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string url = $"http://localhost:{_webServer.Port}/controller";
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open browser: {ex.Message}", "Web Controller", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SettingsWindow(_engine) { Owner = this };
            if (dlg.ShowDialog() == true)
            {
                ResolutionFpsText.Text = $"{_engine.Configuration.OutputResolution} {_engine.Configuration.FrameRate}";
                ApplyMonitorAspect();
                if (_engine.ApplyNdiOutput() is { } ndiError)
                    MessageBox.Show(this, ndiError, "Openmiks - NDI", MessageBoxButton.OK, MessageBoxImage.Warning);
                if (_webServer.Port != _engine.Configuration.WebServerPort)
                {
                    _webServer.Stop();
                    _webServer = new WebServerService(_engine, _engine.Configuration.WebServerPort);
                    _webServer.Start();
                }
                WebUrlText.Text = $"http://localhost:{_webServer.Port}/controller";
                StatusLeftText.Text = $"Ready | Web API active on http://localhost:{_webServer.Port}/api | Remote: http://localhost:{_webServer.Port}/controller";
                UpdateUI();
            }
        }

        private void NewPreset_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Create a new blank preset?", "New Preset", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _engine.Inputs.Clear();
                _engine.Inputs.Add(new InputItem { Number = 1, Title = "Color Bars", Type = Models.InputType.ColorBars });
                _engine.Inputs.Add(new InputItem { Number = 2, Title = "Studio Clock", Type = Models.InputType.Clock });
                _engine.SetProgram(1);
                _engine.SetPreview(2);
                Title = "Openmiks 29 Pro - Untitled Preset";
                UpdateUI();
            }
        }

        private void OpenPreset_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "vMix / Openmiks Preset (*.vmix)|*.vmix|All Files (*.*)|*.*",
                Title = "Open Openmiks Preset"
            };
            if (dlg.ShowDialog() == true)
            {
                if (PresetService.LoadPreset(dlg.FileName, _engine, _engine.Configuration))
                {
                    Title = $"Openmiks 29 Pro - {System.IO.Path.GetFileNameWithoutExtension(dlg.FileName)}";
                    UpdateUI();
                }
                else
                {
                    MessageBox.Show("Failed to load preset file.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void SavePreset_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "vMix / Openmiks Preset (*.vmix)|*.vmix",
                Title = "Save Openmiks Preset",
                FileName = "StudioProduction.vmix"
            };
            if (dlg.ShowDialog() == true)
            {
                PresetService.SavePreset(dlg.FileName, _engine, _engine.Configuration);
                Title = $"Openmiks 29 Pro - {System.IO.Path.GetFileNameWithoutExtension(dlg.FileName)}";
                MessageBox.Show("Preset saved successfully!", "Preset Saved", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void InputCardSettings_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                var dlg = new InputSettingsWindow(item, _engine.Inputs) { Owner = this };
                if (dlg.ShowDialog() == true && dlg.IsDeleted)
                {
                    _engine.Inputs.Remove(item);
                }
            }
        }

        private void PreviewObsEditToggle_Click(object sender, RoutedEventArgs e)
        {
            bool isEditing = PreviewObsEditToggle.IsChecked == true;
            PreviewGizmo.Visibility = isEditing ? Visibility.Visible : Visibility.Collapsed;
            if (isEditing)
            {
                PreviewGizmo.Item = _engine.PreviewInput;
                PreviewGizmo.UpdateGizmoLayout();
            }
        }

        private void OpenPreviewObjectEdit_Click(object sender, RoutedEventArgs e)
        {
            if (_engine.PreviewInput != null)
            {
                var editor = new ObjectEditWindow(_engine.PreviewInput) { Owner = this };
                editor.ShowDialog();
                PreviewGizmo.UpdateGizmoLayout();
            }
        }

        private void OpenMultiView_Click(object sender, RoutedEventArgs e)
        {
            var mv = new MultiViewWindow(_engine) { Owner = this };
            mv.Show();
        }

        private void OpenReplay_Click(object sender, RoutedEventArgs e)
        {
            var replayWin = new ReplayWindow(_engine.Replay, _engine) { Owner = this };
            replayWin.Show();
        }

        private void OpenVse_Click(object sender, RoutedEventArgs e)
        {
            var vse = new VirtualSetEditorWindow(null, _engine.Inputs) { Owner = this };
            vse.Show();
        }

        private void AddInput_Click(object sender, RoutedEventArgs e)
        {
            int nextNumber = _engine.Inputs.Count > 0 ? _engine.Inputs.Max(x => x.Number) + 1 : 1;
            var dlg = new AddInputDialog(nextNumber, _engine.Inputs) { Owner = this };
            if (dlg.ShowDialog() == true && dlg.ResultItem != null)
            {
                dlg.ResultItem.Number = nextNumber;
                _engine.Inputs.Add(dlg.ResultItem);
            }
        }

        private void InputCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement el && el.DataContext is InputItem item)
            {
                _engine.SetPreview(item.Number);
            }
        }

        private void InputCardCut_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                _engine.SetProgram(item.Number);
            }
        }

        private void InputCardPlay_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                _engine.QuickPlay(item.Number);
            }
        }

        private void InputCardPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                item.IsPlaying = !item.IsPlaying;
            }
        }

        private void InputCardClose_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                if (MessageBox.Show($"Remove input {item.Number}: '{item.Title}'?", "Close Input", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                {
                    _engine.Inputs.Remove(item);
                }
            }
        }

        private void InputCardAudio_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement el && el.Tag is InputItem item)
            {
                item.IsMuted = !item.IsMuted;
            }
        }

        private void CardOverlay_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string chStr && int.TryParse(chStr, out int ch) && btn.DataContext is InputItem item)
            {
                _engine.ToggleOverlay(ch, item.Number);
            }
        }

        // PreviewKeyDown: hotkeys win over a focused button (Space on a focused STREAM button
        // used to stop the stream instead of cutting), but typing in text fields is left alone.
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox
                || (Keyboard.FocusedElement is ComboBox { IsEditable: true }))
            {
                return;
            }
            // Alt+key arrives as Key.System with the real key in SystemKey.
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            var binding = Shortcuts.Find(_engine.Configuration.Shortcuts, Shortcuts.Gesture(key, Keyboard.Modifiers));
            if (binding == null) return;

            RunShortcut(binding);
            e.Handled = true;
        }

        // Set while the Shortcuts window is waiting for a key: MIDI and pad presses go there instead.
        public Action<string>? SurfaceCapture { get; set; }

        private void OnSurfaceGesture(string gesture, int? value, int? previous)
        {
            if (SurfaceCapture is { } capture) { capture(gesture); return; }
            var binding = Shortcuts.Find(_engine.Configuration.Shortcuts, gesture);
            if (binding != null && Shortcuts.ShouldRun(binding, value, previous)) RunShortcut(binding, value);
        }

        private void RunShortcut(ShortcutBinding binding, int? controlValue = null)
        {
            if (string.Equals(binding.Function, Shortcuts.FullscreenFunction, StringComparison.OrdinalIgnoreCase))
            {
                FullscreenBtn_Click(this, new RoutedEventArgs());
                return;
            }
            _engine.ExecuteApiFunction(binding.Function, Shortcuts.ToApiParameters(binding, controlValue));
        }

        private void Shortcuts_Click(object sender, RoutedEventArgs e)
        {
            var win = new Views.ShortcutsWindow(_engine.Configuration) { Owner = this };
            win.SurfaceCaptureChanged = capture => SurfaceCapture = capture;
            win.ShowDialog();
            SurfaceCapture = null;
        }

        private void MultiCorder_Click(object sender, RoutedEventArgs e)
        {
            new Views.MultiCorderWindow(_engine) { Owner = this }.Show();
        }

        private void Snapshot_Click(object sender, RoutedEventArgs e)
        {
            string? path = _engine.SaveSnapshot();
            if (path == null)
            {
                MessageBox.Show(this, "Snapshot gagal: Program output belum siap atau folder tidak bisa ditulis.",
                                "Openmiks - Snapshot", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
