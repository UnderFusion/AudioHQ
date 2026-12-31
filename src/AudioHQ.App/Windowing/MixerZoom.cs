using System;
using System.Windows;
using System.Windows.Media;

namespace AudioHQ.App;

/// <summary>
/// The full-screen view: a maximized main window shows the same mixer enlarged, as one centred
/// block, instead of stretching thin faders over the whole screen.
/// </summary>
internal sealed class MixerZoom
{
    private readonly MainWindow _window;
    private readonly double _viewHeight = ThemeResources.Size("Main.FullViewHeight");
    private readonly double _maxZoom = ThemeResources.Size("Main.FullMaxZoom");
    private readonly double _panelSpace = ThemeResources.Size("Main.FullPanelSpace");
    private readonly double _minContent = ThemeResources.Size("Main.MinContentWidth");
    private readonly double _minStrip = ThemeResources.Size("Strip.MinWidth");
    private readonly double _maxStrip = ThemeResources.Size("Strip.MaxWidth");
    private readonly double _gap = ThemeResources.Size("SpacingS");

    public MixerZoom(MainWindow window)
    {
        _window = window;
        _window.Stage.SizeChanged += (_, _) => Update();
        _window.AppMixerRegion.SizeChanged += (_, _) => Update();
        _window.StateChanged += (_, _) => Update();
    }

    /// <summary>
    /// How far a mixer that needs <paramref name="minWidth"/> can grow in the given space when it
    /// should look <paramref name="viewHeight"/> tall. Never shrinks.
    /// </summary>
    public static double Zoom(Size space, double viewHeight, double minWidth, double max) =>
        Math.Clamp(Math.Min(space.Height / viewHeight, space.Width / minWidth), 1, max);

    public void Update()
    {
        if (_window.WindowState == WindowState.Minimized) return; // keeps the view it comes back to
        if (_window.WindowState != WindowState.Maximized)
        {
            _window.Board.LayoutTransform = Transform.Identity;
            _window.Board.MaxWidth = double.PositiveInfinity;
            return;
        }

        int outputs = _window.StripItems.Items.Count;
        double Content(double strip) => _minContent + 2 * (strip - _minStrip) + (outputs - 1) * (strip + _gap);

        // Always leaves room for the app mixer, so opening it does not change the zoom.
        double zoom = Zoom(_window.Stage.RenderSize, _viewHeight, _panelSpace + Content(_minStrip), _maxZoom);
        _window.Board.LayoutTransform = new ScaleTransform(zoom, zoom);
        // A stretched element that hits its MaxWidth is centred: panel and strips stay together.
        _window.Board.MaxWidth = _window.AppMixerRegion.ActualWidth + Content(_maxStrip);
    }
}
