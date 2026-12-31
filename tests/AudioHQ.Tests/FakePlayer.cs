using NAudio.Wave;

namespace AudioHQ.Tests;

internal sealed class FakePlayer : IWavePlayer
{
    private IWaveProvider? _pipeline;
    public float Volume { get; set; }
    public PlaybackState PlaybackState { get; private set; }
    public WaveFormat OutputWaveFormat => _pipeline!.WaveFormat;
    public event EventHandler<StoppedEventArgs>? PlaybackStopped;
    public bool HasHandler => PlaybackStopped is not null;

    public Exception? InitError { get; set; }
    public Action? OnPlay { get; set; }
    public Action? OnStop { get; set; }
    public bool FailDispose { get; set; }
    public int StopCount { get; private set; }
    public int DisposeCount { get; private set; }

    public void Init(IWaveProvider waveProvider)
    {
        if (InitError is not null) throw InitError;
        _pipeline = waveProvider;
    }

    /// <summary>First sample of the second 10 ms pull. The first one plays the start cushion.</summary>
    public float PullSample()
    {
        byte[] bytes = new byte[480 * _pipeline!.WaveFormat.BlockAlign];
        _pipeline.Read(bytes, 0, bytes.Length);
        _pipeline.Read(bytes, 0, bytes.Length);
        return BitConverter.ToSingle(bytes);
    }

    /// <summary>Loudest sample of a single 10 ms pull.</summary>
    public float PullPeak()
    {
        byte[] bytes = new byte[480 * _pipeline!.WaveFormat.BlockAlign];
        _pipeline.Read(bytes, 0, bytes.Length);
        float peak = 0;
        for (int i = 0; i < bytes.Length; i += sizeof(float))
            peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(bytes, i)));
        return peak;
    }

    public void Play()
    {
        OnPlay?.Invoke();
        PlaybackState = PlaybackState.Playing;
    }

    public void Pause() => PlaybackState = PlaybackState.Paused;

    public void Stop()
    {
        StopCount++;
        OnStop?.Invoke();
        PlaybackState = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, new StoppedEventArgs());
    }

    public void Dispose()
    {
        DisposeCount++;
        if (FailDispose) throw new InvalidOperationException("Player dispose failed");
    }
}
