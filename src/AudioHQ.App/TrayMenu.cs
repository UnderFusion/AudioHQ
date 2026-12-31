using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>
/// The tray icon's right-click menu. It is a WPF menu rather than the WinForms one, so it looks
/// like every other menu in the app, and it is built fresh each time it opens.
/// </summary>
internal sealed class TrayMenu(
    Action show,
    Action exit,
    Func<IReadOnlyList<TraySceneItem>>? scenes,
    Action<string>? onSceneChosen)
{
    private ContextMenu? _open;

    /// <summary>Opens the menu at the mouse pointer.</summary>
    public void Open()
    {
        Close();
        var menu = Build();
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) =>
        {
            Application.Current.Deactivated -= OnAppDeactivated;
            if (_open == menu) _open = null;
        };
        _open = menu;
        Application.Current.Deactivated += OnAppDeactivated;
        menu.IsOpen = true;

        // The click landed on the taskbar, so another app is still in front. Without this the
        // menu gets no keyboard and does not notice a click outside it.
        if (PresentationSource.FromVisual(menu) is HwndSource source && !WindowInterop.SetForegroundWindow(source.Handle))
            Log.Write("Tray: menu could not come to the front");
    }

    public void Close()
    {
        if (_open is { } menu) menu.IsOpen = false;
    }

    /// <summary>One row per saved scene: ticked when it is the mix on the strips now, with its hotkey.</summary>
    internal ContextMenu Build()
    {
        var menu = AppMenu.Create();
        menu.AddRow("Show AudioHQ", show);
        if (scenes is not null)
        {
            var parent = menu.AddRow("Scenes", () => { });
            var items = scenes();
            if (items.Count == 0) parent.AddRow("No scenes saved", null);
            foreach (var scene in items)
            {
                var row = parent.AddRow(scene.Name, () => onSceneChosen?.Invoke(scene.Name));
                row.IsChecked = scene.IsActive;
                row.InputGestureText = scene.Hotkey ?? "";
            }
        }
        menu.Items.Add(new Separator());
        menu.AddRow("Exit", exit);
        return menu;
    }

    private void OnAppDeactivated(object? sender, EventArgs e) => Close();
}
