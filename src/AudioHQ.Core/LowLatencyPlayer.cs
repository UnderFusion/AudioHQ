using System.Runtime.InteropServices;
using NAudio.Wave;
using static AudioHQ.Core.AudioClient3Interop;

namespace AudioHQ.Core;

/// <summary>
/// Shared-mode player that runs the endpoint at a short engine period (often 3 ms instead of
/// 10) and keeps only <paramref name="queueMs"/> of audio queued in Windows.
///
/// One thread owns every COM object from activation to release, so nothing crosses an
/// apartment. Drivers without short periods fail in <see cref="Init"/>, and the output
/// falls back to the regular players.
/// </summary>
internal sealed class LowLatencyPlayer(string deviceId, int queueMs) : IWavePlayer
{
    private const int EventCallback = 0x00040000;
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(5);
    private const int StreamTimeoutMs = 2000;

    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEvent _play = new(false);
    private readonly ManualResetEvent _stop = new(false);
    private Thread? _thread;
    private int _disposed;
    private volatile bool _playing;

    public event EventHandler<StoppedEventArgs>? PlaybackStopped;

    public WaveFormat OutputWaveFormat { get; private set; } = new();
    public PlaybackState PlaybackState => _playing ? PlaybackState.Playing : PlaybackState.Stopped;

    /// <summary>Audio pulled per wake-up. Known once <see cref="Init"/> returns.</summary>
    public double PeriodMs { get; private set; }

    public float Volume
    {
        get => 1;
        set => throw new NotSupportedException("The output gain belongs to the signal chain.");
    }

    public void Init(IWaveProvider waveProvider)
    {
        OutputWaveFormat = waveProvider.WaveFormat;
        _thread = new Thread(() => Run(waveProvider)) { IsBackground = true, Name = "AudioHQ low-latency render" };
        _thread.Start();
        // WaitAny leaves the driver's own error unwrapped for the caller to report.
        if (Task.WaitAny([_opened.Task], OpenTimeout) < 0) throw new TimeoutException("The low-latency stream did not open.");
        _opened.Task.GetAwaiter().GetResult();
    }

    public void Play()
    {
        _playing = true;
        _play.Set();
    }

    public void Pause() => throw new NotSupportedException();

    public void Stop()
    {
        _stop.Set();
        // A thread still stuck inside the driver has already cost Init its timeout. It sees
        // the stop signal as soon as the driver lets go.
        if (!_opened.Task.IsCompleted) return;
        // PlaybackStopped is raised on the render thread. A handler may stop the player.
        if (_thread is { } thread && thread != Thread.CurrentThread) thread.Join(OpenTimeout);
    }

    private void Run(IWaveProvider source)
    {
        IAudioClient3? client = null;
        IAudioRenderClient? render = null;
        Exception? error = null;
        // Outlives the client below: a running stream may signal it until it is released.
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset);
        try
        {
            client = Activate(deviceId);
            uint queue = Open(client, source.WaveFormat, wake);
            render = GetRenderClient(client);
            _opened.SetResult();

            if (WaitHandle.WaitAny([_stop, _play]) == 0) return;
            AudioThread.EnsurePriority();
            Render(client, render, source, wake, queue);
        }
        catch (Exception ex)
        {
            // Before opening, Init reports the failure. After it, the stream has died.
            if (!_opened.TrySetException(ex)) error = ex;
        }
        finally
        {
            _playing = false;
            if (client is not null) _ = client.Stop();
            Release(render);
            Release(client);
        }
        if (_opened.Task.IsCompletedSuccessfully) PlaybackStopped?.Invoke(this, new StoppedEventArgs(error));
    }

    private uint Open(IAudioClient3 client, WaveFormat format, EventWaitHandle wake)
    {
        uint period = 0;
        WithFormat(format, pointer =>
        {
            Check(client.GetSharedModeEnginePeriod(pointer, out uint standard, out uint step, out uint minimum, out uint maximum));
            // No short period means no gain over the regular player.
            if (minimum >= standard) throw new NotSupportedException("The driver has no short shared-mode period.");
            period = ChoosePeriod((uint)(format.SampleRate * queueMs / 1000 / EngineTunables.LowLatencyPeriodsPerQueue),
                step, minimum, maximum);
            Check(client.InitializeSharedAudioStream(EventCallback, period, pointer, 0));
        });
        Check(client.SetEventHandle(wake.SafeWaitHandle.DangerousGetHandle()));
        Check(client.GetBufferSize(out uint capacity));
        PeriodMs = period * 1000.0 / format.SampleRate;
        // Two periods are the least that survives one late wake-up.
        uint queue = Math.Clamp((uint)(format.SampleRate * queueMs / 1000), Math.Min(2 * period, capacity), capacity);
        Log.Write($"LowLatencyPlayer: period={PeriodMs:0.0}ms, queue={queue * 1000.0 / format.SampleRate:0.0}ms, " +
                  $"capacity={capacity * 1000.0 / format.SampleRate:0.0}ms");
        return queue;
    }

    /// <summary>The largest driver step that does not exceed the wish, within the driver's limits.</summary>
    internal static uint ChoosePeriod(uint wish, uint step, uint minimum, uint maximum)
    {
        if (step == 0) return minimum;
        return Math.Clamp(wish / step * step, minimum, maximum);
    }

    private void Render(IAudioClient3 client, IAudioRenderClient render, IWaveProvider source,
        EventWaitHandle wake, uint queue)
    {
        int frameBytes = source.WaveFormat.BlockAlign;
        byte[] buffer = new byte[queue * frameBytes];
        Fill(render, source, buffer, queue, frameBytes);
        Check(client.Start());

        WaitHandle[] signals = [_stop, wake];
        while (true)
        {
            int signal = WaitHandle.WaitAny(signals, StreamTimeoutMs);
            if (signal == 0) return;
            // A removed endpoint can stop signalling. Padding then reports why.
            Check(client.GetCurrentPadding(out uint padding));
            if (signal == WaitHandle.WaitTimeout) throw new TimeoutException("The output stopped requesting audio.");
            if (padding < queue) Fill(render, source, buffer, queue - padding, frameBytes);
        }
    }

    private static void Fill(IAudioRenderClient render, IWaveProvider source, byte[] buffer, uint frames, int frameBytes)
    {
        int bytes = (int)frames * frameBytes;
        int read = source.Read(buffer, 0, bytes);
        buffer.AsSpan(read, bytes - read).Clear();
        Check(render.GetBuffer(frames, out nint data));
        Marshal.Copy(buffer, 0, data, bytes);
        Check(render.ReleaseBuffer(frames, 0));
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Stop();
        // A stream that never finished opening still owns the events. Let the finalizer
        // release them instead of closing them under a live thread.
        if (_thread is { IsAlive: true }) return;
        _play.Dispose();
        _stop.Dispose();
    }
}
