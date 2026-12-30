using System.Collections.Generic;
using System.Linq;

namespace AudioHQ.App.ViewModels;

/// <summary>Reconcile output strips after choosing capture and before reactivating any output.</summary>
public static class ChannelDeviceSync
{
    /// <returns>True when a replacement endpoint id must be persisted.</returns>
    public static bool Reconcile(
        IReadOnlyList<ChannelViewModel> channels,
        IReadOnlyList<AudioEndpointIdentity> endpoints,
        string? sourceId)
    {
        var activeIds = endpoints.Select(endpoint => endpoint.Id).ToHashSet();
        var reservedIds = channels
            .Where(channel => activeIds.Contains(channel.DeviceId))
            .Select(channel => channel.DeviceId)
            .ToHashSet();
        // Never adopt the live capture endpoint by name, even if it has no output strip.
        if (sourceId is not null) reservedIds.Add(sourceId);
        bool rebound = false;

        foreach (var channel in channels)
        {
            if (!activeIds.Contains(channel.DeviceId))
            {
                string? replacementId = AudioEndpointIdentityResolver.Resolve(
                    channel.DeviceId, channel.DeviceName, endpoints, reservedIds);
                if (replacementId is not null)
                {
                    var replacement = endpoints.First(d => d.Id == replacementId);
                    channel.RebindDevice(replacement.Id, replacement.Name);
                    reservedIds.Add(replacement.Id);
                    rebound = true;
                }
            }

            channel.IsSource = channel.DeviceId == sourceId;
            channel.SetPresent(activeIds.Contains(channel.DeviceId));
        }

        return rebound;
    }
}
