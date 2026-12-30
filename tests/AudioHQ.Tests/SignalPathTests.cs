using AudioHQ.Core;
using NAudio.Wave;

namespace AudioHQ.Tests;

public sealed class SignalPathTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    [InlineData(8)]
    public void InterleavedEqualizationMatchesIndependentMonoFilters(int channels)
    {
        const int frames = 480;
        var settings = new EqSettings
        {
            Enabled = true, Bands = 6, GainsDb = [3, -4, 5, 0, 0, -3],
            LowPassEnabled = true, LowPassHz = 210, LowPassSlope = 2
        };
        var bank = new EqualizerProvider(new Samples(channels));
        bank.Configure(settings);
        float[] actual = new float[frames * channels + 2];
        actual[0] = actual[^1] = -1;
        for (int c = 0; c < channels; c++) actual[1 + c] = (c + 1f) / channels;
        Assert.Equal(frames * channels, bank.Read(actual, 1, frames * channels));
        Assert.Equal(-1, actual[0]);
        Assert.Equal(-1, actual[^1]);

        for (int c = 0; c < channels; c++)
        {
            var mono = new EqualizerProvider(new Samples(1));
            mono.Configure(settings);
            float[] expected = new float[frames];
            expected[0] = (c + 1f) / channels;
            mono.Read(expected, 0, frames);
            for (int n = 0; n < frames; n++)
                Assert.Equal(expected[n], actual[1 + c + n * channels]);
        }
    }

    [Fact]
    public void CorruptBandDataCannotPoisonLaterSamples()
    {
        var bank = new EqualizerProvider(new Samples(2));
        bank.Configure(new EqSettings
        {
            Enabled = true, GainsDb = [double.NaN, double.MaxValue, double.NegativeInfinity],
            LowPassEnabled = true, LowPassHz = double.NaN
        });
        float[] samples = [1, 0, 0, 0, 0, 0];
        bank.Read(samples, 0, samples.Length);
        Assert.All(samples, sample => Assert.True(float.IsFinite(sample)));
    }

    private sealed class Samples(int channels) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, channels);
        public int Read(float[] buffer, int offset, int count) => count;
    }
}
