using System.Runtime.InteropServices;
using AudioHQ.App.ViewModels;

namespace AudioHQ.Tests;

public sealed class SourceRecoveryPolicyTests
{
    private static readonly string[] Devices = { "first", "default", "working" };
    private readonly RetryClock _clock = new();

    [Fact]
    public void EmptySnapshot_NeverRestartsVanishedIdsOrReadsDefault()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        Assert.Null(policy.TryStart(Array.Empty<string>(), "preferred", "stale", UnexpectedLookup,
            _ => throw new InvalidOperationException("No device can be started.")));
    }

    [Fact]
    public void Recovery_TriesEachIdOnceAndSkipsAllFailuresUntilCooldownExpires()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        var attempts = new List<string>();
        string? Recover() => policy.TryStart(Devices, "working", null, () => "default", id =>
        {
            attempts.Add(id);
            return false;
        });

        Assert.Null(Recover());
        Assert.Equal(new[] { "working", "default", "first" }, attempts);
        attempts.Clear();
        _clock.Seconds = 29;
        Assert.Null(Recover());
        Assert.Empty(attempts);
        _clock.Seconds = 30;
        Assert.Null(Recover());
        Assert.Equal(new[] { "working", "default", "first" }, attempts);
    }

    [Fact]
    public void FailedPreference_CannotSneakBackAsDefaultOrFirstDevice()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        var attempts = new List<string>();
        string? Recover() => policy.TryStart(Devices, "first", null, () => "first", id =>
        {
            attempts.Add(id);
            return id != "first";
        });

        Assert.Equal("default", Recover());
        Assert.Equal("default", Recover());
        Assert.Equal(new[] { "first", "default", "default" }, attempts);
        Assert.Null(policy.GetSwitchTarget(Devices, "first", "default", UnexpectedLookup, true));
        _clock.Seconds = 30;
        Assert.Equal("first", policy.GetSwitchTarget(Devices, "first", "default", UnexpectedLookup, true));
    }

    [Fact]
    public void FailedDefault_RestoresLastWorkingSourceAndNeedsTwoFreshTicksAfterCooldown()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        string? Tick() => policy.GetSwitchTarget(Devices, null, "working", () => "default", true);
        Assert.Null(Tick());
        Assert.Equal("default", Tick());

        var attempts = new List<string>();
        var result = policy.TryStart(Devices, "default", "working", UnexpectedLookup, id =>
        {
            attempts.Add(id);
            return id == "working";
        });
        Assert.Equal("working", result);
        Assert.Equal(new[] { "default", "working" }, attempts);
        Assert.Null(Tick());
        Assert.Null(Tick());
        _clock.Seconds = 30;
        Assert.Null(Tick());
        Assert.Equal("default", Tick());
    }

    [Fact]
    public void CachedWatchdog_StillRetriesWhenOnlyTheFailedSourceIsPresent()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        string[] cached = { "preferred" };
        int attempts = 0;
        string? Recover() => policy.TryStart(cached, "preferred", null, UnexpectedLookup, _ => ++attempts == 2);

        Assert.Null(Recover());
        Assert.Null(Recover());
        Assert.Equal(1, attempts);
        _clock.Seconds = 30;
        Assert.Equal("preferred", Recover());
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void DeviceNotifications_NeverAdvanceDefaultTicksAndCanInvalidatePendingDefault()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        string? Check(bool tick, string? id = "default") =>
            policy.GetSwitchTarget(Devices, null, "working", () => id, tick);

        Assert.Null(Check(false));
        Assert.Null(Check(true));
        Assert.Null(Check(false));
        Assert.Null(Check(false, "first"));
        Assert.Null(Check(true));
        Assert.Null(Check(true, null));
        Assert.Null(Check(true));
        Assert.Null(Check(false));
        Assert.Equal("default", Check(true));
    }

    [Fact]
    public void Reconnect_ExplicitPickAndResume_ReleaseSuppressionImmediately()
    {
        var policy = new SourceRecoveryPolicy(_clock);
        void Fail() => Assert.Equal("working",
            policy.TryStart(Devices, "first", "working", UnexpectedLookup, id => id == "working"));
        string? Notification() => policy.GetSwitchTarget(Devices, "first", "working", UnexpectedLookup, false);

        Fail();
        Assert.Null(Notification());
        Assert.Null(policy.GetSwitchTarget(new[] { "working" }, "first", "working", UnexpectedLookup, false));
        Assert.Equal("first", Notification());
        Fail();
        policy.AllowRetry("first");
        Assert.Equal("first", Notification());
        Fail();
        policy.Reset();
        Assert.Equal("first", Notification());
    }

    [Theory]
    [InlineData(null, "Pick a different source.")]
    [InlineData("Speakers", "Using 'Speakers'.")]
    public void ExclusiveMode_RemainsVisibleEvenWithAFallback(string? fallback, string action)
    {
        var error = new COMException("driver", unchecked((int)0x8889000A));
        var failure = new SourceCaptureFailure("Headset", error);
        Assert.Equal($"Cannot capture 'Headset': locked in exclusive mode by another app. {action}",
            failure.Status(fallback));
    }

    private static string? UnexpectedLookup() => throw new InvalidOperationException("Unexpected default lookup");
}
