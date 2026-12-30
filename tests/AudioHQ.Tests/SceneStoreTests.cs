using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using AudioHQ.App;

namespace AudioHQ.Tests;

public sealed class SceneStoreTests
{
    /// <summary>Stands in for user32: records claims and can report a combination as taken.</summary>
    private sealed class FakeRegistrar : IHotkeyRegistrar
    {
        public List<HotkeyGesture> Claimed { get; } = new();
        public HashSet<HotkeyGesture> Blocked { get; } = new();
        public int UnregisterCalls { get; private set; }

        public bool TryRegister(HotkeyGesture gesture)
        {
            if (Blocked.Contains(gesture)) return false;
            Claimed.Add(gesture);
            return true;
        }

        public void UnregisterAll()
        {
            UnregisterCalls++;
            Claimed.Clear();
        }
    }

    private sealed class Harness
    {
        public FakeRegistrar Registrar { get; } = new();
        public List<SceneDefinition> Scenes { get; } = new();
        public List<string> Statuses { get; } = new();
        public int Saves { get; private set; }
        public int ApplyCalls { get; private set; }
        public SceneDefinition? Applied { get; private set; }
        public int Skipped { get; set; }
        public SceneStore Store { get; }

        public Harness(params SceneDefinition[] initial)
        {
            Scenes.AddRange(initial);
            SceneStore? store = null;
            store = new SceneStore(
                Scenes,
                Registrar,
                name => new SceneDefinition
                {
                    Name = name,
                    MasterVolume = 0.5,
                    MasterMuted = false,
                    Channels = new List<ChannelDefinition>
                    {
                        new() { DeviceId = "dev-1", DeviceName = "USB DAC", Name = "Desk", Gain = 0.4 },
                    },
                },
                scene =>
                {
                    ApplyCalls++;
                    Applied = scene;
                    // Every strip edit during apply goes through markDirty - it must not clear
                    // the scene that is being applied.
                    store?.NotifyUserEdited();
                    return Skipped;
                },
                (message, _) => Statuses.Add(message),
                () => Saves++);
            Store = store!;
        }
    }

    private static HotkeyGesture Gesture(HotkeyModifiers modifiers, Key key) => new(modifiers, key);

    [Fact]
    public void Save_NewName_AddsScene_ActivatesIt_AndPersists()
    {
        var h = new Harness();

        var scene = h.Store.Save("  Night  ");

        Assert.NotNull(scene);
        Assert.Equal("Night", scene!.Name);
        Assert.Same(scene, Assert.Single(h.Store.Scenes));
        Assert.Equal("Night", h.Store.ActiveSceneName);
        Assert.Equal(1, h.Saves);
        Assert.Equal("Scene 'Night' saved.", Assert.Single(h.Statuses));
        Assert.Equal(0.5, scene.MasterVolume);
        Assert.Equal("dev-1", Assert.Single(scene.Channels).DeviceId);
    }

    [Fact]
    public void Save_BlankName_IsIgnored()
    {
        var h = new Harness();

        Assert.Null(h.Store.Save("   "));
        Assert.Empty(h.Store.Scenes);
        Assert.Equal(0, h.Saves);
        Assert.Empty(h.Statuses);
    }

    [Fact]
    public void Save_ExistingNameOverwrites_AndKeepsTheHotkey()
    {
        var h = new Harness();
        var first = h.Store.Save("Night")!;
        first.Hotkey = "Ctrl+Alt+1";
        first.Channels.Clear();

        var again = h.Store.Save("night");

        Assert.Same(first, again);
        Assert.Same(first, Assert.Single(h.Store.Scenes));
        Assert.Equal("Ctrl+Alt+1", first.Hotkey);
        Assert.Single(first.Channels);
        Assert.Equal(2, h.Saves);
        Assert.Equal("Scene 'Night' updated.", h.Statuses[^1]);
    }

    [Fact]
    public void Save_AtTheCap_IsRejected()
    {
        var initial = Enumerable.Range(0, MixerSettingsSanitizer.MaxScenes)
            .Select(i => new SceneDefinition { Name = $"Scene {i}" })
            .ToArray();
        var h = new Harness(initial);

        Assert.Null(h.Store.Save("One more"));

        Assert.Equal(MixerSettingsSanitizer.MaxScenes, h.Store.Scenes.Count);
        Assert.Equal(0, h.Saves);
        Assert.Contains("limited", h.Statuses[^1]);
    }

