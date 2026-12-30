using NAudio.Dsp;
using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Sample-rate converter that continuously nudges its conversion ratio to keep each
/// output's backlog safe. It compensates for the unavoidable drift between the
/// capture-device clock and the output-device clock by gently speeding up or slowing
/// down playback (by a fraction of a percent - inaudible) so the latency holds steady.
///
/// It steers the per-window MINIMUM backlog (the "trough"), not the average. A bursty
/// source - e.g. a wireless endpoint that delivers ~60 ms of audio at a time instead of
/// ~10 ms - makes the backlog saw-tooth by the burst size; controlling the trough keeps
/// that low point above one render pull (so the buffer never starves and feeds silence)
/// while letting the peaks ride as high as the bursts push them. The conversion ratio is
/// recomputed only a few times per second, so it never jitters per callback.
/// It also folds in the fixed capture-rate -> device-rate conversion, so it always runs
/// even when the rates already match (the drift still needs correcting).
/// </summary>
public sealed class AdaptiveResampler : ISampleProvider
{
    // Tuning lives in EngineTunables (const, so these still inline into the hot loop).
    private const double MaxCorrection = EngineTunables.ResamplerMaxCorrection;
    private const double Gain = EngineTunables.ResamplerGain;
    private const double TroughSmoothing = EngineTunables.ResamplerTroughSmoothing;
    private const int MaxIterations = EngineTunables.ResamplerMaxIterations;

    private readonly ISampleProvider _source;
    private readonly WdlResampler _resampler;
    private readonly Func<double> _bufferedSeconds;
    private readonly double _targetSeconds;
    private readonly double _nominalInRate;
    private readonly int _channels;
    private readonly long _controlFrames; // frames per control tick (~0.2 s)

    private double _windowMinFill = double.MaxValue;
    private long _windowFrames;
    private double _smoothedTrough;
    private float[] _offsetBuffer = [];
    private readonly float[] _partialFrame;
    private int _partialSamples;

    public WaveFormat WaveFormat { get; }

    /// <param name="source">Upstream provider (the buffered capture stream).</param>
    /// <param name="targetRate">Output sample rate (the device mix rate).</param>
    /// <param name="bufferedSeconds">Live read of the upstream backlog, in seconds.</param>
    /// <param name="targetSeconds">Trough backlog the controller steers toward.</param>
    public AdaptiveResampler(ISampleProvider source, int targetRate,
                             Func<double> bufferedSeconds, double targetSeconds)
    {
        _source = source;
        _bufferedSeconds = bufferedSeconds;
        _targetSeconds = targetSeconds;
        _smoothedTrough = targetSeconds;
        _channels = source.WaveFormat.Channels;
        _partialFrame = new float[_channels];
        _nominalInRate = source.WaveFormat.SampleRate;
        _controlFrames = targetRate / 5; // recompute the ratio ~5x per second

        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(targetRate, _channels);

        // Same setup WdlResamplingSampleProvider uses; output-driven so each Read pulls
        // exactly as many input frames as the requested output count needs.
        _resampler = new WdlResampler();
        _resampler.SetMode(true, 2, false);
        _resampler.SetFilterParms();
        _resampler.SetFeedMode(false);
        _resampler.SetRates(_nominalInRate, targetRate);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var destination = buffer.AsSpan(offset, count);
        int framesRequested = count / _channels;
        if (framesRequested == 0) return 0;

        double fill = _bufferedSeconds();
        if (fill < _windowMinFill) _windowMinFill = fill;

        // A short input tells WDL to flush. Gather partial reads first, sharing the
        // existing iteration budget with retries for a short ResampleOut.
        int framesProduced = 0;
        int iterations = 0;
        while (framesProduced < framesRequested && iterations < MaxIterations)
        {
            int need = framesRequested - framesProduced;
            int inNeeded = _resampler.ResamplePrepare(need, _channels, out float[] inBuffer, out int inBufferOffset);
            int inGot = PullFrames(inBuffer, inBufferOffset, inNeeded, ref iterations);

            // WDL's upsampling filter in NAudio 2.3 starts at index zero regardless
            // of outBufferIndex. Protect the prefix (including earlier iterations).
            int written = framesProduced * _channels;
            bool useScratch = offset + written != 0;
            if (useScratch && _offsetBuffer.Length < need * _channels)
                _offsetBuffer = new float[need * _channels];
            int outGot = _resampler.ResampleOut(useScratch ? _offsetBuffer : buffer, 0, inGot, need, _channels);
            if (useScratch)
                _offsetBuffer.AsSpan(0, outGot * _channels).CopyTo(destination[written..]);
            framesProduced += outGot;
            if (outGot == 0 || inGot < inNeeded) break;
        }

        _windowFrames += framesProduced;
        if (_windowFrames >= _controlFrames)
        {
            // Drive the smoothed trough toward target. error < 0 means the low point is
            // dipping toward starvation, so slow down (consume less input) to let it refill;
            // error > 0 means we are carrying needless latency, so speed up to drain it.
            _smoothedTrough += TroughSmoothing * (_windowMinFill - _smoothedTrough);
            double error = _smoothedTrough - _targetSeconds;
            double correction = Math.Clamp(error * Gain, -MaxCorrection, MaxCorrection);
            _resampler.SetRates(_nominalInRate * (1.0 + correction), WaveFormat.SampleRate);
            _windowMinFill = double.MaxValue;
            _windowFrames = 0;
        }

        // WasapiOut treats zero as end-of-stream. Return all requested whole frames,
        // preserving any audio produced and silencing only the missing tail.
        int samples = framesRequested * _channels;
        destination[(framesProduced * _channels)..samples].Clear();
        return samples;
    }

    private int PullFrames(float[] buffer, int offset, int frames, ref int iterations)
    {
        int requested = frames * _channels;
        int received = 0;
        if (_partialSamples != 0 && requested != 0)
        {
            Array.Copy(_partialFrame, 0, buffer, offset, _partialSamples);
            received = _partialSamples;
            _partialSamples = 0;
        }

        do
        {
            iterations++;
            int remaining = requested - received;
            if (remaining == 0) break;
            int read = _source.Read(buffer, offset + received, remaining);
            if ((uint)read > (uint)remaining)
                throw new InvalidOperationException("The source returned an invalid sample count.");
            if (read == 0) break;
            received += read;
        } while (received < requested && iterations < MaxIterations);

        if (received == requested) return frames;

        // A gap or the retry limit can split an interleaved frame. Dropping its
        // leading samples would swap channels on every subsequent pull.
        int complete = received / _channels;
        _partialSamples = received - complete * _channels;
        if (_partialSamples != 0)
            Array.Copy(buffer, offset + complete * _channels, _partialFrame, 0, _partialSamples);
        return complete;
    }
}
