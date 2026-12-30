using System;
using NAudio.Dsp;
using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Inserts a bank of peaking-EQ biquad filters into the sample chain - one filter per
/// band per audio channel. Disabled by default (pure pass-through); reconfigured live
/// from the UI. Filter swaps are locked against the audio Read so a gain change can
/// never tear a filter mid-block.
/// </summary>
public sealed class EqualizerProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private readonly int _sampleRate;
    private readonly object _lock = new();

    // Flat, not rectangular: [channel * _bands + band]. A 2-D array access costs an extra
    // multiply and bounds check per element, and Read touches these bands x channels times
    // per sample. Same layout rule for _lowPass: [channel * _lpStages + stage].
    private BiQuadFilter[]? _filters;   // null while disabled
    private BiQuadFilter[]? _lowPass;   // null when the high-cut is off
    private int _bands;
    private int _lpStages;
    private volatile bool _enabled;

    public EqualizerProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        _sampleRate = source.WaveFormat.SampleRate;
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>
    /// Apply settings to the filter bank. Safe to call on the UI thread while audio runs.
    /// When the topology (band count, low-pass stages) is unchanged, the existing filters'
    /// coefficients are updated IN PLACE under the lock: their delay-line state survives, so
    /// dragging a fader (which calls this dozens of times per second) never resets the
    /// filters and never clicks. The bank is only rebuilt on a topology change.
    /// </summary>
    public void Configure(EqSettings? eq)
    {
        if (eq is null || !eq.Enabled)
        {
            bool wasEnabled;
            lock (_lock)
            {
                wasEnabled = _enabled;
                _enabled = false;
                _filters = null; _bands = 0;
                _lowPass = null; _lpStages = 0;
            }
            if (wasEnabled) Log.Write($"Equalizer: disabled ({_channels}ch, {_sampleRate}Hz)");
            return;
        }

        int bands = eq.Bands == 6 ? 6 : 3;
        var freqs = EqBands.Frequencies(bands);
        float defaultQ = EqBands.Q(bands);
        var qs = eq.QValues;

        int lpStages = eq.LowPassEnabled ? Math.Clamp(eq.LowPassSlope, 1, EqBands.LowPassMaxStages) : 0;
        double cutoff = double.IsFinite(eq.LowPassHz)
            ? Math.Clamp(eq.LowPassHz, EqBands.LowPassMinHz, EqBands.LowPassMaxHz)
            : EqBands.LowPassDefaultHz;
        cutoff = Math.Min(cutoff, _sampleRate / 2f - 1f); // keep below Nyquist on low rates

        bool rebuilt;
        lock (_lock)
        {
            rebuilt = _filters is null || _bands != bands;
            if (rebuilt) { _filters = new BiQuadFilter[_channels * bands]; _bands = bands; }

            for (int b = 0; b < bands; b++)
            {
                double gain = eq.GainsDb is { } gains && b < gains.Length ? gains[b] : 0;
                float gainDb = double.IsFinite(gain) ? (float)Math.Clamp(gain, -EqBands.MaxCutDb, EqBands.MaxBoostDb) : 0;
                // Per-band Q if the user set one, else the band-count default. Clamp to the knob range.
                float q = qs is not null && b < qs.Length && qs[b] > 0
                    ? (float)Math.Clamp(qs[b], EqBands.QMin, EqBands.QMax)
                    : defaultQ;
                // Centre frequency must stay below Nyquist; clamp the top band on low rates.
                float freq = Math.Min(freqs[b], _sampleRate / 2f - 1f);
                for (int c = 0; c < _channels; c++)
                {
                    int i = c * bands + b;
                    if (rebuilt)
                        _filters![i] = BiQuadFilter.PeakingEQ(_sampleRate, freq, q, gainDb);
                    else
                        _filters![i].SetPeakingEq(_sampleRate, freq, q, gainDb);
                }
            }

            // "Bass-only" high-cut: a cascade of identical low-pass biquads. Each Butterworth
            // stage is 12 dB/oct, so two stages give a 24 dB/oct rolloff above the cutoff.
            if (lpStages == 0)
            {
                _lowPass = null;
                _lpStages = 0;
            }
            else
            {
                bool rebuildLp = _lowPass is null || _lpStages != lpStages;
                if (rebuildLp) { _lowPass = new BiQuadFilter[_channels * lpStages]; _lpStages = lpStages; }
                for (int s = 0; s < lpStages; s++)
                    for (int c = 0; c < _channels; c++)
                    {
                        int i = c * lpStages + s;
                        if (rebuildLp)
                            _lowPass![i] = BiQuadFilter.LowPassFilter(_sampleRate, (float)cutoff, 0.707f);
                        else
                            _lowPass![i].SetLowPassFilter(_sampleRate, (float)cutoff, 0.707f);
                    }
            }

            _enabled = true;
        }

        // Log only structural changes, not every fader tick.
        if (rebuilt)
            Log.Write($"Equalizer: {bands} bands enabled ({_channels}ch, {_sampleRate}Hz)" +
                      (lpStages > 0 ? $", low-pass {cutoff:0}Hz x{lpStages} stage(s)" : ""));
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        if (!_enabled) return read;
        lock (_lock)
        {
            if (!_enabled || _filters is null) return read;
            var filters = _filters;
            var lowPass = _lowPass;
            int bands = _bands;
            int lpStages = lowPass is null ? 0 : _lpStages;
            // Samples are interleaved. Advance filter offsets once per sample without
            // integer division, preserving processing order and per-channel state.
            int fBase = 0, lpBase = 0;
            foreach (ref float sample in buffer.AsSpan(offset, read))
            {
                float s = sample;
                for (int b = 0; b < bands; b++)
                    s = filters[fBase + b].Transform(s);
                for (int st = 0; st < lpStages; st++)
                    s = lowPass![lpBase + st].Transform(s);
                sample = s;
                fBase += bands;
                lpBase += lpStages;
                if (fBase == filters.Length) fBase = lpBase = 0;
            }
        }
        return read;
    }
}
