using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.App;

public partial class MainWindow : AppWindow
{
    private MixerViewModel? _viewModel;
    private AppMixerViewModel? _appMixer;
    private MainWindowTraySync? _traySync;
    private AppPanelAnimator? _appPanelAnimator;
    private AppRowDragController? _appRowDrag;
    private AppMixerDockController? _appMixerDock;
    private MixerWindowSizer? _sizer;
    private MixerZoom? _zoom;

    public static readonly DependencyProperty StripWidthProperty = DependencyProperty.Register(
        nameof(StripWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(double.NaN));

    /// <summary>Width of every strip card, set by <see cref="MixerWindowSizer"/>.</summary>
    public double StripWidth
    {
        get => (double)GetValue(StripWidthProperty);
        set => SetValue(StripWidthProperty, value);
    }

    public bool LaunchMinimized => _viewModel?.TrayOptions.LaunchMinimized == true;

    /// <summary>Brings the window back from the tray when a second launch asks us to show.</summary>
    public void RestoreFromTray() => _traySync?.Restore();

    public MainWindow()
    {
        InitializeComponent();
        Title = $"AudioHQ v{AppVersion.Display}";
        HeaderSubtitle = $"v{AppVersion.Display}";

        try
        {
            _viewModel = new MixerViewModel();
            DataContext = _viewModel;
            _sizer = new MixerWindowSizer(this, _viewModel.Settings);
            HeaderTheme.Changed += _sizer.HeaderChanged;
            _zoom = new MixerZoom(this);
            _viewModel.Channels.CollectionChanged += (_, _) =>
            {
                _zoom.Update();
                _sizer.UpdateStrips();
            };
            RestoreWindowPosition();

            // Per-app mixer lives in its own view model, bound to the left panel only.
            _appMixer = new AppMixerViewModel(_viewModel.Settings, _viewModel.SaveSettings);
            AppMixerRegion.DataContext = _appMixer;
            AppPanel.DataContext = _appMixer;
            void SyncPanelVisibility() => _appMixer.SetHostVisible(AppPanel.IsVisible && WindowState != WindowState.Minimized);
            AppPanel.IsVisibleChanged += (_, _) => SyncPanelVisibility();
            StateChanged += (_, _) => SyncPanelVisibility();
            SyncPanelVisibility();
            void SyncToolsVisibility() =>
                _viewModel.Tools.SetHostVisible(IsVisible && WindowState != WindowState.Minimized);
            IsVisibleChanged += (_, _) => SyncToolsVisibility();
            StateChanged += (_, _) => SyncToolsVisibility();
            _appPanelAnimator = new AppPanelAnimator(this, AppPanel);
            _appRowDrag = new AppRowDragController(AppPanel, () => _appMixer);
            _appMixerDock = new AppMixerDockController(this, () => _appMixer, () => _viewModel);

            Loaded += (_, _) =>
            {
                if (_viewModel.Settings.AppMixerDetached) _appMixerDock.Detach();
                else _appMixerDock.RestoreAttached(_viewModel.Settings.AppMixerExpanded);
            };

            _traySync = new MainWindowTraySync(this, _viewModel);

        }
        catch (Exception ex)
        {
            Log.Write($"Mixer initialization failed: {ex}");
            _traySync?.Dispose();
            _appMixer?.Dispose();
            _viewModel?.Dispose();
            throw;
        }
    }

    private void Scenes_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null) ScenesWindow.ShowFor(this, _viewModel.Scenes);
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is not null) ChangelogWindow.ShowFor(this, _viewModel.Updates);
    }

    /// <summary>
    /// Shows what an update changed. An app that starts hidden in the tray waits until its window
    /// is opened.
    /// </summary>
    internal void ShowWhatsNewOnceVisible()
    {
        void Show() => Dispatcher.BeginInvoke(() =>
        {
            if (_viewModel is not null && IsVisible)
                ChangelogWindow.ShowFor(this, _viewModel.Updates, $"AudioHQ was updated to v{AppVersion.Display}.");
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);

        void Opened(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!IsVisible) return;
            IsVisibleChanged -= Opened;
            Show();
        }

        if (IsVisible) Show();
        else IsVisibleChanged += Opened;
    }

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        var window = OwnedWindows.OfType<OptionsWindow>().FirstOrDefault();
        if (window is null)
        {
            window = new OptionsWindow { Owner = this, DataContext = _viewModel };
            WindowPlacement.FollowOwner(window);
            window.Show();
        }
        else
        {
            if (!window.IsVisible) window.Show();
            window.Activate();
        }
    }

    // --- Per-app mixer panel (left slide-out) ----------------------------------

    // Toggle the panel open/closed; the setter refreshes the list when it opens.
    private void ToggleAppPanel_Click(object sender, RoutedEventArgs e)
    {
        if (_appMixer is null) return;
        // While detached the chevron shows/hides the floating window instead.
        if (_appMixerDock?.ToggleFloatingVisibility() == true) return;

        bool expand = !_appMixer.IsExpanded;
        _appMixer.IsExpanded = expand;
        _appPanelAnimator?.Animate(expand);
    }

    private void RestoreWindowPosition()
    {
        if (_viewModel is null) return;
        WindowPositionPersistence.Restore(this, _viewModel.Settings);
    }

    private void SaveWindowPosition()
    {
        if (_viewModel is null) return;
        WindowPositionPersistence.Save(this, _viewModel.Settings);
        _sizer?.Save(_viewModel.Settings);
        _viewModel.SaveSettings();
    }

    private void AppMixerDock_Click(object sender, RoutedEventArgs e) => _appMixerDock?.Detach();

    // Drag-reorder an app row. The drag handle (bottom-left of each row) starts the drag;
    // a ghost adorner follows the cursor and the source row is dimmed while dragging.
    private void AppRow_DragStart(object sender, MouseButtonEventArgs e)
    {
        _appRowDrag?.Start(sender, e);
    }

    private void AppRow_DragOver(object sender, DragEventArgs e)
    {
        _appRowDrag?.DragOver(sender, e);
    }

    private void AppRow_Drop(object sender, DragEventArgs e)
    {
        _appRowDrag?.Drop(sender, e);
    }

    // Open the graphic-EQ editor for the channel whose EQ pill was clicked.
    private void ChannelEq_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ChannelViewModel channel)
        {
            var window = OwnedWindows.OfType<EqWindow>()
                .FirstOrDefault(w => ReferenceEquals(w.DataContext, channel));
            if (window is null)
            {
                window = new EqWindow { Owner = this, DataContext = channel };
                WindowPlacement.FollowOwner(window);
                window.Show();
            }
            else
            {
                if (!window.IsVisible) window.Show();
                window.Activate();
            }
        }
    }

    // Double-click anywhere in a channel fader zone to snap the gain to 100%.
    private void FaderZone_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        var slider = FindVisualChild<Slider>(sender as DependencyObject);
        if (slider is not null)
        {
            slider.Value = 1.0;
            e.Handled = true;
        }
    }

    private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent is null) return null;
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var found = FindVisualChild<T>(child);
            if (found is not null) return found;
        }
        return null;
    }

    // --- Drag-and-drop reorder -------------------------------------------------

    private void Grip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ChannelDragDropController.StartDrag(sender, e);
    }

    private void Channel_DragOver(object sender, DragEventArgs e)
    {
        ChannelDragDropController.DragOver(e);
    }

    private void Channel_Drop(object sender, DragEventArgs e)
    {
        if (_viewModel is null) return;
        ChannelDragDropController.Drop(_viewModel, sender, e);
    }

    // --- Inline rename ---------------------------------------------------------

    private void Name_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement fe && fe.DataContext is ChannelViewModel channel)
        {
            channel.IsEditing = true;
            e.Handled = true;
        }
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box) RenameTextBoxController.FocusWhenVisible(box);
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = RenameTextBoxController.HandleKeyDown(box, e, () =>
        {
            if (box.DataContext is ChannelViewModel channel) channel.IsEditing = false;
        });
    }

    private void RenameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) CommitRename(box);
    }

    private static void CommitRename(TextBox box)
    {
        RenameTextBoxController.Commit(box, () =>
        {
            if (box.DataContext is ChannelViewModel channel) channel.IsEditing = false;
        });
    }

    // --- Add channel -----------------------------------------------------------

    private void AddChannel_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null || sender is not Button button) return;

        var devices = _viewModel.GetAvailableDevices();
        var menu = AppMenu.Create();
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;

        if (devices.Count == 0) menu.AddRow("No more devices available", null);
        foreach (var device in devices)
        {
            var id = device.ID;
            menu.AddRow(device.FriendlyName, () =>
            {
                // A device menu may stay open across an unplug or a source switch.
                var current = _viewModel.GetAvailableDevices().FirstOrDefault(d => d.ID == id);
                if (current is not null) _viewModel.AddChannel(current);
            });
        }

        menu.IsOpen = true;
    }

    protected override void OnUserResized(bool widthChanged, bool heightChanged) =>
        _sizer?.UserResized(widthChanged, heightChanged);

    protected override void OnDeactivated(EventArgs e)
    {
        // Losing focus is a natural checkpoint: the user may not touch the app again before
        // it is killed or minimized to tray for hours, so do not wait out the debounce.
        _viewModel?.FlushPendingSave();
        base.OnDeactivated(e);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SaveWindowPosition();
        // Close-to-tray (when enabled) hides instead of exiting; the tray Exit item
        // bypasses this and lets the window really close.
        if (_traySync?.HandleClosing(e) == true) return;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_sizer is not null) HeaderTheme.Changed -= _sizer.HeaderChanged;
        _appMixerDock?.CloseFloating();
        _traySync?.Dispose();
        _appMixer?.Dispose();
        _viewModel?.Dispose();
        base.OnClosed(e);
    }
}
