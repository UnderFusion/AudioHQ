using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioHQ.Core;

/// <summary>
/// One mirrored output: buffer -> fold down -> resample -> EQ -> gain/mute -> limiter and meter
/// -> delay -> spread out -> WASAPI render. The middle runs on the smaller of the two channel
/// counts, so a surround device costs no more than a stereo one.
/// </summary>
public sealed class OutputChannel : IDisposable
{
    private const int ResyncLogIntervalMs = 5000;

    /// <summary>Longest supported <see cref="DelayMs"/>.</summary>
    public const int MaxDelayMs = EngineTunables.MaxOutputDelayMs;

    private readonly IAudioEndpoint _endpoint;
    private readonly BufferedWaveProvider _buffer;
    private readonly EqualizerProvider _equalizer;
    private readonly VolumeSampleProvider _volume;
    private readonly DelayLine _delay;
    private readonly AdaptiveResampler _resampler;
    private readonly IWavePlayer _out;
    private readonly TimeSpan _maxBacklog;
    private readonly string _deviceName;

    private int _delayMs;
    private float _gain = 1f;
    private bool _muted;
    private int _disposed;
    private volatile bool _stopped;
    private int _writeFailureLogged;
    private long _nextResyncLog;

    /// <summary>
    /// The channel owns this instance once AddOutput succeeds. On failure it remains
    /// the caller's to dispose.
    /// </summary>
    public MMDevice Device => _endpoint.Device;

    /// <summary>
    /// Raised when playback stops on its own - the output device was removed, disabled or
    /// invalidated (sleep/resume, unplug) - as opposed to an intentional Dispose. Fires on
    /// the render thread; marshal before touching UI.
    /// </summary>
    public event Action<OutputChannel, Exception?>? PlaybackStopped;

    public bool HasStopped => _stopped;

    internal OutputChannel(IAudioEndpoint device, WaveFormat captureFormat, int latencyMs,
        float gain = 1, bool muted = false, EqSettings? eq = null)
    {
        _endpoint = device;
        // Cache the name: reading it later off a dead device would hit COM again.
        _deviceName = device.Name;

        var mixFormat = device.GetMixFormat();
        _maxBacklog = TimeSpan.FromMilliseconds(latencyMs + EngineTunables.StallCeilingMs);
        Log.Write($"OutputChannel: device='{_deviceName}', capture={captureFormat}, deviceMix={mixFormat}, latency={latencyMs}ms");

        _buffer = new BufferedWaveProvider(captureFormat)
        {
            DiscardOnBufferOverflow = true,
            // Report an empty buffer instead of padding it with silence, or the backlog gate
            // never learns about a gap. The resampler pads what reaches the player.
            ReadFully = false,
            BufferDuration = TimeSpan.FromSeconds(EngineTunables.BufferSeconds),
        };

        var signal = _buffer.ToSampleProvider();
        if (mixFormat.Channels < captureFormat.Channels) signal = new ChannelMapper(signal, mixFormat.Channels);
        _resampler = new AdaptiveResampler(
            signal,
            mixFormat.SampleRate,
            () => _buffer.BufferedDuration.TotalSeconds,
            (latencyMs + EngineTunables.TargetBacklogMarginMs) / 1000,
            EngineTunables.MaxJitterGrowthMs / 1000,
            LogTiming);

        // Apply the saved mix before the first packet can reach the player. A muted
        // channel must never briefly play at unity during a reconnect.
        _equalizer = new EqualizerProvider(_resampler);
        _equalizer.Configure(eq);
        _volume = new VolumeSampleProvider(_equalizer);
        _muted = muted;
        Gain = gain;
        _delay = new DelayLine(new OutputLimiter(_volume, Level));
        signal = _delay;
        if (mixFormat.Channels > captureFormat.Channels) signal = new ChannelMapper(signal, mixFormat.Channels);

        var opened = OutputPlayer.Open(_endpoint, new MixFormatProvider(signal, mixFormat), latencyMs, _deviceName);
        _out = opened.Player;
        double targetMs = opened.PullMs + EngineTunables.TargetBacklogMarginMs;
        _resampler.Configure(targetMs / 1000, opened.PullMs / 1000);
        Log.Write($"OutputChannel: {captureFormat.SampleRate}Hz/{captureFormat.Channels}ch -> " +
                  $"{mixFormat.SampleRate}Hz/{mixFormat.Channels}ch, target backlog={targetMs:0.0}ms");
        try
        {
            _out.PlaybackStopped += OnOutPlaybackStopped;
            _out.Play();
            if (_stopped) throw new IOException("Playback stopped during startup.");
            Log.Write($"OutputChannel: playing on '{_deviceName}'");
        }
        catch
        {
            AbortActivation();
            throw;
        }
    }

