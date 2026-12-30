using System;
using System.Collections.Generic;
using System.Linq;

namespace AudioHQ.App.ViewModels;

/// <summary>Tracks source failures and stable Windows defaults independently of WASAPI and the UI.</summary>
public sealed class SourceRecoveryPolicy
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private const int FollowDefaultStableTicks = 2;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, long> _failedAt = new();
    private string? _pendingDefaultId;
    private int _pendingDefaultTicks;

    public SourceRecoveryPolicy(TimeProvider clock) => _clock = clock;

    /// <summary>A healthy capture can move back to a preferred device immediately. Only watchdog
    /// ticks count towards following the system default, even during a burst of device events.</summary>
    public string? GetSwitchTarget(
        IReadOnlyList<string> presentIds,
        string? preferredId,
        string capturedId,
        Func<string?> defaultId,
        bool watchdogTick)
    {
        ExpireFailures(presentIds);
        if (preferredId is not null)
        {
            ResetDefault();
            return SourceSelectionRules.ShouldSwitchToPreferred(preferredId, capturedId, _failedAt.Keys, presentIds)
                ? preferredId : null;
        }

        if (!watchdogTick && _pendingDefaultId is null) return null;
        string? current = defaultId();
        if (!SourceSelectionRules.ShouldFollowDefault(null, current, capturedId, _failedAt.Keys, presentIds))
        {
            ResetDefault();
            return null;
        }

        if (current != _pendingDefaultId) ResetDefault();
        if (!watchdogTick) return null;
        _pendingDefaultId = current;
        return ++_pendingDefaultTicks >= FollowDefaultStableTicks ? current : null;
    }

    /// <summary>Start the first working candidate and remember every failure, including fallbacks.</summary>
    public string? TryStart(
        IReadOnlyList<string> presentIds,
        string? targetId,
        string? lastWorkingId,
        Func<string?> defaultId,
        Func<string, bool> start)
    {
        ResetDefault();
        ExpireFailures(presentIds);
        foreach (var id in SourceSelectionRules.Candidates(presentIds, targetId, lastWorkingId, defaultId, _failedAt.Keys))
        {
            if (start(id)) return id;
            _failedAt[id] = _clock.GetTimestamp();
        }
        return null;
    }

    public void AllowRetry(string id) => _failedAt.Remove(id);

    public void Reset()
    {
        _failedAt.Clear();
        ResetDefault();
    }

    private void ResetDefault()
    {
        _pendingDefaultId = null;
        _pendingDefaultTicks = 0;
    }

    private void ExpireFailures(IReadOnlyList<string> presentIds)
    {
        if (_failedAt.Count == 0) return;
        long now = _clock.GetTimestamp();
        foreach (var (id, failed) in _failedAt)
            if (!presentIds.Contains(id) || _clock.GetElapsedTime(failed, now) >= RetryDelay)
                _failedAt.Remove(id);
    }
}
