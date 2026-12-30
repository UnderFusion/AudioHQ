using System;
using System.Collections.Generic;
using System.Linq;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

/// <summary>
/// Turns the live mixer into a scene and back. Kept out of the view models so the matching
/// rules and the safety order can be tested without a window.
/// </summary>
public static class SceneApplier
{
    /// <summary>Snapshot the current mix under <paramref name="name"/> (EQ arrays are copied).</summary>
    public static SceneDefinition Capture(string name, double? masterVolume, bool? masterMuted,
        IEnumerable<ChannelViewModel> strips) => new()
    {
        Name = name,
        MasterVolume = masterVolume,
        MasterMuted = masterMuted,
        Channels = strips.Select(s => s.ToDefinition()).ToList(),
    };

    /// <summary>
    /// Apply <paramref name="scene"/> to the mixer and return how many of its channels had no
    /// strip to land on. Strips the scene does not mention are left untouched.
    /// </summary>
    public static int Apply(SceneDefinition scene, IReadOnlyList<ChannelViewModel> strips,
        Action<double> setMasterVolume, Action<bool> setMasterMuted)
    {
        if (scene.MasterMuted is bool muted) setMasterMuted(muted);
        if (scene.MasterVolume is double volume) setMasterVolume(volume);

        var pairs = Match(scene.Channels, strips, out int skipped);

        // Safety order: anything that ends up off or muted goes first, so a strip running at an
        // old gain is silenced before any other gain changes; then the strips that stay on get
        // their gain/EQ and (re)activation.
        foreach (var pair in pairs.Where(p => !p.Mix.Active || p.Mix.Muted)) pair.Strip.ApplyMix(pair.Mix);
        foreach (var pair in pairs.Where(p => p.Mix.Active && !p.Mix.Muted)) pair.Strip.ApplyMix(pair.Mix);
        return skipped;
    }

    private static List<(ChannelViewModel Strip, ChannelDefinition Mix)> Match(
        IReadOnlyList<ChannelDefinition> channels, IReadOnlyList<ChannelViewModel> strips, out int skipped)
    {
        var pairs = new List<(ChannelViewModel Strip, ChannelDefinition Mix)>();
        var used = new HashSet<ChannelViewModel>();
        var pending = new List<ChannelDefinition>();

        // Exact endpoint ids first; a stripped name match never steals from an id match.
        foreach (var mix in channels)
        {
            var strip = string.IsNullOrEmpty(mix.DeviceId)
                ? null
                : strips.FirstOrDefault(s => !used.Contains(s)
                    && string.Equals(s.DeviceId, mix.DeviceId, StringComparison.OrdinalIgnoreCase));
            if (strip is null)
            {
                pending.Add(mix);
                continue;
            }
            used.Add(strip);
            pairs.Add((strip, mix));
        }

        // Then the endpoint this driver recreated under a new id: only when exactly one
        // remaining strip carries that device name, so a scene can never grab the wrong one.
        skipped = 0;
        foreach (var mix in pending)
        {
            if (string.IsNullOrWhiteSpace(mix.DeviceName))
            {
                skipped++;
                continue;
            }

            var candidates = strips
                .Where(s => !used.Contains(s)
                    && string.Equals(s.DeviceName, mix.DeviceName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (candidates.Count != 1)
            {
                skipped++;
                continue;
            }

            used.Add(candidates[0]);
            pairs.Add((candidates[0], mix));
        }

        return pairs;
    }
}
