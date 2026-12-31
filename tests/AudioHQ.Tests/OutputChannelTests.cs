using AudioHQ.Core;
using NAudio.Wave;

namespace AudioHQ.Tests;

public sealed class OutputChannelTests
{
    [Fact]
    public void EventClientDisposeFailureDoesNotPreventPushFallback()
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint();
        output.EventPlayer.InitError = new InvalidOperationException("Event sync rejected");
        output.EventPlayer.FailDispose = true;

        var channel = engine.AddOutput(output);

        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(PlaybackState.Playing, output.PushPlayer.PlaybackState);
        Assert.Equal(0, output.DisposeCount);
        engine.RemoveOutput(channel);
        engine.RemoveOutput(channel);
        engine.Stop();
        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(1, output.PushPlayer.DisposeCount);
        Assert.Equal(1, output.DisposeCount);
    }

    [Fact]
    public void EveryModeFailingReportsTheLastErrorAndKeepsCallerOwnership()
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint { MixChannels = 6 };
        output.EventPlayer.InitError = new InvalidOperationException("Event sync rejected");
        output.PushPlayer.InitError = new InvalidOperationException("Push rejected");
        output.PushPlayer.FailDispose = true;

        var error = Assert.Throws<InvalidOperationException>(() => engine.AddOutput(output));
        engine.Stop();

        Assert.Same(output.PushPlayer.InitError, error);
        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(1, output.PushPlayer.DisposeCount);
        Assert.Equal(0, output.DisposeCount);
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(30, false)]
    public void ShortEnginePeriodsAreTriedOnlyForLowPresetsAndFallBack(int latencyMs, bool tried)
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint();
        output.LowLatencyPlayer.InitError = new NotSupportedException("No short period");

        engine.AddOutput(output, latencyMs);

        Assert.Equal(tried ? 1 : 0, output.LowLatencyPlayer.DisposeCount);
        Assert.Equal(PlaybackState.Playing, output.EventPlayer.PlaybackState);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(8)]
    public void OutputTakesTheDeviceChannelCount(int channels)
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint { MixChannels = channels };

        engine.AddOutput(output);

        Assert.Equal(channels, output.EventPlayer.OutputWaveFormat.Channels);
    }

    [Fact]
    public void RunningDryRebuildsTheCushionBeforePlayingAgain()
    {
        var output = new FakeEndpoint();
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        using var channel = new OutputChannel(output, format, 30);
        void Capture(int ms)
        {
            var samples = Enumerable.Repeat(0.5f, 48 * ms * 2).ToArray();
            var bytes = new byte[samples.Length * sizeof(float)];
            Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            channel.Write(bytes, bytes.Length);
        }

        Capture(40);
        Assert.Contains(Enumerable.Range(0, 3), _ => output.EventPlayer.PullPeak() > 0);
        for (int i = 0; i < 10; i++) output.EventPlayer.PullPeak();

        Capture(5);
        Assert.Equal(0, output.EventPlayer.PullPeak()); // Too little to start on.
        Capture(60);
        Assert.Contains(Enumerable.Range(0, 5), _ => output.EventPlayer.PullPeak() > 0);
    }

    [Fact]
    public void PlayFailureDetachesAndReleasesClientEvenIfStopThrows()
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint();
        var failure = new InvalidOperationException("Play failed");
        output.EventPlayer.OnPlay = () => throw failure;
        output.EventPlayer.OnStop = () => throw new InvalidOperationException("Stop failed");

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => engine.AddOutput(output)));
        output.Dispose();
        engine.Stop();

        Assert.False(output.EventPlayer.HasHandler);
        Assert.Equal(1, output.EventPlayer.StopCount);
        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(0, output.PushPlayer.DisposeCount);
        Assert.Equal(1, output.DisposeCount);
    }
}
