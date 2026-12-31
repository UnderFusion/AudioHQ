using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;

namespace AudioHQ.App;

/// <summary>Modifier keys of a hotkey combination, mirroring the Win32 MOD_* flags.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Windows = 8,
}

/// <summary>
/// One global hotkey combination: the modifiers plus the non-modifier key, in the same text
/// form the settings file holds ("Ctrl+Alt+1", "Ctrl+Shift+F9"). Pure data - it never touches
/// the OS; <see cref="GlobalHotkeys"/> is what claims it.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, Key Key)
{
    /// <summary>Friendly key names besides letters, digits and F1-F24.</summary>
    private static readonly Dictionary<string, Key> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = Key.Space,
        ["Tab"] = Key.Tab,
        ["Enter"] = Key.Enter,
        ["Escape"] = Key.Escape,
        ["Insert"] = Key.Insert,
        ["Delete"] = Key.Delete,
        ["Home"] = Key.Home,
        ["End"] = Key.End,
        ["PageUp"] = Key.PageUp,
        ["PageDown"] = Key.PageDown,
        ["Up"] = Key.Up,
        ["Down"] = Key.Down,
        ["Left"] = Key.Left,
        ["Right"] = Key.Right,
        ["Pause"] = Key.Pause,
        ["PrintScreen"] = Key.PrintScreen,
    };

    /// <summary>True for keys that only modify another key (never a combination on their own).</summary>
    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl
        or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
        or Key.LWin or Key.RWin or Key.System or Key.None;

    /// <summary>True for the keys a hotkey may end with: letters, digits, F1-F24 and named keys.</summary>
    public static bool IsSupportedKey(Key key) =>
        key is (>= Key.D0 and <= Key.D9) or (>= Key.A and <= Key.Z) or (>= Key.F1 and <= Key.F24)
        || NamedKeys.ContainsValue(key);

    /// <summary>
    /// A usable combination: at least Ctrl, Alt or Win, because anything less would swallow
    /// ordinary typing. The bare F13-F24 keys are the exception - no keyboard sends them.
    /// </summary>
    public static bool IsAllowed(HotkeyModifiers modifiers, Key key)
    {
        if (!IsSupportedKey(key)) return false;
        bool hasMain = (modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Windows)) != 0;
        if (hasMain) return true;
        return modifiers == HotkeyModifiers.None && key is >= Key.F13 and <= Key.F24;
    }

    /// <summary>Parses the persisted text form. Rejects unknowns, modifier-only and bare keys.</summary>
    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        var modifiers = HotkeyModifiers.None;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!TryParseModifier(parts[i], out var modifier)) return false;
            // "Ctrl+Ctrl+A" is a typo, not a second modifier.
            if ((modifiers & modifier) != 0) return false;
            modifiers |= modifier;
        }

        if (!TryParseKey(parts[^1], out var key)) return false;
        if (!IsAllowed(modifiers, key)) return false;

        gesture = new HotkeyGesture(modifiers, key);
        return true;
    }

    public static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        // Spelled out rather than key.ToString(): several Key members share a value with an
        // alias (PageDown/Next, PageUp/Prior, PrintScreen/Snapshot) and ToString picks whichever
        // was declared first, which would format to text TryParse cannot read back.
        Key.Space => "Space",
        Key.Tab => "Tab",
        Key.Enter => "Enter",
        Key.Escape => "Escape",
        Key.Insert => "Insert",
        Key.Delete => "Delete",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Left => "Left",
        Key.Right => "Right",
        Key.Pause => "Pause",
        Key.PrintScreen => "PrintScreen",
        _ => key.ToString(),
    };

    private static bool TryParseKey(string token, out Key key)
    {
        key = Key.None;
        var trimmed = (token ?? "").Trim();
        if (trimmed.Length == 0) return false;

        if (trimmed.Length == 1)
        {
            char c = char.ToUpperInvariant(trimmed[0]);
            if (c is >= 'A' and <= 'Z')
            {
                key = Key.A + (c - 'A');
                return true;
            }
            if (c is >= '0' and <= '9')
            {
                key = Key.D0 + (c - '0');
                return true;
            }
            return false;
        }

        if (trimmed[0] is 'F' or 'f'
            && int.TryParse(trimmed.AsSpan(1), out int number)
            && number >= 1 && number <= 24)
        {
            key = Key.F1 + (number - 1);
            return true;
        }

        return NamedKeys.TryGetValue(trimmed, out key);
    }

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch ((token ?? "").Trim().ToLowerInvariant())
        {
            case "ctrl":
            case "control":
                modifier = HotkeyModifiers.Control;
                return true;
            case "alt":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "shift":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "win":
            case "windows":
                modifier = HotkeyModifiers.Windows;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    /// <summary>Canonical text form: modifiers always in the same order, then the key.</summary>
    public override string ToString()
    {
        var builder = new StringBuilder();
        if ((Modifiers & HotkeyModifiers.Control) != 0) builder.Append("Ctrl+");
        if ((Modifiers & HotkeyModifiers.Alt) != 0) builder.Append("Alt+");
        if ((Modifiers & HotkeyModifiers.Shift) != 0) builder.Append("Shift+");
        if ((Modifiers & HotkeyModifiers.Windows) != 0) builder.Append("Win+");
        builder.Append(KeyName(Key));
        return builder.ToString();
    }
}
