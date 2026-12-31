using System;
using System.Windows;
using System.Windows.Input;

namespace AudioHQ.App;

/// <summary>The app's own cursors: an open hand over anything draggable, a closed one while it moves.</summary>
/// <remarks>Drawings: Mocu by sevmeyer, CC0 (https://github.com/sevmeyer/mocu-xcursor).</remarks>
public static class AppCursors
{
    public static Cursor Grab { get; } = Load("grab");
    public static Cursor Grabbing { get; } = Load("grabbing");

    private static Cursor Load(string name)
    {
        var uri = new Uri($"/AudioHQ;component/Resources/Cursors/{name}.cur", UriKind.Relative);
        using var stream = Application.GetResourceStream(uri).Stream;
        return new Cursor(stream, scaleWithDpi: true);
    }
}
