using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Captures the source device via WASAPI loopback and fans the stream out
/// to any number of independent output channels, each with its own gain/mute.
/// </summary>
public sealed class MirrorEngine : IDisposable
{
    // Serialize the entire operation, including opening and closing WASAPI clients.
    // Neither callback takes this lock. Dispose can wait for the capture thread.
    private readonly Lock _lifecycle = new();
    private volatile CaptureSession? _session;

    /// <summary>The engine owns this fresh instance from successful Start until Stop.</summary>
    public MMDevice? Source => _session?.Source.Device;

    /// <summary>Cached at Start so health checks never query a possibly-dead COM object.</summary>
    public string? SourceId => _session?.SourceId;

    public bool IsCapturing => _session?.IsCapturing == true;

    /// <summary>Peak of the captured source signal, before the Windows volume of that device.</summary>
    public LevelMeter SourceLevel { get; } = new();

    /// <summary>
    /// Raised when capture stops on its own - the source device was removed, disabled or
    /// invalidated - as opposed to an intentional <see cref="Stop"/>. The argument is the
    /// driver exception, if any. May fire on a background thread; marshal before touching UI.
    /// </summary>
    public event Action<Exception?>? SourceLost;

    /// <summary>On failure the caller still owns <paramref name="source"/>.</summary>
    public void Start(MMDevice source) => Start(new AudioEndpoint(source));

    /// <summary>Start one route from fresh devices, closing both clients if either step fails.</summary>
    public void StartMirror(string sourceId, string targetId, int latencyMs = 100)
    {
        lock (_lifecycle)
        {
            MMDevice? pending = null;
            try
            {
                pending = AudioDevices.FindRenderById(sourceId)
                    ?? throw new InvalidOperationException("Source is offline.");
                Start(pending);
                pending = null;
                pending = AudioDevices.FindRenderById(targetId)
                    ?? throw new InvalidOperationException("Output is offline.");
                AddOutput(pending, latencyMs);
                pending = null;
            }
            catch
            {
                StopCore();
                if (pending is not null) AudioCleanup.Try(pending.Dispose, "Engine: failed route cleanup");
                throw;
            }
        }
    }

    internal void Start(IAudioEndpoint source)
    {
        lock (_lifecycle)
        {
            StopCore();
            string id = source.Id;
            Log.Write($"Engine.Start: source='{source.Name}'");
            var session = new CaptureSession(this, source, id, source.OpenCapture());
            try
            {
                session.Start();
            }
            catch
            {
                session.Close();
                throw;
            }
        }
    }

    private void ReportLoss(CaptureSession session, Exception? error)
    {
        // NAudio can post an already-copied delegate to a synchronization context.
        if (!ReferenceEquals(_session, session)) return;
        Log.Callbacks.TryWrite("Engine: capture stopped unexpectedly (source lost)", error);
        if (ReferenceEquals(_session, session)) SourceLost?.Invoke(error);
    }

    /// <summary>On failure the caller still owns <paramref name="device"/>.</summary>
    public OutputChannel AddOutput(MMDevice device, int latencyMs = 100) =>
        AddOutput(new AudioEndpoint(device), latencyMs);

    public OutputChannel AddOutput(MMDevice device, int latencyMs, float gain, bool muted, EqSettings? eq) =>
        AddOutput(new AudioEndpoint(device), latencyMs, gain, muted, eq);

