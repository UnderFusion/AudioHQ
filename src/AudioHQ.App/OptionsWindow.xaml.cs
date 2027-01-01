using System.Windows;

namespace AudioHQ.App;

/// <summary>Settings dialog: source device and latency preset. Binds to the same MixerViewModel.</summary>
public partial class OptionsWindow : DialogWindow
{
    public OptionsWindow()
    {
        InitializeComponent();
        // The click has its only off switch here, so it must not outlive the window.
        IsVisibleChanged += (_, _) => { if (!IsVisible) (DataContext as ViewModels.MixerViewModel)?.Tools.StopClick(); };
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MixerViewModel mixer) ChangelogWindow.ShowFor(this, mixer.Updates);
    }
}
