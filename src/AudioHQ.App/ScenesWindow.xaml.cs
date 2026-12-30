using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AudioHQ.App;

/// <summary>
/// Non-modal Scenes window: saves the current mix, lists the saved scenes and captures each
/// scene's global hotkey. Binds to its own <see cref="ScenesViewModel"/> over the store.
/// </summary>
public partial class ScenesWindow : Window
{
    public ScenesWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - ThemeResources.Size("Options.TitleBarAllowance");
        Loaded += (_, _) => WindowPlacement.BesideOwner(this);
        Closed += (_, _) =>
        {
            // Closing while a capture box holds focus never fires LostKeyboardFocus, so make
            // sure the scenes' global hotkeys come back.
            ViewModel?.ResumeHotkeys();
            ViewModel?.Detach();
        };
    }

    /// <summary>Open (or bring forward) the one Scenes window owned by <paramref name="owner"/>.</summary>
    public static void ShowFor(Window owner, SceneStore store)
    {
        var window = owner.OwnedWindows.OfType<ScenesWindow>().FirstOrDefault();
        if (window is null)
        {
            window = new ScenesWindow { Owner = owner, DataContext = new ScenesViewModel(store) };
            WindowPlacement.FollowOwner(window);
            window.Show();
            return;
        }
        if (!window.IsVisible) window.Show();
        window.Activate();
    }

    private ScenesViewModel? ViewModel => DataContext as ScenesViewModel;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // Enter in the name box saves, exactly like the button.
    private void NameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        ViewModel?.SaveCurrent();
        e.Handled = true;
    }

    // --- Inline rename ---------------------------------------------------------

    private void SceneName_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || sender is not FrameworkElement element) return;
        if (element.DataContext is not SceneRowViewModel row) return;
        row.IsEditing = true;
        e.Handled = true;
    }

    private void SceneNameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box) RenameTextBoxController.FocusWhenVisible(box);
    }

    private void SceneNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = RenameTextBoxController.HandleKeyDown(box, e, () => EndRename(box));
    }

    private void SceneNameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) RenameTextBoxController.Commit(box, () => EndRename(box));
    }

    private static void EndRename(TextBox box)
    {
        if (box.DataContext is not SceneRowViewModel row) return;
        row.IsEditing = false;
        row.Refresh();
    }

    // --- Hotkey capture --------------------------------------------------------

    // Holding focus in a capture box releases the global combinations, otherwise pressing an
    // existing one would switch scenes instead of being recorded.
    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        ViewModel?.SuspendHotkeys();

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) =>
        ViewModel?.ResumeHotkeys();

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not SceneRowViewModel row) return;

        // Alt-combinations arrive as Key.System with the real key in SystemKey.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Back or Key.Delete)
        {
            row.SetHotkey(null);
            e.Handled = true;
            return;
        }

        if (key == Key.Escape)
        {
            e.Handled = true; // cancel: leave the scene's combination as it was
            return;
        }

        if (HotkeyGesture.IsModifierKey(key)) return; // wait for the key that follows
        if (key == Key.Tab && (Keyboard.Modifiers & ~ModifierKeys.Shift) == 0) return; // keyboard users can leave

        var gesture = new HotkeyGesture(ToModifiers(Keyboard.Modifiers), key);
        e.Handled = true;
        if (!HotkeyGesture.IsAllowed(gesture.Modifiers, key)) return;
        row.SetHotkey(gesture);
    }

    private static HotkeyModifiers ToModifiers(ModifierKeys keys)
    {
        var result = HotkeyModifiers.None;
        if ((keys & ModifierKeys.Control) != 0) result |= HotkeyModifiers.Control;
        if ((keys & ModifierKeys.Alt) != 0) result |= HotkeyModifiers.Alt;
        if ((keys & ModifierKeys.Shift) != 0) result |= HotkeyModifiers.Shift;
        if ((keys & ModifierKeys.Windows) != 0) result |= HotkeyModifiers.Windows;
        return result;
    }
}
