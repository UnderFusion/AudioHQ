using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Converts between speaker layouts, so a stereo source can feed a 5.1 receiver and a
/// surround source can feed headphones. Folds missing speakers into the nearest ones at
/// -3 dB without lowering the rest; the limiter catches the rare sum above full scale.
/// </summary>
internal sealed class ChannelMapper : ISampleProvider
{
    private enum Speaker { FrontLeft, FrontRight, Center, Lfe, BackLeft, BackRight, SideLeft, SideRight, BackCenter, Mono }

    private const float Fold = 0.70710678f;

    private readonly ISampleProvider _source;
    private readonly int _in;
    private readonly int _out;
    private readonly float[] _gains; // [output * _in + input]
    private float[] _buffer = [];

    public ChannelMapper(ISampleProvider source, int channels)
    {
        _source = source;
        _in = source.WaveFormat.Channels;
        _out = channels;
        _gains = BuildGains(_in, _out);
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, channels);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        int needed = count / _out * _in;
        if (_buffer.Length < needed) _buffer = new float[needed];
        int frames = _source.Read(_buffer, 0, needed) / _in;
        var input = _buffer.AsSpan(0, frames * _in);
        var output = buffer.AsSpan(offset, frames * _out);
        ReadOnlySpan<float> gains = _gains;
        for (int f = 0; f < frames; f++)
        {
            var from = input.Slice(f * _in, _in);
            for (int o = 0; o < _out; o++)
            {
                float sum = 0;
                var row = gains.Slice(o * _in, _in);
                for (int i = 0; i < from.Length; i++) sum += from[i] * row[i];
                output[f * _out + o] = sum;
            }
        }
        return frames * _out;
    }

    internal static float[] BuildGains(int inputs, int outputs)
    {
        var gains = new float[inputs * outputs];
        var from = Layout(inputs);
        var to = Layout(outputs);
        if (from is null || to is null)
        {
            // An unusual layout has no known positions. Keep the shared channels in order.
            for (int i = 0; i < Math.Min(inputs, outputs); i++) gains[i * inputs + i] = 1;
            return gains;
        }
        for (int i = 0; i < inputs; i++) Route(from[i], 1, i);
        return gains;

        void Route(Speaker speaker, float gain, int input)
        {
            int output = Array.IndexOf(to, speaker);
            if (output >= 0)
            {
                gains[output * inputs + input] += gain;
                return;
            }
            switch (speaker)
            {
                case Speaker.Mono:
                    Route(Speaker.FrontLeft, gain, input);
                    Route(Speaker.FrontRight, gain, input);
                    break;
                // One speaker plays the average, so centred sound keeps its level.
                case Speaker.FrontLeft or Speaker.FrontRight:
                    Route(Speaker.Mono, gain / 2, input);
                    break;
                case Speaker.Center:
                    Route(Speaker.FrontLeft, gain * Fold, input);
                    Route(Speaker.FrontRight, gain * Fold, input);
                    break;
                case Speaker.BackCenter:
                    Route(Speaker.BackLeft, gain * Fold, input);
                    Route(Speaker.BackRight, gain * Fold, input);
                    break;
                // Surround pairs stand in for each other before folding to the front.
                case Speaker.SideLeft or Speaker.BackLeft:
                    Surround(speaker == Speaker.SideLeft ? Speaker.BackLeft : Speaker.SideLeft, Speaker.FrontLeft);
                    break;
                case Speaker.SideRight or Speaker.BackRight:
                    Surround(speaker == Speaker.SideRight ? Speaker.BackRight : Speaker.SideRight, Speaker.FrontRight);
                    break;
                case Speaker.Lfe:
                    break; // Small speakers cannot use it, and the main channels already carry bass.
            }

            void Surround(Speaker twin, Speaker front)
            {
                if (Array.IndexOf(to, twin) >= 0) Route(twin, gain, input);
                else Route(front, gain * Fold, input);
            }
        }
    }

    // Windows channel order for the common speaker setups.
    private static Speaker[]? Layout(int channels) => channels switch
    {
        1 => [Speaker.Mono],
        2 => [Speaker.FrontLeft, Speaker.FrontRight],
        4 => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.BackLeft, Speaker.BackRight],
        5 => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.BackLeft, Speaker.BackRight],
        6 => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackLeft, Speaker.BackRight],
        7 => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackCenter, Speaker.SideLeft, Speaker.SideRight],
        8 => [Speaker.FrontLeft, Speaker.FrontRight, Speaker.Center, Speaker.Lfe, Speaker.BackLeft, Speaker.BackRight, Speaker.SideLeft, Speaker.SideRight],
        _ => null,
    };
}
