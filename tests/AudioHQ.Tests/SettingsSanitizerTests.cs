using System;
using System.IO;
using System.Text.Json;
using AudioHQ.App;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class SettingsSanitizerTests : SettingsSandbox
{
    [Fact]
    public void Load_MissingFile_ReturnsNull_AndCreatesNothing()
    {
        Assert.Null(SettingsFile.Load(FilePath));
        Assert.False(File.Exists(FilePath));
        Assert.False(File.Exists(BackupPath));
    }

    [Fact]
    public void Load_NullListsAndOutOfRangeLatency_ReturnSafeDefaults()
    {
        WriteLive("""
        {
          "SourceDeviceId": "source-1",
          "LatencyMs": 0,
          "Channels": null,
          "AppMixerApps": null,
          "EqPresets": null
        }
        """);

        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal("source-1", loaded.SourceDeviceId);
        Assert.Equal(MixerSettingsSanitizer.DefaultLatencyMs, loaded.LatencyMs);
        Assert.NotNull(loaded.Channels);
        Assert.Empty(loaded.Channels);
        Assert.NotNull(loaded.AppMixerApps);
        Assert.Empty(loaded.AppMixerApps);
        Assert.NotNull(loaded.EqPresets);
        Assert.Empty(loaded.EqPresets);
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(501)]
    [InlineData(9999)]
    public void Load_LatencyOutsideRange_FallsBackToDefault(int latency)
    {
        WriteLive($$"""{ "LatencyMs": {{latency}} }""");

        Assert.Equal(MixerSettingsSanitizer.DefaultLatencyMs, SettingsFile.Load(FilePath)!.LatencyMs);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(500)]
    public void Load_LatencyInsideRange_IsKept(int latency)
    {
        WriteLive($$"""{ "LatencyMs": {{latency}} }""");

        Assert.Equal(latency, SettingsFile.Load(FilePath)!.LatencyMs);
    }

    [Fact]
    public void Load_DuplicateChannels_KeepFirst_AndNullEntriesAreDropped()
    {
        WriteLive("""
        {
          "Channels": [
            null,
            { "DeviceId": "dev-1", "Name": "First", "Gain": 1.0 },
            { "DeviceId": "dev-1", "Name": "Duplicate" },
            { "DeviceId": "DEV-1", "Name": "Case duplicate" },
            { "DeviceId": "dev-2", "Name": "Second" }
          ]
        }
        """);

        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal(2, loaded.Channels.Count);
        Assert.Equal("First", loaded.Channels[0].Name);
        Assert.Equal("dev-2", loaded.Channels[1].DeviceId);
    }

    [Fact]
    public void Load_ChannelWithNullStringsAndExtremeGain_IsRepaired()
    {
        WriteLive("""
        {
          "Channels": [
            { "DeviceId": null, "DeviceName": null, "Name": null, "Gain": 99.0 },
            { "DeviceId": "dev-2", "Name": "Quiet", "Gain": -3.0 },
            { "DeviceId": "dev-3", "Name": "Mid", "Gain": 1.25 }
          ]
        }
        """);

        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal("", loaded.Channels[0].DeviceId);
        Assert.Equal("", loaded.Channels[0].DeviceName);
        Assert.Equal("", loaded.Channels[0].Name);
        Assert.Equal(MixerSettingsSanitizer.MaxGain, loaded.Channels[0].Gain);
        Assert.Equal(MixerSettingsSanitizer.MinGain, loaded.Channels[1].Gain);
        Assert.Equal(1.25, loaded.Channels[2].Gain);
    }

    [Fact]
    public void Load_ChannelEqWithWrongBandCountAndRanges_IsNormalized()
    {
        WriteLive("""
        {
          "Channels": [
            {
              "DeviceId": "dev-1",
              "Eq": {
                "Enabled": true,
                "Bands": 5,
                "GainsDb": [ 99.0, -99.0 ],
                "QValues": [ 9.0, 0.0 ],
                "LowPassEnabled": true,
                "LowPassHz": 9999.0,
                "LowPassSlope": 7
              }
            }
          ]
        }
        """);

        var eq = SettingsFile.Load(FilePath)!.Channels[0].Eq!;

        Assert.Equal(3, eq.Bands);
        Assert.Equal(new[] { EqBands.MaxBoostDb, -EqBands.MaxCutDb, 0.0 }, eq.GainsDb);
        Assert.NotNull(eq.QValues);
        Assert.Equal(3, eq.QValues!.Length);
        Assert.Equal(EqBands.QMax, eq.QValues[0]);
        Assert.Equal(EqBands.Q(3), eq.QValues[1], 3); // non-positive Q -> band default
        Assert.Equal(EqBands.Q(3), eq.QValues[2], 3); // missing entry -> band default
        Assert.Equal(EqBands.LowPassMaxHz, eq.LowPassHz);
        Assert.Equal(EqBands.LowPassMaxStages, eq.LowPassSlope);
    }

    [Fact]
    public void Load_ChannelEqWithNullArrays_IsRepaired()
    {
        WriteLive("""
        {
          "Channels": [
            {
              "DeviceId": "dev-1",
              "Eq": { "Bands": 6, "GainsDb": null, "QValues": null, "LowPassHz": 5.0, "LowPassSlope": 0 }
            }
          ]
        }
        """);

        var eq = SettingsFile.Load(FilePath)!.Channels[0].Eq!;

        Assert.Equal(6, eq.Bands);
        Assert.Equal(6, eq.GainsDb.Length);
        Assert.All(eq.GainsDb, g => Assert.Equal(0.0, g));
        Assert.Null(eq.QValues);
        Assert.Equal(EqBands.LowPassMinHz, eq.LowPassHz);
        Assert.Equal(1, eq.LowPassSlope);
    }

    [Fact]
    public void Load_ChannelWithNullEq_KeepsEqOff()
    {
        WriteLive("""{ "Channels": [ { "DeviceId": "dev-1", "Eq": null } ] }""");

        Assert.Null(SettingsFile.Load(FilePath)!.Channels[0].Eq);
    }

    [Fact]
    public void Load_EqPresetsWithNullEqAndDuplicateNames_AreRepaired()
    {
        WriteLive("""
        {
          "EqPresets": [
            null,
            { "Name": "Bass", "Eq": null },
            { "Name": "Bass", "Eq": { "Bands": 3, "GainsDb": [ 4.0, 0.0, 0.0 ] } },
            { "Name": "  ", "Eq": { "Bands": 3 } },
            { "Name": "Mid", "Eq": { "Bands": 6, "GainsDb": [ 1.0 ] } }
          ]
        }
        """);

        var presets = SettingsFile.Load(FilePath)!.EqPresets;

        Assert.Equal(2, presets.Count);
        Assert.Equal("Bass", presets[0].Name);
        Assert.NotNull(presets[0].Eq);
        Assert.Equal(3, presets[0].Eq.GainsDb.Length);
        Assert.Equal("Mid", presets[1].Name);
        Assert.Equal(6, presets[1].Eq.GainsDb.Length);
        Assert.Equal(1.0, presets[1].Eq.GainsDb[0]);
    }

    [Fact]
    public void Load_AppMixerAppsWithDuplicateKeysAndNullEntries_AreCleaned()
    {
        WriteLive("""
        {
          "AppMixerApps": [
            null,
            { "Key": "spotify", "Pinned": true },
            { "Key": "spotify", "Pinned": false },
            { "Key": "", "Pinned": true },
            { "Key": "discord", "Pinned": false }
          ]
        }
        """);

        var apps = SettingsFile.Load(FilePath)!.AppMixerApps;

        Assert.Equal(2, apps.Count);
        Assert.Equal("spotify", apps[0].Key);
        Assert.True(apps[0].Pinned);
        Assert.Equal("discord", apps[1].Key);
    }

    [Theory]
    [InlineData("""{ "LatencyMs": "fast" }""")]
    [InlineData("""{ "Channels": { "not": "a list" } }""")]
    [InlineData("""{ "Channels": [ { "DeviceId": "dev-1", "Gain": "loud" } ] }""")]
    public void Load_WrongJsonTypes_WithoutBackup_ReturnsNull(string json)
    {
        WriteLive(json);

        Assert.Null(SettingsFile.Load(FilePath));
    }

}
