using System.Windows.Input;
using AudioHQ.App;

namespace AudioHQ.Tests;

public sealed class HotkeyGestureTests
{
    [Theory]
    [InlineData("Ctrl+Alt+1")]
    [InlineData("Ctrl+Shift+F9")]
    [InlineData("Ctrl+Alt+Shift+Win+F24")]
    [InlineData("Ctrl+Space")]
    [InlineData("Alt+Delete")]
    [InlineData("Win+Z")]
    [InlineData("Ctrl+Alt+PageDown")]
    [InlineData("F13")]
    [InlineData("F24")]
    public void ParseAndFormat_RoundTripToTheSameText(string text)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(text, gesture.ToString());

        Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var again));
        Assert.Equal(gesture, again);
    }

    [Fact]
    public void Parse_IsCaseInsensitive_AndAlwaysFormatsModifiersInOneOrder()
    {
        Assert.True(HotkeyGesture.TryParse("shift+win+alt+ctrl+z", out var gesture));

        Assert.Equal(Key.Z, gesture.Key);
        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Windows,
            gesture.Modifiers);
        Assert.Equal("Ctrl+Alt+Shift+Win+Z", gesture.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Shift+A")]
    [InlineData("A")]
    [InlineData("1")]
    [InlineData("F12")]
    [InlineData("Ctrl+Alt+F25")]
    [InlineData("Ctrl+Alt+F0")]
    [InlineData("Ctrl+Alt+Bogus")]
    [InlineData("Meta+A")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Ctrl+Alt+Nothing+1")]
    public void Parse_RejectsUnusableCombinations(string text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out _));
    }

    [Fact]
    public void BareHighFunctionKeys_AreAllowedWithoutModifiers()
    {
        foreach (var key in new[] { Key.F13, Key.F24 })
        {
            var gesture = new HotkeyGesture(HotkeyModifiers.None, key);
            Assert.True(HotkeyGesture.IsAllowed(gesture.Modifiers, gesture.Key));
            Assert.True(HotkeyGesture.TryParse(gesture.ToString(), out var parsed));
            Assert.Equal(gesture, parsed);
        }
    }

    [Fact]
    public void ModifierKeys_AreNeverGesturesOnTheirOwn()
    {
        Assert.True(HotkeyGesture.IsModifierKey(Key.LeftCtrl));
        Assert.True(HotkeyGesture.IsModifierKey(Key.RWin));
        Assert.True(HotkeyGesture.IsModifierKey(Key.LeftAlt));

        Assert.False(HotkeyGesture.IsAllowed(HotkeyModifiers.Control, Key.LeftCtrl));
        Assert.False(HotkeyGesture.IsAllowed(HotkeyModifiers.Control, Key.System));
        Assert.False(HotkeyGesture.IsAllowed(HotkeyModifiers.None, Key.F12));
    }
}
