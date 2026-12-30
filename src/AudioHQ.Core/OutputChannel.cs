using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioHQ.Core;

/// <summary>One mirrored output: buffer -> resample -> EQ -> gain/mute -> WASAPI render.</summary>
public sealed class OutputChannel : IDisposable
{
    private const int ResyncLogIntervalMs = 5000;

    private readonly IAudioEndpoint _endpoint;
    private readonly BufferedWaveProvider _buffer;
    private readonly EqualizerProvider _equalizer;
    private readonly VolumeSampleProvider _volume;
    private readonly IWavePlayer _out;
    private readonly TimeSpan _maxBacklog;
    private readonly string _deviceName;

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
        _maxBacklog = TimeSpan.FromMilliseconds(latencyMs + EngineTunables.ResyncMarginMs);
        Log.Write($"OutputChannel: device='{_deviceName}', capture={captureFormat}, deviceMix={mixFormat}, latency={latencyMs}ms, maxBacklog={_maxBacklog.TotalMilliseconds}ms");

        _buffer = new BufferedWaveProvider(captureFormat)
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromSeconds(EngineTunables.BufferSeconds),
        };

        int targetRate = mixFormat.SampleRate;
        double targetBacklogMs = latencyMs + EngineTunables.TargetBacklogMarginMs;
        ISampleProvider pipeline = new AdaptiveResampler(
            _buffer.ToSampleProvider(),
            targetRate,
            () => _buffer.BufferedDuration.TotalSeconds,
            targetBacklogMs / 1000.0);
        Log.Write($"OutputChannel: adaptive resampling {captureFormat.SampleRate} -> {targetRate}, target backlog={targetBacklogMs:0}ms");

        // Apply the saved mix before the first packet can reach the player. A muted
        // channel must never briefly play at unity during a reconnect.
        _equalizer = new EqualizerProvider(pipeline);
        _equalizer.Configure(eq);
        _volume = new VolumeSampleProvider(_equalizer);
        _muted = muted;
        Gain = gain;

        // Some drivers (notably NVIDIA HDMI) reject event-driven shared mode; fall back to push mode.
        try
        {
            _out = InitPlayer(useEventSync: true, latencyMs);
            Log.Write("OutputChannel: event-sync init OK");
        }
        catch (Exception ex)
        {
            Log.Write($"OutputChannel: event-sync init FAILED: {ex}");
            try
            {
                _out = InitPlayer(useEventSync: false, latencyMs);
                Log.Write("OutputChannel: push-mode init OK");
            }
            catch (Exception pushEx)
            {
                // Diagnose the one cause we can name. Checked only now, AFTER both attempts:
                // pre-empting on a channel-count difference would reject a driver that would
                // have accepted the format anyway.
                if (captureFormat.Channels != mixFormat.Channels)
                {
                    Log.Write($"OutputChannel '{_deviceName}': channel-count mismatch - " +
                              $"source is {captureFormat.Channels}ch, device mix is {mixFormat.Channels}ch");
                    throw new ChannelCountMismatchException(captureFormat.Channels, mixFormat.Channels, pushEx);
                }
                throw;
            }
        }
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

    private IWavePlayer InitPlayer(bool useEventSync, int latencyMs)
    {
        var player = _endpoint.OpenPlayer(useEventSync, latencyMs);
        try
        {
            player.Init(_volume);
            return player;
        }
        catch
        {
            // A disposal failure must not mask Init's error or prevent push-mode fallback.
            AudioCleanup.Try(player.Dispose, $"OutputChannel '{_deviceName}': failed-init client dispose");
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

    private void ApplyVolume() => _volume.Volume = _muted ? 0f : _gain;

    internal void Write(byte[] buffer, int count)
    {
        // The capture thread reads a lock-free snapshot, so one last Write can race a
        // concurrent RemoveOutput; drop it instead of feeding a dead pipeline.
        if (Volatile.Read(ref _disposed) != 0) return;

        // Safety net only: AdaptiveResampler normally holds the backlog near its target,
        // but a stall or a big jump (device hiccup, format glitch) can still overrun it.
        // In that case drop the whole queue rather than let the delay creep up permanently.
        if (_buffer.BufferedDuration > _maxBacklog)
        {
            _buffer.ClearBuffer();
            // Capture is the only writer. Rate-limit before formatting or queuing anything.
            long now = Environment.TickCount64;
            if (now >= _nextResyncLog)
            {
                _nextResyncLog = now + ResyncLogIntervalMs;
                Log.Callbacks.TryWrite($"OutputChannel '{_deviceName}': backlog exceeded {_maxBacklog.TotalMilliseconds}ms, resynced");
            }
        }
        _buffer.AddSamples(buffer, 0, count);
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
