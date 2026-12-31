using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// Hands the finished float signal to a player under the device's own mix format. That
/// format names the speaker positions, which a plain float format cannot, and Windows then
/// has nothing left to convert.
/// </summary>
internal sealed class MixFormatProvider(ISampleProvider source, WaveFormat mixFormat) : IWaveProvider
{
    private float[] _samples = [];

    public WaveFormat WaveFormat { get; } =
        IsFloat(mixFormat) && mixFormat.Channels == source.WaveFormat.Channels ? mixFormat : source.WaveFormat;

    public int Read(byte[] buffer, int offset, int count)
    {
        int needed = count / sizeof(float);
        if (_samples.Length < needed) _samples = new float[needed];
        int bytes = source.Read(_samples, 0, needed) * sizeof(float);
        Buffer.BlockCopy(_samples, 0, buffer, offset, bytes);
        return bytes;
    }

    internal static bool IsFloat(WaveFormat format) => format.BitsPerSample == 32 &&
        (format.Encoding == WaveFormatEncoding.IeeeFloat ||
         format is WaveFormatExtensible { SubFormat: var sub } && sub == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
}
