using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using AudioHQ.Core;
using NAudio.CoreAudioApi;

namespace AudioHQ.App.ViewModels;

/// <summary>Coordinates capture, endpoint snapshots and output intent on the UI thread.</summary>
public sealed class MixerSourceRecoveryViewModel
{
    private enum Trigger { Watchdog, DevicesChanged, SourceLost, Resume, Restart }

    public static TimeSpan HealthInterval { get; } = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ClockJumpThreshold = TimeSpan.FromSeconds(20);
    private const int ResumeGraceTicks = 10;

    private readonly MirrorEngine _engine;
    private readonly ObservableCollection<ChannelViewModel> _channels;
    private readonly Action<string, bool> _setStatus;
    private readonly Action _clearStatus;
    private readonly Action _save;
    private readonly Action _sourceChanged;
    private readonly SourceDeviceSync _deviceSync;
    private readonly SourceRecoveryPolicy _policy = new(TimeProvider.System);
    private SourceDevice? _selected;
    private bool _recovering;
    private bool _hardRefreshPending;
    private int _resumeTicksLeft;
    private DateTime _lastTickUtc = DateTime.UtcNow;

    public MixerSourceRecoveryViewModel(
        MirrorEngine engine,
        ObservableCollection<MMDevice> sources,
        ObservableCollection<ChannelViewModel> channels,
        Action<string, bool> setStatus,
        Action clearStatus,
        Action save,
        Action sourceChanged)
    {
        _engine = engine;
        _channels = channels;
        _setStatus = setStatus;
        _clearStatus = clearStatus;
        _save = save;
        _sourceChanged = sourceChanged;
        _deviceSync = new SourceDeviceSync(sources);
    }

    public MMDevice? SelectedSource => _selected?.Device;
    public string? PreferredSourceId { get; private set; }
    public string SourceName => _selected?.Name ?? "(no source)";

    public void Initialize(string? preferredSourceId)
    {
        PreferredSourceId = string.IsNullOrWhiteSpace(preferredSourceId) ? null : preferredSourceId;
        _deviceSync.Initialize();
        string? id = SourceSelectionRules.Resolve(_deviceSync.Ids, PreferredSourceId, AudioDevices.TryGetDefaultRenderId);
        _selected = _deviceSync.Find(id);
    }

    public void SelectSource(MMDevice source)
    {
        // List replacements can synchronously update the two-way selection binding.
        if (_recovering || ReferenceEquals(source, SelectedSource)) return;
        if (_deviceSync.Find(source) is not { } choice) return;
        PreferredSourceId = choice.Id;
        _policy.AllowRetry(choice.Id);
        Run(Trigger.Restart, refreshDevices: false, choice.Id);
        _save();
    }

    public void SetFollowDefault(bool follow)
    {
        if (_recovering || follow == (PreferredSourceId is null)) return;
        if (!follow && _selected is null) return;
        PreferredSourceId = follow ? null : _selected!.Id;
        _policy.Reset();
        Log.Write($"Follow Windows default: {follow}");
        string? target = follow ? AudioDevices.TryGetDefaultRenderId() : PreferredSourceId;
        if (!_engine.IsCapturing || target != _engine.SourceId)
            Run(Trigger.Restart, refreshDevices: true, target);
        else
            _sourceChanged();
        _save();
    }

    /// <summary>Start the caller's selection without changing the saved preference.</summary>
    public void RestartEngine(MMDevice source)
    {
        if (_deviceSync.Find(source) is { } choice)
            Run(Trigger.Restart, refreshDevices: false, choice.Id);
    }

    public void HandleSourceLost(Exception? error)
    {
        // A queued loss can arrive after a device notification has already restored capture.
        if (_engine.IsCapturing || _recovering || (_selected is null && _engine.SourceId is null)) return;
        Log.Write($"MixerSourceRecovery: source lost ({error?.Message ?? "device removed"}), recovering");
        _setStatus($"Source '{SourceName}' disconnected - recovering...", false);
        Run(Trigger.SourceLost);
    }

    /// <summary>Every three seconds. A cached tick still validates the default and retries failures.</summary>
    public void HealthCheck(bool refreshDevices = true)
    {
        var now = DateTime.UtcNow;
        bool sleptThrough = now - _lastTickUtc > HealthInterval + ClockJumpThreshold;
        _lastTickUtc = now;
        Run(sleptThrough ? Trigger.Resume : Trigger.Watchdog, sleptThrough || refreshDevices);
    }

    /// <summary>A debounced notification refreshes devices without advancing watchdog time.</summary>
    public void OnDevicesChanged() => Run(Trigger.DevicesChanged);

    public void BeginResumeRecovery() => Run(Trigger.Resume);

