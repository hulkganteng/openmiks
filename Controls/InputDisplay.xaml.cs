using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Openmiks.Effects;
using Openmiks.Models;
using Openmiks.Services;

namespace Openmiks.Controls
{
    public partial class InputDisplay : UserControl
    {
        private InputItem? _item;
        private readonly DispatcherTimer _clockTimer;
        private string _lastLoadedVideoPath = string.Empty;
        private TitleTemplate? _template;
        private string _templatePath = string.Empty;
        private PlayoutEngine? _playout;
        private ChromaKeyEffect? _chromaEffect;

        // The engine pushes its playout here so the display renders the currently playing file.
        public void AttachPlayout(PlayoutEngine? playout) => _playout = playout;

        public static readonly DependencyProperty ItemProperty =
            DependencyProperty.Register(
                nameof(Item),
                typeof(InputItem),
                typeof(InputDisplay),
                new PropertyMetadata(null, OnItemChanged));

        public static readonly DependencyProperty IsOverlayModeProperty =
            DependencyProperty.Register(
                nameof(IsOverlayMode),
                typeof(bool),
                typeof(InputDisplay),
                new PropertyMetadata(false, (d, e) =>
                {
                    if (d is InputDisplay display && display.RootContainer != null)
                    {
                        display.RootContainer.Background = (bool)e.NewValue
                            ? Brushes.Transparent
                            : new SolidColorBrush(Color.FromRgb(0x0D, 0x0D, 0x10));
                    }
                }));

        public bool IsOverlayMode
        {
            get => (bool)GetValue(IsOverlayModeProperty);
            set => SetValue(IsOverlayModeProperty, value);
        }

        public InputItem? Item
        {
            get => (InputItem?)GetValue(ItemProperty);
            set => SetValue(ItemProperty, value);
        }

        // Every display owns a MediaElement, so the same clip shown in a thumbnail, Preview and
        // Program would be heard several times over. Only displays marked as audio output
        // (Program, overlays) make sound; all others play muted.
        public static readonly DependencyProperty IsAudioOutputProperty =
            DependencyProperty.Register(nameof(IsAudioOutput), typeof(bool), typeof(InputDisplay),
                new PropertyMetadata(false, (d, _) => (d as InputDisplay)?.ApplyVolume()));

        public bool IsAudioOutput
        {
            get => (bool)GetValue(IsAudioOutputProperty);
            set => SetValue(IsAudioOutputProperty, value);
        }

        // Operator info drawn over the picture (play time, "DIRECTSHOW LIVE", bars label).
        // Only the input thumbnails show it; Program, Preview, overlays, layers and every other
        // output stay clean, like vMix, so it never ends up in the stream or recording.
        public static readonly DependencyProperty ShowInfoProperty =
            DependencyProperty.Register(nameof(ShowInfo), typeof(bool), typeof(InputDisplay),
                new PropertyMetadata(false, (d, _) => (d as InputDisplay)?.ApplyInfoVisibility()));

        public bool ShowInfo
        {
            get => (bool)GetValue(ShowInfoProperty);
            set => SetValue(ShowInfoProperty, value);
        }

        private void ApplyInfoVisibility()
        {
            var v = ShowInfo ? Visibility.Visible : Visibility.Collapsed;
            VideoInfo.Visibility = v;
            CameraInfo.Visibility = v;
            DesktopInfo.Visibility = v;
            BarsInfo.Visibility = v;
            ColourInfo.Visibility = v;
            AudioInfo.Visibility = v;     // vMix: an audio input shows black on outputs
            NoSignalInfo.Visibility = v;
        }

        // Volume, mute, gain, Master routing and Audio Auto all come from the input's MixGain.
        private double OutputVolume =>
            IsAudioOutput && _item != null ? Math.Clamp(_item.MixGain(), 0.0, 1.0) : 0.0;

        // Layers nest at most this deep, which also stops an input that layers itself looping forever.
        private const int MaxLayerDepth = 2;
        public int LayerDepth { get; init; }
        private ColourCorrectionEffect? _colourEffect;
        private readonly Dictionary<int, InputDisplay> _layerDisplays = new();

