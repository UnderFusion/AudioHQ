using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class MirrorEngineTests
{
    [Fact]
    public void RefusesToOpenSourceAsOutputWithoutTakingOwnership()
    {
        using var engine = new MirrorEngine();
        using var duplicate = new FakeEndpoint("source");
        engine.Start(new FakeEndpoint("SOURCE"));
        Assert.Throws<ArgumentException>(() => engine.AddOutput(duplicate));
        Assert.Equal(0, duplicate.DisposeCount);
    }

    [Fact]
    public void RestoredMuteAppliesToTheFirstPacket()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();
        var output = new FakeEndpoint();
        engine.Start(source);
        var channel = engine.AddOutput(output, gain: 1.5f, muted: true);
        source.Capture.CopyPacket(0.5f)();
        Assert.True(channel.Muted);
        Assert.Equal(1.5f, channel.Gain);
        Assert.Equal(0f, output.EventPlayer.PullSample());
    }

    [Fact]
    public void CaptureOpenFailureLeavesNoSourceForStopToRelease()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint { OpenError = new InvalidOperationException("Open failed") };

        Assert.Same(source.OpenError, Assert.Throws<InvalidOperationException>(() => engine.Start(source)));
        source.Dispose();
        engine.Stop();

        Assert.Equal(1, source.DisposeCount);
        Assert.Null(engine.Source);
        Assert.Null(engine.SourceId);
        Assert.False(engine.IsCapturing);
    }

    [Fact]
    public void FailedRestartClosesBothClientsButLeavesNewSourceWithCaller()
    {
        using var engine = new MirrorEngine();
        var previous = new FakeEndpoint("old");
        var source = new FakeEndpoint("new");
        engine.Start(previous);
        var failure = new InvalidOperationException("Start failed");
        source.Capture.OnStart = () => throw failure;
        source.Capture.FailCleanup = true;

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => engine.Start(source)));
        engine.Stop();

        Assert.False(engine.IsCapturing);
        Assert.Null(engine.Source);
        Assert.Null(engine.SourceId);
        Assert.Equal(1, previous.DisposeCount);
        Assert.Equal(1, previous.Capture.DisposeCount);
        Assert.False(source.Capture.HasHandlers);
        Assert.Equal(1, source.Capture.StopCount);
        Assert.Equal(1, source.Capture.DisposeCount);
        Assert.Equal(0, source.DisposeCount);
        source.Dispose();
        engine.Start(new FakeEndpoint("retry"));
        Assert.True(engine.IsCapturing);
        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public void StopInsideStartIsNeverPublishedAsLive()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();
        var failure = new InvalidOperationException("Lost during startup");
        source.Capture.OnStart = () => source.Capture.CopyStop()(failure);
        int notifications = 0;
        engine.SourceLost += _ => notifications++;

        var error = Assert.Throws<InvalidOperationException>(() => engine.Start(source));

        Assert.Same(failure, error.InnerException);
        Assert.False(engine.IsCapturing);
        Assert.Null(engine.SourceId);
        Assert.Equal(0, notifications);
        Assert.Equal(1, source.Capture.DisposeCount);
        Assert.Equal(0, source.DisposeCount);
    }

    [Fact]
    public void CopiedCallbacksCannotStopOrFeedAReplacementWithTheSameId()
    {
        using var engine = new MirrorEngine();
        var old = new FakeEndpoint("same-id");
        var current = new FakeEndpoint("same-id");
        var output = new FakeEndpoint();
        var losses = new List<Exception?>();
        engine.SourceLost += losses.Add;
        engine.Start(old);
        var staleStop = old.Capture.CopyStop();
        var stalePacket = old.Capture.CopyPacket(0.25f);

        engine.Start(current);
        engine.AddOutput(output);
        staleStop(null);
        stalePacket();
        current.Capture.CopyPacket(0.5f)();

        Assert.Empty(losses);
        Assert.True(engine.IsCapturing);
        Assert.Equal(0.5f, output.EventPlayer.PullSample());

        var stop = current.Capture.CopyStop();
        var failure = new InvalidOperationException("Lost");
        stop(failure);
        stop(null);
        Assert.Same(failure, Assert.Single(losses));
        Assert.False(engine.IsCapturing);
        Assert.Equal(current.Id, engine.SourceId);
        Assert.Throws<InvalidOperationException>(() => engine.AddOutput(new FakeEndpoint()));
        engine.Stop();
        Assert.Equal(1, current.DisposeCount);
        Assert.Equal(1, output.DisposeCount);
    }

    [Fact]
    public void CaptureLossDuringAddReleasesOnlyTheNewPlayer()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();
        var output = new FakeEndpoint();
        engine.Start(source);
        output.EventPlayer.OnPlay = () => source.Capture.CopyStop()(null);

        Assert.Throws<InvalidOperationException>(() => engine.AddOutput(output));
        engine.Stop();

        Assert.False(output.EventPlayer.HasHandler);
        Assert.Equal(1, output.EventPlayer.StopCount);
        Assert.Equal(1, output.EventPlayer.DisposeCount);
        Assert.Equal(0, output.DisposeCount);
    }

    [Fact]
    public void FailedCleanupDoesNotSkipOtherReleasesOrDoubleReleaseRemovedChannels()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();
        var first = new FakeEndpoint();
        var second = new FakeEndpoint();
        source.Capture.FailCleanup = true;
        first.EventPlayer.OnStop = () => throw new InvalidOperationException("Stop failed");
        first.EventPlayer.FailDispose = true;
        engine.Start(source);
        var channel = engine.AddOutput(first);
        engine.AddOutput(second);

        engine.Stop();
        engine.RemoveOutput(channel);
        channel.Dispose();
        engine.Stop();

        Assert.False(source.Capture.HasHandlers);
        Assert.Equal(1, source.Capture.DisposeCount);
        Assert.Equal(1, source.DisposeCount);
        Assert.False(first.EventPlayer.HasHandler);
        Assert.Equal(1, first.EventPlayer.StopCount);
        Assert.Equal(1, first.EventPlayer.DisposeCount);
        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, second.DisposeCount);
    }

    [Fact]
    public async Task StopWaitsForStartToFinish()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();

        await Overlap(pause => source.Capture.OnStart = pause,
            () => engine.Start(source), engine.Stop);

        Assert.False(engine.IsCapturing);
        Assert.Null(engine.SourceId);
        Assert.Equal(1, source.DisposeCount);
        Assert.Equal(1, source.Capture.DisposeCount);
    }

    [Fact]
    public async Task OpeningPlayerSerializesStopButDoesNotBlockAudioToExistingOutput()
    {
        using var engine = new MirrorEngine();
        var source = new FakeEndpoint();
        var first = new FakeEndpoint();
        var second = new FakeEndpoint();
        engine.Start(source);
        engine.AddOutput(first);

        await Overlap(pause => second.EventPlayer.OnPlay = pause,
            () => engine.AddOutput(second), engine.Stop, () =>
            {
                source.Capture.CopyPacket(0.25f)();
                Assert.Equal(0.25f, first.EventPlayer.PullSample());
            });

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, second.DisposeCount);
        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task RestartWaitsForRemovalToFinish()
    {
        using var engine = new MirrorEngine();
        var output = new FakeEndpoint();
        engine.Start(new FakeEndpoint("old"));
        var channel = engine.AddOutput(output);

        await Overlap(pause => output.EventPlayer.OnStop = pause,
            () => engine.RemoveOutput(channel), () => engine.Start(new FakeEndpoint("new")));

        Assert.Equal("new", engine.SourceId);
        engine.RemoveOutput(channel);
        Assert.Equal(1, output.DisposeCount);
    }

    // Block in the simulated driver, then issue the competing operation on another
    // thread. Timeouts only bound a deadlock. No sleeps or hardware timing required.
    private static async Task Overlap(Action<Action> installPause, Action first, Action second,
                                      Action? whileBlocked = null)
    {
        var timeout = TimeSpan.FromSeconds(10);
        using var resume = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var competing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        installPause(() =>
        {
            entered.SetResult();
            if (!resume.Wait(timeout)) throw new TimeoutException();
        });

        var opening = Task.Run(first);
        Task closing;
        try
        {
            await entered.Task.WaitAsync(timeout);
            closing = Task.Run(() =>
            {
                competing.SetResult();
                second();
            });
            await competing.Task.WaitAsync(timeout);
            whileBlocked?.Invoke();
            Assert.False(closing.IsCompleted);
        }
        finally
        {
            resume.Set();
        }
        await Task.WhenAll(opening, closing).WaitAsync(timeout);
    }
}
