using NAudio.Wave;

namespace AudioHQ.Tests;

/// <summary>Plays the given samples once, then keeps returning silence.</summary>
internal sealed class ArraySource(float[] samples, int channels = 2, int rate = 48000) : ISampleProvider
{
    private int _position;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);

    public int Read(float[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i++)
            buffer[offset + i] = _position < samples.Length ? samples[_position++] : 0;
        return count;
    }
}
