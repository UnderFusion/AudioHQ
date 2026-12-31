using System;
using System.Runtime.InteropServices;
using System.Threading;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// Keeps one AudioHQ per Windows session. The first copy owns a named mutex and listens
/// on a named event; a later copy signals that event and exits so the first restores
/// its window. The callback stays free of WPF and is marshalled by the caller.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const int AsfwAny = -1;
    private const string ShowSuffix = "-Show";
    private const string InstanceSuffix = "-Instance";

    private Mutex? _mutex;
    private EventWaitHandle? _show;
    private RegisteredWaitHandle? _registration;
    private bool _ownsMutex;

    // Creation of the named objects was refused; the app keeps running unprotected.
    private SingleInstance()
    {
    }

    private SingleInstance(string name)
    {
        // Create the event before the mutex so a copy that loses the race can set the
        // signal before we start listening and it is still there when we do.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}{ShowSuffix}");
        try
        {
            _mutex = new Mutex(false, $@"Local\{name}{InstanceSuffix}");
        }
        catch
        {
            _show.Dispose();
            _show = null;
            throw;
        }
    }

    /// <summary>
    /// Takes the per-session mutex, waiting up to <paramref name="wait"/> for a previous
    /// copy to exit. Returns null after signalling the running copy to show itself.
    /// </summary>
    public static SingleInstance? TryAcquire(string name, TimeSpan wait)
    {
        SingleInstance instance;
        try
        {
            instance = new SingleInstance(name);
        }
        catch (Exception ex)
        {
            // Named objects can be denied by session or security policy. Log it and let
            // the app start rather than refusing to run at all.
            Log.Write($"Single instance unavailable: {ex.Message}");
            return new SingleInstance();
        }

        bool acquired;
        try
        {
            // Ask the running copy to come forward at once, then give one that is just
            // closing the time to finish. If it did, this copy takes over and the request
            // it no longer needs is withdrawn.
            acquired = instance._mutex!.WaitOne(TimeSpan.Zero);
            if (!acquired)
            {
                instance.SignalRunningCopy();
                acquired = instance._mutex.WaitOne(wait);
                if (acquired) instance._show?.Reset();
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous owner died without releasing; the wait still handed us the mutex.
            acquired = true;
        }
        catch (Exception ex)
        {
            Log.Write($"Single instance wait failed: {ex.Message}");
            instance.Dispose();
            return new SingleInstance();
        }

        if (!acquired)
        {
            instance.Dispose();
            return null;
        }

        instance._ownsMutex = true;
        return instance;
    }

    /// <summary>Starts listening for later launches. The callback runs on a pool thread.</summary>
    public void Listen(Action show)
    {
        if (_show is null) return;

        _registration = ThreadPool.RegisterWaitForSingleObject(
            _show,
            (_, timedOut) =>
            {
                if (timedOut) return;
                try { show(); }
                catch (Exception ex) { Log.Write($"Single instance show failed: {ex.Message}"); }
            },
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    private void SignalRunningCopy()
    {
        try
        {
            // The user's click gave this process the foreground; pass that permission on
            // so the already-running copy is allowed to come to the front.
            AllowSetForegroundWindow(AsfwAny);
        }
        catch
        {
            // Best effort: the window still restores, activation may only be throttled.
        }

        try
        {
            _show?.Set();
        }
        catch (ObjectDisposedException)
        {
            // The running copy vanished between our wait and the signal.
        }
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _registration = null;

        _show?.Dispose();
        _show = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); }
                catch (ApplicationException)
                {
                    // Not owned by this thread any more; closing the handle still frees it.
                }
                _ownsMutex = false;
            }
            _mutex.Dispose();
            _mutex = null;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