        private void ApplyVolume()
        {
            if (VideoPlayer.Source != null) VideoPlayer.Volume = OutputVolume;
            if (AudioPlayer.Source != null) AudioPlayer.Volume = OutputVolume;
            if (_item?.VideoDecoder != null)
            {
                double vol = _item.IsOnAir ? Math.Clamp(_item.MixGain(), 0.0, 1.0) : 0.0;
                _item.VideoDecoder.SetVolume(vol);
            }
        }

        private string _loadedImagePath = string.Empty;

        public InputDisplay()
        {
            InitializeComponent();
            ApplyInfoVisibility();

            _clockTimer =new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _clockTimer.Tick += OnClockTick;

            // A running DispatcherTimer roots this control, so a removed input card would keep
            // ticking and playing its media forever. Tie both to the visual tree.
            Loaded += (_, _) =>
            {
                _clockTimer.Start();
                if (_item != null) UpdateDisplay();
            };
            Unloaded += (_, _) =>
            {
                _clockTimer.Stop();
                StopVideo();
                StopAudio();
            };

            SizeChanged += (s, e) => UpdateTransform();
            UpdateDisplay();
        }

        private void StopVideo()
        {
            if (VideoPlayer.Source != null)
            {
                VideoPlayer.Stop();
                VideoPlayer.Source = null;
            }
            FfmpegVideoImage.Source = null;
            FfmpegVideoImage.Visibility = Visibility.Collapsed;
            VideoPlayer.Visibility = Visibility.Visible;
            _lastLoadedVideoPath = string.Empty;
        }

        private void StopAudio()
        {
            if (AudioPlayer.Source == null) return;
            AudioPlayer.Stop();
            AudioPlayer.Source = null;
            _lastLoadedVideoPath = string.Empty;
        }

        private void ShowImage(string path)
        {
            if (_loadedImagePath == path && StaticImage.Source != null) return;
            try
            {
                // OnLoad + Freeze: decode once and release the file so it can be replaced on disk.
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                bmp.Freeze();
                StaticImage.Source = bmp;
                _loadedImagePath = path;
            }
            catch { }
        }

