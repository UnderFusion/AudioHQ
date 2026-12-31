using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Optional fixed delay used to line up a fast output with a slower one. Costs nothing while
/// the delay is zero. A change fades between the old and new position over one block, so
/// moving the slider does not click.
/// </summary>
internal sealed class DelayLine(ISampleProvider source) : ISampleProvider
{
    private readonly int _channels = source.WaveFormat.Channels;
    private float[] _ring = [];
    private int _write;
    private int _currentFrames;
    private volatile int _targetFrames;

    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>Callable from the UI thread while audio runs.</summary>
    public void SetDelay(int milliseconds) =>
        _targetFrames = Math.Clamp(milliseconds, 0, EngineTunables.MaxOutputDelayMs) * WaveFormat.SampleRate / 1000;

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        int target = _targetFrames;
        if (target == 0 && _currentFrames == 0) return read;

        if (_ring.Length == 0)
            _ring = new float[(EngineTunables.MaxOutputDelayMs * WaveFormat.SampleRate / 1000 + 1) * _channels];
        else if (_currentFrames == 0)
            Array.Clear(_ring); // Audio from before the last bypass must not come back.

        int from = _currentFrames * _channels;
        int to = target * _channels;
        float step = read == 0 ? 0 : 1f / read;
        var samples = buffer.AsSpan(offset, read);
        for (int i = 0; i < samples.Length; i++)
        {
            _ring[_write] = samples[i];
            float delayed = At(to);
            samples[i] = from == to ? delayed : At(from) + (delayed - At(from)) * (i * step);
            if (++_write == _ring.Length) _write = 0;
        }
        if (read > 0) _currentFrames = target;
        return read;
    }

    private float At(int samplesAgo)
    {
        int index = _write - samplesAgo;
        return _ring[index < 0 ? index + _ring.Length : index];
    }
}
