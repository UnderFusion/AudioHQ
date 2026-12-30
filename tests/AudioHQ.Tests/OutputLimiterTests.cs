using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class OutputLimiterTests
{
    private static (float[] Output, float Peak) Process(float[] input)
    {
        var meter = new LevelMeter();
        var output = new float[input.Length];
        new OutputLimiter(new ArraySource(input), meter).Read(output, 0, output.Length);
        return (output, meter.Take());
    }

    [Fact]
    public void NormalAudioPassesThroughUntouched()
    {
        float[] input = [0.5f, -0.9f, 0.1f, 0.98f];
        var (output, peak) = Process(input);
        Assert.Equal(input, output);
        Assert.Equal(0.98f, peak);
    }

    [Fact]
    public void LoudAudioNeverReachesFullScale()
    {
        var input = Enumerable.Range(0, 9600).Select(i => 4f * MathF.Sin(i * 0.05f)).ToArray();
        var (output, peak) = Process(input);
        Assert.All(output, sample => Assert.InRange(sample, -0.9901f, 0.9901f));
        Assert.InRange(peak, 0.9f, 0.9901f);
    }

    [Fact]
    public void BothChannelsAreTurnedDownTogether()
    {
        var (output, _) = Process([2f, 1f]);
        Assert.Equal(2, output[0] / output[1], 4);
    }

    [Fact]
    public void LevelRecoversAfterAPeak()
    {
        var input = Enumerable.Repeat(0.5f, 48000 * 2).ToArray();
        input[0] = input[1] = 4;
        var (output, _) = Process(input);
        Assert.True(output[2] < 0.2f);
        Assert.Equal(0.5f, output[^1], 3);
    }

    [Fact]
    public void BrokenSamplesBecomeSilence()
    {
        var (output, peak) = Process([float.NaN, 0.25f, float.PositiveInfinity, float.NegativeInfinity]);
        Assert.Equal([0f, 0.25f, 0f, 0f], output);
        Assert.Equal(0.25f, peak);
    }

    [Fact]
    public void MeterKeepsTheHighestPeakUntilRead()
    {
        var meter = new LevelMeter();
        meter.Report(0.8f);
        meter.Report(0.2f);
        Assert.Equal(0.8f, meter.Take());
        Assert.Equal(0, meter.Take());
    }
}
