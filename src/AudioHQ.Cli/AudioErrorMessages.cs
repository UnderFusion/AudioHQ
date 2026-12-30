using System.Runtime.InteropServices;
using AudioHQ.Core;

namespace AudioHQ.Cli;

/// <summary>
/// One place for the audio failure wording the console tester shares across its paths
/// (enumeration, source capture, output activation), so the same WASAPI HRESULT always
/// produces the same actionable message instead of a raw COM error.
/// </summary>
public static class AudioErrorMessages
{
    public static string Describe(Exception? ex)
    {
        if (ex is null)
            return "unknown error";

        if (ex is ChannelCountMismatchException mismatch)
            return mismatch.Message;

        if (ex is COMException com)
            return DescribeHResult(com.HResult);

        return string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;
    }

    public static string DescribeHResult(int hresult) => unchecked((uint)hresult) switch
    {
        // AUDCLNT_E_DEVICE_IN_USE
        0x8889000A => "device is in use in EXCLUSIVE mode by another application - close it or pick a different output",
        // AUDCLNT_E_UNSUPPORTED_FORMAT
        0x88890008 => "device does not support the required audio format",
        // AUDCLNT_E_DEVICE_INVALIDATED
        0x88890004 => "device is not available (unplugged or disabled?)",
        // HRESULT_FROM_WIN32(ERROR_NOT_FOUND): no default endpoint / endpoint disappeared
        0x80070490 => "no matching audio device was found",
        _ => $"audio device error 0x{unchecked((uint)hresult):X8}",
    };
}
