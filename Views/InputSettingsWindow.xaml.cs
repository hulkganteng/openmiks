using System.Windows;
using System.Windows.Media;
using Openmiks.Models;
using Openmiks.Services;

namespace Openmiks.Views
{
    public partial class InputSettingsWindow : Window
    {
        private readonly InputItem _item;
        private readonly bool _initChromaLoaded;
        public bool IsDeleted { get; private set; } = false;

        private readonly IEnumerable<InputItem> _allInputs;

        public InputSettingsWindow(InputItem item, IEnumerable<InputItem>? allInputs = null)
        {
            InitializeComponent();
            _item = item;
            _allInputs = allInputs ?? Enumerable.Empty<InputItem>();

            HeaderTitle.Text = $"INPUT {item.Number} SETTINGS: {item.Title.ToUpper()}";
            TitleBox.Text = item.Title;

            CategoryCombo.SelectedIndex = item.Category switch
            {
                InputCategory.Red => 1,
                InputCategory.Green => 2,
                InputCategory.Orange => 3,
                InputCategory.Purple => 4,
                InputCategory.Aqua => 5,
                InputCategory.Blue => 6,
                _ => 0
            };

            VolumeSlider.Value = item.Volume;
            VolumeValText.Text = $"{(int)item.Volume}%";
            MuteCheck.IsChecked = item.IsMuted;
            SoloCheck.IsChecked = item.IsSolo;

            ChromaKeyCheck.IsChecked = item.EnableChromaKey;
            ChromaColorCombo.SelectedIndex = ColorToPresetIndex(item.ChromaKeyColor);
            SimilaritySlider.Value = item.ChromaSimilarity;
            SmoothnessSlider.Value = item.ChromaSmoothness;
            SpillSlider.Value = item.ChromaSpill;
            _initChromaLoaded = true;

            UpdateTransformSummary();

            if (item.Type == InputType.Title)
            {
                TitleFieldsPanel.Visibility = Visibility.Visible;
                HeadlineBox.Text = item.Headline;
                SubtitleBox.Text = item.Subtitle;

                // Real vMix templates, plus the built-in lower third as the empty choice.
                TitleTemplateCombo.Items.Add("(built-in lower third)");
                foreach (string path in TitleTemplate.AvailableTemplates())
                {
                    TitleTemplateCombo.Items.Add(path);
                }

                int idx = 0;
                for (int i = 1; i < TitleTemplateCombo.Items.Count; i++)
                {
                    if (string.Equals((string)TitleTemplateCombo.Items[i], item.TitleTemplatePath, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
                TitleTemplateCombo.SelectedIndex = idx;
            }

            // VISCA PTZ only applies to cameras and capture devices.
            if (item.Type is InputType.Camera or InputType.Video or InputType.DesktopCapture)
            {
                PtzPanel.Visibility = Visibility.Visible;
                if (!string.IsNullOrWhiteSpace(item.PtzIpAddress)) PtzIpBox.Text = item.PtzIpAddress;
            }
        }

        private async void PtzLeft_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.PanLeftAsync(ip), "PAN LEFT");
        private async void PtzRight_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.PanRightAsync(ip), "PAN RIGHT");
        private async void PtzUp_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.TiltUpAsync(ip), "TILT UP");
        private async void PtzDown_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.TiltDownAsync(ip), "TILT DOWN");
        private async void PtzStop_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.StopPanTiltAsync(ip), "STOP");
        private async void PtzRecall1_Click(object sender, RoutedEventArgs e) => await PtzAsync(ip => PtzControllerService.RecallPresetAsync(ip, 1), "RECALL PRESET 1");

        private async Task PtzAsync(Func<string, Task> action, string label)
        {
            string ip = PtzIpBox.Text.Trim();
            _item.PtzIpAddress = ip;

            if (string.IsNullOrWhiteSpace(ip))
            {
                PtzStatusText.Text = "Enter the camera IP first.";
                return;
            }

            try
            {
                await action(ip);
                PtzStatusText.Text = $"{label} -> sent to {ip}:52381 (UDP, no reply expected; cameras do not acknowledge VISCA-over-IP by default).";
            }
            catch (Exception ex)
            {
                PtzStatusText.Text = $"{label} failed: {ex.Message}";
            }
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (VolumeValText != null)
            {
                VolumeValText.Text = $"{(int)e.NewValue}%";
            }
        }

        private void UpdateTransformSummary()
        {
            if (TransformSummaryText != null)
            {
                TransformSummaryText.Text = $"Pan: ({_item.PanX:+0.00;-0.00;0.00}, {_item.PanY:+0.00;-0.00;0.00}) • " +
                                           $"Zoom: {(int)(_item.ZoomX * 100)}% x {(int)(_item.ZoomY * 100)}% • " +
                                           $"Rot: {(int)_item.Rotation}° • " +
                                           $"Crop: {(int)((_item.CropLeft + _item.CropRight + _item.CropTop + _item.CropBottom) * 100)}%";
            }
        }

        private void OpenObjectEditor_Click(object sender, RoutedEventArgs e)
        {
            var editor = new ObjectEditWindow(_item) { Owner = this };
            editor.ShowDialog();
            UpdateTransformSummary();
        }

        private void ResetTransform_Click(object sender, RoutedEventArgs e)
        {
            _item.ResetTransform();
            UpdateTransformSummary();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            _item.Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? _item.Title : TitleBox.Text.Trim();
            _item.Category = CategoryCombo.SelectedIndex switch
            {
                1 => InputCategory.Red,
                2 => InputCategory.Green,
                3 => InputCategory.Orange,
                4 => InputCategory.Purple,
                5 => InputCategory.Aqua,
                6 => InputCategory.Blue,
                _ => InputCategory.All
            };

            _item.Volume = VolumeSlider.Value;
            _item.IsMuted = MuteCheck.IsChecked == true;
            _item.IsSolo = SoloCheck.IsChecked == true;

            _item.EnableChromaKey = ChromaKeyCheck.IsChecked == true;
            _item.ChromaKeyColor = PresetIndexToColor(ChromaColorCombo.SelectedIndex);
            _item.ChromaSimilarity = SimilaritySlider.Value;
            _item.ChromaSmoothness = SmoothnessSlider.Value;
            _item.ChromaSpill = SpillSlider.Value;

            if (_item.Type == InputType.Title)
            {
                _item.Headline = HeadlineBox.Text.Trim();
                _item.Subtitle = SubtitleBox.Text.Trim();
                _item.TitleTemplatePath = TitleTemplateCombo.SelectedIndex <= 0
                    ? string.Empty
                    : TitleTemplateCombo.SelectedItem as string ?? string.Empty;
            }

            if (_item.Type is InputType.Camera or InputType.Video or InputType.DesktopCapture)
            {
                _item.PtzIpAddress = PtzIpBox.Text.Trim();
            }

            DialogResult = true;
            Close();
        }

        private void ChromaLive_Changed(object sender, RoutedEventArgs e)
        {
            if (!_initChromaLoaded) return;
            _item.EnableChromaKey = ChromaKeyCheck.IsChecked == true;
            _item.ChromaKeyColor = PresetIndexToColor(ChromaColorCombo.SelectedIndex);
            _item.ChromaSimilarity = SimilaritySlider.Value;
            _item.ChromaSmoothness = SmoothnessSlider.Value;
            _item.ChromaSpill = SpillSlider.Value;
        }

        private static int ColorToPresetIndex(Color c)
        {
            if (c.B > 180 && c.G < 80 && c.R < 80) return 1; // Blue
            if (c.G > 180 && c.B > 180 && c.R < 80) return 2; // Cyan
            if (c.R > 180 && c.B > 180 && c.G < 80) return 3; // Magenta
            return 0; // Green
        }

        private static Color PresetIndexToColor(int idx) => idx switch
        {
            1 => Color.FromRgb(0, 0, 255),
            2 => Color.FromRgb(0, 255, 255),
            3 => Color.FromRgb(255, 0, 255),
            _ => Color.FromRgb(0, 255, 0)
        };

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show($"Are you sure you want to remove input '{_item.Title}'?", "Confirm Delete", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                IsDeleted = true;
                DialogResult = true;
                Close();
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    
        private void OpenAdvanced_Click(object sender, RoutedEventArgs e)
        {
            new InputAdvancedWindow(_item, _allInputs) { Owner = this }.Show();
        }
    }
}
