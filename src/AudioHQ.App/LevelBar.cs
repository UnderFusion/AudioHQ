using System;
using System.Windows;
using System.Windows.Media;

namespace AudioHQ.App;

/// <summary>
/// Thin vertical level meter. Draws itself instead of using a templated control, because it
/// repaints many times per second on every strip.
/// </summary>
public sealed class LevelBar : FrameworkElement
{
    // Fractions of the bar on the MeterBallistics scale: about -9 dB and -2 dB.
    private const double HotFrom = 0.83;
    private const double PeakFrom = 0.96;

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Bar height, 0-1.</summary>
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (ActualHeight <= 0) return;
        Segment(0, 1, "Brush.Control");
        Segment(0, Math.Min(Level, HotFrom), "Brush.AccentPositive");
        Segment(HotFrom, Math.Min(Level, PeakFrom), "Brush.FaderAmber");
        Segment(PeakFrom, Math.Min(Level, 1), "Brush.FaderRed");

        void Segment(double from, double to, string brush)
        {
            if (to <= from) return;
            drawingContext.DrawRectangle(ThemeResources.Brush(brush), null,
                new Rect(0, (1 - to) * ActualHeight, ActualWidth, (to - from) * ActualHeight));
        }
    }
}
