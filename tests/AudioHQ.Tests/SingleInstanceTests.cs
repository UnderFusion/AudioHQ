using System;
using System.Threading;
using AudioHQ.App;

namespace AudioHQ.Tests;

public sealed class SingleInstanceTests
{
    private static string UniqueName() => $"AudioHQ-Test-{Guid.NewGuid():N}";

    // A mutex is recursive per thread, so a second copy must be simulated on another
    // thread; the same thread would just re-enter the mutex and look like an owner.
    private static bool TryAcquireOnOtherThread(string name, TimeSpan wait)
    {
        bool acquired = false;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var instance = SingleInstance.TryAcquire(name, wait);
                acquired = instance is not null;
                instance?.Dispose();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.Start();
        thread.Join();
        if (error is not null) throw new InvalidOperationException("TryAcquire failed", error);
        return acquired;
    }

    [Fact]
    public void FirstAcquireSucceedsAndSecondIsRefused()
    {
        string name = UniqueName();
        using var first = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));
        Assert.NotNull(first);

        Assert.False(TryAcquireOnOtherThread(name, TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public void SecondAcquireSignalsTheListeningCopy()
    {
        string name = UniqueName();
        using var first = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));
        Assert.NotNull(first);
        using var shown = new ManualResetEventSlim();
        first!.Listen(() => shown.Set());

        Assert.False(TryAcquireOnOtherThread(name, TimeSpan.FromMilliseconds(50)));

        Assert.True(shown.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void SignalBeforeListenIsNotLost()
    {
        string name = UniqueName();
        using var first = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));
        Assert.NotNull(first);

        // The second copy signals before the first has started listening.
        Assert.False(TryAcquireOnOtherThread(name, TimeSpan.FromMilliseconds(50)));

        using var shown = new ManualResetEventSlim();
        first!.Listen(() => shown.Set());

        Assert.True(shown.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void ListenIsNotOneShot()
    {
        string name = UniqueName();
        using var first = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));
        Assert.NotNull(first);
        using var signals = new CountdownEvent(2);
        first!.Listen(() => signals.Signal());

        Assert.False(TryAcquireOnOtherThread(name, TimeSpan.FromMilliseconds(50)));
        Assert.False(TryAcquireOnOtherThread(name, TimeSpan.FromMilliseconds(50)));

        Assert.True(signals.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void AcquireSucceedsAfterTheOwnerDisposes()
    {
        string name = UniqueName();
        var first = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));
        Assert.NotNull(first);
        first!.Dispose();

        using var second = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));

        Assert.NotNull(second);
    }

    [Fact]
    public void AbandonedMutexCountsAsAcquired()
    {
        string name = UniqueName();
        string mutexName = $@"Local\{name}-Instance";
        using var holder = new Mutex(false, mutexName);
        var thread = new Thread(() => holder.WaitOne());
        thread.Start();
        thread.Join();              // the thread exits holding the mutex: abandoned

        using var instance = SingleInstance.TryAcquire(name, TimeSpan.FromSeconds(1));

        Assert.NotNull(instance);
    }
}
