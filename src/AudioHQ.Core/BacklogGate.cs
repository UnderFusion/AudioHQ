namespace AudioHQ.Core;

/// <summary>
/// Decides how much audio waits in front of an output. After a gap it holds playback until a
/// safe cushion exists, which gives one clean pause instead of a run of crackles. The cushion
/// starts at the smallest useful size and grows only if this particular source or device
/// proves too jittery for it, so a steady setup never pays for a wireless one.
/// Used by the render thread only.
/// </summary>
internal sealed class BacklogGate(int sampleRate, double maxGrowthSeconds, Action<string>? notice = null)
{
    private double _base;
    private double _growth;
    private double _pull;
    private bool _holding = true;
    private bool _starved;
    private long _silentFrames;
    private long _heldFrames;
    private long _playedFrames;

    /// <summary>Backlog wanted right before a pull, in seconds.</summary>
    public double Target => _base + _growth;

    /// <param name="targetSeconds">Wanted backlog before each pull.</param>
    /// <param name="pullSeconds">How much the device takes per pull.</param>
    public void Configure(double targetSeconds, double pullSeconds)
    {
        _base = targetSeconds;
        _pull = pullSeconds;
    }

    /// <summary>True while this pull should play silence and leave the backlog alone.</summary>
    public bool Hold(double fillSeconds, int frames)
    {
        if (!_holding)
        {
            _playedFrames += frames;
            return false;
        }
        if (fillSeconds <= 0)
        {
            _silentFrames += frames;
            return true;
        }
        if (_starved)
        {
            _starved = false;
            // A long silence is just the source having nothing to play, and a gap right after
            // the start is just the device filling its own queue.
            if (_silentFrames < EngineTunables.JitterGapSeconds * sampleRate
                && _playedFrames >= EngineTunables.JitterSettleSeconds * sampleRate) Grow();
        }
        // The amount alone is not enough: one large packet meets it at once, yet runs dry
        // exactly when the next one is due. Waiting out the margin moves that moment.
        if (fillSeconds >= Target && _heldFrames >= (Target - _pull) * sampleRate)
        {
            _holding = false;
            return false;
        }
        _heldFrames += frames;
        return true;
    }

    /// <summary>The device wanted more than was available.</summary>
    public void NoteUnderrun()
    {
        _holding = _starved = true;
        _silentFrames = _heldFrames = 0;
    }

    private void Grow()
    {
        if (_growth > maxGrowthSeconds - 1e-6) return; // Repeated additions round.
        _growth = Math.Min(_growth + EngineTunables.JitterGrowthMs / 1000, maxGrowthSeconds);
        notice?.Invoke($"ran dry, cushion raised to {Target * 1000:0}ms");
    }
}
