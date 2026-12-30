using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AudioHQ.Core;
using NAudio.CoreAudioApi;

namespace AudioHQ.App.ViewModels;

/// <summary>Cache identity while the endpoint is live. A removed COM object can be unreadable.</summary>
internal sealed record SourceDevice(MMDevice Device, string Id, string Name)
{
    public static SourceDevice Read(MMDevice device) => new(device, device.ID, device.FriendlyName);
}

/// <summary>Owns the UI endpoint list and its last known identities.</summary>
internal sealed class SourceDeviceSync
{
    private readonly ObservableCollection<MMDevice> _sources;
    private readonly List<SourceDevice> _devices = new();

    public SourceDeviceSync(ObservableCollection<MMDevice> sources) => _sources = sources;

    public IReadOnlyList<string> Ids => _devices.Select(d => d.Id).ToArray();
    public IReadOnlyList<AudioEndpointIdentity> Endpoints =>
        _devices.Select(d => new AudioEndpointIdentity(d.Id, d.Name)).ToArray();

    public SourceDevice? Find(string? id) => _devices.FirstOrDefault(d => d.Id == id);
    public SourceDevice? Find(MMDevice device) => _devices.FirstOrDefault(d => ReferenceEquals(d.Device, device));

    /// <summary>Adopt the caller's initial enumeration without taking a second snapshot.</summary>
    public void Initialize()
    {
        _devices.Clear();
        var known = new HashSet<string>();
        for (int i = 0; i < _sources.Count;)
        {
            var device = _sources[i];
            try
            {
                var item = SourceDevice.Read(device);
                if (known.Add(item.Id))
                {
                    _devices.Add(item);
                    i++;
                    continue;
                }
            }
            catch (Exception ex) { Log.Write($"Reading initial render device failed: {ex.Message}"); }

            _sources.RemoveAt(i);
            if (Find(device) is null) AudioDevices.DisposeDevice(device);
        }
    }

    /// <summary>Replace all COM instances after sleep or a device event, even if the ids survived.</summary>
    public bool Refresh(bool replaceExisting)
    {
        // Ownership follows wrapper identity. Two wrappers for the same endpoint must each
        // be released once, including when a metadata read or collection notification throws.
        var owned = new HashSet<MMDevice>(_sources, ReferenceEqualityComparer.Instance);
        try
        {
            var snapshot = AudioDevices.GetActiveRenderDevices();
            owned.UnionWith(snapshot);
            // Read all metadata before touching the last good list. Unplug can also fail an ID read.
            var incoming = snapshot.Select(SourceDevice.Read).DistinctBy(d => d.Id).ToDictionary(d => d.Id);
            for (int i = _devices.Count - 1; i >= 0; i--)
            {
                var old = _devices[i];
                if (incoming.Remove(old.Id, out var next))
                {
                    if (!replaceExisting && old.Name == next.Name) continue;
                    _devices[i] = next;
                    _sources[i] = next.Device;
                }
                else
                {
                    Log.Write($"Device removed: '{old.Name}'");
                    _devices.RemoveAt(i);
                    _sources.RemoveAt(i);
                }
            }

            foreach (var next in incoming.Values)
            {
                Log.Write($"Device appeared: '{next.Name}'");
                _devices.Add(next);
                _sources.Add(next.Device);
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"RefreshDevices failed: {ex.Message}");
            return false;
        }
        finally
        {
            owned.ExceptWith(_sources);
            foreach (var device in owned) AudioDevices.DisposeDevice(device);
        }
    }
}
