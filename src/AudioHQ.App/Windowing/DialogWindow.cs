using System.Windows;

namespace AudioHQ.App;

/// <summary>
/// Options, Scenes and the equalizer: a fixed starting width, as tall as the content needs until
/// the user drags an edge, never taller than the screen, opened beside the main window.
/// </summary>
public class DialogWindow : AppWindow
{
    public DialogWindow()
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        MinHeight = ThemeResources.Size("Dialog.MinHeight");
        MaxHeight = SystemParameters.WorkArea.Height - ThemeResources.Size("Dialog.ScreenGap");
        Loaded += (_, _) => WindowPlacement.BesideOwner(this);
    }
}
