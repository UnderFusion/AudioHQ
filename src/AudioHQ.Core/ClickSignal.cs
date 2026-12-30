using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>An endless soft tick: a few milliseconds of decaying tone, then silence.</summary>
internal sealed class ClickSignal : ISampleProvider
{
    // Wide enough apart that a delay of up to half a second is never mistaken for the next tick.
    private const double IntervalSeconds = 1.2;
    private const double ToneSeconds = 0.012;
    private const double ToneHz = 1500;
    private const float Level = 0.25f;

    private int _frame;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

    public int Read(float[] buffer, int offset, int count)
    {
        int interval = (int)(IntervalSeconds * WaveFormat.SampleRate);
        for (int i = 0; i + 1 < count; i += 2)
        {
            double t = (double)_frame / WaveFormat.SampleRate;
            float value = t < ToneSeconds
                ? Level * (float)(Math.Sin(2 * Math.PI * ToneHz * t) * Math.Exp(-t * 5 / ToneSeconds))
                : 0;
            buffer[offset + i] = buffer[offset + i + 1] = value;
            if (++_frame == interval) _frame = 0;
        }
        return count;
    }
}
