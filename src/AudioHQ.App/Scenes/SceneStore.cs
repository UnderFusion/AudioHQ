using System;
using System.Collections.Generic;
using System.Linq;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// Owns the saved scenes: the persisted list, the global hotkey registrations and the apply
/// flow. The Scenes window, the tray submenu and the hotkeys all go through here, so there is
/// exactly one place that knows what saving or switching a scene means for the mixer.
///
/// The scene list is the settings object's own list, mutated in place, so the mixer's normal
/// save writes it out without a second copy to keep in sync.
/// </summary>
public sealed class SceneStore : ViewModelBase
{
    /// <summary>Shown on a scene row whose hotkey could not be claimed.</summary>
    public const string HotkeyConflictText = "Used by another app";

    private readonly List<SceneDefinition> _scenes;
    private readonly IHotkeyRegistrar _hotkeys;
    private readonly Func<string, SceneDefinition> _snapshot;
    private readonly Func<SceneDefinition, int> _apply;
    private readonly Action<string, bool> _setStatus;
    private readonly Action _persist;
    private readonly HashSet<HotkeyGesture> _claimed = new();
    private string? _activeSceneName;
    private bool _hotkeysSuspended;

    public SceneStore(
        List<SceneDefinition> scenes,
        IHotkeyRegistrar hotkeys,
        Func<string, SceneDefinition> snapshot,
        Func<SceneDefinition, int> apply,
        Action<string, bool> setStatus,
        Action persist)
    {
        _scenes = scenes ?? new List<SceneDefinition>();
        _hotkeys = hotkeys;
        _snapshot = snapshot;
        _apply = apply;
        _setStatus = setStatus;
        _persist = persist;
        RegisterHotkeys();
    }

    public IReadOnlyList<SceneDefinition> Scenes => _scenes;

    /// <summary>The scene the mixer currently matches, or null once the user edits a strip.</summary>
    public string? ActiveSceneName
    {
        get => _activeSceneName;
        private set
        {
            if (string.Equals(_activeSceneName, value, StringComparison.OrdinalIgnoreCase)) return;
            _activeSceneName = value;
            OnPropertyChanged();
            SceneChanged?.Invoke();
        }
    }

    /// <summary>True while <see cref="Apply"/> is driving the strips (edits are not user edits).</summary>
    public bool IsApplying { get; private set; }

    /// <summary>Raised when a scene is added or removed: a row list has to be rebuilt.</summary>
    public event Action? ListChanged;

    /// <summary>Raised when a scene's content or the active scene changed (no list change).</summary>
    public event Action? SceneChanged;

    public bool IsActive(SceneDefinition scene) =>
        scene is not null
        && string.Equals(scene.Name, _activeSceneName, StringComparison.OrdinalIgnoreCase);

