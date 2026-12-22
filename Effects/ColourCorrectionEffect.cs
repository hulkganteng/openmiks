using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Openmiks.Effects
{
    // Per-input colour correction (vMix Input > Colour Correction). See ColourCorrection.hlsl.
    public class ColourCorrectionEffect : ShaderEffect
    {
        private static readonly PixelShader _pixelShader = new();

        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty(nameof(Input), typeof(ColourCorrectionEffect), 0);

        public static readonly DependencyProperty BrightnessProperty = Constant(nameof(Brightness), 0.0, 0);
        public static readonly DependencyProperty ContrastProperty = Constant(nameof(Contrast), 1.0, 1);
        public static readonly DependencyProperty SaturationProperty = Constant(nameof(Saturation), 1.0, 2);
        public static readonly DependencyProperty HueCosProperty = Constant(nameof(HueCos), 1.0, 3);
        public static readonly DependencyProperty HueSinProperty = Constant(nameof(HueSin), 0.0, 4);
        public static readonly DependencyProperty InvGammaProperty = Constant(nameof(InvGamma), 1.0, 5);

        private static DependencyProperty Constant(string name, double initial, int register) =>
            DependencyProperty.Register(name, typeof(double), typeof(ColourCorrectionEffect),
                new UIPropertyMetadata(initial, PixelShaderConstantCallback(register)));

        static ColourCorrectionEffect()
        {
            try
            {
                var packUri = new Uri("pack://application:,,,/Openmiks;component/Effects/ColourCorrection.ps", UriKind.Absolute);
                if (Application.GetResourceStream(packUri) != null)
                {
                    _pixelShader.UriSource = packUri;
                    return;
                }
            }
            catch
            {
                // No WPF application (unit tests): fall back to the file next to the exe.
            }
            string psPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Effects", "ColourCorrection.ps");
            if (File.Exists(psPath)) _pixelShader.UriSource = new Uri(psPath, UriKind.Absolute);
        }

        public ColourCorrectionEffect()
        {
            PixelShader = _pixelShader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(BrightnessProperty);
            UpdateShaderValue(ContrastProperty);
            UpdateShaderValue(SaturationProperty);
            UpdateShaderValue(HueCosProperty);
            UpdateShaderValue(HueSinProperty);
            UpdateShaderValue(InvGammaProperty);
        }

        // Copies an input's settings into the shader constants.
        public void Apply(double brightness, double contrast, double saturation, double hueDegrees, double gamma)
        {
            Brightness = brightness;
            Contrast = contrast;
            Saturation = saturation;
            double rad = hueDegrees * Math.PI / 180.0;
            HueCos = Math.Cos(rad);
            HueSin = Math.Sin(rad);
            InvGamma = 1.0 / Math.Max(0.01, gamma);
        }

        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public double Brightness { get => (double)GetValue(BrightnessProperty); set => SetValue(BrightnessProperty, value); }
        public double Contrast { get => (double)GetValue(ContrastProperty); set => SetValue(ContrastProperty, value); }
        public double Saturation { get => (double)GetValue(SaturationProperty); set => SetValue(SaturationProperty, value); }
        public double HueCos { get => (double)GetValue(HueCosProperty); set => SetValue(HueCosProperty, value); }
        public double HueSin { get => (double)GetValue(HueSinProperty); set => SetValue(HueSinProperty, value); }
        public double InvGamma { get => (double)GetValue(InvGammaProperty); set => SetValue(InvGammaProperty, value); }
    }
}
