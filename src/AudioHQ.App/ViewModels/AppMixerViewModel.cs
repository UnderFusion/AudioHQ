using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Threading;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>
/// The slide-out per-application mixer: the apps currently playing on the default output
/// device, each with its own volume and mute (the Windows volume mixer, in app). Sessions
/// are refreshed automatically while the panel is open and its host is visible, using the
/// same reconcile path as the initial panel-open refresh.
///
/// The row order is user-controlled: pinned rows are kept at the top, and rows can be
/// dragged to reorder within their pin group. <see cref="Refresh"/> preserves that order -
/// it only updates rows in place, drops ended ones, and appends newly-seen apps at the
/// bottom - so a refresh never disturbs the user's arrangement.
/// </summary>
public sealed class AppMixerViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromSeconds(2);
    private readonly MixerSettings _settings;
    private readonly Action _saveSettings;
    private readonly DispatcherTimer _refreshTimer;
    private bool _isExpanded;
    private bool _isEmpty = true;
    private bool _isHostVisible = true;
    private bool _disposed;

    public ObservableCollection<AppSessionViewModel> Apps { get; } = new();

    /// <summary>Toggles a row's pinned state (parameter = the <see cref="AppSessionViewModel"/>).</summary>
    public ICommand PinCommand { get; }

    public AppMixerViewModel(MixerSettings settings, Action saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        PinCommand = new RelayCommand(p => { if (p is AppSessionViewModel vm) TogglePin(vm); });
        _refreshTimer = new DispatcherTimer { Interval = AutoRefreshInterval };
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    /// <summary>Whether the panel is open. Opening it (while the host is visible) refreshes
    /// immediately and starts automatic refresh; closing it stops the timer.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_disposed || _isExpanded == value) return;
            _isExpanded = value;
            OnPropertyChanged();
            _settings.AppMixerExpanded = value;
            _saveSettings();
            if (value) Refresh();
            UpdateRefreshTimer();
        }
    }

    /// <summary>
    /// Tells the mixer whether its host window is actually visible (false while minimised or
    /// hidden to the tray). A hidden host stops the refresh timer and makes
    /// <see cref="Refresh"/> a no-op, so no WASAPI session snapshot or process/icon lookup
    /// runs where nobody can see it. Showing it again refreshes once and restarts the timer
    /// when the panel is open. Defaults to visible so a host that has not wired this yet
    /// keeps the previous behaviour. Idempotent and raises no property change.
    /// </summary>
    public void SetHostVisible(bool visible)
    {
        if (_disposed || _isHostVisible == visible) return;
        _isHostVisible = visible;
        if (visible && _isExpanded) Refresh();
        UpdateRefreshTimer();
    }

    /// <summary>True when no app is currently playing (drives the "No apps playing" hint).</summary>
    public bool IsEmpty
    {
        get => _isEmpty;
        private set { if (_isEmpty == value) return; _isEmpty = value; OnPropertyChanged(); }
    }

    // Polling only makes sense while the panel is open and its host can actually be seen.
    private bool ShouldAutoRefresh => _isExpanded && _isHostVisible && !_disposed;

    /// <summary>Reconcile the row list against a fresh session snapshot, preserving the user's
    /// pinned/dragged order: update in place by key, drop ended sessions, append new ones.
    /// The filter/dedup/diff decisions live in <see cref="AppSessionReconciler"/>.
    /// Does nothing while the host is hidden or after disposal.</summary>
    public void Refresh()
    {
        if (_disposed || !_isHostVisible) return;

        List<AppSession> sessions;
        try { sessions = AppSessions.ForDefaultRender(); }
        catch (Exception ex) { Log.Write($"AppMixer.Refresh failed: {ex.Message}"); return; }

        var plan = AppSessionReconciler.Reconcile(
            sessions, Apps.Select(a => a.Key).ToHashSet(), Environment.ProcessId);

        foreach (var vm in Apps)
            if (plan.Current.TryGetValue(vm.Key, out var session)) vm.Update(session);

        for (int i = Apps.Count - 1; i >= 0; i--)
            if (!plan.Current.ContainsKey(Apps[i].Key))
                Apps.RemoveAt(i);

        // Append newly-seen apps, restoring their pinned state if this app was seen before.
        // Saved ordering is applied after the append so returning pinned apps land back in place.
        // Only touched when something was appended: re-applying it on every tick would rebuild
        // the order and re-issue collection moves for rows the user already arranged.
        if (plan.Added.Count > 0)
        {
            var saved = AppMixerLayout.IndexByKey(_settings.AppMixerApps);
            foreach (var session in plan.Added)
            {
                saved.TryGetValue(session.AppKey, out var state);
                Apps.Add(new AppSessionViewModel(session, state?.Pinned == true));
            }

            ApplySavedOrder();
        }

        IsEmpty = Apps.Count == 0;
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e) => Refresh();

    // The timer only runs while the panel is open AND its host is visible. Start is skipped
    // when already enabled so re-showing the host does not reset the 2 s cadence.
    private void UpdateRefreshTimer()
    {
        if (ShouldAutoRefresh)
        {
            if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
        }
        else
        {
            _refreshTimer.Stop();
        }
    }

    // Flip the pinned state and slide the row to the pinned/unpinned boundary so pinned rows
    // always sit above unpinned ones. FluidMoveBehavior animates the move.
    private void TogglePin(AppSessionViewModel vm)
    {
        if (AppMixerLayout.TogglePin(Apps, vm))
            SaveLayout();
    }

    /// <summary>Drag-reorder: move <paramref name="source"/> to <paramref name="target"/>'s slot.
    /// Reordering is confined to the same pin group so the pinned block stays on top.</summary>
    public void MoveApp(AppSessionViewModel source, AppSessionViewModel target)
    {
        if (AppMixerLayout.MoveWithinPinGroup(Apps, source, target))
            SaveLayout();
    }

    private void ApplySavedOrder()
    {
        AppMixerLayout.ApplySavedOrder(Apps, _settings.AppMixerApps);
    }

    private void SaveLayout()
    {
        _settings.AppMixerApps = AppMixerLayout.PersistLayout(Apps, _settings.AppMixerApps);
        _saveSettings();
    }

    /// <summary>
    /// Stops the timer and unhooks its Tick handler so the dispatcher no longer roots this
    /// view model. Idempotent; after disposal the timer can never be restarted (IsExpanded
    /// and SetHostVisible are ignored) and <see cref="Refresh"/> is a no-op.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
    }
}
