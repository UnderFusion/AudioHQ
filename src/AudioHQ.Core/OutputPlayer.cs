using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioHQ.Core;

internal enum PlayerMode { LowLatency, EventSync, Push }

/// <summary>An initialized player and how much audio it takes per pull.</summary>
internal readonly record struct OutputPlayer(IWavePlayer Player, double PullMs)
{
    /// <summary>
    /// Opens the fastest mode the driver accepts. Short periods are tried only for the
    /// low presets. Some drivers (notably NVIDIA HDMI) also reject event-driven shared
    /// mode, so timer-driven push mode is the last resort.
    /// </summary>
    public static OutputPlayer Open(IAudioEndpoint endpoint, IWaveProvider signal, int latencyMs, string name)
    {
        var mode = latencyMs <= EngineTunables.LowLatencyMaxMs ? PlayerMode.LowLatency : PlayerMode.EventSync;
        while (true)
        {
            try
            {
                var player = Init(endpoint, signal, mode, latencyMs, name);
                double pull = mode switch
                {
                    PlayerMode.LowLatency => (player as LowLatencyPlayer)?.PeriodMs ?? EngineTunables.EnginePeriodMs,
                    PlayerMode.EventSync => EngineTunables.EnginePeriodMs,
                    // Push mode wakes on a coarse timer and may take most of its buffer.
                    _ => latencyMs,
                };
                Log.Write($"OutputChannel '{name}': {mode} init OK, pull={pull:0.0}ms");
                return new OutputPlayer(player, pull);
            }
            catch (Exception ex) when (mode < PlayerMode.Push)
            {
                Log.Write($"OutputChannel '{name}': {mode} init FAILED: {ex.Message}");
                // Every mode opens the same endpoint. None can recover a missing or
                // exclusively held one, but retrying costs little and keeps one path.
                mode++;
            }
        }
    }

    private static IWavePlayer Init(IAudioEndpoint endpoint, IWaveProvider signal, PlayerMode mode, int latencyMs, string name)
    {
        var player = endpoint.OpenPlayer(mode, latencyMs);
        try
        {
            player.Init(signal);
            return player;
        }
        catch
        {
            // A disposal failure must not mask Init's error or prevent the next mode.
            AudioCleanup.Try(player.Dispose, $"OutputChannel '{name}': failed-init client dispose");
            throw;
        }
    }
}
