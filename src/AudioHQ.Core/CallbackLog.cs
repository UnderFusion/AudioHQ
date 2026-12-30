using System.Threading.Channels;

namespace AudioHQ.Core;

/// <summary>One asynchronous reader. Audio callbacks drop diagnostics when the file
/// writer falls behind, without waiting for space or scheduling work per packet.</summary>
internal sealed class CallbackLog
{
    internal const int Capacity = 32;
    private readonly Channel<(string Message, Exception? Error)> _messages =
        Channel.CreateBounded<(string, Exception?)>(new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            AllowSynchronousContinuations = false,
        });

    public CallbackLog(Action<string> write) => _ = DrainAsync(write);

    public bool TryWrite(string message, Exception? error = null) =>
        _messages.Writer.TryWrite((message, error));

    private async Task DrainAsync(Action<string> write)
    {
        await foreach (var (message, error) in _messages.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { write(error is null ? message : $"{message}: {error.Message}"); }
            catch { /* Even formatting a driver exception can fail. Keep draining. */ }
        }
    }
}
