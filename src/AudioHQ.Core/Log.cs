namespace AudioHQ.Core;

/// <summary>Dead-simple file logger: audiohq.log next to the executable.</summary>
public static class Log
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string FilePath { get; } = Path.Combine(AppContext.BaseDirectory, "audiohq.log");

    private static readonly LogFile Writer = new(FilePath, MaxBytes);

    internal static CallbackLog Callbacks { get; } = new(Write);

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                Writer.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch
            {
                // logging must never take the app down
            }
        }
    }
}
