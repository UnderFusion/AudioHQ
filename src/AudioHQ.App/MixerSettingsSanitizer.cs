using System;
using System.Collections.Generic;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// Repairs a settings object that came off disk before the rest of the app sees it.
///
/// settings.json is user-editable and can also be damaged by a crash, a bad sync tool or a
/// half-restored backup. Plain deserialization happily produces null lists, null entries,
/// out-of-range numbers and duplicate identities, while every consumer downstream (channel
/// build, app-mixer dictionary, EQ filter chain) assumes those cannot happen. Normalizing
/// once at load keeps those assumptions true without changing what a valid file means.
/// </summary>
public static class MixerSettingsSanitizer
{
    // Channel fader range from MainWindow.xaml (0-150%).
    public const double MinGain = 0.0;
    public const double MaxGain = 1.5;
    public const double DefaultGain = 1.0;
    public const int MaxDelayMs = OutputChannel.MaxDelayMs;

    // WASAPI shared-mode latency: the UI offers 15-100 ms, so anything far outside that is
    // damage rather than a preference and falls back to the default.
    public const int MinLatencyMs = 10;
    public const int MaxLatencyMs = 500;
    public const int DefaultLatencyMs = 30;

    // Scenes: a mix is a snapshot of the whole mixer, so past a few dozen the list is only
    // noise. Master level is the same 0..1 scalar as Windows endpoint volume.
    public const int MaxScenes = 32;
    public const double MinMasterVolume = 0.0;
    public const double MaxMasterVolume = 1.0;

    /// <summary>Normalizes every list, number and nested EQ in place. Null-safe.</summary>
    public static void Normalize(MixerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.LatencyMs < MinLatencyMs || settings.LatencyMs > MaxLatencyMs)
            settings.LatencyMs = DefaultLatencyMs;

        // Non-finite window coordinates cannot come from a real save.
        if (settings.MainWindowLeft is double left && !double.IsFinite(left))
            settings.MainWindowLeft = null;
        if (settings.MainWindowTop is double top && !double.IsFinite(top))
            settings.MainWindowTop = null;
        if (settings.MainWindowWidth is double width && !(double.IsFinite(width) && width > 0))
            settings.MainWindowWidth = null;
        if (settings.MainWindowHeight is double height && !(double.IsFinite(height) && height > 0))
            settings.MainWindowHeight = null;