    [Fact]
    public void Overwrite_ReplacesTheMix_KeepsNameAndHotkey()
    {
        var scene = new SceneDefinition { Name = "Night", Hotkey = "Ctrl+Alt+1" };
        var h = new Harness(scene);

        Assert.True(h.Store.Overwrite(scene));

        Assert.Equal("Night", scene.Name);
        Assert.Equal("Ctrl+Alt+1", scene.Hotkey);
        Assert.Equal(0.5, scene.MasterVolume);
        Assert.Equal("dev-1", Assert.Single(scene.Channels).DeviceId);
        Assert.Equal("Night", h.Store.ActiveSceneName);
        Assert.Equal(1, h.Saves);
        Assert.False(h.Store.Overwrite(new SceneDefinition { Name = "Not in the list" }));
    }

    [Fact]
    public void Rename_ChangesTheName_AndRefusesBlankOrTakenNames()
    {
        var night = new SceneDefinition { Name = "Night" };
        var party = new SceneDefinition { Name = "Party" };
        var h = new Harness(night, party);

        Assert.True(h.Store.Rename(night, "  Quiet  "));
        Assert.Equal("Quiet", night.Name);

        Assert.False(h.Store.Rename(night, "party"));
        Assert.False(h.Store.Rename(night, "   "));
        Assert.Equal("Quiet", night.Name);
    }

    [Fact]
    public void Rename_KeepsTheActiveSceneActive_NullWhenNone()
    {
        var night = new SceneDefinition { Name = "Night" };
        var other = new SceneDefinition { Name = "Other" };
        var h = new Harness(night, other);

        h.Store.Apply(night);
        Assert.True(h.Store.Rename(night, "Sleep"));
        Assert.Equal("Sleep", h.Store.ActiveSceneName);
        Assert.True(h.Store.IsActive(night));

        // Renaming a scene that is not the active one leaves the active name alone.
        Assert.True(h.Store.Rename(other, "Party"));
        Assert.Equal("Sleep", h.Store.ActiveSceneName);
    }

    [Fact]
    public void Delete_RemovesTheScene_ClearsActive_AndReleasesItsHotkey()
    {
        var night = new SceneDefinition { Name = "Night", Hotkey = "Ctrl+Alt+1" };
        var h = new Harness(night);
        Assert.Single(h.Registrar.Claimed);

        h.Store.Apply(night);
        Assert.Equal("Night", h.Store.ActiveSceneName);

        Assert.True(h.Store.Delete(night));

        Assert.Empty(h.Store.Scenes);
        Assert.Null(h.Store.ActiveSceneName);
        Assert.Empty(h.Registrar.Claimed);
        Assert.Equal(2, h.Saves); // apply + delete
    }

    [Fact]
    public void SetHotkey_RegistersAndReRegistersOnChange()
    {
        var night = new SceneDefinition { Name = "Night" };
        var h = new Harness(night);
        Assert.Empty(h.Registrar.Claimed);

        var first = Gesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, Key.D1);
        Assert.True(h.Store.SetHotkey(night, first));
        Assert.Equal("Ctrl+Alt+1", night.Hotkey);
        Assert.Equal(new[] { first }, h.Registrar.Claimed);
        Assert.Null(h.Store.HotkeyError(night));

        var second = Gesture(HotkeyModifiers.Control | HotkeyModifiers.Shift, Key.F9);
        Assert.True(h.Store.SetHotkey(night, second));
        Assert.Equal("Ctrl+Shift+F9", night.Hotkey);
        Assert.Equal(new[] { second }, h.Registrar.Claimed);

