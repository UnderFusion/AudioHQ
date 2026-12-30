using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace AudioHQ.Core;

/// <summary>Forwards topology hints only. Never enumerate or tear down COM from a notification.</summary>
public sealed class RenderEndpointWatcher : IMMNotificationClient, IDisposable
{
    private MMDeviceEnumerator? _enumerator;
    private Action? _changed;

    private RenderEndpointWatcher(Action changed) => _changed = changed;

    public static RenderEndpointWatcher? TryCreate(Action changed)
    {
        var watcher = new RenderEndpointWatcher(changed);
        try
        {
            watcher._enumerator = new MMDeviceEnumerator();
            Marshal.ThrowExceptionForHR(watcher._enumerator.RegisterEndpointNotificationCallback(watcher));
            Log.Write("Endpoint notifications registered");
            return watcher;
        }
        catch (Exception ex)
        {
            Log.Write($"Endpoint notifications unavailable, using watchdog: {ex.Message}");
            watcher.Dispose();
            return null;
        }
    }

    private void Notify()
    {
        // No exception can cross the COM boundary, including during dispatcher shutdown.
        try { Volatile.Read(ref _changed)?.Invoke(); }
        catch (Exception) { /* The watchdog also observes missed changes. */ }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId)
    {
        if (flow == DataFlow.Render && role == Role.Multimedia) Notify();
    }

    void IMMNotificationClient.OnDeviceAdded(string deviceId) => Notify();
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => Notify();
    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState) => Notify();

    // Property notifications include high-frequency driver changes. A format change
    // invalidating an open stream also raises its stopped event.
    void IMMNotificationClient.OnPropertyValueChanged(string deviceId, PropertyKey key) { }

    public void Dispose()
    {
        Interlocked.Exchange(ref _changed, null);
        var enumerator = Interlocked.Exchange(ref _enumerator, null);
        if (enumerator is null) return;
        try { Marshal.ThrowExceptionForHR(enumerator.UnregisterEndpointNotificationCallback(this)); }
        catch (Exception ex) { Log.Write($"Endpoint notification removal failed: {ex.Message}"); }
        try { enumerator.Dispose(); }
        catch (Exception ex) { Log.Write($"Endpoint enumerator disposal failed: {ex.Message}"); }
    }
}
