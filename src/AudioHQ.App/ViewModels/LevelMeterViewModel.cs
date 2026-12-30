using System;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>One strip's meter bar. Fed by <see cref="PlaybackToolsViewModel"/>, never persisted.</summary>
/// <param name="source">The live signal, or null while the strip is off.</param>
public sealed class LevelMeterViewModel(Func<LevelMeter?> source) : ViewModelBase
{
    // About two pixels. Smaller moves are invisible but would still repaint the strip.
    private const double Step = 1 / 80.0;

    private double _level;
    private double _shown;

    /// <summary>Bar height, 0-1, in visible steps.</summary>
    public double Level
    {
        get => _shown;
        private set { if (_shown == value) return; _shown = value; OnPropertyChanged(); }
    }

    public void Update(double seconds)
    {
        _level = MeterBallistics.Next(_level, source()?.Take() ?? 0, seconds);
        Level = Math.Round(_level / Step) * Step;
    }

    public void Clear() => Level = _level = 0;
}
