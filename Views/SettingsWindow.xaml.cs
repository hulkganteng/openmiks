using System.Windows;
using System.Windows.Controls;
using Openmiks.Models;
using Openmiks.Services;

namespace Openmiks.Views
{
    public partial class SettingsWindow : Window
    {
        private readonly ProductionEngine _engine;
        private readonly VMixConfiguration _config;

        public SettingsWindow(ProductionEngine engine)
        {
            InitializeComponent();
            _engine = engine;
            _config = engine.Configuration;

            LoadSettingsIntoUI();
        }

        private void LoadSettingsIntoUI()
        {
            // Output Res
            foreach (ComboBoxItem item in OutputResCombo.Items)
            {
                if (item.Content.ToString()!.Contains(_config.OutputResolution))
                {
                    OutputResCombo.SelectedItem = item;
                    break;
                }
            }
            if (OutputResCombo.SelectedItem == null) OutputResCombo.SelectedIndex = 0;

            // Frame Rate
            foreach (ComboBoxItem item in FrameRateCombo.Items)
            {
                if (item.Content.ToString() == _config.FrameRate)
                {
                    FrameRateCombo.SelectedItem = item;
                    break;
                }
            }
            if (FrameRateCombo.SelectedItem == null) FrameRateCombo.SelectedIndex = 0;

            // Monitor
            MonitorCombo.SelectedIndex = Math.Clamp(_config.FullscreenMonitorIndex, 0, MonitorCombo.Items.Count - 1);

            // NDI output
            NdiEnabledCheck.IsChecked = _config.EnableNdi;
            NdiNameBox.Text = _config.NdiOutputName;
            string? ndiLib = NdiRuntime.FindLibrary();
            NdiStatusText.Text = ndiLib == null
                ? "NDI runtime not found. Install NDI Tools (ndi.video) to use NDI output."
                : _engine.NdiOut.IsRunning
                    ? $"Sending as \"{_engine.NdiOut.SourceName}\" • {_engine.NdiOut.Connections} receiver(s) • {ndiLib}"
                    : $"NDI runtime: {ndiLib}" + (string.IsNullOrEmpty(_engine.NdiOut.LastError) ? "" : $"\nLast error: {_engine.NdiOut.LastError}");

            // Recording
            RecFolderBox.Text = _config.RecordingFolder;
            foreach (ComboBoxItem item in RecFormatCombo.Items)
            {
                if (item.Content.ToString()!.StartsWith(_config.RecordingFormat))
                {
                    RecFormatCombo.SelectedItem = item;
                    break;
                }
            }
            if (RecFormatCombo.SelectedItem == null) RecFormatCombo.SelectedIndex = 0;

            // Streaming
            foreach (ComboBoxItem item in StreamServiceCombo.Items)
            {
                if (item.Content.ToString() == _config.StreamingService)
                {
                    StreamServiceCombo.SelectedItem = item;
                    break;
                }
            }
            if (StreamServiceCombo.SelectedItem == null) StreamServiceCombo.SelectedIndex = 0;

            StreamUrlBox.Text = _config.StreamingUrl;
            StreamKeyBox.Text = _config.StreamingKey;
            StreamKeyPassword.Password = _config.StreamingKey;
            DesktopAudioCheck.IsChecked = _config.IncludeDesktopAudio;
            SelectKbps(StreamBitrateCombo, _config.StreamingBitrateKbps);
            EncoderCombo.SelectedIndex = 0;
            foreach (ComboBoxItem item in EncoderCombo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), _config.StreamingEncoder, StringComparison.OrdinalIgnoreCase))
                    EncoderCombo.SelectedItem = item;
            }
            SelectKbps(RecBitrateCombo, _config.RecordingBitrateKbps);

            // Web
            WebEnabledCheck.IsChecked = _config.WebServerEnabled;
            WebPortBox.Text = _config.WebServerPort.ToString();
            WebPasswordBox.Text = _config.WebServerPassword;
            WebUrlDisplay.Text = $"http://localhost:{_config.WebServerPort}/controller";

            // Audio (OBS Style Hardware Mic/Aux Ingest + vMix Outputs)
            AutoAudioMixingCheck.IsChecked = _config.AutoAudioMixing;
            PopulateAudioHardwareDevices();
        }

        private void PopulateAudioHardwareDevices()
        {
            MicAux1Combo.Items.Clear();
            MicAux2Combo.Items.Clear();

            string? defaultMic = ProgramAudioMixer.DefaultCaptureDeviceName();
            MicAux1Combo.Items.Add(new ComboBoxItem
            {
                Content = defaultMic != null ? $"Otomatis: mic default Windows ({defaultMic})" : "Otomatis: mic default Windows (tidak ada)",
                Tag = VMixConfiguration.AutoMic
            });
            MicAux1Combo.Items.Add(new ComboBoxItem { Content = "Disabled", Tag = "" });
            MicAux2Combo.Items.Add(new ComboBoxItem { Content = "Disabled", Tag = "" });

            var audioDevs = CameraDeviceService.AudioDevices;
            foreach (var dev in audioDevs)
            {
                MicAux1Combo.Items.Add(new ComboBoxItem { Content = dev, Tag = dev });
                MicAux2Combo.Items.Add(new ComboBoxItem { Content = dev, Tag = dev });
            }

            SelectDeviceInCombo(MicAux1Combo, _config.MicAuxDevice1);
            SelectDeviceInCombo(MicAux2Combo, _config.MicAuxDevice2);
        }

        private static void SelectDeviceInCombo(ComboBox combo, string? target)
        {
            if (string.IsNullOrWhiteSpace(target))
            {
                combo.SelectedIndex = 0;
                return;
            }

            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (combo.Items[i] is ComboBoxItem item && string.Equals(item.Tag?.ToString(), target, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }

            combo.SelectedIndex = 0;
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
            {
                DisplayPanel.Visibility = Visibility.Collapsed;
                RecordingPanel.Visibility = Visibility.Collapsed;
                StreamingPanel.Visibility = Visibility.Collapsed;
                AudioPanel.Visibility = Visibility.Collapsed;
                WebPanel.Visibility = Visibility.Collapsed;
                ShortcutsPanel.Visibility = Visibility.Collapsed;
                AboutPanel.Visibility = Visibility.Collapsed;

                switch (tag)
                {
                    case "Display": DisplayPanel.Visibility = Visibility.Visible; break;
                    case "Recording": RecordingPanel.Visibility = Visibility.Visible; break;
                    case "Streaming": StreamingPanel.Visibility = Visibility.Visible; break;
                    case "Audio": AudioPanel.Visibility = Visibility.Visible; break;
                    case "Web": WebPanel.Visibility = Visibility.Visible; break;
                    case "Shortcuts": ShortcutsPanel.Visibility = Visibility.Visible; break;
                    case "About": AboutPanel.Visibility = Visibility.Visible; break;
                }
            }
        }

        private void StreamService_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (StreamServiceCombo.SelectedItem is ComboBoxItem item)
            {
                string s = item.Content.ToString()!;
                if (s.Contains("YouTube"))
                    StreamUrlBox.Text = "rtmps://a.rtmps.youtube.com:443/live2";
                else if (s.Contains("Facebook"))
                    StreamUrlBox.Text = "rtmps://live-api-s.facebook.com:443/rtmp/";
                else if (s.Contains("Twitch"))
                    StreamUrlBox.Text = "rtmp://live.twitch.tv/app/";
                else if (s.Contains("Restream"))
                    StreamUrlBox.Text = "rtmp://live.restream.io/live";
            }
        }

        private void BrowseRecFolder_Click(object sender, RoutedEventArgs e)
        {
            // Use Win32 Folder Browser Dialog or simple prompt
            var dialog = new Microsoft.Win32.OpenFolderDialog();
            if (dialog.ShowDialog() == true)
            {
                RecFolderBox.Text = dialog.FolderName;
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            // Save from UI to Configuration
            if (OutputResCombo.SelectedItem is ComboBoxItem resItem)
            {
                string r = resItem.Content.ToString()!;
                if (r.Contains("1920x1080")) _config.OutputResolution = "1920x1080";
                else if (r.Contains("1280x720")) _config.OutputResolution = "1280x720";
                else if (r.Contains("3840x2160")) _config.OutputResolution = "3840x2160";
                else if (r.Contains("1080x1920")) _config.OutputResolution = "1080x1920";
            }

            if (FrameRateCombo.SelectedItem is ComboBoxItem fpsItem)
            {
                _config.FrameRate = fpsItem.Content.ToString()!;
            }

            _config.FullscreenMonitorIndex = MonitorCombo.SelectedIndex;
            _config.EnableNdi = NdiEnabledCheck.IsChecked == true;
            if (!string.IsNullOrWhiteSpace(NdiNameBox.Text)) _config.NdiOutputName = NdiNameBox.Text.Trim();
            _config.RecordingFolder = RecFolderBox.Text.Trim();

            if (RecFormatCombo.SelectedItem is ComboBoxItem fmtItem)
            {
                string f = fmtItem.Content.ToString()!;
                if (f.StartsWith("AVI")) _config.RecordingFormat = "AVI";
                else if (f.StartsWith("MKV")) _config.RecordingFormat = "MKV";
                else if (f.StartsWith("WMV")) _config.RecordingFormat = "WMV";
                else _config.RecordingFormat = "MP4";
            }

            if (StreamServiceCombo.SelectedItem is ComboBoxItem srvItem)
            {
                _config.StreamingService = srvItem.Content.ToString()!;
            }
            _config.StreamingUrl = StreamUrlBox.Text.Trim();
            _config.StreamingKey = (ShowKeyCheck.IsChecked == true ? StreamKeyBox.Text : StreamKeyPassword.Password).Trim();
            _config.IncludeDesktopAudio = DesktopAudioCheck.IsChecked == true;
            if (ReadKbps(StreamBitrateCombo) is int streamKbps) _config.StreamingBitrateKbps = streamKbps;
            if (EncoderCombo.SelectedItem is ComboBoxItem encItem) _config.StreamingEncoder = encItem.Tag?.ToString() ?? "auto";
            if (ReadKbps(RecBitrateCombo) is int recKbps) _config.RecordingBitrateKbps = recKbps;

            _config.WebServerEnabled = WebEnabledCheck.IsChecked == true;
            if (int.TryParse(WebPortBox.Text.Trim(), out int port) && port is > 0 and <= 65535)
            {
                _config.WebServerPort = port;
            }
            _config.WebServerPassword = WebPasswordBox.Text.Trim();

            _config.AutoAudioMixing = AutoAudioMixingCheck.IsChecked == true;

            // Audio Hardware Devices (OBS Style)
            if (MicAux1Combo.SelectedItem is ComboBoxItem mic1)
                _config.MicAuxDevice1 = mic1.Tag?.ToString() ?? "";
            if (MicAux2Combo.SelectedItem is ComboBoxItem mic2)
                _config.MicAuxDevice2 = mic2.Tag?.ToString() ?? "";

            // Save to disk
            _config.Save();

            DialogResult = true;
            Close();
        }

        // Bitrate items read "6000 kbps (...)" or "8 Mbps (8000 kbps - ...)": the kbps figure is
        // the number right before "kbps".
        private static int? KbpsOf(ComboBoxItem item)
        {
            var m = System.Text.RegularExpressions.Regex.Match(item.Content?.ToString() ?? "", @"(\d+)\s*kbps");
            return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        private static int? ReadKbps(ComboBox combo) => combo.SelectedItem is ComboBoxItem item ? KbpsOf(item) : null;

        private static void SelectKbps(ComboBox combo, int kbps)
        {
            foreach (ComboBoxItem item in combo.Items)
            {
                if (KbpsOf(item) == kbps)
                {
                    combo.SelectedItem = item;
                    return;
                }
            }
            if (combo.SelectedItem == null) combo.SelectedIndex = 0;
        }

        // Opens a TCP connection to the ingest server: tells "network/firewall blocks it" apart
        // from "key rejected" before going live. Sends no stream and no key.
        private async void TestConnection_Click(object sender, RoutedEventArgs e)
        {
            ConnectionResultText.Visibility = Visibility.Visible;
            ConnectionResultText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(170, 170, 170));
            if (!Uri.TryCreate(StreamUrlBox.Text.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            {
                ConnectionResultText.Text = "URL tidak valid.";
                return;
            }
            int port = uri.Port > 0 ? uri.Port : uri.Scheme.Equals("rtmps", StringComparison.OrdinalIgnoreCase) ? 443 : 1935;
            ConnectionResultText.Text = $"Menghubungi {uri.Host}:{port} ...";
            TestConnectionBtn.IsEnabled = false;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool ok;
            try
            {
                using var tcp = new System.Net.Sockets.TcpClient();
                var connect = tcp.ConnectAsync(uri.Host, port);
                ok = await Task.WhenAny(connect, Task.Delay(5000)) == connect && tcp.Connected;
            }
            catch
            {
                ok = false;
            }
            TestConnectionBtn.IsEnabled = true;
            ConnectionResultText.Foreground = new System.Windows.Media.SolidColorBrush(ok
                ? System.Windows.Media.Color.FromRgb(0, 230, 118)
                : System.Windows.Media.Color.FromRgb(239, 68, 68));
            ConnectionResultText.Text = ok
                ? $"Server terjangkau ({uri.Host}:{port}, {sw.ElapsedMilliseconds} ms). Jika nanti ditolak, berarti stream key yang perlu dicek."
                : $"Server tidak terjangkau ({uri.Host}:{port}). Periksa internet, atau jaringan memblokir port {port}" +
                  (port == 443 ? "; coba rtmp://a.rtmp.youtube.com/live2." : "; coba rtmps://a.rtmps.youtube.com:443/live2.");
        }

        private void ShowKey_Changed(object sender, RoutedEventArgs e)
        {
            bool show = ShowKeyCheck.IsChecked == true;
            if (show) StreamKeyBox.Text = StreamKeyPassword.Password;
            else StreamKeyPassword.Password = StreamKeyBox.Text;
            StreamKeyBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            StreamKeyPassword.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
