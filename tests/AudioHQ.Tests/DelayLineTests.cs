using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class DelayLineTests
{
    private static float[] Ramp(int count) => Enumerable.Range(1, count).Select(i => (float)i).ToArray();

    [Fact]
    public void ZeroDelayChangesNothing()
    {
        var input = Ramp(64);
        var output = new float[64];
        new DelayLine(new ArraySource(input)).Read(output, 0, 64);
        Assert.Equal(input, output);
    }

    [Fact]
    public void DelaysByTheExactTimeAcrossBlocks()
    {
        // 1 kHz mono: one sample is one millisecond.
        var delay = new DelayLine(new ArraySource(Ramp(2000), channels: 1, rate: 1000));
        delay.SetDelay(100);
        var output = new float[1200];
        for (int i = 0; i < output.Length; i += 40) delay.Read(output, i, 40);
        Assert.Equal(0, output[99]);
        for (int i = 100; i < output.Length; i++) Assert.Equal(i - 99, output[i]);
    }

    [Fact]
    public void ChangeFadesInsteadOfJumping()
    {
        var delay = new DelayLine(new ArraySource(Enumerable.Repeat(1f, 4000).ToArray(), channels: 1, rate: 1000));
        delay.SetDelay(10);
        var block = new float[100];
        delay.Read(block, 0, 100);
        delay.SetDelay(400); // Nothing is that old yet, so the target is silence.
        delay.Read(block, 0, 100);
        for (int i = 1; i < 100; i++) Assert.InRange(block[i - 1] - block[i], 0, 0.02f);
    }

    [Fact]
    public void OldAudioDoesNotReturnAfterABypass()
    {
        var delay = new DelayLine(new ArraySource(Enumerable.Repeat(1f, 200).ToArray(), channels: 1, rate: 1000));
        var block = new float[100];
        delay.SetDelay(50);
        delay.Read(block, 0, 100);
        delay.SetDelay(0);
        delay.Read(block, 0, 100);
        delay.SetDelay(50);
        delay.Read(block, 0, 100);
        delay.Read(block, 0, 100);
        Assert.All(block, sample => Assert.Equal(0, sample));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(100000)]
    public void OutOfRangeValuesAreClamped(int milliseconds)
    {
        var delay = new DelayLine(new ArraySource(Ramp(100)));
        delay.SetDelay(milliseconds);
        Assert.Equal(100, delay.Read(new float[100], 0, 100));
    }
}
