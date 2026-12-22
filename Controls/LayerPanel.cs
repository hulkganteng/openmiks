using System.Windows;
using System.Windows.Controls;

namespace Openmiks.Controls
{
    // Lays children out by a rectangle given in fractions of the panel (0..1), so input layers
    // keep their place at any display size: thumbnail, Preview, Program or the 1080p grab.
    public sealed class LayerPanel : Panel
    {
        public static readonly DependencyProperty RectProperty =
            DependencyProperty.RegisterAttached("Rect", typeof(Rect), typeof(LayerPanel),
                new FrameworkPropertyMetadata(new Rect(0, 0, 1, 1), FrameworkPropertyMetadataOptions.AffectsParentArrange));

        public static Rect GetRect(UIElement e) => (Rect)e.GetValue(RectProperty);
        public static void SetRect(UIElement e, Rect value) => e.SetValue(RectProperty, value);

        public static Rect Scale(Rect fraction, Size size) =>
            new(fraction.X * size.Width, fraction.Y * size.Height,
                Math.Max(0, fraction.Width * size.Width), Math.Max(0, fraction.Height * size.Height));

        protected override Size MeasureOverride(Size available)
        {
            var size = new Size(double.IsInfinity(available.Width) ? 0 : available.Width,
                                double.IsInfinity(available.Height) ? 0 : available.Height);
            foreach (UIElement child in InternalChildren)
            {
                var r = Scale(GetRect(child), size);
                child.Measure(new Size(r.Width, r.Height));
            }
            return size;
        }

        protected override Size ArrangeOverride(Size final)
        {
            foreach (UIElement child in InternalChildren)
                child.Arrange(Scale(GetRect(child), final));
            return final;
        }
    }
}
