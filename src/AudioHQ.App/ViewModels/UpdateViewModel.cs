using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using AudioHQ.App.Updates;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

public sealed class UpdateViewModel : ViewModelBase, IDisposable
{
    private readonly MixerSettings _settings;
    private readonly Func<bool> _save;
    private readonly Action<string> _notify;
    private readonly CancellationTokenSource _lifetime = new();
    private PortableRelease? _available;
    private bool _busy;
    private string _status = "Check GitHub for a newer stable release.";

    internal UpdateViewModel(MixerSettings settings, Func<bool> save, Action<string> notify)
    {
        _settings = settings;
        _save = save;
        _notify = notify;
        CheckCommand = new RelayCommand(parameter => _ = CheckAsync(false), _ => !_busy);
        InstallCommand = new RelayCommand(parameter => _ = InstallAsync(), _ => CanInstall);
    }

    public string About { get; } = $"AudioHQ v{AppVersion.Display}  /  Windows audio mixer";
    public string Status => _status;
    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }
    public bool CanInstall => !_busy && PortableInstaller.Supported && _available?.Digest is not null;

    public bool CheckOnStartup
    {
        get => _settings.CheckForUpdatesOnStartup;
        set
        {
            if (value == CheckOnStartup) return;
            _settings.CheckForUpdatesOnStartup = value;
            OnPropertyChanged();
            _save();
        }
    }

    internal Task CheckOnStartupAsync() => CheckOnStartup ? CheckAsync(true) : Task.CompletedTask;

    private void Show(string status, bool busy = false)
    {
        _status = status;
        _busy = busy;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanInstall));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task CheckAsync(bool automatic)
    {
        if (_busy || _lifetime.IsCancellationRequested) return;
        _available = null;
        Show("Checking GitHub...", true);
        try
        {
            var latest = await ReleaseClient.Default.LatestAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            if (latest.Version <= Version.Parse(AppVersion.Display))
            {
                Show("You have the latest version or newer.");
                return;
            }

            _available = latest;
            string message = $"AudioHQ v{latest.Version} is available.";
            Show(message + (!PortableInstaller.Supported ? " Install from GitHub Releases for this build."
                : latest.Digest is null ? " No verified portable package yet." : ""));
            if (automatic) _notify($"{message} See Options to update.");
        }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested) return;
            Log.Write($"Release check failed: {ex.Message}");
            Show("Could not check for updates. Try again later.");
        }
    }

    private async Task InstallAsync()
    {
        if (!CanInstall || _available is not { } release || _lifetime.IsCancellationRequested) return;
        Show("Waiting for confirmation...", true);
        if (MessageBox.Show($"Download AudioHQ v{release.Version} from GitHub and restart? " +
            "Mirroring will pause during restart.", "Update AudioHQ", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            Show($"AudioHQ v{release.Version} is available.");
            return;
        }

        StagedUpdate? staged = null;
        try
        {
            Show("Downloading and verifying the update...", true);
            staged = await ReleaseClient.Default.StageAsync(release, AppContext.BaseDirectory, _lifetime.Token);
            Show("Preparing to restart...", true);
            if (!_save())
            {
                Show("Could not save your mixer settings. The update was cancelled.");
                return;
            }
            await PortableInstaller.HandoffAsync(staged, _lifetime.Token);
            staged = null;
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested) return;
            Log.Write($"Update preparation failed: {ex.Message}");
            Show(ex is UnauthorizedAccessException ? "AudioHQ needs a writable folder to update."
                : ex is InvalidDataException ? "Package verification failed. Nothing was installed."
                : "Update failed. Try again or use GitHub Releases.");
        }
        finally
        {
            if (staged is not null) UpdateArchive.TryDelete(staged.Path);
        }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
