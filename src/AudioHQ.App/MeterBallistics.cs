using System;

namespace AudioHQ.App;

/// <summary>
/// Turns raw peaks into a calm bar: a decibel scale (equal steps look equally loud), an
/// instant rise and a steady fall. Pure, so the feel of the meter can be tested.
/// </summary>
public static class MeterBallistics
{
    /// <summary>Quietest level that still lights the bar.</summary>
    public const double FloorDb = -54;

    /// <summary>Full bar to empty takes about a second.</summary>
    private const double FallPerSecond = 1.1;

    /// <param name="shown">Current bar height, 0-1.</param>
    /// <param name="peak">Linear peak since the last frame.</param>
    /// <param name="seconds">Time since the last frame.</param>
    public static double Next(double shown, float peak, double seconds) =>
        Math.Max(Scale(peak), Math.Max(0, shown - FallPerSecond * seconds));

    /// <summary>Linear peak to bar height.</summary>
    public static double Scale(float peak) => peak <= 0
        ? 0
        : Math.Clamp(1 - 20 * Math.Log10(peak) / FloorDb, 0, 1);
}
