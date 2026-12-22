using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Openmiks.Services
{
    // Gives any Visual a real 32-bit BGRA frame source (cached Fbo per visual) so one code path
    // covers camera, desktop capture, program output, recording and streaming.
    public static class ProgramSurface
    {
        private sealed class Fbo
        {
            // RenderTargetBitmap only accepts Pbgra32 (premultiplied). The program canvas is opaque
            // (alpha 255), where premultiplied equals straight BGRA, so ffmpeg gets -pixel_format bgra.
            public RenderTargetBitmap Rtb = null!;
            // Two buffers so an encoder thread can read the frame just published while the next
            // render writes the other one. ponytail: no queue; a consumer slower than two ticks
            // sees a repeated frame instead of a backlog, which is what live switching wants.
            public byte[][] Buffers = new byte[2][];
            public int Published;
        }

        private static readonly Dictionary<Visual, Fbo> Cache = new();

        // Last failure from Grab, so callers can report why instead of a silent null.
        public static string LastError { get; private set; } = string.Empty;

        public static (int Width, int Height) SizeOf(Visual? visual, int fallbackWidth = 1280, int fallbackHeight = 720)
        {
            double w = visual is FrameworkElement fe ? fe.ActualWidth : 0;
            double h = visual is FrameworkElement fe2 ? fe2.ActualHeight : 0;
            if (w < 2 || h < 2) return (fallbackWidth, fallbackHeight);
            // Even dimensions: encoders reject odd sizes.
            int iw = ((int)Math.Round(w) / 2) * 2;
            int ih = ((int)Math.Round(h) / 2) * 2;
            return (Math.Max(2, iw), Math.Max(2, ih));
        }

        // Renders the visual at a fixed output size (e.g. 1280x720) whatever its on-screen size,
        // so the stream/recording is sharp and never changes resolution when the window resizes.
        // Scaling is done with the bitmap's DPI (vector re-render): ~15x cheaper than a VisualBrush.
        public static byte[]? GrabAt(Visual? visual, int width, int height)
        {
            LastError = string.Empty;
            if (visual is not FrameworkElement fe || fe.ActualWidth < 2 || fe.ActualHeight < 2)
            {
                LastError = "Program visual has no size yet.";
                return null;
            }
            width = Math.Max(2, width / 2 * 2);
            height = Math.Max(2, height / 2 * 2);
            try
            {
                double sx = width / fe.ActualWidth;
                double sy = height / fe.ActualHeight;
                // RenderTargetBitmap draws the element at its offset inside its parent (Margin,
                // alignment): render the area up to it and copy out just the element.
                var offset = VisualTreeHelper.GetOffset(visual);
                int ox = Math.Max(0, (int)Math.Round(offset.X * sx));
                int oy = Math.Max(0, (int)Math.Round(offset.Y * sy));
                int rtbW = ox + width, rtbH = oy + height;
                if (!Cache.TryGetValue(visual, out var fbo) || fbo.Rtb.PixelWidth != rtbW || fbo.Rtb.PixelHeight != rtbH
                    || Math.Abs(fbo.Rtb.DpiX - 96.0 * sx) > 0.01 || Math.Abs(fbo.Rtb.DpiY - 96.0 * sy) > 0.01
                    || fbo.Buffers[0].Length != width * height * 4)
                {
                    fbo = new Fbo
                    {
                        Rtb = new RenderTargetBitmap(rtbW, rtbH, 96.0 * sx, 96.0 * sy, PixelFormats.Pbgra32),
                        Buffers = new[] { new byte[width * height * 4], new byte[width * height * 4] }
                    };
                    Cache[visual] = fbo;
                }

                int next = 1 - fbo.Published;
                fbo.Rtb.Clear();
                var exact = UsePixelExactScaling(fe, sx, sy);
                try { fbo.Rtb.Render(visual); }
                finally { RestoreScaling(exact); }
                fbo.Rtb.CopyPixels(new System.Windows.Int32Rect(ox, oy, width, height), fbo.Buffers[next], width * 4, 0);
                fbo.Published = next;
                return fbo.Buffers[next];
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return null;
            }
        }

        // Smallest rectangle (X0,Y0 inclusive; X1,Y1 exclusive) holding every pixel with alpha > 0
        // of a premultiplied BGRA layer; (0,0,0,0) when the layer is fully transparent.
        public static (int X0, int Y0, int X1, int Y1) OpaqueBounds(byte[] layer, int width, int height)
        {
            int x0 = width, y0 = height, x1 = 0, y1 = 0;
            for (int y = 0; y < height; y++)
            {
                int row = y * width * 4;
                for (int x = 0; x < width; x++)
                {
                    if (layer[row + x * 4 + 3] == 0) continue;
                    if (x < x0) x0 = x;
                    if (x >= x1) x1 = x + 1;
                    if (y < y0) y0 = y;
                    y1 = y + 1;
                }
            }
            return x1 == 0 ? (0, 0, 0, 0) : (x0, y0, x1, y1);
        }

        // Porter-Duff "over" for premultiplied BGRA: dst = src + dst * (1 - srcAlpha), limited
        // to the given bounds (an overlay's OpaqueBounds), so a small logo costs a small blend.
        public static void BlendPremultipliedOver(byte[] src, byte[] dst, int width, (int X0, int Y0, int X1, int Y1) bounds)
        {
            for (int y = bounds.Y0; y < bounds.Y1; y++)
            {
                int i = (y * width + bounds.X0) * 4;
                int end = (y * width + bounds.X1) * 4;
                for (; i < end; i += 4)
                {
                    int a = src[i + 3];
                    if (a == 0) continue;
                    if (a == 255)
                    {
                        dst[i] = src[i]; dst[i + 1] = src[i + 1]; dst[i + 2] = src[i + 2]; dst[i + 3] = 255;
                        continue;
                    }
                    int inv = 255 - a;
                    dst[i] = (byte)(src[i] + (dst[i] * inv + 127) / 255);
                    dst[i + 1] = (byte)(src[i + 1] + (dst[i + 1] * inv + 127) / 255);
                    dst[i + 2] = (byte)(src[i + 2] + (dst[i + 2] * inv + 127) / 255);
                    dst[i + 3] = (byte)(a + (dst[i + 3] * inv + 127) / 255);
                }
            }
        }

        // RenderTargetBitmap rasterises in software, where filtering a 1080p picture costs
        // 40-80 ms. A picture that lands in the output at its own pixel size (a 1080p clip or
        // camera in a 1080p output, no zoom) looks identical with nearest-neighbour, which costs
        // a quarter of that. Only for the grab; the on-screen monitor keeps smooth scaling.
        public const double PixelExactTolerance = 0.02;

        public static bool IsPixelExact(double outputWidth, double outputHeight, int pixelWidth, int pixelHeight) =>
            pixelWidth > 0 && pixelHeight > 0
            && Math.Abs(outputWidth / pixelWidth - 1) <= PixelExactTolerance
            && Math.Abs(outputHeight / pixelHeight - 1) <= PixelExactTolerance;

        private static List<(System.Windows.Controls.Image Image, object Previous)> UsePixelExactScaling(FrameworkElement root, double sx, double sy)
        {
            var changed = new List<(System.Windows.Controls.Image, object)>();
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node is UIElement { Visibility: not Visibility.Visible }) continue;
                if (node is System.Windows.Controls.Image { Source: BitmapSource bmp } img && img.ActualWidth > 0)
                {
                    try
                    {
                        var bounds = img.TransformToAncestor(root).TransformBounds(new Rect(img.RenderSize));
                        if (IsPixelExact(bounds.Width * sx, bounds.Height * sy, bmp.PixelWidth, bmp.PixelHeight))
                        {
                            changed.Add((img, img.ReadLocalValue(RenderOptions.BitmapScalingModeProperty)));
                            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
                        }
                    }
                    catch (InvalidOperationException) { /* not under root */ }
                    continue;
                }
                int n = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
            }
            return changed;
        }

        private static void RestoreScaling(List<(System.Windows.Controls.Image Image, object Previous)> changed)
        {
            foreach (var (img, prev) in changed)
            {
                if (prev == DependencyProperty.UnsetValue) img.ClearValue(RenderOptions.BitmapScalingModeProperty);
                else img.SetValue(RenderOptions.BitmapScalingModeProperty, prev);
            }
        }

        public static byte[]? Grab(Visual? visual, out int width, out int height, int fallbackWidth = 1280, int fallbackHeight = 720)
        {
            var (w, h) = SizeOf(visual, fallbackWidth, fallbackHeight);
            width = w;
            height = h;
            LastError = string.Empty;
            if (visual == null)
            {
                LastError = "No visual to render.";
                return null;
            }

            try
            {
                if (!Cache.TryGetValue(visual, out var fbo) || fbo.Rtb.PixelWidth != w || fbo.Rtb.PixelHeight != h)
                {
                    fbo = new Fbo
                    {
                        Rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32),
                        Buffers = new[] { new byte[w * h * 4], new byte[w * h * 4] }
                    };
                    Cache[visual] = fbo;
                }

                int next = 1 - fbo.Published;
                fbo.Rtb.Render(visual);
                fbo.Rtb.CopyPixels(fbo.Buffers[next], w * 4, 0);
                fbo.Published = next;
                return fbo.Buffers[next];
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return null;
            }
        }

        // ffmpeg args that make a real framebuffer the input instead of gdigrab's desktop.
        // No probing: the format is fully specified, and probing would hold frames back for seconds.
        public static string FfmpegInputArgs(int width, int height, int fps) =>
            $"-probesize 32 -analyzeduration 0 -f rawvideo -pixel_format bgra -video_size {width}x{height} -framerate {fps} -i -";

        public static void Forget(Visual? visual)
        {
            if (visual != null) Cache.Remove(visual);
        }
    }
}
