using AudioHQ.Core;

namespace AudioHQ.Tests;

public sealed class CallbackLogTests
{
    [Fact]
    public async Task BlockedWriterDoesNotBlockProducersAndExcessMessagesAreDropped()
    {
        var timeout = TimeSpan.FromSeconds(10);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log = new CallbackLog(message =>
        {
            if (message == "hold")
            {
                entered.SetResult();
                if (!release.Wait(timeout)) drained.TrySetException(new TimeoutException());
            }
            if (message == "last: driver error") drained.TrySetResult();
        });

        try
        {
            Assert.True(log.TryWrite("hold"));
            await entered.Task.WaitAsync(timeout);

            for (int i = 1; i < CallbackLog.Capacity; i++)
                Assert.True(log.TryWrite("queued"));
            Assert.True(log.TryWrite("last", new InvalidOperationException("driver error")));
            Assert.False(log.TryWrite("overflow"));
        }
        finally
        {
            release.Set();
        }

        await drained.Task.WaitAsync(timeout);
    }
}