        private static void OnItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is InputDisplay display)
            {
                if (e.OldValue is InputItem oldItem)
                {
                    oldItem.PropertyChanged -= display.OnItemPropertyChanged;
                }
                if (e.NewValue is InputItem newItem)
                {
                    newItem.PropertyChanged += display.OnItemPropertyChanged;
                }
                display._item = e.NewValue as InputItem;
                display.UpdateDisplay();
            }
        }

        private void OnItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(InputItem.DesktopCaptureSource))
            {
                if (_item?.Type == InputType.DesktopCapture)
                {
                    DesktopImage.Source = _item.DesktopCaptureSource;
                }
            }
            else if (e.PropertyName is nameof(InputItem.PanX) or nameof(InputItem.PanY)
                     or nameof(InputItem.ZoomX) or nameof(InputItem.ZoomY)
                     or nameof(InputItem.Rotation)
                     or nameof(InputItem.CropLeft) or nameof(InputItem.CropRight)
                     or nameof(InputItem.CropTop) or nameof(InputItem.CropBottom))
            {
                UpdateTransform();
            }
            else if (e.PropertyName is nameof(InputItem.EnableChromaKey)
                     or nameof(InputItem.ChromaKeyColor)
                     or nameof(InputItem.ChromaSimilarity)
                     or nameof(InputItem.ChromaSmoothness)
                     or nameof(InputItem.ChromaSpill))
            {
                UpdateChromaKey();
            }
            else if (e.PropertyName is nameof(InputItem.Volume) or nameof(InputItem.IsMuted)
                     or nameof(InputItem.IsProgram)
                     or nameof(InputItem.IsOverlay1) or nameof(InputItem.IsOverlay2)
                     or nameof(InputItem.IsOverlay3) or nameof(InputItem.IsOverlay4)
                     or nameof(InputItem.IsOverlay5) or nameof(InputItem.IsOverlay6)
                     or nameof(InputItem.IsOverlay7) or nameof(InputItem.IsOverlay8))
            {
                ApplyVolume();
            }
            else if (InputItem.IsColourProperty(e.PropertyName))
            {
                UpdateColourCorrection();
            }
            else if (InputItem.IsAudioProcessingProperty(e.PropertyName))
            {
                ApplyVolume();
            }
            else if (e.PropertyName == nameof(InputItem.Layers))
            {
                UpdateLayers();
            }
            else if (e.PropertyName is nameof(InputItem.MarkIn) or nameof(InputItem.MarkOut) or nameof(InputItem.IsTimerRunning))
            {
                _lastSyncCheck = DateTime.MinValue; // re-check the media position on the next tick
            }
            else if (e.PropertyName is nameof(InputItem.AudioLevelL) or nameof(InputItem.AudioLevelR))
            {
                // Meter values change 20x a second; the clock tick already reads them.
            }
            else if (e.PropertyName == nameof(InputItem.Capture))
            {
                UpdateDisplay();
            }
            else if (e.PropertyName == nameof(InputItem.IsPlaying))
            {
                if (_item != null)
                {
                    if (VideoPlayer.Source != null)
                    {
                        if (_item.IsPlaying) VideoPlayer.Play();
                        else VideoPlayer.Pause();
                    }
                    if (AudioPlayer.Source != null)
                    {
                        if (_item.IsPlaying) AudioPlayer.Play();
                        else AudioPlayer.Pause();
                    }
                    _item.VideoDecoder?.SetPlaying(_item.IsPlaying);
                }
            }
            else
            {
                UpdateDisplay();
            }
        }

        private void OnClockTick(object? sender, EventArgs e)
        {
            KeepInSync();
            if (_item?.Type == InputType.Clock && ClockRoot.Visibility == Visibility.Visible)
            {
                ShowClock(DateTime.Now);
            }
            else if (_item?.Type == InputType.Camera && CameraRoot.Visibility == Visibility.Visible)
            {
                var capture = _item.Capture;
                CameraImage.Source = capture?.Bitmap;
                CameraPlaceholder.Visibility = capture is { IsRunning: true } || !ShowInfo ? Visibility.Collapsed : Visibility.Visible;
                CameraSourceBadge.Text = capture is { IsRunning: true } ? "DIRECTSHOW LIVE" : "NO SIGNAL";
                CameraSpecText.Text = capture is { IsRunning: true }
                    ? $"{capture.Width}x{capture.Height} • {capture.FrameCount} frames • DirectShow"
                    : $"{_item.CameraResolution} @ {_item.CameraFps} • capture not running";
            }
            else if (_item?.Type is InputType.Video or InputType.Playlist && VideoRoot.Visibility == Visibility.Visible)
            {
                if (_item.VideoDecoder is { IsRunning: true } ff)
                {
                    if (FfmpegVideoImage.Source != ff.Bitmap) FfmpegVideoImage.Source = ff.Bitmap;
                    VideoTimeText.Text = ff.IsNetwork ? (ff.IsConnected ? "LIVE STREAM" : ff.LastError)
                        : ff.Duration > TimeSpan.Zero
                        ? $"{ff.Position:mm\\:ss} / {ff.Duration:mm\\:ss}"
                        : $"{ff.Position:mm\\:ss}";
                }
                else if (VideoPlayer.NaturalDuration.HasTimeSpan)
                {
                    var cur = VideoPlayer.Position;
                    var total = VideoPlayer.NaturalDuration.TimeSpan;
                    VideoTimeText.Text = $"{cur:mm\\:ss} / {total:mm\\:ss}";
                }
            }
            else if ((_item?.Type == InputType.AudioFile || _item?.Type == InputType.AudioDevice) && AudioRoot.Visibility == Visibility.Visible)
            {
                if (_item.Type == InputType.AudioFile && AudioPlayer.NaturalDuration.HasTimeSpan)
                {
                    var cur = AudioPlayer.Position;
                    var total = AudioPlayer.NaturalDuration.TimeSpan;
                    AudioTimeText.Text = $"{cur:mm\\:ss} / {total:mm\\:ss}";
                }
                else if (_item.Type == InputType.AudioDevice)
                {
                    AudioTimeText.Text = _item.AudioCapture is { IsRunning: true } ? "LIVE INPUT • 48kHz" : "DIRECTSHOW AUDIO";
                }

                // Animate EQ spectrum bars based on real-time audio levels
                double lvl = Math.Max(_item.AudioLevelL, _item.AudioLevelR);
                if (_item.IsMuted || lvl < 0.01) lvl = 0.05;
                EqBar1.Height = Math.Max(4, lvl * 30 * 0.7);
                EqBar2.Height = Math.Max(4, lvl * 42 * 0.9);
                EqBar3.Height = Math.Max(4, lvl * 26 * 0.6);
                EqBar4.Height = Math.Max(4, lvl * 38 * 0.85);
                EqBar5.Height = Math.Max(4, lvl * 48 * 1.0);
                EqBar6.Height = Math.Max(4, lvl * 34 * 0.8);
                EqBar7.Height = Math.Max(4, lvl * 40 * 0.9);
                EqBar8.Height = Math.Max(4, lvl * 20 * 0.5);
            }
        }

        private void VideoPlayer_MediaEnded(object sender, RoutedEventArgs e) => OnMediaEnded(VideoPlayer);

        private void VideoPlayer_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
        {
            // Fallback to FFmpeg decoder if native WPF MediaElement cannot decode the codec/container
            if (_item != null && !string.IsNullOrEmpty(_lastLoadedVideoPath) && File.Exists(_lastLoadedVideoPath) && !_item.ForceFfmpegVideo)
            {
                string failedPath = _lastLoadedVideoPath;
                _item.ForceFfmpegVideo = true;
                _lastLoadedVideoPath = string.Empty;
                LoadVideoFile(failedPath);
            }
        }

        // File whose first probe is running in the background; its LoadVideoFile resumes after.
        private string? _probingPath;

        // Slowest LoadVideoFile so far (it runs on the UI thread), for the --perf probe.
        public static double MaxVideoLoadMs { get; private set; }

        private void LoadVideoFile(string path)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            try { LoadVideoFileCore(path); }
            finally { MaxVideoLoadMs = Math.Max(MaxVideoLoadMs, timer.Elapsed.TotalMilliseconds); }
        }

        private void LoadVideoFileCore(string path)
        {
            if (_item == null || string.IsNullOrEmpty(path)) return;
            if (!File.Exists(path) && !FfmpegVideoPlayer.IsNetworkUrl(path)) return;

            bool useFfmpeg = FfmpegVideoPlayer.ShouldUseFfmpeg(path) || _item.ForceFfmpegVideo;
            if (useFfmpeg)
            {
                if (VideoPlayer.Source != null)
                {
                    VideoPlayer.Stop();
                    VideoPlayer.Source = null;
                }
                VideoPlayer.Visibility = Visibility.Collapsed;
                FfmpegVideoImage.Visibility = Visibility.Visible;

                if (_item.VideoDecoder is not { IsRunning: true } existing || existing.FilePath != path)
                {
                    // First sight of a local file: probe it off the UI thread, then come back.
                    // A failed probe is not retried here: Start then shows the decode error.
                    if (_probingPath != path && !FfmpegVideoPlayer.IsNetworkUrl(path) && !FfmpegVideoPlayer.IsProbed(path))
                    {
                        var item = _item;
                        _probingPath = path;
                        FfmpegVideoPlayer.ProbeInBackground(path).ContinueWith(_ => Dispatcher.BeginInvoke(() =>
                        {
                            // Still the same input and nothing else loaded meanwhile.
                            if (_item == item && _probingPath == path) LoadVideoFile(path);
                        }), TaskScheduler.Default);
                        return;
                    }
                    _probingPath = null;
                    _item.VideoDecoder?.Dispose();
                    var dec = new FfmpegVideoPlayer { NeedsFullRate = _item.NeedsFullRateVideo };
                    if (dec.Start(path, _item.IsPlaying))
                    {
                        _item.VideoDecoder = dec;
                    }
                    else
                    {
                        VideoTimeText.Text = $"DECODE ERR: {dec.LastError}";
                        return;
                    }
                }

                FfmpegVideoImage.Source = _item.VideoDecoder.Bitmap;
                _lastLoadedVideoPath = path;
                ApplyVolume();
            }
            else
            {
                _probingPath = null; // a pending ffmpeg load for another file must not take over
                FfmpegVideoImage.Source = null;
                FfmpegVideoImage.Visibility = Visibility.Collapsed;
                VideoPlayer.Visibility = Visibility.Visible;

                if (_lastLoadedVideoPath != path)
                {
                    _lastLoadedVideoPath = path;
                    _item.Clock.Attach(path, _item.IsPlaying);
                    VideoPlayer.Source = new Uri(path);
                    VideoPlayer.Volume = OutputVolume;
                    StartFollowingClock(VideoPlayer);
                }
            }
        }

        private void AudioPlayer_MediaEnded(object sender, RoutedEventArgs e) => OnMediaEnded(AudioPlayer);

        private void OnMediaEnded(MediaElement player)
        {
            if (_item?.IsLoop != true) return;
            player.Position = ClockPosition(player);
            if (_item.IsPlaying) player.Play();
        }

        private TimeSpan ClockPosition(MediaElement player)
        {
            TimeSpan? duration = player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan : null;
            return _item?.Clock.Position(duration, _item.IsLoop, _item.MarkIn, _item.MarkOut) ?? TimeSpan.Zero;
        }

        // Joins the input's shared timeline: seek once the file is open, then keep within 300 ms.
        private void StartFollowingClock(MediaElement player)
        {
            void Opened(object? s, RoutedEventArgs e)
            {
                player.MediaOpened -= Opened;
                player.Position = ClockPosition(player);
            }
            player.MediaOpened += Opened;
            if (_item?.IsPlaying != false) player.Play(); else player.Pause();
        }

        private DateTime _lastSyncCheck;

        private void KeepInSync()
        {
            // Mark Out needs a tighter check so the clip wraps or stops close to the mark.
            var interval = _item?.MarkOut != null ? TimeSpan.FromMilliseconds(200) : TimeSpan.FromSeconds(1);
            if (_item == null || DateTime.UtcNow - _lastSyncCheck < interval) return;
            _lastSyncCheck = DateTime.UtcNow;
            foreach (var player in new[] { VideoPlayer, AudioPlayer })
            {
                if (player.Source == null || !player.NaturalDuration.HasTimeSpan) continue;
                var target = ClockPosition(player);
                if (Math.Abs((player.Position - target).TotalMilliseconds) > 300) player.Position = target;
                // Not looping and at Mark Out: hold the frame there, as the clock does.
                if (!_item.IsLoop && _item.MarkOut is { } mo && player.Position >= mo) player.Pause();
                else if (_item.IsPlaying && !_item.IsLoop && _item.MarkOut is { } mo2 && player.Position < mo2) player.Play();
            }
        }

        public void UpdateDisplay()
        {
            VideoRoot.Visibility = Visibility.Collapsed;
            CameraRoot.Visibility = Visibility.Collapsed;
            DesktopRoot.Visibility = Visibility.Collapsed;
            ImageRoot.Visibility = Visibility.Collapsed;
            AudioRoot.Visibility = Visibility.Collapsed;
            ColorBarsRoot.Visibility = Visibility.Collapsed;
            ClockRoot.Visibility = Visibility.Collapsed;
            TitleRoot.Visibility = Visibility.Collapsed;
            ColorRoot.Visibility = Visibility.Collapsed;
            WebRoot.Visibility = Visibility.Collapsed;
            NoSignalRoot.Visibility = Visibility.Collapsed;

            if (_item == null)
            {
                NoSignalRoot.Visibility = Visibility.Visible;
                StopVideo();
                StopAudio();
                return;
            }

            // Hiding a MediaElement does not silence it: stop players this input type does not use.
            if (_item.Type is not (InputType.Video or InputType.Playlist)) StopVideo();
            if (_item.Type != InputType.AudioFile) StopAudio();

            switch (_item.Type)
            {
                case InputType.Video:
                    VideoRoot.Visibility = Visibility.Visible;
                    if (!string.IsNullOrEmpty(_item.FilePath)
                        && (File.Exists(_item.FilePath) || FfmpegVideoPlayer.IsNetworkUrl(_item.FilePath)))
                    {
                        LoadVideoFile(_item.FilePath);
                    }
                    else
                    {
                        VideoTimeText.Text = "VIDEO DEMO (READY)";
                    }
                    break;

                case InputType.Camera:
                    CameraRoot.Visibility = Visibility.Visible;
                    CameraNameText.Text = string.IsNullOrEmpty(_item.CameraDeviceName) ? "NO CAMERA" : _item.CameraDeviceName.ToUpperInvariant();
                    var capture = _item.Capture;
                    CameraSpecText.Text = capture is { IsRunning: true }
                        ? $"{capture.Width}x{capture.Height} @ {capture.FrameCount} frames • DirectShow"
                        : $"{_item.CameraResolution} @ {_item.CameraFps} • capture not running";
                    CameraImage.Source = capture?.Bitmap;
                    CameraPlaceholder.Visibility = capture is { IsRunning: true } || !ShowInfo ? Visibility.Collapsed : Visibility.Visible;
                    CameraSourceBadge.Text = capture is { IsRunning: true } ? "DIRECTSHOW LIVE" : "NO SIGNAL";
                    break;

                case InputType.DesktopCapture:
                    DesktopRoot.Visibility = Visibility.Visible;
                    DesktopImage.Source = _item.DesktopCaptureSource;
                    break;

                case InputType.Playlist:
                case InputType.PhotoSlideshow:
                    // Playout inputs render the engine's resolved current file.
                    var playout = _playout;
                    if (_item.Type == InputType.Playlist)
                    {
                        VideoRoot.Visibility = Visibility.Visible;
                        if (playout != null && !string.IsNullOrEmpty(playout.CurrentFile) && File.Exists(playout.CurrentFile))
                        {
                            LoadVideoFile(playout.CurrentFile);
                        }
                    }
                    else
                    {
                        ImageRoot.Visibility = Visibility.Visible;
                        string current = playout?.CurrentFile ?? _item.FilePath;
                        if (!string.IsNullOrEmpty(current) && File.Exists(current)) ShowImage(current);
                    }
                    break;

                case InputType.Image:
                    ImageRoot.Visibility = Visibility.Visible;
                    if (!string.IsNullOrEmpty(_item.FilePath) && File.Exists(_item.FilePath)) ShowImage(_item.FilePath);
                    break;

                case InputType.AudioFile:
                case InputType.AudioDevice:
                    AudioRoot.Visibility = Visibility.Visible;
                    if (_item.Type == InputType.AudioDevice)
                    {
                        AudioTitleText.Text = string.IsNullOrEmpty(_item.AudioDeviceName) ? _item.Title : _item.AudioDeviceName;
                        AudioTimeText.Text = _item.AudioCapture is { IsRunning: true } ? "LIVE INPUT • 48kHz" : "DIRECTSHOW AUDIO";
                    }
                    else
                    {
                        AudioTitleText.Text = string.IsNullOrEmpty(_item.FilePath) ? _item.Title : Path.GetFileName(_item.FilePath);
                        if (!string.IsNullOrEmpty(_item.FilePath) && File.Exists(_item.FilePath))
                        {
                            if (_lastLoadedVideoPath != _item.FilePath)
                            {
                                _lastLoadedVideoPath = _item.FilePath;
                                _item.Clock.Attach(_item.FilePath, _item.IsPlaying);
                                AudioPlayer.Source = new Uri(_item.FilePath);
                                AudioPlayer.Volume = OutputVolume;
                                StartFollowingClock(AudioPlayer);
                            }
                        }
                        else
                        {
                            AudioTimeText.Text = "READY";
                        }
                    }
                    break;

                case InputType.ColorBars:
                    ColorBarsRoot.Visibility = Visibility.Visible;
                    break;

                case InputType.Clock:
                    ClockRoot.Visibility = Visibility.Visible;
                    ShowClock(DateTime.Now);
                    break;

                case InputType.Title:
                    TitleRoot.Visibility = Visibility.Visible;
                    // Loads the real vMix template once per path and drives its named fields.
                    if (!string.IsNullOrEmpty(_item.TitleTemplatePath) && _templatePath != _item.TitleTemplatePath)
                    {
                        _templatePath = _item.TitleTemplatePath;
                        _template = TitleTemplate.Load(_item.TitleTemplatePath);
                    }
                    else if (string.IsNullOrEmpty(_item.TitleTemplatePath))
                    {
                        _template = null;
                        _templatePath = string.Empty;
                    }

                    // Real vMix template when the input carries one, else the built-in lower third.
                    if (_template != null)
                    {
                        _template.ApplyHeadline(_item.Headline, _item.Subtitle);
                        // SetText fields; ones the template does not have are ignored.
                        foreach (var (field, text) in _item.TitleTexts)
                            if (_template.HasField(field)) _template.SetField(field, text);
                        TitleTemplateHost.Child = _template.Root;
                        TitleTemplateHost.Visibility = Visibility.Visible;
                        BuiltInTitle.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        TitleTemplateHost.Child = null;
                        TitleTemplateHost.Visibility = Visibility.Collapsed;
                        BuiltInTitle.Visibility = Visibility.Visible;
                        HeadlineText.Text = string.IsNullOrEmpty(_item.Headline) ? "LIVE" : _item.Headline;
                        SubtitleText.Text = string.IsNullOrEmpty(_item.Subtitle) ? "vMix Clone" : _item.Subtitle;
                    }
                    break;

                case InputType.WebBrowser:
                    WebRoot.Visibility = Visibility.Visible;
                    WebUrlDisplay.Text = string.IsNullOrEmpty(_item.WebUrl) ? "https://vmix.com" : _item.WebUrl;
                    break;

                case InputType.VirtualSet:
                    VirtualSetRoot.Visibility = Visibility.Visible;
                    if (_item.VirtualSet != null)
                    {
                        VsView.VirtualSet = _item.VirtualSet;
                    }
                    break;

                case InputType.Colour:
                default:
                    ColorRoot.Visibility = Visibility.Visible;
                    ColorBorder.Background = new SolidColorBrush(_item.SolidColor);
                    ColorInputTitle.Text = _item.Title;
                    break;
            }

            UpdateTransform();
            UpdateChromaKey();
            UpdateColourCorrection();
            UpdateLayers();
        }

        private void ShowClock(DateTime now)
        {
            if (_item == null) return;
            ClockText.Text = _item.ClockText(now);
            DateText.Text = _item.ClockMode switch
            {
                ClockMode.Countdown => _item.IsTimerRunning ? "COUNTDOWN" : "COUNTDOWN (PAUSED)",
                ClockMode.Stopwatch => _item.IsTimerRunning ? "STOPWATCH" : "STOPWATCH (PAUSED)",
                _ => now.ToString("yyyy-MM-dd"),
            };
        }

        // Shader only while the input has a non-neutral setting: neutral costs nothing.
        public void UpdateColourCorrection()
        {
            if (_item is { HasColourCorrection: true })
            {
                _colourEffect ??= new ColourCorrectionEffect();
                _colourEffect.Apply(_item.CcBrightness, _item.CcContrast, _item.CcSaturation, _item.CcHue, _item.CcGamma);
                if (!ReferenceEquals(ColourHost.Effect, _colourEffect)) ColourHost.Effect = _colourEffect;
            }
            else if (ColourHost.Effect != null)
            {
                ColourHost.Effect = null;
            }
        }

        // Keeps one child display per used layer; an unchanged layer input is moved, not reloaded,
        // so a video on a layer does not restart when the layer is repositioned.
        public void UpdateLayers()
        {
            var wanted = new Dictionary<int, (InputItem Item, Rect Rect)>();
            if (_item != null && LayerDepth < MaxLayerDepth && _item.HasLayers)
            {
                foreach (var layer in _item.Layers)
                {
                    if (!layer.IsUsed || !layer.IsOn) continue;
                    var source = InputItem.LookupByKey?.Invoke(layer.InputKey);
                    if (source == null || ReferenceEquals(source, _item)) continue;
                    wanted[layer.Index] = (source, new Rect(layer.X, layer.Y, layer.Width, layer.Height));
                }
            }

            foreach (var index in _layerDisplays.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
            {
                var gone = _layerDisplays[index];
                gone.Item = null;
                LayerHost.Children.Remove(gone);
                _layerDisplays.Remove(index);
            }

            foreach (var (index, (item, rect)) in wanted.OrderBy(w => w.Key))
            {
                if (!_layerDisplays.TryGetValue(index, out var display))
                {
                    display = new InputDisplay { LayerDepth = LayerDepth + 1, IsOverlayMode = true };
                    display.AttachPlayout(_playout);
                    _layerDisplays[index] = display;
                    LayerHost.Children.Add(display);
                }
                if (!ReferenceEquals(display.Item, item)) display.Item = item;
                LayerPanel.SetRect(display, rect);
                Panel.SetZIndex(display, index);
            }
        }

        public void UpdateChromaKey()
        {
            if (_item != null && _item.EnableChromaKey)
            {
                _chromaEffect ??= new ChromaKeyEffect();
                _chromaEffect.KeyColor = _item.ChromaKeyColor;
                _chromaEffect.Similarity = _item.ChromaSimilarity;
                _chromaEffect.Smoothness = _item.ChromaSmoothness;
                _chromaEffect.SpillSuppression = _item.ChromaSpill;
                if (!ReferenceEquals(TransformHost.Effect, _chromaEffect))
                    TransformHost.Effect = _chromaEffect;

                if (CameraBgBorder != null) CameraBgBorder.Background = Brushes.Transparent;
            }
            else
            {
                if (TransformHost.Effect != null) TransformHost.Effect = null;
                if (CameraBgBorder != null)
                {
                    CameraBgBorder.Background = IsOverlayMode
                        ? Brushes.Transparent
                        : new SolidColorBrush(Color.FromRgb(0x15, 0x20, 0x2B));
                }
            }
        }

        public void UpdateTransform()
        {
            if (_item == null)
            {
                HostScale.ScaleX = 1;
                HostScale.ScaleY = 1;
                HostRotate.Angle = 0;
                HostTranslate.X = 0;
                HostTranslate.Y = 0;
                TransformHost.Clip = null;
                RootContainer.ClipToBounds = false;
                return;
            }

            HostScale.ScaleX = _item.ZoomX;
            HostScale.ScaleY = _item.ZoomY;
            HostRotate.Angle = _item.Rotation;

            double w = ActualWidth > 0 ? ActualWidth : 1920;
            double h = ActualHeight > 0 ? ActualHeight : 1080;

            HostTranslate.X = _item.PanX * (w / 2.0);
            HostTranslate.Y = _item.PanY * (h / 2.0);

            if (_item.CropLeft > 0 || _item.CropRight > 0 || _item.CropTop > 0 || _item.CropBottom > 0)
            {
                double left = _item.CropLeft * w;
                double top = _item.CropTop * h;
                double rw = Math.Max(0, w - left - (_item.CropRight * w));
                double rh = Math.Max(0, h - top - (_item.CropBottom * h));
                TransformHost.Clip = new RectangleGeometry(new Rect(left, top, rw, rh));
            }
            else
            {
                TransformHost.Clip = null;
            }

            // Clip only when something can spill outside: zoom, pan or rotation. In the Program grab
            // (software rendering) every clip is a full-frame mask layer, ~10 ms at 1080p.
            bool moved = Math.Abs(_item.ZoomX - 1) > 1e-6 || Math.Abs(_item.ZoomY - 1) > 1e-6
                         || Math.Abs(_item.Rotation) > 1e-6 || Math.Abs(_item.PanX) > 1e-6 || Math.Abs(_item.PanY) > 1e-6;
            RootContainer.ClipToBounds = moved;
        }
    }
}
