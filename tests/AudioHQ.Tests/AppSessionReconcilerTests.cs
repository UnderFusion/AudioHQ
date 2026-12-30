using System.Linq;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

/// <summary>
/// The per-app mixer's reconcile rules against plain fakes - no live WASAPI sessions.
/// These decide which apps get a row, so the filters (self, System Sounds), the one-row-
/// per-app dedup and the update/drop/append split all have to hold for every refresh.
/// </summary>
public sealed class AppSessionReconcilerTests
{
    private const int SelfPid = 42;

    private sealed record FakeSession(
        string AppKey,
        string FriendlyName,
        uint ProcessId = 100,
        bool IsSystemSounds = false) : IAppSessionInfo;

    private static AppSessionReconciler.Result<FakeSession> Reconcile(
        FakeSession[] sessions, params string[] existingKeys) =>
        AppSessionReconciler.Reconcile(sessions, existingKeys.ToHashSet(), SelfPid);

    [Fact]
    public void Reconcile_ExcludesTheHostAppItself()
    {
        // AudioHQ always appears in the session list; a row for it would be circular.
        var result = Reconcile(new[]
        {
            new FakeSession("exe:SELF", "AudioHQ", ProcessId: SelfPid),
            new FakeSession("exe:GAME", "Game"),
        });

        var only = Assert.Single(result.Current);
        Assert.Equal("exe:GAME", only.Key);
    }

    [Fact]
    public void Reconcile_ExcludesSystemSounds()
    {
        var result = Reconcile(new[]
        {
            new FakeSession("system-sounds", "System sounds", IsSystemSounds: true),
            new FakeSession("exe:GAME", "Game"),
        });

        var only = Assert.Single(result.Current);
        Assert.Equal("exe:GAME", only.Key);
    }

    [Fact]
    public void Reconcile_CollapsesAnAppsManySessionsIntoOneRow_FirstWins()
    {
        // A browser exposes one session per tab/process; the panel shows one row per app.
        var first = new FakeSession("exe:BROWSER", "Browser", ProcessId: 200);
        var second = new FakeSession("exe:BROWSER", "Browser", ProcessId: 201);

        var result = Reconcile(new[] { first, second });

        var only = Assert.Single(result.Current);
        Assert.Same(first, only.Value);
        Assert.Single(result.Added);
    }

    [Fact]
    public void Reconcile_CollapsesSessionsFromTheSameProcess_IntoOneRow()
    {
        // One process can expose several WASAPI sessions (same pid); still one row.
        var first = new FakeSession("exe:GAME", "Game", ProcessId: 300);
        var second = new FakeSession("exe:GAME", "Game", ProcessId: 300);

        var result = Reconcile(new[] { first, second });

        var only = Assert.Single(result.Current);
        Assert.Same(first, only.Value);
        Assert.Single(result.Added);
    }

    [Fact]
    public void Reconcile_OrdersAddedRowsByName()
    {
        var result = Reconcile(new[]
        {
            new FakeSession("exe:Z", "zulu"),
            new FakeSession("exe:A", "Alpha"),
            new FakeSession("exe:M", "Mike"),
        });

        Assert.Equal(new[] { "Alpha", "Mike", "zulu" }, result.Added.Select(s => s.FriendlyName));
    }

    [Fact]
    public void Reconcile_NeverReAddsAnExistingRow()
    {
        var result = Reconcile(new[] { new FakeSession("exe:GAME", "Game") }, "exe:GAME");

        Assert.Empty(result.Added);
        Assert.True(result.Current.ContainsKey("exe:GAME"));
    }

    [Fact]
    public void Reconcile_WithDuplicateExistingKeys_AddsNothing()
    {
        var result = Reconcile(
            new[] { new FakeSession("exe:GAME", "Game") },
            "exe:GAME", "exe:GAME", "exe:GAME");

        Assert.Empty(result.Added);
        Assert.Single(result.Current);
    }

    [Fact]
    public void Reconcile_SkipsSessionWithEmptyAppKey()
    {
        // A session without an identity cannot be matched to a row; it must not throw.
        var result = Reconcile(new[]
        {
            new FakeSession("", "No identity"),
            new FakeSession("exe:GAME", "Game"),
        });

        var only = Assert.Single(result.Current);
        Assert.Equal("exe:GAME", only.Key);
    }

    [Fact]
    public void Reconcile_WhenHostAppIsFiltered_TheAppsOtherSessionStillGetsARow()
    {
        // The self filter must not claim the shared app identity for the host's session.
        var host = new FakeSession("exe:SHARED", "AudioHQ", ProcessId: SelfPid);
        var other = new FakeSession("exe:SHARED", "Shared", ProcessId: 500);

        var result = Reconcile(new[] { host, other });

        var only = Assert.Single(result.Current);
        Assert.Same(other, only.Value);
    }
}
