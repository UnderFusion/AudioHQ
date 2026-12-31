using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// System-wide hotkeys through RegisterHotKey, on a message-only window so they keep working
/// while the main window sits hidden in the tray. One combination per scene; registering a
/// combination another app already owns simply fails and the scene stays usable without one.
/// </summary>
public sealed class GlobalHotkeys : IHotkeyRegistrar, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int FirstId = 0x4A00;

    /// <summary>HWND_MESSAGE: the parent that makes the window invisible and input-less.</summary>
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly Dictionary<int, HotkeyGesture> _registered = new();
    private HwndSource? _source;
    private int _nextId = FirstId;
    private bool _disposed;

    /// <summary>Raised on the UI thread when one of our combinations is pressed.</summary>
    public event Action<HotkeyGesture>? Pressed;

    public bool TryRegister(HotkeyGesture gesture)
    {
        if (_disposed) return false;
        if (!TryCreateSource()) return false;

        int virtualKey = KeyInterop.VirtualKeyFromKey(gesture.Key);
        if (virtualKey <= 0) return false;

        int id = _nextId++;
        if (!RegisterHotKey(_source!.Handle, id, ToWin32(gesture.Modifiers) | ModNoRepeat, (uint)virtualKey))
        {
            Log.Write($"GlobalHotkeys: {gesture} is already used by another app");
            return false;
        }

        _registered[id] = gesture;
        Log.Write($"GlobalHotkeys: registered {gesture}");
        return true;
    }

    public void UnregisterAll()
    {
        if (_source is not null)
        {
            foreach (var id in _registered.Keys) UnregisterHotKey(_source.Handle, id);
        }
        _registered.Clear();
        _nextId = FirstId;
    }

    private bool TryCreateSource()
    {
        if (_source is not null) return true;
        try
        {
            var parameters = new HwndSourceParameters("AudioHQ.Hotkeys")
            {
                ParentWindow = HwndMessage,
                WindowStyle = 0,
                Width = 0,
                Height = 0,
            };
            _source = new HwndSource(parameters);
            _source.AddHook(WndProc);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write($"GlobalHotkeys: message window failed: {ex.Message}");
            return false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registered.TryGetValue(wParam.ToInt32(), out var gesture))
        {
            handled = true;
            Log.Write($"GlobalHotkeys: {gesture} pressed");
            Pressed?.Invoke(gesture);
        }
        return IntPtr.Zero;
    }

    private static uint ToWin32(HotkeyModifiers modifiers)
    {
        uint value = 0;
        if ((modifiers & HotkeyModifiers.Alt) != 0) value |= ModAlt;
        if ((modifiers & HotkeyModifiers.Control) != 0) value |= ModControl;
        if ((modifiers & HotkeyModifiers.Shift) != 0) value |= ModShift;
        if ((modifiers & HotkeyModifiers.Windows) != 0) value |= ModWin;
        return value;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnregisterAll();
        if (_source is null) return;
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
