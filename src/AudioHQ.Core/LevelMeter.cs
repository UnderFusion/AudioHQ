namespace AudioHQ.Core;

/// <summary>
/// Peak level handed from an audio thread to the UI. The audio side publishes one peak per
/// block and never waits. The reader takes the highest peak since its last look, so a short
/// hit between two UI frames still shows.
/// </summary>
public sealed class LevelMeter
{
    private float _peak;

    internal void Report(float peak)
    {
        // Losing a race against Take only shows this block's peak one UI frame later.
        if (peak > Volatile.Read(ref _peak)) Volatile.Write(ref _peak, peak);
    }

    /// <summary>Highest linear peak (1 = full scale) since the previous call.</summary>
    public float Take() => Interlocked.Exchange(ref _peak, 0);
}
