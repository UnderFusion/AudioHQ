using System;
using System.Threading;
using System.Windows.Threading;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>Coalesces endpoint bursts and keeps an independent, slower safety scan.</summary>
internal sealed class DeviceMonitor : IDisposable
{
    private readonly DispatcherTimer _health;
    private readonly DispatcherTimer _settle;
    private readonly RenderEndpointWatcher? _watcher;
    private readonly MixerSourceRecoveryViewModel _recovery;
    private int _ticks;
    private int _pending;
    private volatile bool _disposed;

    public DeviceMonitor(MixerSourceRecoveryViewModel recovery)
    {
        _recovery = recovery;
        _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _settle.Tick += OnSettled;
        _watcher = RenderEndpointWatcher.TryCreate(OnChanged);
        _health = new DispatcherTimer { Interval = MixerSourceRecoveryViewModel.HealthInterval };
        _health.Tick += OnTick;
        _health.Start();
    }

    private void OnChanged()
    {
        if (_disposed || Interlocked.Exchange(ref _pending, 1) != 0) return;
        _settle.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!_disposed) _settle.Start();
        });
    }

    private void OnSettled(object? sender, EventArgs args)
    {
        _settle.Stop();
        Interlocked.Exchange(ref _pending, 0);
        if (!_disposed) _recovery.OnDevicesChanged();
    }

    internal static bool NeedsScan(bool registered, int tick) => !registered || tick % 5 == 0;

    private void OnTick(object? sender, EventArgs args)
    {
        if (!_disposed) _recovery.HealthCheck(NeedsScan(_watcher is not null, _ticks++));
    }

    public void Dispose()
    {
        _disposed = true;
        _health.Stop();
        _settle.Stop();
        _watcher?.Dispose();
    }
}
