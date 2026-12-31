using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

namespace AudioHQ.App;

/// <summary>
/// Base of every AudioHQ window: replaces the Windows title bar with the app's own header (see
/// Resources/Controls/Windows.xaml). The header is still a real caption to Windows, so moving,
/// snapping, the system menu, the shadow and the resize edges stay native.
/// </summary>
public class AppWindow : Window
{
    public static readonly DependencyProperty HeaderTitleProperty = DependencyProperty.Register(
        nameof(HeaderTitle), typeof(string), typeof(AppWindow));

    public static readonly DependencyProperty HeaderSubtitleProperty = DependencyProperty.Register(
        nameof(HeaderSubtitle), typeof(string), typeof(AppWindow));

    public static readonly DependencyProperty HeaderActionsProperty = DependencyProperty.Register(
        nameof(HeaderActions), typeof(object), typeof(AppWindow));

    public static readonly DependencyProperty IsPrimaryProperty = DependencyProperty.Register(
        nameof(IsPrimary), typeof(bool), typeof(AppWindow), new PropertyMetadata(false));

    private static readonly DependencyPropertyKey FrameInsetPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(FrameInset), typeof(Thickness), typeof(AppWindow), new PropertyMetadata(default(Thickness)));

    public static readonly DependencyProperty FrameInsetProperty = FrameInsetPropertyKey.DependencyProperty;

    private Size _sizeBeforeDrag;
    private bool _sizing;

    public AppWindow()
    {
        SetResourceReference(StyleProperty, "AppWindow");
        CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand, (_, _) => Close()));
        CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand,
            (_, _) => SystemCommands.MinimizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand,
            (_, _) => SystemCommands.MaximizeWindow(this)));
        CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand,
            (_, _) => SystemCommands.RestoreWindow(this)));
    }

    public string? HeaderTitle
    {
        get => (string?)GetValue(HeaderTitleProperty);
        set => SetValue(HeaderTitleProperty, value);
    }

    /// <summary>Dim text after the title: the version, or the channel being edited.</summary>
    public string? HeaderSubtitle
    {
        get => (string?)GetValue(HeaderSubtitleProperty);
        set => SetValue(HeaderSubtitleProperty, value);
    }

    /// <summary>The window's own buttons, left of the window buttons.</summary>
    public object? HeaderActions
    {
        get => GetValue(HeaderActionsProperty);
        set => SetValue(HeaderActionsProperty, value);
    }

    /// <summary>The main window: larger title, and it can be minimized and maximized.</summary>
    public bool IsPrimary
    {
        get => (bool)GetValue(IsPrimaryProperty);
        set => SetValue(IsPrimaryProperty, value);
    }

    /// <summary>How far a maximized window hangs over the screen edges; keeps the content on screen.</summary>
    public Thickness FrameInset => (Thickness)GetValue(FrameInsetProperty);

    /// <summary>The user finished dragging an edge.</summary>
    protected virtual void OnUserResized(bool widthChanged, bool heightChanged) { }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this);
        WindowInterop.ApplyFrameColors(source.Handle, ThemeResources.Brush("Brush.WindowBorder").Color);
        if (!IsPrimary) WindowInterop.RemoveMinimizeAndMaximize(source.Handle);
        source.AddHook(WndProc);
        // The first SizeToContent pass still counts the native frame that is gone by now.
        InvalidateMeasure();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        double inset = 0;
        if (WindowState == WindowState.Maximized && PresentationSource.FromVisual(this) is HwndSource source)
            inset = SystemParameters.WindowResizeBorderThickness.Left + WindowInterop.PaddedBorder(source);
        SetValue(FrameInsetPropertyKey, new Thickness(inset));
        base.OnStateChanged(e);
    }

    private void OpenHeaderMenu()
    {
        var menu = AppMenu.Create();
        menu.Placement = PlacementMode.MousePoint;
        if (IsPrimary)
        {
            menu.AddRow("Minimize", () => SystemCommands.MinimizeWindow(this));
            if (WindowState == WindowState.Maximized)
                menu.AddRow("Exit full screen", () => SystemCommands.RestoreWindow(this));
            else
                menu.AddRow("Full screen", () => SystemCommands.MaximizeWindow(this));
            menu.Items.Add(new Separator());
        }
        menu.AddRow("Close", Close);
        menu.IsOpen = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            // WPF sets no cursor over a caption, and Windows would show the arrow.
            case WindowInterop.WmSetCursor when (lParam.ToInt64() & 0xFFFF) == WindowInterop.HtCaption:
                Mouse.SetCursor(AppCursors.Grab);
                handled = true;
                return 1;
            case WindowInterop.WmNcLButtonDown when wParam == WindowInterop.HtCaption:
            case WindowInterop.WmMoving:
                Mouse.SetCursor(AppCursors.Grabbing);
                break;
            // Our own menu instead of the white Windows one. Alt+Space still opens that one.
            case WindowInterop.WmNcRButtonUp when wParam == WindowInterop.HtCaption:
                OpenHeaderMenu();
                handled = true;
                break;
            // Maximizing. Automatic width would shrink the window straight back to its content, and
            // StateChanged comes after that. The main window turns it on again when restored.
            case WindowInterop.WmWindowPosChanging when SizeToContent != SizeToContent.Manual && WindowInterop.IsZoomed(hwnd):
                SizeToContent = SizeToContent.Manual;
                break;
            case WindowInterop.WmEnterSizeMove:
                _sizing = false;
                _sizeBeforeDrag = new Size(ActualWidth, ActualHeight);
                break;
            case WindowInterop.WmSizing when !_sizing:
                _sizing = true;
                SizeToContent = SizeToContent.Manual; // the edge follows the mouse from here on
                break;
            case WindowInterop.WmExitSizeMove when _sizing:
                _sizing = false;
                OnUserResized(
                    Math.Abs(ActualWidth - _sizeBeforeDrag.Width) >= 1,
                    Math.Abs(ActualHeight - _sizeBeforeDrag.Height) >= 1);
                break;
        }
        return IntPtr.Zero;
    }
}
