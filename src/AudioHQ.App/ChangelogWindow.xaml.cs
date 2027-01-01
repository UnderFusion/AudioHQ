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

    /// <summary>Open (or bring forward) the one What's new window.</summary>
    public static void ShowFor(Window owner, UpdateViewModel updates)
    {
        var window = Application.Current.Windows.OfType<ChangelogWindow>().FirstOrDefault();
        if (window is null)
        {
            window = new ChangelogWindow { Owner = owner, DataContext = new ChangelogViewModel(updates) };
            WindowPlacement.FollowOwner(window);
        }
        if (!window.IsVisible) window.Show();
        window.Activate();
    }
}
