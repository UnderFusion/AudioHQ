using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AudioHQ.Core;

/// <summary>
/// The slice of the Windows Core Audio COM API that NAudio does not expose: opening a
/// shared-mode stream with a period below the default 10 ms (IAudioClient3).
/// Method order is the vtable order. Do not sort or trim the interfaces.
/// </summary>
internal static class AudioClient3Interop
{
    private const int ClsCtxAll = 23;

    /// <summary>Activate a fresh client by endpoint id. Pair it with <see cref="Release"/>.</summary>
    public static IAudioClient3 Activate(string deviceId)
    {
        var enumerator = CreateEnumerator();
        IMMDevice? device = null;
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.GetDevice(deviceId, out device));
            Guid iid = typeof(IAudioClient3).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, ClsCtxAll, 0, out object client));
            return (IAudioClient3)client;
        }
        finally
        {
            Release(device);
            Release(enumerator);
        }
    }

    // Windows hands every caller the same enumerator, and .NET would wrap it in whichever
    // class touched it first - NAudio's, inside the app. A private wrapper avoids both the
    // failed cast and releasing NAudio's copy.
    private static IMMDeviceEnumerator CreateEnumerator()
    {
        Guid clsid = MMDeviceEnumeratorClass, iid = typeof(IMMDeviceEnumerator).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref clsid, 0, ClsCtxAll, ref iid, out nint pointer));
        try
        {
#pragma warning disable CA1416 // Windows-only engine, see Release.
            return (IMMDeviceEnumerator)Marshal.GetUniqueObjectForIUnknown(pointer);
#pragma warning restore CA1416
        }
        finally { Marshal.Release(pointer); }
    }

    public static IAudioRenderClient GetRenderClient(IAudioClient3 client)
    {
        Guid iid = typeof(IAudioRenderClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out object service));
        return (IAudioRenderClient)service;
    }

    public static void Release(object? instance)
    {
#pragma warning disable CA1416 // The whole engine is Windows-only; the library targets plain net10.0.
        if (instance is not null) Marshal.ReleaseComObject(instance);
#pragma warning restore CA1416
    }

    /// <summary>Run <paramref name="use"/> with an unmanaged copy of a wave format.</summary>
    public static void WithFormat(WaveFormat format, Action<nint> use)
    {
        nint pointer = WaveFormat.MarshalToPtr(format);
        try { use(pointer); }
        finally { Marshal.FreeHGlobal(pointer); }
    }

    private static readonly Guid MMDeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, nint outer, int context, ref Guid iid, out nint instance);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out nint device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int context, nint parameters,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient3
    {
        // IAudioClient
        [PreserveSig] int Initialize(int shareMode, int flags, long duration, long period, nint format, ref Guid session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, nint format, out nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        // IAudioClient2
        [PreserveSig] int IsOffloadCapable(int category, out int capable);
        [PreserveSig] int SetClientProperties(nint properties);
        [PreserveSig] int GetBufferSizeLimits(nint format, int eventDriven, out long minimum, out long maximum);
        // IAudioClient3
        [PreserveSig]
        int GetSharedModeEnginePeriod(nint format, out uint defaultFrames, out uint fundamentalFrames,
            out uint minimumFrames, out uint maximumFrames);
        [PreserveSig] int GetCurrentSharedModeEnginePeriod(out nint format, out uint frames);
        [PreserveSig] int InitializeSharedAudioStream(int flags, uint periodFrames, nint format, nint session);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out nint data);
        [PreserveSig] int ReleaseBuffer(uint frames, int flags);
    }
}
