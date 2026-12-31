using System.Collections.Generic;

namespace AudioHQ.App;

/// <summary>
/// One saved mix: the master level and every strip's device, label, gain, mute, EQ and ON
/// intent, captured under a name. The source device and the latency preset are deliberately
/// NOT part of a scene - switching output hardware or buffer size is a separate decision.
/// </summary>
public sealed class SceneDefinition
{
    public string Name { get; set; } = "";

    /// <summary>Global hotkey in canonical text form ("Ctrl+Alt+1"), or null when unset.</summary>
    public string? Hotkey { get; set; }

    /// <summary>Master volume 0..1, or null to leave the master alone.</summary>
    public double? MasterVolume { get; set; }

    /// <summary>Master mute, or null to leave the master alone.</summary>
    public bool? MasterMuted { get; set; }

    public List<ChannelDefinition> Channels { get; set; } = new();
}
