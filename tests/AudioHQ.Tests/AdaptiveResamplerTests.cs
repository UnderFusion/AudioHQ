using AudioHQ.Core;
using NAudio.Wave;

namespace AudioHQ.Tests;

public sealed class AdaptiveResamplerTests
{
    private sealed class Chunks(float[] samples, int maxRead = int.MaxValue, int pauseAtRead = 0) : ISampleProvider
    {
        private int _position;
        public int Reads { get; private set; }
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            Reads++;
            if (Reads == pauseAtRead) return 0;
            int take = Math.Min(Math.Min(count, maxRead), samples.Length - _position);
            Array.Copy(samples, _position, buffer, offset, take);
            _position += take;
            return take;
        }
    }

    private static AdaptiveResampler Create(ISampleProvider source, int rate = 48000) =>
        new(source, rate, () => 0.1, 0.1);

    [Fact]
    public void ShortReadsAcrossStereoFramesKeepAudioAndPadOnlyTheMissingTail()
    {
        var source = new Chunks([0.25f, -0.25f, 0.5f, -0.5f], maxRead: 3);
        var resampler = Create(source);
        var buffer = Enumerable.Repeat(9f, 11).ToArray();

        int read = resampler.Read(buffer, 2, 8);

        Assert.Equal(8, read);
        Assert.Equal(new[] { 9f, 9f, 0.25f, -0.25f, 0.5f, -0.5f, 0f, 0f, 0f, 0f, 9f }, buffer);
    }

    [Fact]
    public void GapInsideAFrameDoesNotSwapLeftAndRightOnTheNextPull()
    {
        var source = new Chunks([0.25f, -0.25f, 0.5f, -0.5f], maxRead: 3, pauseAtRead: 2);
        var resampler = Create(source);
        var buffer = new float[4];

        Assert.Equal(4, resampler.Read(buffer, 0, 4));
        Assert.Equal(new[] { 0.25f, -0.25f, 0f, 0f }, buffer);
        Assert.Equal(4, resampler.Read(buffer, 0, 4));
        Assert.Equal(new[] { 0.5f, -0.5f, 0f, 0f }, buffer);
    }

    [Fact]
    public void EmptyInputReturnsSilenceButZeroLengthRequestNeverPulls()
    {
        var source = new Chunks([]);
        var resampler = Create(source);
        float[] buffer = [1, 2, 3, 4];

        Assert.Equal(0, resampler.Read(buffer, 1, 0));
        Assert.Equal(0, source.Reads);
        Assert.Equal(2, resampler.Read(buffer, 1, 2));
        Assert.Equal(1, source.Reads);
        Assert.Equal(new[] { 1f, 0f, 0f, 4f }, buffer);
    }

    [Fact]
    public void OneFrameAtATimeCannotExceedThePullBudget()
    {
        var source = new Chunks(Enumerable.Repeat(0.25f, 1024).ToArray(), maxRead: 2);
        var resampler = Create(source);
        var buffer = Enumerable.Repeat(9f, 128).ToArray();

        Assert.Equal(buffer.Length, resampler.Read(buffer, 0, buffer.Length));

        Assert.Equal(EngineTunables.ResamplerMaxIterations, source.Reads);
        int valid = source.Reads * 2;
        Assert.All(buffer[..valid], sample => Assert.Equal(0.25f, sample));
        Assert.All(buffer[valid..], sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void UpsamplingAtAnOffsetMatchesZeroOffsetAndPreservesBothGuards()
    {
        var samples = Enumerable.Repeat(0.25f, 512).ToArray();
        var reference = Create(new Chunks(samples), 96000);
        var shifted = Create(new Chunks(samples), 96000);
        var expected = new float[32];
        var actual = Enumerable.Repeat(9f, 36).ToArray();

        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(32, reference.Read(expected, 0, 32));
            Assert.Equal(32, shifted.Read(actual, 3, 32));
            Assert.Equal(expected, actual[3..35]);
            Assert.All(actual[..3], sample => Assert.Equal(9f, sample));
            Assert.Equal(9f, actual[^1]);
        }
    }
}