    private void OnOutPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0 || !ReferenceEquals(sender, _out)) return;
        _stopped = true;
        Log.Callbacks.TryWrite($"OutputChannel '{_deviceName}': playback stopped unexpectedly", e.Exception);
        PlaybackStopped?.Invoke(this, e.Exception);
    }

    /// <summary>The per-channel graphic EQ; reconfigure it live via <see cref="EqualizerProvider.Configure"/>.</summary>
    public EqualizerProvider Equalizer => _equalizer;

    public float Gain
    {
        get => _gain;
        set { _gain = float.IsFinite(value) ? Math.Clamp(value, 0f, 2f) : 1f; ApplyVolume(); }
    }

    public bool Muted
    {
        get => _muted;
        set { _muted = value; ApplyVolume(); }
    }

    /// <summary>Peak of what this output plays, after EQ, gain and mute.</summary>
    public LevelMeter Level { get; } = new();

    /// <summary>Extra delay that lines this output up with slower ones.</summary>
    public int DelayMs
    {
        get => _delayMs;
        set { _delayMs = Math.Clamp(value, 0, EngineTunables.MaxOutputDelayMs); _delay.SetDelay(_delayMs); }
    }

    private void ApplyVolume() => _volume.Volume = _muted ? 0f : _gain;

    internal void Write(byte[] buffer, int count)
    {
        // The capture thread reads a lock-free snapshot, so one last Write can race a
        // concurrent RemoveOutput; drop it instead of feeding a dead pipeline.
        if (Volatile.Read(ref _disposed) != 0) return;

        // Safety net only: the resampler steers the backlog and skips stale audio itself.
        // This catches a player that stopped pulling, so playback cannot resume seconds late.
        if (_buffer.BufferedDuration > _maxBacklog)
        {
            _buffer.ClearBuffer();
            LogTiming($"backlog exceeded {_maxBacklog.TotalMilliseconds}ms, cleared");
        }
        _buffer.AddSamples(buffer, 0, count);
    }

    // Called from both audio threads. Rate-limit before queuing; a rare double line is harmless.
    private void LogTiming(string what)
    {
        long now = Environment.TickCount64;
        if (now < Volatile.Read(ref _nextResyncLog)) return;
        Volatile.Write(ref _nextResyncLog, now + ResyncLogIntervalMs);
        Log.Callbacks.TryWrite($"OutputChannel '{_deviceName}': {what}");
    }

    /// <summary>
    /// Records a failure thrown out of <see cref="Write"/>. Logs the first one only: the
    /// capture callback runs ~100 times a second, so a permanently broken output would
    /// otherwise flood the log with the same line.
    /// </summary>
    internal void NoteWriteFailure(Exception ex)
    {
        if (Interlocked.Exchange(ref _writeFailureLogged, 1) != 0) return;
        Log.Callbacks.TryWrite($"OutputChannel '{_deviceName}': write failed, this output is dropping audio", ex);
    }

    internal void AbortActivation() => Close(releaseDevice: false);

    public void Dispose() => Close(releaseDevice: true);

    private void Close(bool releaseDevice)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        string prefix = $"OutputChannel '{_deviceName}'";
        AudioCleanup.Try(() => _out.PlaybackStopped -= OnOutPlaybackStopped, $"{prefix}: detach stop handler");
        AudioCleanup.Try(_out.Stop, $"{prefix}: stop");
        AudioCleanup.Try(_out.Dispose, $"{prefix}: client dispose");
        if (releaseDevice) AudioCleanup.Try(_endpoint.Dispose, $"{prefix}: device dispose");
    }
}
