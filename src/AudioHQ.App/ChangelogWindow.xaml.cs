using System.Linq;
using System.Windows;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

/// <summary>What's new: the changelog, with the notes of an available update on top.</summary>
public partial class ChangelogWindow : DialogWindow
{
    public ChangelogWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => _ = (DataContext as ChangelogViewModel)?.LoadAsync();
        Closed += (_, _) => (DataContext as ChangelogViewModel)?.Dispose();
    }

    /// <summary>
    /// Runs before the command adds rows. After the End key WPF keeps "the very end" as the
    /// position and would jump past everything just added.
    /// </summary>
    private void ShowOlder_Click(object sender, RoutedEventArgs e) =>
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset);

    /// <summary>Open (or bring forward) the one What's new window.</summary>
    /// <param name="notice">A line above the list, such as the result of an update.</param>
    public static void ShowFor(Window owner, UpdateViewModel updates, string notice = "")
    {
        var window = Application.Current.Windows.OfType<ChangelogWindow>().FirstOrDefault();
        if (window is null)
        {
            window = new ChangelogWindow { Owner = owner, DataContext = new ChangelogViewModel(updates) { Notice = notice } };
            WindowPlacement.FollowOwner(window);
        }
        if (!window.IsVisible) window.Show();
        window.Activate();
    }
}