    private void Run(Trigger trigger, bool refreshDevices = true, string? requestedId = null)
    {
        if (_recovering) return;
        _recovering = true;
        try
        {
            if (trigger == Trigger.Resume)
            {
                Log.Write("Resume detected: refreshing devices and restarting capture");
                _lastTickUtc = DateTime.UtcNow;
                _hardRefreshPending = true;
                _resumeTicksLeft = ResumeGraceTicks;
                _policy.Reset();
                foreach (var channel in _channels) channel.ResetAutoRetry();
            }

            // Debouncing can hide a disconnect/reconnect under the same id. Renew the UI
            // wrappers on notifications and loss, while routine polls retain unchanged ones.
            if (trigger is Trigger.DevicesChanged or Trigger.SourceLost ||
                (trigger == Trigger.Watchdog && _selected is not null && !_engine.IsCapturing))
                _hardRefreshPending = true;

            // One snapshot per pass. Keep a deferred or failed hard refresh due until it succeeds.
            bool refreshed = refreshDevices && _deviceSync.Refresh(_hardRefreshPending);
            if (refreshed) _hardRefreshPending = false;
            RecoverCapture(trigger, requestedId, refreshed);
        }
        catch (Exception ex)
        {
            Log.Write($"Source recovery ({trigger}) failed: {ex}");
        }
        finally
        {
            _recovering = false;
        }
    }

    private void RecoverCapture(Trigger trigger, string? requestedId, bool refreshed)
    {
        var previous = _selected;
        var ids = _deviceSync.Ids;
        var current = _engine.IsCapturing ? _deviceSync.Find(_engine.SourceId) : null;
        bool watchdog = trigger == Trigger.Watchdog;
        bool forceRestart = trigger is Trigger.Restart or Trigger.Resume;
        string? switchTo = current is null || forceRestart ? null
            : _policy.GetSwitchTarget(ids, PreferredSourceId, current.Id, AudioDevices.TryGetDefaultRenderId, watchdog);

        SourceCapture? capture = null;
        if (current is null || forceRestart || switchTo is not null)
        {
            foreach (var channel in _channels) channel.Suspend();
            // The driver can still report capturing after removal. Stop even with no replacement.
            if ((current is null || trigger == Trigger.Resume) && (_engine.IsCapturing || _engine.SourceId is not null))
                _engine.Stop();

            capture = new SourceCapture(_engine);
            string? started = _policy.TryStart(
                ids, requestedId ?? switchTo ?? PreferredSourceId,
                trigger == Trigger.Resume ? null : current?.Id,
                () => switchTo is not null && PreferredSourceId is null ? switchTo : AudioDevices.TryGetDefaultRenderId(),
                id => _deviceSync.Find(id) is { } source && capture.TryStart(source));
            _selected = _deviceSync.Find(started);
            if (_selected is null && _engine.IsCapturing) _engine.Stop();
        }
        else
        {
            // A hard refresh or a renamed endpoint can replace the selected UI instance.
            _selected = current;
        }

        if (refreshed)
        {
            if (ChannelDeviceSync.Reconcile(_channels, _deviceSync.Endpoints, _selected?.Id)) _save();
        }
        else if (capture is not null)
            foreach (var channel in _channels) channel.IsSource = channel.DeviceId == _selected?.Id;

        if (!ReferenceEquals(previous, _selected) || trigger == Trigger.Restart) _sourceChanged();
        if (capture is not null) ReportCapture(previous?.Id, switchTo, capture, ids.Count);
        if (_selected is not null && _engine.IsCapturing)
            ReactivateWantedChannels(watchdog, force: capture is not null);
    }

    private void ReactivateWantedChannels(bool watchdog, bool force)
    {
        bool resumeGrace = watchdog && _resumeTicksLeft > 0;
        if (resumeGrace) _resumeTicksLeft--;
        foreach (var channel in _channels)
        {
            if (resumeGrace) channel.ResetAutoRetry();
            if (channel.DeviceId != _engine.SourceId) channel.TryAutoReactivate(force);
        }
    }

    private void ReportCapture(string? previousId, string? switchTo, SourceCapture capture, int deviceCount)
    {
        if (capture.FailureStatus(_selected?.Name) is { } error)
            _setStatus(error, true);
        else if (deviceCount == 0)
            _setStatus("No audio output device available. Connect a device.", true);
        else if (_selected is null)
            return; // All candidates are cooling down. Preserve the last failure.
        else if (switchTo is not null)
            _setStatus(PreferredSourceId is null
                ? $"Source followed the Windows default to '{SourceName}'."
                : $"Source restored to '{SourceName}'.", false);
        else if (previousId != _selected.Id)
            _setStatus($"Source switched to '{SourceName}'.", false);
        else
            _clearStatus();
    }
}
