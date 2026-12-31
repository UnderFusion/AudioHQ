using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioHQ.App;

/// <summary>The Win32 calls the custom window frame needs.</summary>
internal static class WindowInterop
{
    public const int WmSetCursor = 0x0020;
    public const int WmWindowPosChanging = 0x0046;
    public const int WmNcLButtonDown = 0x00A1;
    public const int WmNcRButtonUp = 0x00A5;
    public const int WmSizing = 0x0214;
    public const int WmMoving = 0x0216;
    public const int WmEnterSizeMove = 0x0231;
    public const int WmExitSizeMove = 0x0232;
    public const int HtCaption = 2;

    private const int GwlStyle = -16;
    private const int WsMinimizeBox = 0x00020000;
    private const int WsMaximizeBox = 0x00010000;
    private const int SmCxPaddedBorder = 92;
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmBorderColor = 34;

    /// <summary>Takes minimize and maximize away from a dialog, including double-click and Win+arrow.</summary>
    public static void RemoveMinimizeAndMaximize(IntPtr hwnd) =>
        _ = SetWindowLong(hwnd, GwlStyle, GetWindowLong(hwnd, GwlStyle) & ~(WsMinimizeBox | WsMaximizeBox));

    /// <summary>Dark frame with a border in our colour. Windows versions that lack one ignore it.</summary>
    public static void ApplyFrameColors(IntPtr hwnd, Color border)
    {
        int dark = 1;
        int color = border.R | (border.G << 8) | (border.B << 16);
        _ = DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        _ = DwmSetWindowAttribute(hwnd, DwmBorderColor, ref color, sizeof(int));
    }

    /// <summary>The frame thickness Windows adds on top of the resize border, in WPF units.</summary>
    public static double PaddedBorder(HwndSource source) =>
        GetSystemMetrics(SmCxPaddedBorder) / (source.CompositionTarget?.TransformToDevice.M11 ?? 1);

    /// <summary>The window is maximized, also while Windows is still resizing it.</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
