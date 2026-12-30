using System;

namespace AudioHQ.App.ViewModels;

/// <summary>Three quick attempts, then one probe per cooldown until activation succeeds.</summary>
public sealed class ChannelRetryBudget
{
    private const int MaxAutoRetries = 3;
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(30);
    private readonly TimeProvider _clock;
    private int _remaining = MaxAutoRetries;
    private long _lastAttempt;

    public ChannelRetryBudget() : this(TimeProvider.System) { }

    public ChannelRetryBudget(TimeProvider clock) => _clock = clock;

    public bool TryConsume(bool force)
    {
        if (force) return true;
        long now = _clock.GetTimestamp();
        if (_remaining > 0) _remaining--;
        else if (_clock.GetElapsedTime(_lastAttempt, now) < ProbeInterval) return false;
        _lastAttempt = now;
        return true;
    }

    public void Reset() => _remaining = MaxAutoRetries;
}
