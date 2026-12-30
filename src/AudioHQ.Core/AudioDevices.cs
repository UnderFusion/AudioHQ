using NAudio.CoreAudioApi;

namespace AudioHQ.Core;

/// <summary>Enumeration of Windows audio render endpoints.</summary>
public static class AudioDevices
{
    /// <summary>Returns a fresh device owned by the caller.</summary>
    public static MMDevice GetDefaultRender()
    {
        MMDevice? device = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device;
        }
        catch
        {
            DisposeDevice(device);
            throw;
        }
    }

    /// <summary>Reads the default without retaining an endpoint. Windows may have no default.</summary>
    public static string? TryGetDefaultRenderId()
    {
        MMDevice? device = null;
        try
        {
            device = GetDefaultRender();
            return device.ID;
        }
        catch (Exception ex)
        {
            Log.Write($"Default render device lookup failed: {ex.Message}");
            return null;
        }
        finally
        {
            DisposeDevice(device);
        }
    }

    /// <summary>Returns a complete caller-owned snapshot. A failed scan must not look like an empty one.</summary>
    public static List<MMDevice> GetActiveRenderDevices()
    {
        var devices = new List<MMDevice>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                devices.Add(device);
            return devices;
        }
        catch
        {
            foreach (var device in devices) DisposeDevice(device);
            throw;
        }
    }

    /// <summary>
    /// Fresh MMDevice for an endpoint id, or null when the endpoint is missing or not active.
    /// Always activate audio clients through a fresh instance: a cached MMDevice can be
    /// invalidated by sleep/resume or an unplug/replug while the endpoint itself is fine
    /// (AUDCLNT_E_DEVICE_INVALIDATED on the old COM object). The caller owns the instance
    /// and must dispose it.
    /// </summary>
    public static MMDevice? FindRenderById(string id)
    {
        MMDevice? device = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            device = enumerator.GetDevice(id);
            if (device.State == DeviceState.Active) return device;
        }
        catch (Exception ex)
        {
            Log.Write($"FindRenderById('{id}') failed: {ex.Message}");
        }

        // State can throw when the endpoint disappears between lookup and activation.
        DisposeDevice(device);
        return null;
    }

    /// <summary>One disappearing endpoint must not prevent release of the remaining devices.</summary>
    public static void DisposeDevice(MMDevice? device)
    {
        try { device?.Dispose(); }
        catch (Exception ex) { Log.Write($"Render device disposal failed: {ex.Message}"); }
    }
}
