using System.Diagnostics;

namespace Openmiks.Models
{
    // One playback timeline per input. Every display of a video input (thumbnail, Preview,
    // Program, overlay, multiview) has its own MediaElement; they all follow this clock, so a
    // clip cut from Preview to Program carries on where it was instead of restarting at 0:00.
    public sealed class MediaClock
    {
        private readonly Stopwatch _running = new();
        private readonly object _lock = new();
        private TimeSpan _offset;
        private string _file = string.Empty;

        // Starts the timeline for a file the first time any display loads it; later displays join.
        public void Attach(string file, bool playing)
        {
            lock (_lock)
            {
                if (string.Equals(_file, file, StringComparison.OrdinalIgnoreCase)) return;
                _file = file;
                _offset = TimeSpan.Zero;
                _running.Reset();
                if (playing) _running.Start();
            }
        }

        public void Pause()
        {
            lock (_lock) _running.Stop();
        }

        public void Resume()
        {
            lock (_lock) _running.Start();
        }

        public void Restart()
        {
            lock (_lock)
            {
                _offset = TimeSpan.Zero;
                bool wasRunning = _running.IsRunning;
                _running.Reset();
                if (wasRunning) _running.Start();
            }
        }

        // Jumps the timeline (vMix SetPosition / Mark In); keeps playing or paused as it was.
        public void Seek(TimeSpan position)
        {
            lock (_lock)
            {
                _offset = position < TimeSpan.Zero ? TimeSpan.Zero : position;
                bool wasRunning = _running.IsRunning;
                _running.Reset();
                if (wasRunning) _running.Start();
            }
        }

        // Current position; wraps when looping, holds at the end otherwise. Mark In/Out narrow
        // the playable range: looping wraps from Mark Out back to Mark In.
        public TimeSpan Position(TimeSpan? duration, bool loop, TimeSpan? markIn = null, TimeSpan? markOut = null)
        {
            TimeSpan p;
            lock (_lock) p = _offset + _running.Elapsed;
            TimeSpan start = markIn ?? TimeSpan.Zero;
            TimeSpan? end = markOut is { } mo && mo > start ? mo : duration;
            if (end is { } e && e > start)
            {
                if (p < start) p = start;
                if (p >= e)
                {
                    if (loop) p = start + TimeSpan.FromTicks((p - start).Ticks % (e - start).Ticks);
                    else p = e;
                }
            }
            return p;
        }
    }
}
