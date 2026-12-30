using AudioHQ.App;
using AudioHQ.App.ViewModels;
using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class ChannelDeviceSyncTests
{
    [Fact]
    public void FallbackOnAWantedOutput_BlocksFeedbackAndKeepsIntentThroughRemoval()
    {
        using var engine = new MirrorEngine();
        var channel = CreateChannel(engine, "speakers");
        var channels = new[] { channel };
        var devices = new[] { new AudioEndpointIdentity("speakers", "USB") };

        Assert.False(ChannelDeviceSync.Reconcile(channels, devices, "speakers"));
        Assert.True(channel.IsSource);
        Assert.False(channel.IsAvailable);
        Assert.True(channel.WantsActive);

        Assert.False(ChannelDeviceSync.Reconcile(channels, Array.Empty<AudioEndpointIdentity>(), null));
        Assert.False(channel.IsSource);
        Assert.False(channel.IsPresent);
        Assert.False(channel.IsAvailable);
        Assert.True(channel.WantsActive);

        Assert.False(ChannelDeviceSync.Reconcile(channels, devices, null));
        Assert.True(channel.IsAvailable);
    }

    [Fact]
    public void MissingStrip_CannotAdoptSourceByNameOrStealAnotherStripsEndpoint()
    {
        using var engine = new MirrorEngine();
        var missing = CreateChannel(engine, "old");
        var channels = new[] { missing, CreateChannel(engine, "taken") };
        var devices = new List<AudioEndpointIdentity> { new("capture", "USB"), new("taken", "USB") };

        Assert.False(ChannelDeviceSync.Reconcile(channels, devices, "capture"));
        Assert.Equal("old", missing.DeviceId);
        Assert.False(missing.IsPresent);

        devices.Add(new AudioEndpointIdentity("replacement", "USB"));
        Assert.True(ChannelDeviceSync.Reconcile(channels, devices, "capture"));
        Assert.Equal("replacement", missing.DeviceId);
        Assert.True(missing.IsAvailable);
        Assert.True(missing.WantsActive);
        Assert.False(ChannelDeviceSync.Reconcile(channels, devices, "capture"));
    }

    private static ChannelViewModel CreateChannel(MirrorEngine engine, string id) =>
        new(engine, id, true, "Label", 1, () => 30, () => { },
            new EqPresetStore(Array.Empty<EqPreset>(), () => { }), deviceName: "USB") { WantsActive = true };
}
