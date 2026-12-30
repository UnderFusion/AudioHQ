using System.Windows;

namespace AudioHQ.App;

/// <summary>Settings dialog: source device and latency preset. Binds to the same MixerViewModel.</summary>
public partial class OptionsWindow : Window
{
    public OptionsWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - ThemeResources.Size("Options.TitleBarAllowance");
        Loaded += (_, _) => WindowPlacement.BesideOwner(this);
        // The click has its only off switch here, so it must not outlive the window.
        IsVisibleChanged += (_, _) => { if (!IsVisible) (DataContext as ViewModels.MixerViewModel)?.Tools.StopClick(); };
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
