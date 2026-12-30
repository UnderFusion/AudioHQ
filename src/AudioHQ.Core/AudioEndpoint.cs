using System.Runtime.CompilerServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

[assembly: InternalsVisibleTo("AudioHQ.Tests")]

namespace AudioHQ.Core;

// Keep COM access at the endpoint boundary. The engine can exercise the same ownership
// and event paths with in-memory IWaveIn/IWavePlayer implementations.
internal interface IAudioEndpoint : IDisposable
{
    MMDevice Device { get; }
    string Id { get; }
    string Name { get; }
    IWaveIn OpenCapture();
    WaveFormat GetMixFormat();
    IWavePlayer OpenPlayer(PlayerMode mode, int latencyMs);
}

internal sealed class AudioEndpoint(MMDevice device) : IAudioEndpoint
{
    public MMDevice Device => device;
    public string Id => device.ID;
    public string Name => device.FriendlyName;
    public IWaveIn OpenCapture() => new EventLoopbackCapture(device);

    public WaveFormat GetMixFormat()
    {
        // MMDevice.AudioClient creates a separate client on every access.
        var client = device.AudioClient;
        try { return client.MixFormat; }
        finally { AudioCleanup.Try(client.Dispose, "OutputChannel: mix-format client dispose"); }
    }

    public IWavePlayer OpenPlayer(PlayerMode mode, int latencyMs) => mode == PlayerMode.LowLatency
        ? new LowLatencyPlayer(device.ID, latencyMs)
        : new WasapiOut(device, AudioClientShareMode.Shared, mode == PlayerMode.EventSync, latencyMs);

    public void Dispose() => device.Dispose();
}
