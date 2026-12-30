using System.Collections.Generic;
using System.Linq;
using AudioHQ.App;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class SceneSanitizerTests : SettingsSandbox
{
    [Fact]
    public void Load_RepairsNullBlankDuplicateScenesAndBadValues()
    {
        WriteLive("""
        {
          "Scenes": [
            null,
            { "Name": "  ", "Hotkey": "Ctrl+Alt+1" },
            { "Name": "Night", "Hotkey": "Ctrl+Alt+1", "MasterVolume": 1.4,
              "Channels": [ { "DeviceId": "dev-1", "Name": "Desk", "Gain": 9.0 }, null ] },
            { "Name": "night", "Hotkey": "Ctrl+Alt+2" },
            { "Name": "Party", "Hotkey": "Ctrl+Alt+1", "MasterVolume": 0.4, "Channels": null }
          ]
        }
        """);

        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal(2, loaded.Scenes.Count);

        var night = loaded.Scenes[0];
        Assert.Equal("Night", night.Name);
        Assert.Equal("Ctrl+Alt+1", night.Hotkey);
        Assert.Equal(MixerSettingsSanitizer.MaxMasterVolume, night.MasterVolume);
        var channel = Assert.Single(night.Channels);
        Assert.Equal("dev-1", channel.DeviceId);
        Assert.Equal(MixerSettingsSanitizer.MaxGain, channel.Gain);

        var party = loaded.Scenes[1];
        Assert.Equal("Party", party.Name);
        Assert.Null(party.Hotkey); // duplicate of Night's combination
        Assert.Equal(0.4, party.MasterVolume);
        Assert.NotNull(party.Channels);
        Assert.Empty(party.Channels);
    }

    [Theory]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Shift+A")]
    [InlineData("nonsense")]
    public void Load_UnparsableHotkeyIsDropped(string hotkey)
    {
        WriteLive($$"""{ "Scenes": [ { "Name": "Night", "Hotkey": "{{hotkey}}" } ] }""");

        Assert.Null(SettingsFile.Load(FilePath)!.Scenes[0].Hotkey);
    }

    [Fact]
    public void Load_ValidHotkeyIsStoredInCanonicalForm()
    {
        WriteLive("""{ "Scenes": [ { "Name": "Night", "Hotkey": "shift+ctrl+z" } ] }""");

        Assert.Equal("Ctrl+Shift+Z", SettingsFile.Load(FilePath)!.Scenes[0].Hotkey);
    }

    [Fact]
    public void Load_ClampsMasterVolume_AndLeavesMissingValuesNull()
    {
        WriteLive("""
        {
          "Scenes": [
            { "Name": "Loud", "MasterVolume": 3.0 },
            { "Name": "Negative", "MasterVolume": -1.0 },
            { "Name": "Quiet", "MasterVolume": 0.25, "MasterMuted": true }
          ]
        }
        """);

        var scenes = SettingsFile.Load(FilePath)!.Scenes;

        Assert.Equal(MixerSettingsSanitizer.MaxMasterVolume, scenes[0].MasterVolume);
        Assert.Null(scenes[0].MasterMuted);
        Assert.Equal(MixerSettingsSanitizer.MinMasterVolume, scenes[1].MasterVolume);
        Assert.Equal(0.25, scenes[2].MasterVolume);
        Assert.True(scenes[2].MasterMuted);
    }

    [Fact]
    public void Load_CapsTheSceneListAtTheMaximum()
    {
        var entries = string.Join(",", Enumerable.Range(0, MixerSettingsSanitizer.MaxScenes + 8)
            .Select(i => $$"""{ "Name": "Scene {{i}}" }"""));
        WriteLive($$"""{ "Scenes": [ {{entries}} ] }""");

        var scenes = SettingsFile.Load(FilePath)!.Scenes;

        Assert.Equal(MixerSettingsSanitizer.MaxScenes, scenes.Count);
        Assert.Equal("Scene 0", scenes[0].Name);
        Assert.Equal($"Scene {MixerSettingsSanitizer.MaxScenes - 1}", scenes[^1].Name);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsScenesThroughTheSettingsFile()
    {
        var settings = new MixerSettings
        {
            Scenes = new List<SceneDefinition>
            {
                new()
                {
                    Name = "Night",
                    Hotkey = "Ctrl+Alt+1",
                    MasterVolume = 0.35,
                    MasterMuted = false,
                    Channels = new List<ChannelDefinition>
                    {
                        new()
                        {
                            DeviceId = "dev-1",
                            DeviceName = "USB DAC",
                            Name = "Desk",
                            Gain = 0.8,
                            Muted = true,
                            Active = true,
                            Focused = true,
                            Eq = new EqSettings
                            {
                                Enabled = true,
                                Bands = 6,
                                GainsDb = new[] { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 },
                                QValues = new[] { 1.0, 1.1, 1.2, 1.3, 1.4, 1.5 },
                                LowPassEnabled = true,
                                LowPassHz = 90,
                                LowPassSlope = 1,
                            },
                        },
                    },
                },
                new() { Name = "Party", MasterMuted = true },
            },
        };

        Assert.True(SettingsFile.Save(settings, FilePath));
        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal(2, loaded.Scenes.Count);

        var night = loaded.Scenes[0];
        Assert.Equal("Night", night.Name);
        Assert.Equal("Ctrl+Alt+1", night.Hotkey);
        Assert.Equal(0.35, night.MasterVolume);
        Assert.False(night.MasterMuted);

        var channel = Assert.Single(night.Channels);
        Assert.Equal("dev-1", channel.DeviceId);
        Assert.Equal("USB DAC", channel.DeviceName);
        Assert.Equal("Desk", channel.Name);
        Assert.Equal(0.8, channel.Gain);
        Assert.True(channel.Muted);
        Assert.True(channel.Active);
        Assert.True(channel.Focused);
        Assert.NotNull(channel.Eq);
        Assert.True(channel.Eq!.Enabled);
        Assert.Equal(6, channel.Eq.Bands);
        Assert.Equal(6.0, channel.Eq.GainsDb[5]);
        Assert.Equal(1.3, channel.Eq.QValues![3]);
        Assert.True(channel.Eq.LowPassEnabled);
        Assert.Equal(90, channel.Eq.LowPassHz);
        Assert.Equal(1, channel.Eq.LowPassSlope);

        var party = loaded.Scenes[1];
        Assert.Equal("Party", party.Name);
        Assert.Null(party.Hotkey);
        Assert.Null(party.MasterVolume);
        Assert.True(party.MasterMuted);
        Assert.NotNull(party.Channels);
        Assert.Empty(party.Channels);
    }
}
