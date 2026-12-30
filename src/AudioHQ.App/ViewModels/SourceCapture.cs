using System;
using System.Runtime.InteropServices;
using AudioHQ.Core;
using NAudio.CoreAudioApi;

namespace AudioHQ.App.ViewModels;

/// <summary>One recovery pass. Keep the first useful failure even if a fallback starts.</summary>
internal sealed class SourceCapture
{
    private readonly MirrorEngine _engine;
    private SourceCaptureFailure? _failure;

    public SourceCapture(MirrorEngine engine) => _engine = engine;

    public bool TryStart(SourceDevice source)
    {
        // A missing switch target may have failed lookup before Start touched the old capture.
        if (_failure is not null && _engine.IsCapturing && _engine.SourceId == source.Id) return true;

        MMDevice? live = null;
        try
        {
            live = AudioDevices.FindRenderById(source.Id)
                ?? throw new InvalidOperationException("The device is no longer active.");
            _engine.Start(live);
            live = null; // Only a successful Start transfers ownership.
            if (!_engine.IsCapturing)
                throw new InvalidOperationException("Capture stopped during startup.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"Engine.Start failed for '{source.Name}': {ex}");
            if (live is not null || !_engine.IsCapturing)
            {
                // Start publishes the endpoint only on success. A rejected device
                // stays with this caller and is released in the finally block.
                _engine.Stop();
            }
            var failure = new SourceCaptureFailure(source.Name, ex);
            if (_failure is null || !_failure.IsExclusive && failure.IsExclusive)
                _failure = failure;
            return false;
        }
        finally
        {
            AudioDevices.DisposeDevice(live);
        }
    }

    public string? FailureStatus(string? fallbackName) => _failure?.Status(fallbackName);
}

public sealed record SourceCaptureFailure(string SourceName, Exception Error)
{
    public bool IsExclusive => (uint)Error.HResult == 0x8889000A;

    public string Status(string? fallbackName)
    {
        string reason = IsExclusive ? "locked in exclusive mode by another app."
            : Error is COMException ? $"error 0x{Error.HResult:X8}."
            : Error.Message;
        string action = fallbackName is null ? "Pick a different source." : $"Using '{fallbackName}'.";
        return $"Cannot capture '{SourceName}': {reason} {action}";
    }
}
