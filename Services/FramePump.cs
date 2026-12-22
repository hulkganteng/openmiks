using System.Diagnostics;
using System.IO;

namespace Openmiks.Services
{
    // Feeds an ffmpeg rawvideo stdin at a fixed frame rate and a fixed size.
    // rawvideo timestamps are frame-count based, so writing faster than real time makes the
    // stream run ahead of the clock (RTMP servers buffer or drop it) and a size change
    // misaligns every following frame. This pump fixes both.
    public static class FramePump
    {
        // Frames handed to any encoder since start (diagnostics: a stalled encoder stops this).
        public static long FramesWritten;
        public static double LongestWriteMs;

        public static void Run(IFrameSource source, Stream stdin, int width, int height, int fps,
                               Func<bool> keepRunning, Action? onDroppedFrame = null, string tag = "pump",
                               ManualResetEventSlim? startGate = null)
        {
            var output = new byte[width * height * 4];
            // Audio and video are timed by frame/sample count from ffmpeg's start, so both
            // clocks must start at the same moment or the whole stream is out of lip-sync.
            if (startGate != null)
            {
                while (keepRunning() && !startGate.Wait(100)) { }
            }
            var clock = Stopwatch.StartNew();
            double frameMs = 1000.0 / Math.Max(1, fps);
            long index = 0;

            while (keepRunning())
            {
                double due = index * frameMs;
                double now = clock.Elapsed.TotalMilliseconds;
                if (now < due)
                {
                    Thread.Sleep(Math.Max(1, (int)(due - now)));
                    continue;
                }

                // Encoder fell more than a second behind: skip ahead instead of building latency.
                if (now - due > 1000)
                {
                    long target = (long)(now / frameMs);
                    for (long i = index; i < target; i++) onDroppedFrame?.Invoke();
                    index = target;
                }

                if (source.TryGetFrame(out byte[]? frame, out int fw, out int fh) && frame != null && fw > 0 && fh > 0)
                {
                    if (fw == width && fh == height && frame.Length >= output.Length)
                        Buffer.BlockCopy(frame, 0, output, 0, output.Length);
                    else
                        ScaleNearest(frame, fw, fh, output, width, height);
                }
                // No frame yet: the last one (or black) repeats, which keeps the timeline intact.

                try
                {
                    long writeStart = Stopwatch.GetTimestamp();
                    stdin.Write(output, 0, output.Length);
                    stdin.Flush();
                    LongestWriteMs = Math.Max(LongestWriteMs, Stopwatch.GetElapsedTime(writeStart).TotalMilliseconds);
                    Interlocked.Increment(ref FramesWritten);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[{tag}] pump stopped: {ex.Message}");
                    return;
                }
                index++;
            }
        }

        // Nearest-neighbour BGRA resize, so a resized preview window never changes the encoded size.
        public static void ScaleNearest(byte[] src, int sw, int sh, byte[] dst, int dw, int dh)
        {
            if (src.Length < sw * sh * 4) return;
            for (int y = 0; y < dh; y++)
            {
                int sy = (int)((long)y * sh / dh);
                int srcRow = sy * sw * 4;
                int dstRow = y * dw * 4;
                for (int x = 0; x < dw; x++)
                {
                    int s = srcRow + (int)((long)x * sw / dw) * 4;
                    int d = dstRow + x * 4;
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    dst[d + 3] = src[s + 3];
                }
            }
        }
    }
}
