using System.Windows;
using System.Windows.Input;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

public static class ChannelDragDropController
{
    public static void StartDrag(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not ChannelViewModel channel) return;
        DragDrop.AddGiveFeedbackHandler(fe, ShowGrabbing);
        try
        {
            DragDrop.DoDragDrop(fe, channel, DragDropEffects.Move);
        }
        finally
        {
            DragDrop.RemoveGiveFeedbackHandler(fe, ShowGrabbing);
        }
        e.Handled = true;
    }

    // The closed hand while the strip can be dropped; Windows' own "no" sign where it cannot.
    private static void ShowGrabbing(object sender, GiveFeedbackEventArgs e)
    {
        bool canDrop = e.Effects.HasFlag(DragDropEffects.Move);
        e.UseDefaultCursors = !canDrop;
        if (canDrop) Mouse.SetCursor(AppCursors.Grabbing);
        e.Handled = true;
    }

    public static void DragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ChannelViewModel))
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    public static void Drop(MixerViewModel viewModel, object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(ChannelViewModel)) is not ChannelViewModel source) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not ChannelViewModel target) return;
        if (ReferenceEquals(source, target)) return;

        int from = viewModel.Channels.IndexOf(source);
        int to = viewModel.Channels.IndexOf(target);
        viewModel.MoveChannel(from, to);
        e.Handled = true;
    }
}
