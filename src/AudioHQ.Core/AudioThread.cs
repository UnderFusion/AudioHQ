using System.Runtime.InteropServices;

namespace AudioHQ.Core;

/// <summary>
/// Registers the calling thread with the Windows multimedia scheduler (MMCSS), so a busy
/// CPU cannot delay a capture or render wake-up long enough to empty a small buffer.
/// </summary>
internal static class AudioThread
{
    [ThreadStatic] private static bool _registered;

    /// <summary>Cheap to call per packet: only the first call on a thread does any work.</summary>
    public static void EnsurePriority()
    {
        if (_registered) return;
        _registered = true;
        // Windows drops the registration when the thread exits, so there is no handle to
        // keep. Failure is not fatal: the thread stays at normal priority.
        uint task = 0;
        if (AvSetMmThreadCharacteristics("Pro Audio", ref task) == 0)
            Log.Callbacks.TryWrite($"AudioThread: MMCSS unavailable (error {Marshal.GetLastPInvokeError()})");
    }

    [DllImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);
}
