using NAudio.CoreAudioApi;

namespace AudioHQ.Core;

/// <summary>
/// Loopback capture woken by the audio engine for every period (~10 ms).
///
/// NAudio's own WasapiLoopbackCapture polls a 100 ms buffer at half its length, which hands
/// the mirror one ~50 ms lump at a time - and every output then has to carry that much extra
/// delay. Event-driven loopback works on Windows 10 1703 and later. The long buffer only
/// protects against a stalled capture thread; it adds no delay, because each period is read
/// as soon as it is signalled.
/// </summary>
internal sealed class EventLoopbackCapture : WasapiCapture
{
    public EventLoopbackCapture(MMDevice device)
        : base(device, useEventSync: true, EngineTunables.CaptureBufferMs) =>
        DataAvailable += (_, _) => AudioThread.EnsurePriority();

    protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
        AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
}
