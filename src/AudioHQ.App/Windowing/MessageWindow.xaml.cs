using System;
using System.Linq;
using System.Windows;
using AudioHQ.Core;

namespace AudioHQ.App;

/// <summary>The app's own message box: an error to acknowledge, or a question to confirm.</summary>
public partial class MessageWindow : AppWindow
{
    private MessageWindow(string title, string text, string confirm, bool isQuestion)
    {
        InitializeComponent();
        Title = $"AudioHQ - {title}";
        HeaderTitle = title;
        Body.Text = text;
        ConfirmButton.Content = confirm;
        CancelButton.Visibility = isQuestion ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.IsDefault = !isQuestion;
        ConfirmButton.IsCancel = !isQuestion;
        IconSign.Text = isQuestion ? "?" : "!";
        IconDisc.Fill = ThemeResources.Brush(isQuestion ? "Brush.AccentInfo" : "Brush.AccentNegative");
        MaxHeight = SystemParameters.WorkArea.Height - ThemeResources.Size("Dialog.ScreenGap");
        // A question starts on Cancel, so a held Enter key cannot confirm it by accident.
        Loaded += (_, _) => (isQuestion ? CancelButton : ConfirmButton).Focus();

        Owner = VisibleOwner(this);
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        // Without a window behind it the message must be findable on its own.
        ShowInTaskbar = Topmost = Owner is null;
    }

    public static bool Confirm(string title, string text, string confirm) =>
        new MessageWindow(title, text, confirm, isQuestion: true).ShowDialog() == true;

    /// <summary>
    /// Reports an error. Falls back to the Windows message box, because the error may be the very
    /// thing that keeps our own windows from opening.
    /// </summary>
    public static void ShowError(string title, string text)
    {
        try
        {
            new MessageWindow(title, text, "OK", isQuestion: false).ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Write($"MessageWindow failed, using the Windows one: {ex.Message}");
            MessageBox.Show(text, $"AudioHQ - {title}", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static Window? VisibleOwner(Window self)
    {
        var windows = Application.Current.Windows.OfType<Window>()
            .Where(w => w != self && w.IsVisible && w.WindowState != WindowState.Minimized).ToList();
        return windows.FirstOrDefault(w => w.IsActive)
            ?? windows.FirstOrDefault(w => w == Application.Current.MainWindow);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
