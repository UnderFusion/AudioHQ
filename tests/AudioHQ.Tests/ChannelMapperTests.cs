using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class ChannelMapperTests
{
    private const float Fold = 0.70710678f;

    private static float[] Map(float[] frame, int channels)
    {
        var output = new float[channels];
        var mapper = new ChannelMapper(new ArraySource(frame, frame.Length), channels);
        Assert.Equal(channels, mapper.Read(output, 0, channels));
        return output;
    }

    [Fact]
    public void MonoPlaysOnBothFrontSpeakersOnly() =>
        Assert.Equal([1f, 1f, 0f, 0f, 0f, 0f], Map([1], 6));

    [Fact]
    public void StereoStaysInFrontOnSurround() =>
        Assert.Equal([0.5f, -0.5f, 0f, 0f, 0f, 0f, 0f, 0f], Map([0.5f, -0.5f], 8));

    [Fact]
    public void StereoToMonoKeepsCentredSoundAtItsLevel() =>
        Assert.Equal([0.5f], Map([0.5f, 0.5f], 1));

    [Theory]
    [InlineData(0, 1f, 0f)]           // front left
    [InlineData(1, 0f, 1f)]           // front right
    [InlineData(2, Fold, Fold)]       // centre
    [InlineData(3, 0f, 0f)]           // subwoofer
    [InlineData(4, Fold, 0f)]         // back left
    [InlineData(7, 0f, Fold)]         // side right
    public void SurroundFoldsIntoStereo(int input, float left, float right)
    {
        var frame = new float[8];
        frame[input] = 1;
        var stereo = Map(frame, 2);
        Assert.Equal(left, stereo[0], 5);
        Assert.Equal(right, stereo[1], 5);
    }

    [Fact]
    public void SevenOneSidesJoinTheFiveOneSurrounds()
    {
        float[] frame = [0, 0, 0, 0, 0.1f, 0.2f, 0.3f, 0.4f];
        var output = Map(frame, 6);
        Assert.Equal(0.4f, output[4], 5);
        Assert.Equal(0.6f, output[5], 5);
    }

    [Fact]
    public void EveryChannelCountIsAccepted()
    {
        for (int inputs = 1; inputs <= 16; inputs++)
            for (int outputs = 1; outputs <= 16; outputs++)
            {
                var gains = ChannelMapper.BuildGains(inputs, outputs);
                Assert.Equal(inputs * outputs, gains.Length);
                Assert.Contains(gains, gain => gain > 0);
            }
    }
}
