using System;
using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace AudioHQ.Core;

/// <summary>
/// One Windows audio session - a single application's playback stream on a render
/// device, exactly as listed by the Windows volume mixer. Wraps the WASAPI session so
/// the UI can read the app's name/icon and drive its own per-app volume and mute.
///
/// Sessions are volatile: an app can stop and its session expire at any moment, so every
/// COM access here is guarded and never throws - a dead session reports its last values
/// and silently ignores writes.
/// </summary>
public sealed class AppSession : IAppSessionInfo
{
    // The panel refreshes every 2 s and one snapshot can hold several sessions of the same
    // process (browsers/Electron). Resolving the exe path and its version resource is the
    // expensive part. Include the session instance in the key so a reused process id
    // cannot label a new app with an old app's name or icon.
    private const int ProcessCacheCapacity = 128;
    private static readonly TimeSpan ProcessCacheTtl = TimeSpan.FromSeconds(30);
    private static readonly BoundedCache<(uint Pid, string Session), ProcessIdentity> ProcessCache =
        new(ProcessCacheCapacity, ProcessCacheTtl);

    // Windows keeps sessions of exited processes around; log a dead pid once per bounded
    // window instead of on every refresh (issue #11). Bounded so it cannot grow forever.
    private static readonly BoundedCache<uint, byte> ProcessFailureLog =
        new(256, TimeSpan.FromMinutes(10));

    private readonly record struct ProcessIdentity(string ExePath, string FriendlyName);

    // Rooting the session's own volume object is enough to keep it usable: its COM reference
    // is independent of the device and the enumerator that produced it, so it survives both
    // going away (the caller disposes the device right after taking the snapshot). The RCW
    // is released by its finalizer when this wrapper is collected - never released manually,
    // because the same COM object may still be reachable from another wrapper.
    private readonly SimpleAudioVolume? _volume;

    internal AppSession(AudioSessionControl control)
    {
        _volume = TryGet(() => control.SimpleAudioVolume);

        ProcessId = TryGet(() => control.GetProcessID);
        IsSystemSounds = TryGet(() => control.IsSystemSoundsSession);
        IconPath = TryGet(() => control.IconPath) ?? "";
        Key = ResolveKey(control, ProcessId);

        // System sounds has a fixed label and identity, and the reconciler drops it anyway,
        // so skip its process lookup (and the COM DisplayName read) entirely.
        string exe = "";
        string friendly;
        if (IsSystemSounds)
        {
            friendly = "System sounds";
        }
        else
        {
            (exe, friendly) = ResolveProcess(ProcessId, Key, control);
        }
        ExecutablePath = exe;
        FriendlyName = friendly;
        AppKey = ResolveAppKey(IsSystemSounds, ExecutablePath, FriendlyName, IconPath);
    }

    /// <summary>OS process id behind the session (0 when unknown).</summary>
    public uint ProcessId { get; }

    /// <summary>Best human label: app file description, else process name, else declared name.</summary>
    public string FriendlyName { get; }

    /// <summary>Full path to the app's exe (for icon extraction in the UI); empty when unavailable.</summary>
    public string ExecutablePath { get; }

    /// <summary>The session's own declared icon path (rarely set); a fallback for the UI.</summary>
    public string IconPath { get; }

    /// <summary>True for the aggregate "System sounds" session.</summary>
    public bool IsSystemSounds { get; }

    /// <summary>Stable identity used to match a session across refreshes.</summary>
    public string Key { get; }

    /// <summary>Stable application identity used to group multiple sessions/processes into one UI row.</summary>
    public string AppKey { get; }

    /// <summary>Per-app volume scalar 0..1 (the app's own slider in the Windows mixer).</summary>
    public float Volume
    {
        get => _volume is null ? 1f : TryGet(() => _volume.Volume);
        set { if (_volume is not null) TryRun(() => _volume.Volume = Math.Clamp(value, 0f, 1f)); }
    }

    /// <summary>Per-app mute state.</summary>
    public bool Muted
    {
        get => _volume is not null && TryGet(() => _volume.Mute);
        set { if (_volume is not null) TryRun(() => _volume.Mute = value); }
    }

    private static string ResolveKey(AudioSessionControl control, uint pid)
    {
        var id = TryGet(() => control.GetSessionInstanceIdentifier);
        return string.IsNullOrEmpty(id) ? $"pid:{pid}" : id!;
    }

    private static string ResolveAppKey(bool isSystemSounds, string exe, string friendly, string iconPath)
    {
        if (isSystemSounds) return "system-sounds";
        if (!string.IsNullOrWhiteSpace(exe))
            return "exe:" + exe.Trim().ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(iconPath))
            return "icon:" + iconPath.Trim().ToUpperInvariant();
        return "name:" + friendly.Trim().ToUpperInvariant();
    }

    private static (string exe, string friendly) ResolveProcess(uint pid, string key, AudioSessionControl control)
    {
        bool cacheable = pid != 0 && !key.StartsWith("pid:", StringComparison.Ordinal);
        if (cacheable && ProcessCache.TryGet((pid, key), out var cached))
            return (cached.ExePath, cached.FriendlyName);

        string displayName = TryGet(() => control.DisplayName) ?? "";
        if (pid == 0) return ("", Clean(displayName) ?? "Unknown");
        var (exe, friendly) = LookupProcess(pid, displayName);
        if (cacheable) ProcessCache.Set((pid, key), new ProcessIdentity(exe, friendly));
        return (exe, friendly);
    }

    // Friendly name priority: exe FileDescription (what the Windows mixer shows) -> process
    // name -> the session's declared DisplayName -> "Unknown".
    private static (string exe, string friendly) LookupProcess(uint pid, string displayName)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);

            string exe = "";
            try { exe = process.MainModule?.FileName ?? ""; }
            catch (Exception ex) { LogProcessFailureOnce(pid, $"AppSession: exe path for pid {pid} unavailable: {ex.Message}"); }

            string? description = null;
            if (exe.Length > 0)
            {
                try { description = Clean(FileVersionInfo.GetVersionInfo(exe).FileDescription); }
                catch (Exception ex) { LogProcessFailureOnce(pid, $"AppSession: version info for '{exe}' failed: {ex.Message}"); }
            }

            string friendly = description ?? Clean(displayName) ?? Clean(process.ProcessName) ?? "Unknown";
            return (exe, friendly);
        }
        catch (Exception ex)
        {
            LogProcessFailureOnce(pid, $"AppSession: process {pid} lookup failed: {ex.Message}");
            return ("", Clean(displayName) ?? "Unknown");
        }
    }

    private static void LogProcessFailureOnce(uint pid, string message)
    {
        if (ProcessFailureLog.TryGet(pid, out _)) return;
        ProcessFailureLog.Set(pid, 0);
        Log.Write(message);
    }

    // Drop resource-string DisplayNames (e.g. "@%SystemRoot%\System32\...,-1") and blanks.
    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('@')) return null;
        return value.Trim();
    }

    private static T TryGet<T>(Func<T> get)
    {
        try { return get(); }
        catch { return default!; }
    }

    private static void TryRun(Action run)
    {
        try { run(); }
        catch (Exception ex) { Log.Write($"AppSession: write failed: {ex.Message}"); }
    }
}
