using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Plays a short click on the SOURCE device. The mirror picks it up like any other sound, so
/// each output plays it after its real delay - which is exactly what has to be lined up.
/// </summary>
public sealed class TestClick : IDisposable
{
    private readonly MMDevice _device;
    private readonly WasapiOut _player;
    private readonly Action _stopped;
    private int _disposed;

    private TestClick(MMDevice device, WasapiOut player, Action stopped)
    {
        _stopped = stopped;
        _device = device;
        _player = player;
    }

    /// <summary>
    /// Opens its own instance of the endpoint. Throws when the device is unavailable.
    /// <paramref name="stopped"/> runs when the device goes away, possibly on an audio thread
    /// and possibly before this method returns.
    /// </summary>
    public static TestClick Start(string deviceId, Action stopped)
    {
        var device = AudioDevices.FindRenderById(deviceId) ?? throw new InvalidOperationException("The source is offline.");
        WasapiOut? player = null;
        try
        {
            player = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
            player.Init(new ClickSignal());
            var click = new TestClick(device, player, stopped);
            player.PlaybackStopped += click.OnStopped;
            player.Play();
            Log.Write("TestClick: started on the source device");
            return click;
        }
        catch
        {
            if (player is not null) AudioCleanup.Try(player.Dispose, "TestClick: failed player dispose");
            AudioCleanup.Try(device.Dispose, "TestClick: failed device dispose");
            throw;
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (Volatile.Read(ref _disposed) == 0) _stopped();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        AudioCleanup.Try(() => _player.PlaybackStopped -= OnStopped, "TestClick: detach");
        AudioCleanup.Try(_player.Dispose, "TestClick: player dispose");
        AudioCleanup.Try(_device.Dispose, "TestClick: device dispose");
        Log.Write("TestClick: stopped");
    }
}
