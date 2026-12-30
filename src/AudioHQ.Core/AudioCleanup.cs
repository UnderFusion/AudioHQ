namespace AudioHQ.Core;

internal static class AudioCleanup
{
    // A vanished endpoint can fail at any step. Always attempt the remaining releases
    // and preserve the original exception when unwinding a failed start.
    public static void Try(Action release, string operation)
    {
        try { release(); }
        catch (Exception ex) { Log.Write($"{operation} failed: {ex.Message}"); }
    }
}
