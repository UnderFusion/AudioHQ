using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Threading;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>
/// The optional playback helpers: level meters and the per-output delay with its test click.
/// Everything here is off, or stops, when nobody can see it.
/// </summary>
public sealed class PlaybackToolsViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan MeterInterval = TimeSpan.FromMilliseconds(40);

    private readonly MixerSettings _settings;
    private readonly MirrorEngine _engine;
    private readonly IReadOnlyList<ChannelViewModel> _channels;
    private readonly Action _save;
    private readonly Action<string, bool> _setStatus;
    private readonly DispatcherTimer _meterTimer;
    private readonly Stopwatch _meterClock = new();
    private TestClick? _click;
    private bool _hostVisible;

    public PlaybackToolsViewModel(MixerSettings settings, MirrorEngine engine,
        IReadOnlyList<ChannelViewModel> channels, Action save, Action<string, bool> setStatus)
    {
        _settings = settings;
        _engine = engine;
        _channels = channels;
        _save = save;
        _setStatus = setStatus;
        SourceMeter = new LevelMeterViewModel(() => engine.SourceLevel);
        _meterTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = MeterInterval };
        _meterTimer.Tick += (_, _) => UpdateMeters();
        ToggleClickCommand = new RelayCommand(_ => ToggleClick());
    }

    public ICommand ToggleClickCommand { get; }

    public IReadOnlyList<ChannelViewModel> Channels => _channels;

    /// <summary>The captured source, shown on the master strip.</summary>
    public LevelMeterViewModel SourceMeter { get; }

    public bool ShowLevelMeters
    {
        get => _settings.ShowLevelMeters;
        set
        {
            if (_settings.ShowLevelMeters == value) return;
            _settings.ShowLevelMeters = value;
            OnPropertyChanged();
            UpdateMeterTimer();
            _save();
        }
    }

    /// <summary>Off means no delay at all. The saved values stay for the next time.</summary>
    public bool OutputDelayEnabled
    {
        get => _settings.OutputDelayEnabled;
        set
        {
            if (_settings.OutputDelayEnabled == value) return;
            _settings.OutputDelayEnabled = value;
            Log.Write($"Output delay: {(value ? "on" : "off")}");
            if (!value) StopClick();
            foreach (var channel in _channels) channel.ApplyDelay();
            OnPropertyChanged();
            _save();
        }
    }

    public string ClickLabel => _click is null ? "Play test click" : "Stop test click";

    /// <summary>The main window went to the tray, was minimized, or came back.</summary>
    public void SetHostVisible(bool visible)
    {
        _hostVisible = visible;
        UpdateMeterTimer();
    }

    private void UpdateMeterTimer()
    {
        bool run = _hostVisible && _settings.ShowLevelMeters;
        if (run == _meterTimer.IsEnabled) return;
        if (run)
        {
            _meterClock.Restart();
            _meterTimer.Start();
            return;
        }
        _meterTimer.Stop();
        SourceMeter.Clear();
        foreach (var channel in _channels) channel.Meter.Clear();
    }

    private void UpdateMeters()
    {
        double seconds = _meterClock.Elapsed.TotalSeconds;
        _meterClock.Restart();
        SourceMeter.Update(seconds);
        foreach (var channel in _channels) channel.Meter.Update(seconds);
    }

    private void ToggleClick()
    {
        if (_click is not null)
        {
            StopClick();
            return;
        }
        if (_engine.SourceId is not { } source) return;
        try
        {
            // Posted, so a device lost during Start is still handled after _click is set.
            TestClick? click = null;
            click = TestClick.Start(source,
                () => UiDispatcher.Post(() => { if (ReferenceEquals(_click, click)) StopClick(); }));
            _click = click;
        }
        catch (Exception ex)
        {
            Log.Write($"Test click failed: {ex.Message}");
            _setStatus("The test click could not be played on the source device.", true);
        }
        OnPropertyChanged(nameof(ClickLabel));
    }

    public void StopClick()
    {
        if (_click is null) return;
        _click.Dispose();
        _click = null;
        OnPropertyChanged(nameof(ClickLabel));
    }

    public void Dispose()
    {
        _meterTimer.Stop();
        StopClick();
    }
}
