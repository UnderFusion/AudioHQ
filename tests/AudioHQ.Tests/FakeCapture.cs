using NAudio.Wave;

namespace AudioHQ.Tests;

internal sealed class FakeCapture : IWaveIn
{
    public WaveFormat WaveFormat { get; set; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;
    public bool HasHandlers => DataAvailable is not null || RecordingStopped is not null;

    public Action? OnStart { get; set; }
    public bool FailCleanup { get; set; }
    public int StopCount { get; private set; }
    public int DisposeCount { get; private set; }

    public void StartRecording() => OnStart?.Invoke();

    // Save the invocation list, like a callback posted before unsubscription.
    public Action<Exception?> CopyStop()
    {
        var handler = RecordingStopped;
        return error => handler?.Invoke(this, new StoppedEventArgs(error));
    }

    public Action CopyPacket(float value)
    {
        var handler = DataAvailable;
        // 20 ms: enough to fill the start cushion in one packet.
        var samples = Enumerable.Repeat(value, 48 * 20 * 2).ToArray();
        byte[] bytes = new byte[samples.Length * sizeof(float)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        return () => handler?.Invoke(this, new WaveInEventArgs(bytes, bytes.Length));
    }

    public void StopRecording()
    {
        StopCount++;
        RecordingStopped?.Invoke(this, new StoppedEventArgs());
        if (FailCleanup) throw new InvalidOperationException("Capture stop failed");
    }

    public void Dispose()
    {
        DisposeCount++;
        if (FailCleanup) throw new InvalidOperationException("Capture dispose failed");
    }
}
