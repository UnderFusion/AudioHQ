using System;
using System.Windows;
using System.Windows.Controls;

namespace AudioHQ.App;

/// <summary>
/// Places marks beside a vertical fader where its thumb centre would be, so labels and the unity
/// line stay on their value at any fader height. Give it the fader's own margin.
/// </summary>
public sealed class FaderScale : Panel
{
    /// <summary>Position on the fader's travel: 0 is the top, 1 the bottom.</summary>
    public static readonly DependencyProperty AtProperty = DependencyProperty.RegisterAttached(
        "At", typeof(double), typeof(FaderScale),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static double GetAt(DependencyObject element) => (double)element.GetValue(AtProperty);
    public static void SetAt(DependencyObject element, double value) => element.SetValue(AtProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
        }
        return new Size(width, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double thumb = ThemeResources.Size("Fader.ThumbHeight");
        double travel = Math.Max(0, finalSize.Height - thumb);
        foreach (UIElement child in InternalChildren)
        {
            double centre = thumb / 2 + GetAt(child) * travel;
            child.Arrange(new Rect(0, centre - child.DesiredSize.Height / 2, finalSize.Width, child.DesiredSize.Height));
        }
        return finalSize;
    }
}
