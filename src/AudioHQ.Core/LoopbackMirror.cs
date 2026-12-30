using NAudio.CoreAudioApi;

namespace AudioHQ.Core;

/// <summary>Single-target compatibility API backed by the same pipeline as the app and CLI.</summary>
public sealed class LoopbackMirror : IDisposable
{
    private readonly MirrorEngine _engine = new();
    private readonly string _sourceId;
    private readonly string _targetId;
    private readonly int _latency;
    private bool _disposed;

    public LoopbackMirror(MMDevice source, MMDevice target, int outputLatencyMs = 100)
    {
        _sourceId = source.ID;
        _targetId = target.ID;
        if (string.Equals(_sourceId, _targetId, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Cannot mirror a source to itself.", nameof(target));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputLatencyMs);
        _latency = outputLatencyMs;

        // Successful construction takes ownership. Keep only the identities so a
        // later Start resolves fresh devices even after an unplug or resume.
        AudioCleanup.Try(source.Dispose, "LoopbackMirror: release source snapshot");
        AudioCleanup.Try(target.Dispose, "LoopbackMirror: release target snapshot");
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_engine.IsCapturing) return;
        _engine.StartMirror(_sourceId, _targetId, _latency);
    }

    public void Stop() => _engine.Stop();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine.Dispose();
    }
}
