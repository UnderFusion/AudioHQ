using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Final safety stage: keeps boosted gain, EQ and surround folding from clipping. Gain drops
/// instantly on a peak above the ceiling and recovers smoothly, with no look-ahead and so no
/// added latency. All channels share one gain, which keeps the stereo image in place.
/// Audio below the ceiling passes through untouched. Also feeds the strip's level meter,
/// because this stage has to look at every sample anyway.
/// </summary>
internal sealed class OutputLimiter : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly LevelMeter _meter;
    private readonly int _channels;
    private readonly float _recovery;
    private float _gain = 1;

    public OutputLimiter(ISampleProvider source, LevelMeter meter)
    {
        _source = source;
        _meter = meter;
        _channels = source.WaveFormat.Channels;
        _recovery = 1 - MathF.Exp(-1000f / (EngineTunables.LimiterReleaseMs * source.WaveFormat.SampleRate));
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        var samples = buffer.AsSpan(offset, read);
        float blockPeak = Peak(samples);
        if (_gain >= 1 && blockPeak <= EngineTunables.LimiterCeiling)
        {
            _meter.Report(blockPeak);
            return read;
        }

        blockPeak = 0;
        for (int i = 0; i + _channels <= samples.Length; i += _channels)
        {
            var frame = samples.Slice(i, _channels);
            _gain += (1 - _gain) * _recovery;
            float peak = Peak(frame);
            if (peak * _gain > EngineTunables.LimiterCeiling) _gain = EngineTunables.LimiterCeiling / peak;
            foreach (ref float sample in frame) sample *= _gain;
            blockPeak = MathF.Max(blockPeak, peak * _gain);
        }
        // The curve approaches unity forever. Snap back once the difference is inaudible.
        if (_gain > 0.9999f) _gain = 1;
        _meter.Report(blockPeak);
        return read;
    }

    /// <summary>Largest absolute sample. A broken sample becomes silence, never a full-scale click.</summary>
    internal static float Peak(Span<float> samples)
    {
        float peak = 0;
        foreach (ref float sample in samples)
        {
            float level = MathF.Abs(sample);
            if (level > peak)
            {
                if (float.IsInfinity(level)) sample = 0;
                else peak = level;
            }
            else if (float.IsNaN(level)) sample = 0;
        }
        return peak;
    }
}
