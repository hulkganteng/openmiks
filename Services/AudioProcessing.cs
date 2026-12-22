using NAudio.Dsp;
using NAudio.Wave;
using Openmiks.Models;

namespace Openmiks.Services
{
    // Snapshot of an input's audio processing, read once per 10 ms chunk by the mixer thread.
    public sealed record AudioProcessingSettings(
        double DelayMs,
        bool EqEnabled, double EqLowDb, double EqMidDb, double EqHighDb,
        bool GateEnabled, double GateThresholdDb,
        bool CompressorEnabled, double CompThresholdDb, double CompRatio)
    {
        public static readonly AudioProcessingSettings None = new(0, false, 0, 0, 0, false, -80, false, 0, 1);

        public static AudioProcessingSettings From(InputItem i) => new(
            i.AudioDelayMs, i.EqEnabled, i.EqLowDb, i.EqMidDb, i.EqHighDb,
            i.GateEnabled, i.GateThresholdDb, i.CompressorEnabled, i.CompThresholdDb, i.CompRatio);
    }

    // vMix's per-input audio chain on a stereo float stream: delay, 3-band EQ (120 Hz shelf,
    // 1 kHz peak, 8 kHz shelf), noise gate, then compressor. Volume/gain stay in the mixer.
    public sealed class InputAudioProcessor : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly Func<AudioProcessingSettings> _settings;
        private readonly int _channels;
        private readonly float _sampleRate;

        private float[] _delay = Array.Empty<float>();
        private int _delayPos;
        private BiQuadFilter[]? _eq; // [channel * 3 + band]
        private (double Low, double Mid, double High) _eqGains = (double.NaN, 0, 0);
        private float _env;        // peak envelope (linear)
        private float _gateGain = 1f;
        private float _compGain = 1f;

        public InputAudioProcessor(ISampleProvider source, Func<AudioProcessingSettings> settings)
        {
            _source = source;
            _settings = settings;
            _channels = source.WaveFormat.Channels;
            _sampleRate = source.WaveFormat.SampleRate;
        }

        public WaveFormat WaveFormat => _source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            int read = _source.Read(buffer, offset, count);
            var s = _settings();
            ApplyDelay(buffer, offset, read, s.DelayMs);
            if (s.EqEnabled) ApplyEq(buffer, offset, read, s);
            if (s.GateEnabled || s.CompressorEnabled) ApplyDynamics(buffer, offset, read, s);
            return read;
        }

        private void ApplyDelay(float[] buffer, int offset, int count, double delayMs)
        {
            int len = (int)Math.Round(delayMs / 1000.0 * _sampleRate) * _channels;
            if (len <= 0)
            {
                if (_delay.Length != 0) _delay = Array.Empty<float>();
                return;
            }
            if (_delay.Length != len)
            {
                _delay = new float[len]; // a changed delay restarts from silence
                _delayPos = 0;
            }
            for (int i = offset; i < offset + count; i++)
            {
                float delayed = _delay[_delayPos];
                _delay[_delayPos] = buffer[i];
                buffer[i] = delayed;
                if (++_delayPos == len) _delayPos = 0;
            }
        }

        private void ApplyEq(float[] buffer, int offset, int count, AudioProcessingSettings s)
        {
            if (_eq == null || _eqGains != (s.EqLowDb, s.EqMidDb, s.EqHighDb))
            {
                _eqGains = (s.EqLowDb, s.EqMidDb, s.EqHighDb);
                _eq = new BiQuadFilter[_channels * 3];
                for (int ch = 0; ch < _channels; ch++)
                {
                    _eq[ch * 3] = BiQuadFilter.LowShelf(_sampleRate, 120f, 1f, (float)s.EqLowDb);
                    _eq[ch * 3 + 1] = BiQuadFilter.PeakingEQ(_sampleRate, 1000f, 0.9f, (float)s.EqMidDb);
                    _eq[ch * 3 + 2] = BiQuadFilter.HighShelf(_sampleRate, 8000f, 1f, (float)s.EqHighDb);
                }
            }
            for (int i = 0; i < count; i++)
            {
                int ch = i % _channels;
                float x = buffer[offset + i];
                x = _eq[ch * 3].Transform(x);
                x = _eq[ch * 3 + 1].Transform(x);
                x = _eq[ch * 3 + 2].Transform(x);
                buffer[offset + i] = x;
            }
        }

        private void ApplyDynamics(float[] buffer, int offset, int count, AudioProcessingSettings s)
        {
            // Per-sample coefficients: 1 ms attack, 120 ms release for the envelope;
            // gate opens in ~2 ms and closes over ~80 ms so words are not chopped.
            float attack = Coef(1), release = Coef(120), gateOpen = Coef(2), gateClose = Coef(80);
            float gateThreshold = DbToLin(s.GateThresholdDb);
            double ratio = Math.Max(1, s.CompRatio);

            for (int i = 0; i < count; i += _channels)
            {
                float peak = 0;
                for (int ch = 0; ch < _channels && i + ch < count; ch++)
                    peak = Math.Max(peak, Math.Abs(buffer[offset + i + ch]));
                _env = peak > _env ? attack * _env + (1 - attack) * peak : release * _env + (1 - release) * peak;

                float g = 1f;
                if (s.GateEnabled)
                {
                    float target = _env >= gateThreshold ? 1f : 0f;
                    float c = target > _gateGain ? gateOpen : gateClose;
                    _gateGain = c * _gateGain + (1 - c) * target;
                    g *= _gateGain;
                }
                if (s.CompressorEnabled)
                {
                    double envDb = 20 * Math.Log10(Math.Max(_env, 1e-6));
                    double over = envDb - s.CompThresholdDb;
                    float target = over > 0 ? DbToLin(-over * (1 - 1 / ratio)) : 1f;
                    float c = target < _compGain ? attack : release;
                    _compGain = c * _compGain + (1 - c) * target;
                    g *= _compGain;
                }
                for (int ch = 0; ch < _channels && i + ch < count; ch++)
                    buffer[offset + i + ch] *= g;
            }
        }

        private float Coef(double ms) => (float)Math.Exp(-1.0 / (ms / 1000.0 * _sampleRate));
        private static float DbToLin(double db) => (float)Math.Pow(10, db / 20.0);
    }
}
