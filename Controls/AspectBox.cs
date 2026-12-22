using System.Windows;
using System.Windows.Controls;

namespace Openmiks.Controls
{
    // Keeps its child at a fixed aspect ratio (the output resolution's), as large as fits and
    // centred, like vMix's Preview/Program monitors. Without it the Program panel took the
    // panel's shape, so the monitor differed from the stream and the 16:9 grab was stretched.
    public sealed class AspectBox : Decorator
    {
        public static readonly DependencyProperty AspectRatioProperty =
            DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(AspectBox),
                new FrameworkPropertyMetadata(16.0 / 9.0,
                    FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange),
                v => v is double d && d > 0 && !double.IsInfinity(d));

        public double AspectRatio
        {
            get => (double)GetValue(AspectRatioProperty);
            set => SetValue(AspectRatioProperty, value);
        }

        public static Size Fit(Size available, double ratio)
        {
            double w = available.Width, h = available.Height;
            if (double.IsInfinity(w) && double.IsInfinity(h)) return new Size(0, 0);
            if (double.IsInfinity(w)) w = h * ratio;
            if (double.IsInfinity(h)) h = w / ratio;
            return w / h > ratio ? new Size(h * ratio, h) : new Size(w, w / ratio);
        }

        protected override Size MeasureOverride(Size constraint)
        {
            var size = Fit(constraint, AspectRatio);
            Child?.Measure(size);
            return size;
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            var size = Fit(arrangeSize, AspectRatio);
            Child?.Arrange(new Rect((arrangeSize.Width - size.Width) / 2, (arrangeSize.Height - size.Height) / 2, size.Width, size.Height));
            return arrangeSize;
        }
    }
}
