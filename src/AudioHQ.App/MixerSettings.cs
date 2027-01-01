using System;
using System.Collections.Generic;
using System.IO;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>One persisted output channel: which device, the user's label, its gain.</summary>
public sealed class ChannelDefinition
{
    public string DeviceId { get; set; } = "";
    // Last known Windows friendly name, used only to recover when an HDMI/USB driver
    // recreates the same endpoint under a different volatile id.
    public string DeviceName { get; set; } = "";
    public string Name { get; set; } = "";
    public double Gain { get; set; } = 1.0;
    // Absent on channels saved before mute was persisted; defaults to unmuted.
    public bool Muted { get; set; }
    public bool Active { get; set; }
    public bool Focused { get; set; }
    // Extra delay in ms. Kept while the feature is switched off, but not applied.
    public int DelayMs { get; set; }
    // Per-channel graphic EQ; null on channels saved before EQ existed (treated as off).
    public EqSettings? Eq { get; set; }
}

/// <summary>Persisted per-app mixer row state: stable app identity, pin state and order.</summary>
public sealed class AppMixerDefinition
{
    public string Key { get; set; } = "";
    public bool Pinned { get; set; }
}

/// <summary>
/// User-curated mixer state persisted to settings.json in %APPDATA%\AudioHQ (see
/// <see cref="SettingsLocation"/>): the chosen source, latency, and the ordered list of named
/// channels. Survives restarts, rebuilds and framework retargets; a missing file falls back to
/// defaults (first run), and a damaged one is recovered from the backup copy (see
/// <see cref="SettingsFile"/>).
/// </summary>
public sealed class MixerSettings
{
    public string? SourceDeviceId { get; set; }
    // Optional user label for the master strip; null/empty falls back to the source device name.
    public string? MasterName { get; set; }
    public int LatencyMs { get; set; } = 30;
    public List<ChannelDefinition> Channels { get; set; } = new();

    // Per-app mixer layout. Entries are kept even while an app is not currently playing so
    // pinned/order state comes back when the app creates a new audio session later.
    public List<AppMixerDefinition> AppMixerApps { get; set; } = new();

    // The app mixer can live inside the main window or in its own panel beside it.
    // Expanded distinguishes the attached-open and attached-closed states.
    public bool AppMixerDetached { get; set; }
    public bool AppMixerExpanded { get; set; }

    // Last normal main-window position. Null means first launch and uses CenterScreen.
    public double? MainWindowLeft { get; set; }
    public double? MainWindowTop { get; set; }

    // Main-window size, saved only after the user resized it: null keeps the automatic size.
    // The width leaves out the app-mixer panel, which opens and closes on its own.
    public double? MainWindowWidth { get; set; }
    public double? MainWindowHeight { get; set; }

    // Window header look: false = seamless (default), true = a raised bar.
    public bool RaisedHeader { get; set; }

    // App-wide saved EQ presets (shared across channels).
    public List<EqPreset> EqPresets { get; set; } = new();

    // Saved mixes: master level plus every strip, switchable from the Scenes window, the tray
    // submenu or a global hotkey each. Empty until the user saves one.
    public List<SceneDefinition> Scenes { get; set; } = new();

    // Tray behaviour (see TrayController). RunWithWindows mirrors the HKCU Run key.
    public bool CloseToTray { get; set; }
    public bool MinimizeToTray { get; set; }
    public bool LaunchMinimized { get; set; }
    public bool RunWithWindows { get; set; }

    public bool ShowLevelMeters { get; set; } = true;
    // Opt-in: per-output delay controls. Off also means no delay is applied.
    public bool OutputDelayEnabled { get; set; }

    // Opt-in: look for a newer release at startup and while running. Off unless the user enables it.
    public bool CheckForUpdatesOnStartup { get; set; }

    // The version that ran last, so the first start of a newer one can show what changed.
    public string? LastVersion { get; set; }

    private static string FilePath => SettingsLocation.FilePath;

    public static MixerSettings Load()
    {
        try
        {
            // ResolveLoadPath migrates a legacy file across first; with no legacy file it
            // returns null and the live path is still tried so a leftover .bak is recovered.
            var path = ResolveLoadPath() ?? SettingsLocation.FilePath;
            var settings = SettingsFile.Load(path);
            if (settings is null)
            {
                Log.Write("MixerSettings: no usable settings.json, using defaults (first run or unrecoverable)");
                return new MixerSettings();
            }

            Log.Write($"MixerSettings: loaded {settings.Channels.Count} channels, source='{settings.SourceDeviceId}'");
            return settings;
        }
        catch (Exception ex)
        {
            Log.Write($"MixerSettings.Load FAILED, using defaults: {ex}");
            return new MixerSettings();
        }
    }

    /// <summary>
    /// Picks the file to load: the live %APPDATA% copy, or a pre-0.5.35 file left next to the
    /// exe, which is copied across on the way so later saves land in one place. The original is
    /// deliberately left behind rather than deleted. Returns null when neither exists (first run).
    /// </summary>
    private static string? ResolveLoadPath()
    {
        var path = FilePath;
        if (File.Exists(path) || File.Exists(SettingsLocation.BackupFilePath)) return path;

        var legacy = SettingsLocation.LegacyFilePath;
        if (!File.Exists(legacy)) return null;

        try
        {
            Directory.CreateDirectory(SettingsLocation.Directory);
            File.Copy(legacy, path);
            Log.Write($"MixerSettings: migrated settings from '{legacy}' to '{path}'");
            return path;
        }
        catch (Exception ex)
        {
            // Best-effort: read the old file where it lies rather than lose the user's setup.
            Log.Write($"MixerSettings: migration from '{legacy}' failed, loading it in place: {ex.Message}");
            return legacy;
        }
    }

    /// <summary>
    /// Writes settings.json atomically: serialize to a temp file next to it, flush to disk, then
    /// swap it in, keeping the previous file as settings.json.bak. Autosave means this runs
    /// while the user is still working, so a forced kill or power loss mid-write must never
    /// leave a truncated settings.json behind - the old file survives intact until the replace
    /// succeeds. Safe to call repeatedly; never throws.
    /// </summary>
    public void Save() => SettingsFile.Save(this, FilePath);

    internal bool TrySave() => SettingsFile.Save(this, FilePath);
}
