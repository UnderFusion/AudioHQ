using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

/// <summary>
/// Host of the app mixer while it is detached from the main window. It is as tall as its rows, up
/// to ten of them; the user can make it shorter, or wider for longer app names.
/// </summary>
public sealed class AppMixerWindow : AppWindow
{
    private const double LayoutRoundingAllowance = 2;
    private const int MaximumVisibleRows = 10;
    private const double FallbackRowHeight = 72;
    private readonly ItemsControl _items;
    private readonly AppMixerViewModel _viewModel;
    private readonly double _minHeight = ThemeResources.Size("AppMixerDetachedMinHeight");
    private double _naturalHeight;
    private bool _wasUserResized;
    private bool _allowClose;

    public AppMixerWindow(
        Window owner,
        FrameworkElement mixer,
        ItemsControl items,
        AppMixerViewModel viewModel,
        Action attach)
    {
        Owner = owner;
        _items = items;
        _viewModel = viewModel;
        Title = "AudioHQ - Mixer";
        HeaderTitle = "Mixer";
        HeaderActions = AttachButton(attach);
        ShowInTaskbar = false;
        // Without a panel behind them the rows have to lift off the window themselves.
        Resources["Brush.AppRow"] = ThemeResources.Brush("Brush.SurfaceRaised");
        MinWidth = Width = ThemeResources.Size("AppMixerPanelWidth");
        MaxWidth = ThemeResources.Size("AppMixerDetachedMaxWidth");
        MaxHeight = AvailableHeight();
        SizeToContent = SizeToContent.Height;
        Content = mixer;

        Loaded += (_, _) =>
        {
            RecalculateNaturalHeight();
            WindowPlacement.LeftOfOwner(this);
        };
        owner.LocationChanged += OwnerMoved;
        owner.SizeChanged += OwnerMoved;
        viewModel.Apps.CollectionChanged += Apps_CollectionChanged;
        HeaderTheme.Changed += HeaderTheme_Changed;
    }

    private static Button AttachButton(Action attach)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.FindResource("HeaderButton"),
            ToolTip = "Attach mixer",
            Content = new Path
            {
                Style = (Style)Application.Current.FindResource("HeaderGlyph"),
                Data = (Geometry)Application.Current.FindResource("Icon.AttachMixer"),
            },
        };
        AutomationProperties.SetName(button, "Attach mixer");
        button.Click += (_, _) => attach();
        return button;
    }

    protected override void OnUserResized(bool widthChanged, bool heightChanged)
    {
        if (heightChanged) _wasUserResized = Height < _naturalHeight - 0.5;
        if (widthChanged) WindowPlacement.LeftOfOwner(this);
    }

    private void Apps_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RecalculateLater();

    private void HeaderTheme_Changed(double delta) => RecalculateLater();

    private void RecalculateLater() =>
        Dispatcher.BeginInvoke(RecalculateNaturalHeight, DispatcherPriority.Loaded);

    private void RecalculateNaturalHeight()
    {
        _items.UpdateLayout();
        // The list scrolls, so it always asks for its full height; all rows are equal.
        int count = _viewModel.Apps.Count;
        double rowsHeight = _items.DesiredSize.Height;
        double rowHeight = count > 0 && rowsHeight > 0 ? rowsHeight / count : FallbackRowHeight;
        int visibleRows = Math.Min(count, MaximumVisibleRows);
        // Not ActualHeight - content: while opening, that still includes the native title bar.
        double headerHeight = ThemeResources.Size("Header.Height") + HeaderTheme.Gap;
        double contentHeight = headerHeight + rowHeight * visibleRows + LayoutRoundingAllowance
                               + ThemeResources.Margin("AppMixerDetachedMargin").Bottom;
        _naturalHeight = Math.Min(Math.Max(100, contentHeight), AvailableHeight());
        SizeToContent = SizeToContent.Manual;
        MinHeight = Math.Min(_minHeight, _naturalHeight);
        MaxHeight = _naturalHeight;

        if (Height >= _naturalHeight) _wasUserResized = false;
        if (!_wasUserResized) Height = _naturalHeight;
    }

    private void OwnerMoved(object? sender, EventArgs e)
    {
        if (_naturalHeight > 0) MaxHeight = Math.Min(_naturalHeight, AvailableHeight());
        WindowPlacement.LeftOfOwner(this);
    }

    private double AvailableHeight() => Math.Max(_minHeight, SystemParameters.WorkArea.Bottom - Owner.Top);

    public void ReleaseMixer() => Content = null;

    public void ClosePermanently()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            _viewModel.IsExpanded = false;
            return;
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (Owner is { } owner)
        {
            owner.LocationChanged -= OwnerMoved;
            owner.SizeChanged -= OwnerMoved;
        }
        _viewModel.Apps.CollectionChanged -= Apps_CollectionChanged;
        HeaderTheme.Changed -= HeaderTheme_Changed;
        base.OnClosed(e);
    }
}
