using AudioHQ.App;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class PlaybackToolsTests
{
    [Fact]
    public void MeterRisesAtOnceAndFallsSteadily()
    {
        Assert.Equal(1, MeterBallistics.Next(0, 1, 0.033));
        double shown = MeterBallistics.Next(1, 0, 0.5);
        Assert.InRange(shown, 0.3, 0.6);
        Assert.Equal(0, MeterBallistics.Next(shown, 0, 1));
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 1)]
    [InlineData(4f, 1)]
    [InlineData(0.0001f, 0)]
    public void MeterScaleIsBounded(float peak, double expected) =>
        Assert.Equal(expected, MeterBallistics.Scale(peak));

    [Theory]
    [InlineData(40u, 48u, 144u, 480u, 144u)]  // below the driver minimum
    [InlineData(240u, 48u, 128u, 480u, 240u)]
    [InlineData(250u, 48u, 128u, 480u, 240u)] // rounded down to a driver step
    [InlineData(900u, 48u, 128u, 480u, 480u)]
    [InlineData(240u, 0u, 128u, 480u, 128u)]
    public void EnginePeriodRespectsTheDriver(uint wish, uint step, uint min, uint max, uint expected) =>
        Assert.Equal(expected, LowLatencyPlayer.ChoosePeriod(wish, step, min, max));

    [Fact]
    public void DelayIsSavedWhileOffAndRepairedWhenDamaged()
    {
        using var engine = new MirrorEngine();
        int edits = 0;
        var channel = new ChannelViewModel(engine, "id", present: false, "TV", 1, () => 30, () => edits++,
            new EqPresetStore([], () => { }), delayMs: 40);
        channel.DelayMs = 120;
        channel.DelayMs = 120;
        Assert.Equal(1, edits);
        Assert.Equal(120, channel.ToDefinition().DelayMs);

        var settings = new MixerSettings();
        Assert.True(settings.ShowLevelMeters);
        Assert.False(settings.OutputDelayEnabled);
        settings.Channels.Add(new ChannelDefinition { DeviceId = "a", DelayMs = -4 });
        settings.Channels.Add(new ChannelDefinition { DeviceId = "b", DelayMs = 9999 });
        MixerSettingsSanitizer.Normalize(settings);
        Assert.Equal([0, 500], settings.Channels.Select(c => c.DelayMs));
    }
}
