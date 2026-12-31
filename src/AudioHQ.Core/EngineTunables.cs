namespace AudioHQ.Core;

/// <summary>
/// The engine's tuning numbers, in one place with the reasoning behind them.
///
/// These were scattered as literals across OutputChannel, LoopbackMirror and
/// AdaptiveResampler, where the trade-off each one encodes was invisible - and where two
/// related values (the resync ceiling and the backlog target) could drift into each other
/// without anyone noticing. They are `const`, so the compiler still inlines them and the
/// EQ/resampler hot loops gain no indirection.
///
/// Changing anything here changes how the mirror sounds. Read the comment first.
/// </summary>
internal static class EngineTunables
{
    /// <summary>
    /// How much audio a channel's buffer can hold at all. Only a ceiling for pathological
    /// stalls - the adaptive resampler normally keeps the real backlog near
    /// its target, orders of magnitude below this.
    /// </summary>
    public const int BufferSeconds = 2;

    /// <summary>
    /// Loopback capture buffer. Capacity only: every engine period is read when signalled,
    /// so this covers a stalled thread without adding delay.
    /// </summary>
    public const int CaptureBufferMs = 100;

    /// <summary>The Windows shared-mode engine period used by capture and the regular players.</summary>
    public const double EnginePeriodMs = 10.0;

    /// <summary>
    /// Backlog kept beyond one device pull, covering ordinary delivery jitter. This is only
    /// the starting point: <see cref="BacklogGate"/> raises it when an output underruns.
    /// </summary>
    public const double TargetBacklogMarginMs = 5.0;

    /// <summary>How much the backlog target grows after each jitter underrun, and at most.</summary>
    public const double JitterGrowthMs = 5.0;
    public const double MaxJitterGrowthMs = 60.0;

    /// <summary>A gap shorter than this is jitter. A longer one means the source went quiet.</summary>
    public const double JitterGapSeconds = 0.25;

    /// <summary>Gaps before an output has played this long say nothing about its jitter.</summary>
    public const double JitterSettleSeconds = 0.5;

    /// <summary>
    /// When even the LOWEST backlog of a control window sits this far above the target, the
    /// surplus is skipped at once instead of drained over many seconds.
    /// </summary>
    public const double ResyncMarginMs = 25.0;

    /// <summary>Writer-side ceiling above the preset, for a player that stopped pulling.</summary>
    public const double StallCeilingMs = 200.0;

    /// <summary>Presets up to this value use short engine periods when the driver has them.</summary>
    public const int LowLatencyMaxMs = 15;

    /// <summary>Wake-ups per queued buffer in low-latency mode: enough to ride out a late one.</summary>
    public const int LowLatencyPeriodsPerQueue = 3;

    /// <summary>Limiter threshold, just under full scale (-0.1 dB).</summary>
    public const float LimiterCeiling = 0.989f;

    /// <summary>Limiter recovery time. Short enough to go unnoticed, long enough not to distort bass.</summary>
    public const float LimiterReleaseMs = 120f;

    /// <summary>Longest optional output delay. Covers a slow Bluetooth or TV path.</summary>
    public const int MaxOutputDelayMs = 500;

    /// <summary>Largest ratio deviation the resampler ever applies (0.5% ~= 8 cents of pitch - inaudible).</summary>
    public const double ResamplerMaxCorrection = 0.005;

    /// <summary>Proportional gain: correction per second of trough error (0.01 s error -> max).</summary>
    public const double ResamplerGain = 0.5;

    /// <summary>EMA factor applied to the trough each control tick (~5/s) -> ~1 s settling.</summary>
    public const double ResamplerTroughSmoothing = 0.3;

    /// <summary>Hard cap on the resampler fill loop so a pathological ratio can never spin forever.</summary>
    public const int ResamplerMaxIterations = 8;
}