    internal OutputChannel AddOutput(IAudioEndpoint device, int latencyMs = 100,
        float gain = 1, bool muted = false, EqSettings? eq = null)
    {
        lock (_lifecycle)
        {
            if (_session is not { IsCapturing: true } session)
                throw new InvalidOperationException("Engine is not capturing.");

            if (string.Equals(device.Id, session.SourceId, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Cannot mirror a source to itself.", nameof(device));
            return session.AddOutput(device, latencyMs, gain, muted, eq);
        }
    }

    public void RemoveOutput(OutputChannel channel)
    {
        lock (_lifecycle)
        {
            _session?.RemoveOutput(channel);
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            StopCore();
        }
    }

    private void StopCore()
    {
        var session = _session;
        if (session is null) return;

        _session = null;
        session.Close();
        AudioCleanup.Try(session.Source.Dispose, "Engine.Stop: source dispose");
    }

    public void Dispose() => Stop();

    // Each capture owns its handlers and snapshot. An in-flight callback can only
    // see outputs from its own session, even if a restart reuses the same endpoint id.
    private sealed class CaptureSession(MirrorEngine engine, IAudioEndpoint source, string id, IWaveIn capture)
    {
        // Only protects publication against an unsolicited stop. Never run driver code,
        // logging or subscribers under this lock.
        private readonly Lock _publication = new();
        private volatile StoppedEventArgs? _stopped;
        private volatile OutputChannel[] _outputs = [];
        private readonly bool _isFloat = MixFormatProvider.IsFloat(capture.WaveFormat);

        public IAudioEndpoint Source => source;
        public string SourceId => id;
        public bool IsCapturing => _stopped is null;

        public void Start()
        {
            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            capture.StartRecording();
            Log.Write($"Engine.Start: capture format={capture.WaveFormat}");

            lock (_publication)
            {
                // A driver can stop before StartRecording even returns. Treat this as
                // a failed Start, without publishing the source or raising SourceLost.
                if (_stopped is not null)
                    throw new InvalidOperationException("Capture stopped during startup.", _stopped.Exception);
                engine._session = this;
            }
        }

        // The engine releases the source separately, only for a published session.
        public void Close()
        {
            var outputs = _outputs;
            _outputs = [];
            AudioCleanup.Try(() => capture.RecordingStopped -= OnRecordingStopped, "Engine.Stop: detach stop handler");
            AudioCleanup.Try(() => capture.DataAvailable -= OnDataAvailable, "Engine.Stop: detach data handler");
            AudioCleanup.Try(capture.StopRecording, "Engine.Stop: StopRecording");
            AudioCleanup.Try(capture.Dispose, "Engine.Stop: capture dispose");
            foreach (var output in outputs)
                AudioCleanup.Try(output.Dispose, "Engine.Stop: output dispose");
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            if (!ReferenceEquals(sender, capture)) return;
            lock (_publication)
            {
                if (_stopped is not null) return;
                _stopped = e;
            }
            engine.ReportLoss(this, e.Exception);
        }

        public OutputChannel AddOutput(IAudioEndpoint device, int latencyMs, float gain, bool muted, EqSettings? eq)
        {
            var current = _outputs;
            var next = new OutputChannel[current.Length + 1];
            current.CopyTo(next, 0);
            var channel = new OutputChannel(device, capture.WaveFormat, latencyMs, gain, muted, eq);
            next[^1] = channel;
            lock (_publication)
            {
                if (IsCapturing && ReferenceEquals(engine._session, this))
                {
                    _outputs = next;
                    return channel;
                }
            }

            // The source died while opening the player. AddOutput never handed the
            // channel back, so the caller still has to release the endpoint.
            channel.AbortActivation();
            throw new InvalidOperationException("Capture stopped while opening the output.");
        }

        public void RemoveOutput(OutputChannel channel)
        {
            var current = _outputs;
            int index = Array.IndexOf(current, channel);
            if (index < 0) return;
            var next = new OutputChannel[current.Length - 1];
            Array.Copy(current, next, index);
            Array.Copy(current, index + 1, next, index, next.Length - index);
            _outputs = next;
            channel.Dispose();
        }

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            if (!ReferenceEquals(sender, capture) || !ReferenceEquals(engine._session, this) || !IsCapturing)
                return;
            // An idle endpoint still wakes the capture, with nothing to deliver.
            if (e.BytesRecorded == 0) return;

            if (_isFloat)
                engine.SourceLevel.Report(OutputLimiter.Peak(
                    MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded))));

            // A concurrent removal may allow one last Write. The disposed guard drops it.
            foreach (var output in _outputs)
            {
                try { output.Write(e.Buffer, e.BytesRecorded); }
                catch (Exception ex) { output.NoteWriteFailure(ex); }
            }
        }
    }
}