        settings.Channels = NormalizeChannels(settings.Channels);
        settings.AppMixerApps = NormalizeAppMixerApps(settings.AppMixerApps);
        settings.EqPresets = NormalizeEqPresets(settings.EqPresets);
        settings.Scenes = NormalizeScenes(settings.Scenes);
    }

    private static List<ChannelDefinition> NormalizeChannels(List<ChannelDefinition>? channels)
    {
        var result = new List<ChannelDefinition>();
        if (channels is null) return result;

        var seenDeviceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in channels)
        {
            if (channel is null) continue;

            channel.DeviceId ??= "";
            channel.DeviceName ??= "";
            channel.Name ??= "";
            channel.Gain = NormalizeGain(channel.Gain);
            channel.DelayMs = Math.Clamp(channel.DelayMs, 0, MaxDelayMs);
            if (channel.Eq is not null) NormalizeEq(channel.Eq);

            // Two rows pointing at one endpoint would each try to open the same device. Keep
            // the first (older) row and drop the duplicate; empty ids are kept as they are
            // because name-based endpoint recovery can still rescue them.
            if (channel.DeviceId.Length > 0 && !seenDeviceIds.Add(channel.DeviceId))
                continue;

            result.Add(channel);
        }

        return result;
    }

    private static List<AppMixerDefinition> NormalizeAppMixerApps(List<AppMixerDefinition>? apps)
    {
        var result = new List<AppMixerDefinition>();
        if (apps is null) return result;

        // AppMixerViewModel builds a dictionary keyed on Key, so duplicate or blank keys
        // would throw on start instead of just losing the row.
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var app in apps)
        {
            if (app is null) continue;

            if (string.IsNullOrWhiteSpace(app.Key)) continue;
            if (!seenKeys.Add(app.Key)) continue;

            result.Add(app);
        }

        return result;
    }

    private static List<EqPreset> NormalizeEqPresets(List<EqPreset>? presets)
    {
        var result = new List<EqPreset>();
        if (presets is null) return result;

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets)
        {
            if (preset is null) continue;

            preset.Name = (preset.Name ?? "").Trim();
            if (preset.Name.Length == 0) continue;
            if (!seenNames.Add(preset.Name)) continue;

            // JSON "Eq": null overrides the property's non-null default and would NRE in
            // the preset store / EQ editor.
            preset.Eq ??= new EqSettings();
            NormalizeEq(preset.Eq);

            result.Add(preset);
        }

        return result;
    }

    /// <summary>
    /// Repairs the saved scenes: blank names and null entries go, names are unique
    /// (OrdinalIgnoreCase), each mix's channels go through the same normalization as the live
    /// channels, master values are finite/clamped and hotkeys are canonical or dropped when
    /// unparsable or already taken by an earlier scene.
    /// </summary>
    private static List<SceneDefinition> NormalizeScenes(List<SceneDefinition>? scenes)
    {
        var result = new List<SceneDefinition>();
        if (scenes is null) return result;

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenHotkeys = new HashSet<HotkeyGesture>();
        foreach (var scene in scenes)
        {
            if (scene is null) continue;

            scene.Name = (scene.Name ?? "").Trim();
            if (scene.Name.Length == 0) continue;
            if (!seenNames.Add(scene.Name)) continue;

            if (scene.MasterVolume is double volume)
            {
                scene.MasterVolume = double.IsFinite(volume)
                    ? Math.Clamp(volume, MinMasterVolume, MaxMasterVolume)
                    : null;
            }

            scene.Channels = NormalizeChannels(scene.Channels);
            scene.Hotkey = NormalizeHotkey(scene.Hotkey, seenHotkeys);

            result.Add(scene);
            if (result.Count >= MaxScenes) break;
        }

        return result;
    }

    /// <summary>Canonical hotkey text, or null when blank, unparsable or already used.</summary>
    private static string? NormalizeHotkey(string? hotkey, HashSet<HotkeyGesture> seen)
    {
        if (string.IsNullOrWhiteSpace(hotkey)) return null;
        if (!HotkeyGesture.TryParse(hotkey, out var gesture)) return null;
        if (!seen.Add(gesture)) return null;
        return gesture.ToString();
    }

    /// <summary>Repairs one EQ curve: band count, gain array length/range, Q range and low-pass.</summary>
    public static void NormalizeEq(EqSettings eq)
    {
        ArgumentNullException.ThrowIfNull(eq);

        // Only 3- and 6-band layouts exist; anything else is treated as 3-band, matching
        // what EqualizerProvider builds when it sees a non-6 value.
        if (eq.Bands != 6) eq.Bands = 3;
        int bandCount = eq.Bands;

        var gains = eq.GainsDb;
        var normalizedGains = new double[bandCount];
        for (int i = 0; i < bandCount; i++)
        {
            double gain = gains is not null && i < gains.Length ? gains[i] : 0.0;
            normalizedGains[i] = NormalizeBandGain(gain);
        }
        eq.GainsDb = normalizedGains;

        var qs = eq.QValues;
        if (qs is null || qs.Length == 0)
        {
            // Null/empty means "use the band-count default Q" (see EqSettings.QValues).
            eq.QValues = null;
        }
        else
        {
            double defaultQ = EqBands.Q(bandCount);
            var normalizedQs = new double[bandCount];
            for (int i = 0; i < bandCount; i++)
            {
                double q = i < qs.Length ? qs[i] : defaultQ;
                normalizedQs[i] = double.IsFinite(q) && q > 0
                    ? Math.Clamp(q, EqBands.QMin, EqBands.QMax)
                    : defaultQ;
            }
            eq.QValues = normalizedQs;
        }

        eq.LowPassHz = double.IsFinite(eq.LowPassHz)
            ? Math.Clamp(eq.LowPassHz, EqBands.LowPassMinHz, EqBands.LowPassMaxHz)
            : EqBands.LowPassDefaultHz;

        // 1 stage = 12 dB/oct, 2 = 24 dB/oct; EqualizerProvider clamps the same way.
        eq.LowPassSlope = Math.Clamp(eq.LowPassSlope, 1, EqBands.LowPassMaxStages);
    }

    private static double NormalizeGain(double gain)
    {
        if (!double.IsFinite(gain)) return DefaultGain;
        return Math.Clamp(gain, MinGain, MaxGain);
    }

    private static double NormalizeBandGain(double gain)
    {
        if (!double.IsFinite(gain)) return 0.0;
        return Math.Clamp(gain, -EqBands.MaxCutDb, EqBands.MaxBoostDb);
    }
}
