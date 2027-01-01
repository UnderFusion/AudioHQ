using System;
using System.Threading.Tasks;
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
        // Per-session objects are Local\AudioHQ-Instance and Local\AudioHQ-Show.
        private const string InstanceName = "AudioHQ";
        private SingleInstance? _singleInstance;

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

            // After an update the old copy may still be exiting when the installer
            // relaunches us, so a restart gets a much longer grace period.
            TimeSpan wait = PortableInstaller.IsRestart(e.Args)
                ? TimeSpan.FromSeconds(15)
                : TimeSpan.FromSeconds(2);
            _singleInstance = SingleInstance.TryAcquire(InstanceName, wait);
            if (_singleInstance is null)
            {
                // TryAcquire already asked the running copy to show its window.
                Log.Write("Startup: AudioHQ is already running, asked it to show its window");
                Shutdown();
                return;
            }

            Log.Write("=== AudioHQ started ===");

            DispatcherUnhandledException += (_, args) =>
            {
                Log.Write($"UNHANDLED: {args.Exception}");
                MessageWindow.ShowError("Unexpected error", args.Exception.Message);
                args.Handled = true;
            };

            base.OnStartup(e);

            // The event stays signalled until we listen, so an early second launch is not lost.
            _singleInstance.Listen(() => Dispatcher.BeginInvoke(new Action(ShowExistingWindow)));

            try
            {
                var window = new MainWindow();
                MainWindow = window;
                if (window.LaunchMinimized)
                    Log.Write("Startup: main window kept hidden in system tray");
                else
                    window.Show();
                PortableInstaller.ConfirmStartup(e.Args);
                bool restarted = PortableInstaller.IsRestart(e.Args);
                if (PortableInstaller.Supported && !restarted)
                    _ = Task.Run(() => PortableInstaller.CleanUpLeftovers(AppContext.BaseDirectory));
                if (window.DataContext is ViewModels.MixerViewModel mixer)
                {
                    if (mixer.Updates.RecordVersion(restarted)) window.ShowWhatsNewOnceVisible();
                    _ = mixer.Updates.WatchAsync();
                }
            }
            catch (System.Exception ex)
            {
                Log.Write($"Startup failed: {ex}");
                if (!PortableInstaller.IsRestart(e.Args))
                    MessageWindow.ShowError("Could not start", $"AudioHQ failed to start:\n{ex.Message}");
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // The mutex is owned by the UI thread, so release it on the same thread.
            _singleInstance?.Dispose();
            _singleInstance = null;
            base.OnExit(e);
        }

        private void ShowExistingWindow()
        {
            if (MainWindow is AudioHQ.App.MainWindow window)
                window.RestoreFromTray();
        }
    }
}