        Assert.True(h.Store.SetHotkey(night, null));
        Assert.Null(night.Hotkey);
        Assert.Empty(h.Registrar.Claimed);
    }

    [Fact]
    public void SetHotkey_RejectsCombinationsAnotherSceneOwns()
    {
        var night = new SceneDefinition { Name = "Night" };
        var party = new SceneDefinition { Name = "Party" };
        var h = new Harness(night, party);
        var gesture = Gesture(HotkeyModifiers.Control, Key.F9);

        Assert.True(h.Store.SetHotkey(night, gesture));
        Assert.False(h.Store.SetHotkey(party, gesture));
        Assert.Null(party.Hotkey);
    }

    [Fact]
    public void HotkeyTakenByAnotherApp_ShowsOnTheRow_ButTheSceneStillApplies()
    {
        var night = new SceneDefinition { Name = "Night" };
        var h = new Harness(night);
        var gesture = Gesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, Key.D1);
        h.Registrar.Blocked.Add(gesture);

        Assert.True(h.Store.SetHotkey(night, gesture));
        Assert.Equal("Ctrl+Alt+1", night.Hotkey);
        Assert.Equal(SceneStore.HotkeyConflictText, h.Store.HotkeyError(night));

        h.Store.Apply(night);
        Assert.Equal(1, h.ApplyCalls);
        Assert.Equal(night, h.Applied);
    }

    [Fact]
    public void SuspendHotkeys_ReleasesEverything_AndResumeClaimsItBack()
    {
        var night = new SceneDefinition { Name = "Night", Hotkey = "Ctrl+Alt+1" };
        var h = new Harness(night);
        Assert.Single(h.Registrar.Claimed);

        h.Store.SuspendHotkeys();
        Assert.Empty(h.Registrar.Claimed);
        Assert.Null(h.Store.HotkeyError(night)); // not a conflict, just paused

        h.Store.ResumeHotkeys();
        Assert.Single(h.Registrar.Claimed);
        Assert.Null(h.Store.HotkeyError(night));
    }

    [Fact]
    public void Apply_SetsActiveScene_ReportsSkippedOutputs_AndSavesOnce()
    {
        var night = new SceneDefinition { Name = "Night" };
        var h = new Harness(night) { Skipped = 1 };

        h.Store.Apply(night);

        Assert.Equal(1, h.ApplyCalls);
        Assert.Same(night, h.Applied);
        Assert.Equal(1, h.Saves);
        Assert.Equal("Scene 'Night' applied. (1 output not in the mixer)", h.Statuses[^1]);
        Assert.Equal("Night", h.Store.ActiveSceneName);
        Assert.True(h.Store.IsActive(night));

        h.Skipped = 2;
        h.Store.Apply(night);
        Assert.Equal("Scene 'Night' applied. (2 outputs not in the mixer)", h.Statuses[^1]);

        h.Skipped = 0;
        h.Store.Apply(night);
        Assert.Equal("Scene 'Night' applied.", h.Statuses[^1]);
        Assert.Equal(3, h.Saves);
    }

    [Fact]
    public void UserEdit_ClearsTheActiveScene()
    {
        var night = new SceneDefinition { Name = "Night" };
        var h = new Harness(night);
        h.Store.Apply(night);
        Assert.Equal("Night", h.Store.ActiveSceneName);

        h.Store.NotifyUserEdited();

        Assert.Null(h.Store.ActiveSceneName);
        Assert.False(h.Store.IsActive(night));
    }

    [Fact]
    public void TriggerHotkey_AndApplyByName_FindTheScene()
    {
        var night = new SceneDefinition { Name = "Night", Hotkey = "Ctrl+Alt+1" };
        var h = new Harness(night);
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+1", out var gesture));

        h.Store.TriggerHotkey(gesture);
        Assert.Equal(1, h.ApplyCalls);
        Assert.Same(night, h.Applied);

        h.Store.ApplyByName("night");
        Assert.Equal(2, h.ApplyCalls);

        h.Store.TriggerHotkey(Gesture(HotkeyModifiers.Control, Key.F9));
        h.Store.ApplyByName("Missing");
        Assert.Equal(2, h.ApplyCalls);
    }

    [Fact]
    public void ScenesViewModel_RebuildsRows_AndSavesFromTheNameBox()
    {
        var night = new SceneDefinition { Name = "Night", Hotkey = "Ctrl+Alt+1" };
        var h = new Harness(night);

        var vm = new ScenesViewModel(h.Store);
        Assert.Single(vm.Rows);
        Assert.False(vm.IsEmpty);
        Assert.Equal("Night", vm.Rows[0].Name);
        Assert.Equal("Ctrl+Alt+1", vm.Rows[0].HotkeyText);
        Assert.False(vm.Rows[0].HasHotkeyError);

        vm.NewName = "Party";
        vm.SaveCurrent();

        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("", vm.NewName);
        Assert.Equal("Party", h.Store.ActiveSceneName);
        Assert.True(vm.Rows[1].IsActive);
        Assert.False(vm.Rows[0].IsActive);
    }

    [Fact]
    public void ScenesViewModel_Row_AppliesRenamesAndCapturesHotkeys()
    {
        var night = new SceneDefinition { Name = "Night" };
        var h = new Harness(night);
        var vm = new ScenesViewModel(h.Store);
        var row = vm.Rows[0];

        row.ApplyCommand.Execute(null);
        Assert.Equal(1, h.ApplyCalls);

        row.UpdateCommand.Execute(null);
        Assert.Equal(2, h.Saves); // apply + update

        row.SetHotkey(Gesture(HotkeyModifiers.Control | HotkeyModifiers.Alt, Key.D2));
        Assert.Equal("Ctrl+Alt+2", row.HotkeyText);
        Assert.Equal("Ctrl+Alt+2", night.Hotkey);

        row.Name = "Sleep";
        Assert.Equal("Sleep", row.Name);
        Assert.Equal("Sleep", night.Name);

        row.DeleteCommand.Execute(null);
        Assert.Empty(vm.Rows);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public void ScenesViewModel_EmptyStore_ShowsEmptyState()
    {
        var h = new Harness();
        var vm = new ScenesViewModel(h.Store);

        Assert.True(vm.IsEmpty);
        Assert.Empty(vm.Rows);
    }
}
