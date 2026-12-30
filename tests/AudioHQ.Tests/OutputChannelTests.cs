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
    public void BothModesFailingPreservesMismatchCauseAndCallerOwnership()
    {
        using var engine = new MirrorEngine();
        engine.Start(new FakeEndpoint());
        var output = new FakeEndpoint { MixChannels = 6 };
        output.EventPlayer.InitError = new InvalidOperationException("Event sync rejected");
        output.PushPlayer.InitError = new InvalidOperationException("Push rejected");
        output.PushPlayer.FailDispose = true;

        var error = Assert.Throws<ChannelCountMismatchException>(() => engine.AddOutput(output));
        engine.Stop();

        Assert.Equal(2, error.SourceChannels);
        Assert.Equal(6, error.DeviceChannels);
        Assert.Same(output.PushPlayer.InitError, error.InnerException);
        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(1, output.PushPlayer.DisposeCount);
        Assert.Equal(0, output.DisposeCount);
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
