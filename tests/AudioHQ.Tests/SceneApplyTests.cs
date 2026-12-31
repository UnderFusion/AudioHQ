using System;
using System.Collections.Generic;
using System.ComponentModel;
using AudioHQ.App;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class SceneApplyTests
{
    /// <summary>
    /// Offline strips: the device half never opens, so gain/mute/EQ/intent are the only thing
    /// under test. That is exactly the state ApplyMix has to keep working in.
    /// </summary>
    private static ChannelViewModel Strip(MirrorEngine engine, string id, string deviceName) =>
        new(engine, id, false, "Label", 1.0, () => 30, () => { },
            new EqPresetStore(Array.Empty<EqPreset>(), () => { }), deviceName: deviceName);

    [Fact]
    public void Apply_SetsMasterAndStripsById_AndLeavesOtherStripsAlone()
    {
        using var engine = new MirrorEngine();
        var desk = Strip(engine, "dev-1", "USB DAC");
        var spare = Strip(engine, "dev-2", "Speakers");
        var scene = new SceneDefinition
        {
            Name = "Night",
            MasterVolume = 0.25,
            MasterMuted = true,
            Channels = new List<ChannelDefinition>
            {
                new()
                {
                    DeviceId = "dev-1", DeviceName = "USB DAC", Name = "Desk",
                    Gain = 0.4, Muted = true, Active = true,
                },
            },
        };
        double? volume = null;
        bool? muted = null;

        int skipped = SceneApplier.Apply(scene, new[] { desk, spare }, v => volume = v, m => muted = m);

        Assert.Equal(0, skipped);
        Assert.Equal(0.25, volume);
        Assert.True(muted);

        Assert.Equal(0.4, desk.Gain);
        Assert.True(desk.IsMuted);
        Assert.True(desk.WantsActive);

        Assert.Equal(1.0, spare.Gain);
        Assert.False(spare.IsMuted);
        Assert.False(spare.WantsActive);
    }

    [Fact]
    public void Apply_LeavesTheMasterAlone_WhenTheSceneDoesNotCarryIt()
    {
        using var engine = new MirrorEngine();
        var masterCalls = 0;

        int skipped = SceneApplier.Apply(
            new SceneDefinition { Name = "Night" },
            Array.Empty<ChannelViewModel>(),
            _ => masterCalls++,
            _ => masterCalls++);

        Assert.Equal(0, skipped);
        Assert.Equal(0, masterCalls);
    }

    [Fact]
    public void Apply_MatchesByDeviceName_WhenTheEndpointIdChanged()
    {
        using var engine = new MirrorEngine();
        var desk = Strip(engine, "new-id", "USB DAC");
        var scene = new SceneDefinition
        {
            Name = "Night",
            Channels = new List<ChannelDefinition>
            {
                new() { DeviceId = "old-id", DeviceName = "USB DAC", Gain = 0.3, Active = true },
            },
        };

        int skipped = SceneApplier.Apply(scene, new[] { desk }, _ => { }, _ => { });

        Assert.Equal(0, skipped);
        Assert.Equal(0.3, desk.Gain);
        Assert.True(desk.WantsActive);
    }

    [Fact]
    public void Apply_SkipsANameThatIsNotUnique_AndCountsEveryUnmatchedChannel()
    {
        using var engine = new MirrorEngine();
        var first = Strip(engine, "id-1", "USB DAC");
        var second = Strip(engine, "id-2", "USB DAC");
        var scene = new SceneDefinition
        {
            Name = "Night",
            Channels = new List<ChannelDefinition>
            {
                new() { DeviceId = "gone", DeviceName = "USB DAC", Gain = 0.3, Active = true },
                new() { DeviceId = "also-gone", DeviceName = "Headset", Gain = 0.2, Active = true },
                new() { DeviceId = "no-name", DeviceName = "", Gain = 0.6, Active = true },
            },
        };

        int skipped = SceneApplier.Apply(scene, new[] { first, second }, _ => { }, _ => { });

        Assert.Equal(3, skipped);
        Assert.Equal(1.0, first.Gain);
        Assert.Equal(1.0, second.Gain);
        Assert.False(first.WantsActive);
        Assert.False(second.WantsActive);
    }

    [Fact]
    public void Apply_StripsThatEndUpOffOrMutedAreTouchedBeforeTheRest()
    {
        using var engine = new MirrorEngine();
        var loud = Strip(engine, "a", "A");
        var quiet = Strip(engine, "b", "B");
        var order = new List<string>();
        loud.PropertyChanged += (_, e) => Record(order, "a", e);
        quiet.PropertyChanged += (_, e) => Record(order, "b", e);

        var scene = new SceneDefinition
        {
            Name = "Night",
            Channels = new List<ChannelDefinition>
            {
                new() { DeviceId = "a", DeviceName = "A", Gain = 0.5, Active = true, Muted = false },
                new() { DeviceId = "b", DeviceName = "B", Gain = 0.2, Active = false, Muted = false },
            },
        };

        SceneApplier.Apply(scene, new[] { loud, quiet }, _ => { }, _ => { });

        Assert.NotEmpty(order);
        Assert.Equal("b", order[0]);
        Assert.Contains("a", order);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplyMix_ChangesTheLevelOnlyWhileMuted(bool endsMuted)
    {
        using var engine = new MirrorEngine();
        var strip = Strip(engine, "dev-1", "USB DAC");
        strip.IsMuted = !endsMuted;
        var mutedAtChange = new List<bool>();
        strip.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ChannelViewModel.Gain) or nameof(ChannelViewModel.EqEnabled))
                mutedAtChange.Add(strip.IsMuted);
        };

        strip.ApplyMix(new ChannelDefinition
        {
            DeviceId = "dev-1", Gain = 0.5, Muted = endsMuted, Active = true, Eq = new EqSettings { Enabled = true },
        });

        Assert.NotEmpty(mutedAtChange);
        Assert.DoesNotContain(false, mutedAtChange);
        Assert.Equal(endsMuted, strip.IsMuted);
    }

    [Fact]
    public void ApplyMix_StoresTheOnIntent_ForAnOfflineStrip()
    {
        using var engine = new MirrorEngine();
        var strip = Strip(engine, "dev-1", "USB DAC");
        Assert.False(strip.IsAvailable);

        strip.ApplyMix(new ChannelDefinition { DeviceId = "dev-1", Gain = 0.5, Active = true });
        Assert.True(strip.WantsActive);
        Assert.False(strip.IsActive);

        strip.ApplyMix(new ChannelDefinition { DeviceId = "dev-1", Gain = 0.5, Active = false });
        Assert.False(strip.WantsActive);
        Assert.False(strip.IsActive);
    }

    [Fact]
    public void ApplyMix_LoadsTheSceneEq_WithoutLinkingTheLiveCurve()
    {
        using var engine = new MirrorEngine();
        var strip = Strip(engine, "dev-1", "USB DAC");
        var saved = new EqSettings { Enabled = true, Bands = 3, GainsDb = new[] { 3.0, 0.0, -2.0 } };

        strip.ApplyMix(new ChannelDefinition { DeviceId = "dev-1", Gain = 1.0, Eq = saved });

        Assert.True(strip.EqEnabled);
        Assert.Equal(3.0, strip.Eq.Bands[0].GainDb);
        Assert.Equal(-2.0, strip.Eq.Bands[2].GainDb);

        strip.Eq.Bands[0].GainDb = -6.0;
        Assert.Equal(3.0, saved.GainsDb[0]);

        // A snapshot without an EQ curve switches the strip's EQ off.
        strip.ApplyMix(new ChannelDefinition { DeviceId = "dev-1", Gain = 1.0, Eq = null });
        Assert.False(strip.EqEnabled);
        Assert.Equal(0.0, strip.Eq.Bands[0].GainDb);
    }

    [Fact]
    public void Capture_DeepCopiesTheEq_AndTakesTheMaster()
    {
        using var engine = new MirrorEngine();
        var strip = Strip(engine, "dev-1", "USB DAC");
        strip.Eq.Bands[1].GainDb = 4.0;

        var scene = SceneApplier.Capture("Night", 0.5, false, new[] { strip });

        Assert.Equal("Night", scene.Name);
        Assert.Equal(0.5, scene.MasterVolume);
        Assert.False(scene.MasterMuted);
        var mix = Assert.Single(scene.Channels);
        Assert.Equal("dev-1", mix.DeviceId);
        Assert.Equal("USB DAC", mix.DeviceName);
        Assert.NotNull(mix.Eq);
        Assert.Equal(4.0, mix.Eq!.GainsDb[1]);

        strip.Eq.Bands[1].GainDb = -4.0;
        Assert.Equal(4.0, mix.Eq.GainsDb[1]);
    }

    private static void Record(List<string> order, string strip, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ChannelViewModel.Gain) or nameof(ChannelViewModel.IsMuted)) order.Add(strip);
    }
}
