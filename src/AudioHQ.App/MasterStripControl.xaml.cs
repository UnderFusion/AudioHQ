using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

public partial class MasterStripControl : UserControl
{
    public MasterStripControl() => InitializeComponent();

    private void Fader_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is Slider slider)
        {
            slider.Value = 1.0;
            e.Handled = true;
        }
    }

    private void MasterName_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && DataContext is MixerViewModel viewModel)
        {
            viewModel.Master.IsEditing = true;
            e.Handled = true;
        }
    }

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box) RenameTextBoxController.FocusWhenVisible(box);
    }

    private void MasterRenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = RenameTextBoxController.HandleKeyDown(box, e, CloseEditor);
    }

    private void MasterRenameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) RenameTextBoxController.Commit(box, CloseEditor);
    }

    private void CloseEditor()
    {
        if (DataContext is MixerViewModel viewModel) viewModel.Master.IsEditing = false;
    }
}
