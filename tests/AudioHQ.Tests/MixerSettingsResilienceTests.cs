using System;
using System.IO;
using System.Text.Json;
using AudioHQ.App;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class MixerSettingsResilienceTests : SettingsSandbox
{
    [Fact]
    public void Save_KeepsPreviousFileAsBackup_OnOverwrite()
    {
        SettingsFile.Save(new MixerSettings { SourceDeviceId = "first", LatencyMs = 60 }, FilePath);
        Assert.False(File.Exists(BackupPath)); // nothing to back up on the first write

        SettingsFile.Save(new MixerSettings { SourceDeviceId = "second", LatencyMs = 15 }, FilePath);

        Assert.Equal("second", SettingsFile.Load(FilePath)!.SourceDeviceId);
        Assert.True(File.Exists(BackupPath));
        var backup = JsonSerializer.Deserialize<MixerSettings>(File.ReadAllText(BackupPath))!;
        Assert.Equal("first", backup.SourceDeviceId);
        Assert.Equal(60, backup.LatencyMs);
    }

    [Theory]
    [InlineData("{ \"SourceDeviceId\": \"trunc")]
    [InlineData("{ broken")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1, 2, 3]")]
    public void Load_DamagedLiveFile_RecoversBackup_AndPutsItBackInPlace(string damaged)
    {
        SettingsFile.Save(new MixerSettings { SourceDeviceId = "good", LatencyMs = 60 }, FilePath);
        SettingsFile.Save(new MixerSettings { SourceDeviceId = "newer", LatencyMs = 15 }, FilePath);
        WriteLive(damaged);

        var loaded = SettingsFile.Load(FilePath);

        Assert.NotNull(loaded);
        Assert.Equal("good", loaded!.SourceDeviceId);
        Assert.Equal(60, loaded.LatencyMs);

        // The backup is put back as the live file, so a second load (and the next save)
        // sees the good copy rather than the damaged one.
        Assert.Equal("good", SettingsFile.Load(FilePath)!.SourceDeviceId);
    }

    [Fact]
    public void Load_DamagedLiveFileWithoutBackup_ReturnsNull()
    {
        WriteLive("{ broken");

        Assert.Null(SettingsFile.Load(FilePath));
    }

    [Fact]
    public void Load_DamagedLiveAndDamagedBackup_ReturnsNull()
    {
        WriteLive("{ broken");
        WriteBackup("also broken");

        Assert.Null(SettingsFile.Load(FilePath));
    }

    [Fact]
    public void Load_MissingLiveFileButGoodBackup_RecoversBackup()
    {
        SettingsFile.Save(new MixerSettings { SourceDeviceId = "kept", LatencyMs = 60 }, FilePath);
        SettingsFile.Save(new MixerSettings { SourceDeviceId = "latest", LatencyMs = 15 }, FilePath);
        File.Delete(FilePath);

        var loaded = SettingsFile.Load(FilePath);

        Assert.Equal("kept", loaded!.SourceDeviceId);
        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public void SaveThenLoad_ValidSettings_AreUnchanged()
    {
        var original = new MixerSettings
        {
            SourceDeviceId = "source-1",
            MasterName = "Desk",
            LatencyMs = 60,
            AppMixerDetached = true,
            MainWindowLeft = 240,
            MainWindowTop = 120,
            CheckForUpdatesOnStartup = true,
            Channels =
            {
                new ChannelDefinition
                {
                    DeviceId = "dev-1",
                    DeviceName = "Headphones (USB Audio)",
                    Name = "Headphones",
                    Gain = 1.25,
                    Muted = true,
                    Active = true,
                    Eq = new EqSettings
                    {
                        Enabled = true,
                        Bands = 6,
                        GainsDb = new[] { 3.0, -2.0, 0.0, 0.0, 1.5, 0.0 },
                        QValues = new[] { 0.7, 1.1, 1.1, 1.1, 1.1, 1.1 },
                        LowPassEnabled = true,
                        LowPassHz = 120.0,
                        LowPassSlope = 2,
                    },
                },
            },
            AppMixerApps =
            {
                new AppMixerDefinition { Key = "spotify", Pinned = true },
            },
            EqPresets =
            {
                new EqPreset
                {
                    Name = "Bass",
                    Eq = new EqSettings { Enabled = true, Bands = 3, GainsDb = new[] { 5.0, -2.0, -6.0 } },
                },
            },
        };

        SettingsFile.Save(original, FilePath);
        var loaded = SettingsFile.Load(FilePath)!;

        Assert.Equal("source-1", loaded.SourceDeviceId);
        Assert.Equal("Desk", loaded.MasterName);
        Assert.Equal(60, loaded.LatencyMs);
        Assert.True(loaded.AppMixerDetached);
        Assert.Equal(240, loaded.MainWindowLeft);
        Assert.Equal(120, loaded.MainWindowTop);
        Assert.True(loaded.CheckForUpdatesOnStartup);

        var channel = Assert.Single(loaded.Channels);
        Assert.Equal("dev-1", channel.DeviceId);
        Assert.Equal("Headphones (USB Audio)", channel.DeviceName);
        Assert.Equal("Headphones", channel.Name);
        Assert.Equal(1.25, channel.Gain);
        Assert.True(channel.Muted);
        Assert.True(channel.Active);
        Assert.NotNull(channel.Eq);
        Assert.Equal(6, channel.Eq!.Bands);
        Assert.Equal(new[] { 3.0, -2.0, 0.0, 0.0, 1.5, 0.0 }, channel.Eq.GainsDb);
        Assert.Equal(new[] { 0.7, 1.1, 1.1, 1.1, 1.1, 1.1 }, channel.Eq.QValues!);
        Assert.True(channel.Eq.LowPassEnabled);
        Assert.Equal(120.0, channel.Eq.LowPassHz);
        Assert.Equal(2, channel.Eq.LowPassSlope);

        var app = Assert.Single(loaded.AppMixerApps);
        Assert.Equal("spotify", app.Key);
        Assert.True(app.Pinned);

        var preset = Assert.Single(loaded.EqPresets);
        Assert.Equal("Bass", preset.Name);
        Assert.Equal(new[] { 5.0, -2.0, -6.0 }, preset.Eq.GainsDb);
    }

    [Fact]
    public void CheckForUpdatesOnStartup_DefaultsFalse_AndIsPersisted()
    {
        Assert.False(new MixerSettings().CheckForUpdatesOnStartup);

        SettingsFile.Save(new MixerSettings(), FilePath);

        Assert.False(SettingsFile.Load(FilePath)!.CheckForUpdatesOnStartup);
    }

    [Fact]
    public void Normalize_NonFiniteNumbers_FallBackToSafeDefaults()
    {
        // JSON cannot carry NaN/Infinity through the default serializer, so these come from
        // in-memory damage rather than a file; Normalize still has to make them safe.
        var settings = new MixerSettings
        {
            LatencyMs = 30,
            MainWindowLeft = double.NaN,
            MainWindowTop = double.PositiveInfinity,
            Channels =
            {
                new ChannelDefinition
                {
                    DeviceId = "dev-1",
                    Gain = double.NaN,
                    Eq = new EqSettings
                    {
                        Bands = 3,
                        GainsDb = new[] { double.NaN, double.PositiveInfinity, 4.0 },
                        QValues = new[] { double.NaN, 0.5, 2.0 },
                        LowPassHz = double.NaN,
                        LowPassSlope = 2,
                    },
                },
            },
        };

        MixerSettingsSanitizer.Normalize(settings);

        Assert.Null(settings.MainWindowLeft);
        Assert.Null(settings.MainWindowTop);
        var channel = settings.Channels[0];
        Assert.Equal(MixerSettingsSanitizer.DefaultGain, channel.Gain);
        Assert.Equal(new[] { 0.0, 0.0, 4.0 }, channel.Eq!.GainsDb);
        Assert.Equal(EqBands.Q(3), channel.Eq.QValues![0], 3);
        Assert.Equal(0.5, channel.Eq.QValues[1]);
        Assert.Equal(2.0, channel.Eq.QValues[2]);
        Assert.Equal(EqBands.LowPassDefaultHz, channel.Eq.LowPassHz);
    }
}
