using AudioHQ.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioHQ.Tests;

// No MMDevice, device enumerator or audio client is created in these tests.
internal sealed class FakeEndpoint(string? id = null) : IAudioEndpoint
{
    public MMDevice Device => throw new NotSupportedException();
    public string Id { get; } = id ?? Guid.NewGuid().ToString("N");
    public string Name => Id;
    public int DisposeCount { get; private set; }
    public FakeCapture Capture { get; } = new();
    public FakePlayer LowLatencyPlayer { get; } = new();
    public FakePlayer EventPlayer { get; } = new();
    public FakePlayer PushPlayer { get; } = new();
    public int MixChannels { get; init; } = 2;
    public Exception? OpenError { get; init; }

    public IWaveIn OpenCapture() => OpenError is null ? Capture : throw OpenError;
    public WaveFormat GetMixFormat() => WaveFormat.CreateIeeeFloatWaveFormat(48000, MixChannels);
    public IWavePlayer OpenPlayer(PlayerMode mode, int latencyMs) => mode switch
    {
        PlayerMode.LowLatency => LowLatencyPlayer,
        PlayerMode.EventSync => EventPlayer,
        _ => PushPlayer,
    };
    public void Dispose() => DisposeCount++;
}