    public SceneDefinition? Find(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return null;
        return _scenes.FirstOrDefault(s => string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Save the live mix under <paramref name="name"/>. An existing name is overwritten (its
    /// hotkey is kept); returns null when the name is blank or the list is full.
    /// </summary>
    public SceneDefinition? Save(string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) return null;

        var existing = Find(trimmed);
        if (existing is not null)
        {
            Overwrite(existing);
            return existing;
        }

        if (_scenes.Count >= MixerSettingsSanitizer.MaxScenes)
        {
            _setStatus($"Scenes are limited to {MixerSettingsSanitizer.MaxScenes}.", true);
            return null;
        }

        var scene = _snapshot(trimmed);
        scene.Name = trimmed;
        _scenes.Add(scene);
        Log.Write($"Scene '{trimmed}' saved ({scene.Channels.Count} outputs)");
        ActiveSceneName = trimmed;
        _setStatus($"Scene '{trimmed}' saved.", false);
        _persist();
        ListChanged?.Invoke();
        return scene;
    }

    /// <summary>Overwrite a scene with the live mix, keeping its name and hotkey.</summary>
    public bool Overwrite(SceneDefinition scene)
    {
        if (scene is null || !_scenes.Contains(scene)) return false;
        var fresh = _snapshot(scene.Name);
        scene.MasterVolume = fresh.MasterVolume;
        scene.MasterMuted = fresh.MasterMuted;
        scene.Channels = fresh.Channels;
        Log.Write($"Scene '{scene.Name}' updated ({scene.Channels.Count} outputs)");
        ActiveSceneName = scene.Name;
        _setStatus($"Scene '{scene.Name}' updated.", false);
        _persist();
        SceneChanged?.Invoke();
        return true;
    }

    /// <summary>Rename a scene. Refuses blank names and names another scene already uses.</summary>
    public bool Rename(SceneDefinition scene, string? newName)
    {
        if (scene is null || !_scenes.Contains(scene)) return false;
        var trimmed = (newName ?? "").Trim();
        if (trimmed.Length == 0 || string.Equals(trimmed, scene.Name, StringComparison.Ordinal)) return false;
        var clash = Find(trimmed);
        if (clash is not null && !ReferenceEquals(clash, scene)) return false;

        var previous = scene.Name;
        bool wasActive = IsActive(scene);
        scene.Name = trimmed;
        if (wasActive) ActiveSceneName = trimmed;
        Log.Write($"Scene '{previous}' renamed to '{trimmed}'");
        _persist();
        SceneChanged?.Invoke();
        return true;
    }

    public bool Delete(SceneDefinition scene)
    {
        if (scene is null) return false;
        bool wasActive = IsActive(scene);
        if (!_scenes.Remove(scene)) return false;
        if (wasActive) ActiveSceneName = null;
        Log.Write($"Scene '{scene.Name}' deleted");
        RegisterHotkeys();
        _persist();
        ListChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Set or clear a scene's global hotkey. Refuses a combination another scene already owns;
    /// a combination another APP owns is accepted and simply shown as unavailable on the row.
    /// </summary>
    public bool SetHotkey(SceneDefinition scene, HotkeyGesture? gesture)
    {
        if (scene is null || !_scenes.Contains(scene)) return false;
        if (gesture is not null && !HotkeyGesture.IsAllowed(gesture.Value.Modifiers, gesture.Value.Key)) return false;

        foreach (var other in _scenes)
        {
            if (ReferenceEquals(other, scene) || other.Hotkey is null) continue;
            if (HotkeyGesture.TryParse(other.Hotkey, out var taken) && taken == gesture) return false;
        }

        scene.Hotkey = gesture?.ToString();
        RegisterHotkeys();
        Log.Write(gesture is null
            ? $"Scene '{scene.Name}': hotkey cleared"
            : $"Scene '{scene.Name}': hotkey {scene.Hotkey}");
        _persist();
        SceneChanged?.Invoke();
        return true;
    }

    /// <summary>Why this scene's hotkey cannot be used, or null when it is fine / unset.</summary>
    public string? HotkeyError(SceneDefinition scene)
    {
        if (scene?.Hotkey is null || _hotkeysSuspended) return null;
        if (!HotkeyGesture.TryParse(scene.Hotkey, out var gesture)) return HotkeyConflictText;
        return _claimed.Contains(gesture) ? null : HotkeyConflictText;
    }

    /// <summary>Apply a scene to the mixer, then persist and report what happened.</summary>
    public void Apply(SceneDefinition scene)
    {
        if (scene is null || !_scenes.Contains(scene)) return;

        int skipped;
        IsApplying = true;
        try
        {
            skipped = _apply(scene);
        }
        finally
        {
            IsApplying = false;
        }

        ActiveSceneName = scene.Name;
        var notice = skipped > 0
            ? $"Scene '{scene.Name}' applied. ({skipped} output{(skipped == 1 ? "" : "s")} not in the mixer)"
            : $"Scene '{scene.Name}' applied.";
        Log.Write(notice);
        _setStatus(notice, false);
        _persist();
        SceneChanged?.Invoke();
    }

    /// <summary>Tray entry point: apply the scene with this name, if it still exists.</summary>
    public void ApplyByName(string? name)
    {
        var scene = Find(name);
        if (scene is not null) Apply(scene);
    }

    /// <summary>Global hotkey fired: apply the scene that owns the combination.</summary>
    public void TriggerHotkey(HotkeyGesture gesture)
    {
        foreach (var scene in _scenes)
        {
            if (scene.Hotkey is null) continue;
            if (HotkeyGesture.TryParse(scene.Hotkey, out var own) && own == gesture)
            {
                Apply(scene);
                return;
            }
        }
    }

    /// <summary>
    /// The user edited a strip, so the mixer no longer matches the active scene. Ignored while
    /// a scene is being applied, where every strip edit is ours.
    /// </summary>
    public void NotifyUserEdited()
    {
        if (IsApplying) return;
        ActiveSceneName = null;
    }

    /// <summary>Release the global combinations while a capture box has focus.</summary>
    public void SuspendHotkeys()
    {
        if (_hotkeysSuspended) return;
        _hotkeysSuspended = true;
        _hotkeys.UnregisterAll();
        _claimed.Clear();
        SceneChanged?.Invoke();
    }

    public void ResumeHotkeys()
    {
        if (!_hotkeysSuspended) return;
        _hotkeysSuspended = false;
        RegisterHotkeys();
        SceneChanged?.Invoke();
    }

    private void RegisterHotkeys()
    {
        _hotkeys.UnregisterAll();
        _claimed.Clear();
        if (_hotkeysSuspended) return;

        foreach (var scene in _scenes)
        {
            if (scene.Hotkey is null) continue;
            if (!HotkeyGesture.TryParse(scene.Hotkey, out var gesture)) continue;
            if (_claimed.Contains(gesture)) continue;

            if (_hotkeys.TryRegister(gesture))
            {
                _claimed.Add(gesture);
                continue;
            }
            Log.Write($"Scene '{scene.Name}': hotkey {gesture} is {HotkeyConflictText.ToLowerInvariant()}");
        }
    }
}
