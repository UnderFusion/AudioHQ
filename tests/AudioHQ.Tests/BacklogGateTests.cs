using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class BacklogGateTests
{
    private const int Rate = 48000;
    private const int Pull = 480; // 10 ms

    private static BacklogGate Create(List<string>? notices = null)
    {
        var gate = new BacklogGate(Rate, 0.060, notices is null ? null : notices.Add);
        gate.Configure(0.015, 0.010);
        return gate;
    }

    // One second of steady playback.
    private static void Play(BacklogGate gate)
    {
        for (int i = 0; i < 100; i++) gate.Hold(0.02, Pull);
    }

    [Fact]
    public void WaitsForACushionBeforeTheFirstSound()
    {
        var gate = Create();
        Assert.True(gate.Hold(0, Pull));
        Assert.True(gate.Hold(0.010, Pull));
        Assert.False(gate.Hold(0.020, Pull));
        Assert.False(gate.Hold(0.001, Pull)); // Once running, only an underrun stops it.
    }

    [Fact]
    public void OneLargePacketStillWaitsOutTheMargin()
    {
        var gate = Create();
        Assert.True(gate.Hold(0.060, Pull));
        Assert.False(gate.Hold(0.060, Pull));
    }

    [Fact]
    public void JitterRaisesTheTargetUpToItsLimit()
    {
        var notices = new List<string>();
        var gate = Create(notices);
        Play(gate);
        for (int i = 0; i < 50; i++)
        {
            gate.NoteUnderrun();
            Assert.True(gate.Hold(0, Pull));
            for (int n = 0; n < 20 && gate.Hold(0.5, Pull); n++) { }
        }
        Assert.Equal(0.075, gate.Target, 6);
        Assert.Equal(12, notices.Count);
    }

    [Fact]
    public void AGapRightAfterTheStartDoesNotCostLatency()
    {
        var gate = Create();
        while (gate.Hold(0.02, Pull)) { }
        gate.NoteUnderrun();
        Assert.True(gate.Hold(0, Pull));
        gate.Hold(0.02, Pull);
        Assert.Equal(0.015, gate.Target, 6);
    }

    [Fact]
    public void APausedSourceDoesNotCostLatency()
    {
        var gate = Create();
        Play(gate);
        gate.NoteUnderrun();
        for (int i = 0; i < 100; i++) Assert.True(gate.Hold(0, Pull)); // one second of nothing
        gate.Hold(0.02, Pull);
        Assert.Equal(0.015, gate.Target, 6);
    }

    [Fact]
    public void StaleAudioIsSkippedInOneStep()
    {
        var source = new ArraySource(new float[48000 * 4]);
        double backlog = 0.2;
        string? notice = null;
        var resampler = new AdaptiveResampler(source, Rate, () => backlog, 0.015, 0, text => notice = text);
        var buffer = new float[Pull * 2];

        for (int i = 0; i < 25 && notice is null; i++) resampler.Read(buffer, 0, buffer.Length);

        Assert.Equal("skipped 185ms of stale audio", notice);
    }

    [Fact]
    public void ABurstySourceIsNotMistakenForStaleAudio()
    {
        var source = new ArraySource(new float[48000 * 4]);
        int pull = 0;
        string? notice = null;
        // 100 ms packets: the backlog peaks far above the target but always comes back down.
        var resampler = new AdaptiveResampler(source, Rate, () => 0.115 - pull++ % 10 * 0.010, 0.015, 0, text => notice = text);
        var buffer = new float[Pull * 2];

        for (int i = 0; i < 200; i++) resampler.Read(buffer, 0, buffer.Length);

        Assert.Null(notice);
    }
}
