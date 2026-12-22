using System.ComponentModel;
using System.Runtime.CompilerServices;
using Openmiks.Models;

namespace Openmiks.Services
{
    // One ISO recording: a single input to a single file.
    public interface IIsoRecorder
    {
        bool Start(IFrameSource frames, string tag);
        void Stop();
        string LastError { get; }
        string CurrentFilePath { get; }
    }

    // Raw frames of one input, straight from its camera capture or ffmpeg decoder, without the
    // switcher's compositing (that is Program's recording). Keeps one buffer per input.
    public sealed class InputFrameSource : IFrameSource
    {
        private readonly InputItem _item;
        private byte[] _buffer = Array.Empty<byte>();

        public InputFrameSource(InputItem item) => _item = item;

        public static bool CanRecord(InputItem item) => item.Capture != null || item.VideoDecoder != null;

        public bool TryGetFrame(out byte[] buffer, out int width, out int height)
        {
            bool ok = false;
            width = height = 0;
            if (_item.Capture is { } cam) ok = cam.TryCopyFrame(ref _buffer, out width, out height);
            else if (_item.VideoDecoder is { } dec) ok = dec.TryCopyFrame(ref _buffer, out width, out height);
            buffer = _buffer;
            return ok;
        }
    }

    // vMix MultiCorder: records the chosen inputs to separate files at the same time as (and
    // independent of) the Program recording. Inputs with no live frame are skipped and reported.
    public sealed class MultiCorderEngine : INotifyPropertyChanged
    {
        private readonly Func<IIsoRecorder> _newRecorder;
        private readonly Func<InputItem, IFrameSource?> _sourceFor;
        private readonly List<(InputItem Input, IIsoRecorder Recorder)> _active = new();
        private DateTime _startedUtc;

        public MultiCorderEngine(Func<IIsoRecorder> newRecorder, Func<InputItem, IFrameSource?>? sourceFor = null)
        {
            _newRecorder = newRecorder;
            _sourceFor = sourceFor ?? (i => InputFrameSource.CanRecord(i) ? new InputFrameSource(i) : null);
        }

        public bool IsRecording => _active.Count > 0;
        public TimeSpan Duration => IsRecording ? DateTime.UtcNow - _startedUtc : TimeSpan.Zero;
        public IReadOnlyList<string> Files => _active.Select(a => a.Recorder.CurrentFilePath).ToList();
        public IReadOnlyList<InputItem> RecordingInputs => _active.Select(a => a.Input).ToList();
        public List<string> Warnings { get; } = new();

        // File-name safe tag: input number and title.
        public static string Tag(InputItem i)
        {
            var safe = new string(i.Title.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');
            return $"{i.Number:00}_{(safe.Length > 24 ? safe[..24] : safe)}";
        }

        public int Start(IEnumerable<InputItem> inputs)
        {
            if (IsRecording) return _active.Count;
            Warnings.Clear();
            foreach (var input in inputs)
            {
                var frames = _sourceFor(input);
                if (frames == null || !frames.TryGetFrame(out _, out int w, out _) || w <= 0)
                {
                    Warnings.Add($"Input {input.Number} ({input.Title}): no live video yet (camera not running or not a video file).");
                    continue;
                }
                var rec = _newRecorder();
                if (rec.Start(frames, Tag(input))) _active.Add((input, rec));
                else Warnings.Add($"Input {input.Number} ({input.Title}): {rec.LastError}");
            }
            if (_active.Count > 0) _startedUtc = DateTime.UtcNow;
            OnPropertyChanged(nameof(IsRecording));
            return _active.Count;
        }

        public void Stop()
        {
            foreach (var (_, rec) in _active)
            {
                try { rec.Stop(); } catch { }
            }
            _active.Clear();
            OnPropertyChanged(nameof(IsRecording));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // The real ISO recorder: RecordingEngine with the input's raw frames and no audio.
    public sealed class FfmpegIsoRecorder : IIsoRecorder
    {
        private readonly RecordingEngine _engine = new();
        private readonly Func<VMixConfiguration> _config;
        private readonly Func<int> _fps;

        public FfmpegIsoRecorder(Func<VMixConfiguration> config, Func<int> fps)
        {
            _config = config;
            _fps = fps;
        }

        public string LastError => _engine.LastError;
        public string CurrentFilePath => _engine.CurrentFilePath;

        public bool Start(IFrameSource frames, string tag)
        {
            var c = _config();
            RecordingEngine.PreferredFfmpegPath = c.FfmpegPath;
            return _engine.Start(c.RecordingFolder, c.RecordingFormat, c.RecordingBitrateKbps, frames, _fps(),
                                 audioFactory: null, encoder: StreamEncoder.Resolve(c.StreamingEncoder), fileTag: tag);
        }

        public void Stop() => _engine.Stop();
    }
}
