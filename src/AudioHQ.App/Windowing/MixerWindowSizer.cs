using System;
using System.Windows;

namespace AudioHQ.App;

/// <summary>
/// Sizing rules of the main window. Until the user drags a side edge, the window is exactly as
/// wide as its strips. After that the chosen width stays: the strips widen to fill it, or scroll
/// when they do not fit, and the app mixer panel still adds its own width when it opens.
/// </summary>
internal sealed class MixerWindowSizer
{
    private readonly MainWindow _window;
    private readonly double _minStrip = ThemeResources.Size("Strip.MinWidth");
    private readonly double _maxStrip = ThemeResources.Size("Strip.MaxWidth");
    private readonly double _addCard = ThemeResources.Size("Strip.AddWidth");
    private readonly double _gap = ThemeResources.Size("SpacingS");
    private readonly double _autoRowWidth = ThemeResources.Size("Strip.AutoRowWidth");
    private readonly double _minContent = ThemeResources.Size("Main.MinContentWidth");
    private bool _customWidth;
    private bool _customHeight;

    public MixerWindowSizer(MainWindow window, MixerSettings settings)
    {
        _window = window;
        _customHeight = settings.MainWindowHeight is not null;
        // A size saved on a larger monitor must not reach past this desktop.
        var desktop = WindowPositionPersistence.VirtualScreen;
        _window.Height = Math.Min(desktop.Height,
            settings.MainWindowHeight ?? ThemeResources.Size("Main.Height") + HeaderTheme.Gap);
        if (settings.MainWindowWidth is double width)
        {
            // Saved without the app mixer panel, which adds itself as soon as it is laid out.
            _customWidth = true;
            _window.SizeToContent = SizeToContent.Manual;
            _window.Width = Math.Min(desktop.Width, width);
        }
        _window.AppMixerRegion.SizeChanged += Region_SizeChanged;
        _window.StripArea.SizeChanged += (_, _) => UpdateStrips();
        _window.StateChanged += Window_StateChanged;
        UpdateStrips();
    }

    /// <summary>Width of one strip when the master and <paramref name="outputs"/> strips share the area.</summary>
    public static double StripWidth(double area, int outputs, double addCard, double gap, double min, double max)
    {
        double free = area - (addCard + gap) - outputs * gap;
        return Math.Clamp(Math.Floor(free / (outputs + 1)), min, max);
    }

    public void UserResized(bool widthChanged, bool heightChanged)
    {
        _customWidth |= widthChanged;
        _customHeight |= heightChanged;
        // Dragging only the bottom edge must not stop the window from following its strips.
        if (!_customWidth) _window.SizeToContent = SizeToContent.Width;
        UpdateStrips();
    }

    public void UpdateStrips()
    {
        if (_window.SizeToContent != SizeToContent.Manual)
        {
            _window.StripWidth = _minStrip;
            _window.StripScroller.MaxWidth = _autoRowWidth;
            return;
        }
        double area = _window.StripArea.ActualWidth;
        if (area <= 0) return;
        double strip = StripWidth(area, _window.StripItems.Items.Count, _addCard, _gap, _minStrip, _maxStrip);
        _window.StripWidth = strip;
        _window.StripScroller.MaxWidth = Math.Max(0, area - strip - _addCard - _gap);
    }

    /// <summary>The header look changed its height: move the edge instead of squeezing the faders.</summary>
    public void HeaderChanged(double delta)
    {
        if (_window.WindowState == WindowState.Normal) _window.Height += delta;
    }

    public void Save(MixerSettings settings)
    {
        var size = _window.WindowState == WindowState.Normal
            ? new Size(_window.ActualWidth, _window.ActualHeight)
            : _window.RestoreBounds.Size;
        if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return; // never shown
        settings.MainWindowWidth = _customWidth ? size.Width - _window.AppMixerRegion.ActualWidth : null;
        settings.MainWindowHeight = _customHeight ? size.Height : null;
    }

    private void Region_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        double delta = e.NewSize.Width - e.PreviousSize.Width;
        // Lower the limit before shrinking, or it would stop the window half way.
        if (delta < 0) _window.MinWidth = e.NewSize.Width + _minContent;
        if (_customWidth && _window.WindowState == WindowState.Normal) _window.Width += delta;
        _window.MinWidth = e.NewSize.Width + _minContent;
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        // Maximizing turns SizeToContent off for good; bring it back with the normal size.
        if (_window.WindowState == WindowState.Normal && !_customWidth)
            _window.SizeToContent = SizeToContent.Width;
        UpdateStrips();
    }
}
