using System.Windows;
using AudioHQ.Core;
using AudioHQ.App.Updates;

namespace AudioHQ.App
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            if (MainWindow?.DataContext is ViewModels.MixerViewModel mixer)
                mixer.FlushPendingSave();
            base.OnSessionEnding(e);
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            if (PortableInstaller.HandleStartup(e.Args))
            {
                Shutdown();
                return;
            }
            Log.Write("=== AudioHQ started ===");

            DispatcherUnhandledException += (_, args) =>
            {
                Log.Write($"UNHANDLED: {args.Exception}");
                MessageBox.Show(args.Exception.Message, "AudioHQ - unexpected error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            base.OnStartup(e);

            try
            {
                var window = new MainWindow();
                MainWindow = window;
                if (window.LaunchMinimized)
                    Log.Write("Startup: main window kept hidden in system tray");
                else
                    window.Show();
                PortableInstaller.ConfirmStartup(e.Args);
                if (window.DataContext is ViewModels.MixerViewModel mixer)
                    _ = mixer.Updates.CheckOnStartupAsync();
            }
            catch (System.Exception ex)
            {
                Log.Write($"Startup failed: {ex}");
                if (!PortableInstaller.IsRestart(e.Args))
                    MessageBox.Show($"Failed to start AudioHQ:\n{ex.Message}", "AudioHQ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }
    }
}
