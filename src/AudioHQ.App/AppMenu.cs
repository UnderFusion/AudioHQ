using System;
using System.Windows.Controls;

namespace AudioHQ.App;

/// <summary>Context menus built in code, in the app's own style (Resources/Controls/Popups.xaml).</summary>
internal static class AppMenu
{
    public static ContextMenu Create() => new() { Style = ThemeResources.Style("AppMenu") };

    /// <summary>Adds one row to a menu or submenu. A row without an action is shown disabled.</summary>
    public static MenuItem AddRow(this ItemsControl menu, string text, Action? onClick)
    {
        var item = new MenuItem { Header = text, IsEnabled = onClick is not null };
        if (onClick is not null) item.Click += (_, _) => onClick();
        menu.Items.Add(item);
        return item;
    }
}
