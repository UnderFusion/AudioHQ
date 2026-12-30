using AudioHQ.App.ViewModels;

namespace AudioHQ.Tests;

internal sealed class RetryClock : TimeProvider
{
    public long Seconds { get; set; }
    public override long TimestampFrequency => 1;
    public override long GetTimestamp() => Seconds;
}

public sealed class ChannelRetryBudgetTests
{
    [Fact]
    public void TryConsume_AllowsThreeNormalAttempts()
    {
        var budget = new ChannelRetryBudget();

        Assert.True(budget.TryConsume(force: false));
        Assert.True(budget.TryConsume(force: false));
        Assert.True(budget.TryConsume(force: false));
        Assert.False(budget.TryConsume(force: false));
    }

    [Fact]
    public void Reset_RestoresNormalAttempts()
    {
        var budget = new ChannelRetryBudget();
        budget.TryConsume(force: false);
        budget.TryConsume(force: false);
        budget.TryConsume(force: false);
        budget.TryConsume(force: false);

        budget.Reset();

        Assert.True(budget.TryConsume(force: false));
    }

    [Fact]
    public void Force_DoesNotConsumeNormalBudget()
    {
        var budget = new ChannelRetryBudget();

        Assert.True(budget.TryConsume(force: true));
        Assert.True(budget.TryConsume(force: true));
        Assert.True(budget.TryConsume(force: false));
        Assert.True(budget.TryConsume(force: false));
        Assert.True(budget.TryConsume(force: false));
        Assert.False(budget.TryConsume(force: false));
    }

    [Fact]
    public void ExhaustedBudget_AllowsOneProbePerCooldownWithoutAReconnect()
    {
        var clock = new RetryClock();
        var budget = new ChannelRetryBudget(clock);
        for (int i = 0; i < 3; i++) Assert.True(budget.TryConsume(force: false));

        clock.Seconds = 29;
        Assert.False(budget.TryConsume(force: false));
        Assert.True(budget.TryConsume(force: true));
        clock.Seconds = 30;
        Assert.True(budget.TryConsume(force: false));
        Assert.False(budget.TryConsume(force: false));
        clock.Seconds = 60;
        Assert.True(budget.TryConsume(force: false));
        Assert.False(budget.TryConsume(force: false));
    }
}
