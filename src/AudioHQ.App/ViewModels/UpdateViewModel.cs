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
    private readonly ReleaseClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private PortableRelease? _available;
    private bool _busy;
    private bool _announced;
    private string _status = "Check GitHub for a newer stable release.";

    internal UpdateViewModel(MixerSettings settings, Func<bool> save, ReleaseClient? client = null)
    {
        _settings = settings;
        _save = save;
        _client = client ?? ReleaseClient.Default;
        CheckCommand = new RelayCommand(parameter => _ = CheckAsync(false), _ => !_busy);
        InstallCommand = new RelayCommand(parameter => _ = InstallAsync(), _ => CanInstall);
        DismissCommand = new RelayCommand(_ =>
        {
            _announced = false;
            OnPropertyChanged(nameof(ShowBanner));
        });
    }

    public string About { get; } = $"AudioHQ v{AppVersion.Display}  /  Windows audio mixer";
    public string Status => _status;
    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }

    /// <summary>Hides the banner until the next start. The update stays available in Options.</summary>
    public ICommand DismissCommand { get; }

    internal Version? AvailableVersion => _available?.Version;
    public bool HasUpdate => _available is not null;
    public string InstallLabel => $"Update to v{_available?.Version}";

    /// <summary>The startup check found an update and the user has not closed the banner.</summary>
    public bool ShowBanner => _announced && HasUpdate;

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

    private void SetAvailable(PortableRelease? release)
    {
        _available = release;
        OnPropertyChanged(nameof(AvailableVersion));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(ShowBanner));
    }

    private async Task CheckAsync(bool automatic)
    {
        if (_busy || _lifetime.IsCancellationRequested) return;
        Show("Checking GitHub...", true);
        try
        {
            var latest = await _client.LatestAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            if (latest.Version <= Version.Parse(AppVersion.Display))
            {
                SetAvailable(null);
                Show("You have the latest version or newer.");
                return;
            }

            _announced |= automatic;
            SetAvailable(latest);
            Show($"AudioHQ v{latest.Version} is available."
                + (!PortableInstaller.Supported ? " To update from here, name the program AudioHQ.exe."
                : latest.Digest is null ? " Its download is not ready yet." : ""));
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
        if (!MessageWindow.Confirm("Update AudioHQ", $"Download AudioHQ v{release.Version} from GitHub and restart? " +
            "Mirroring will pause during restart." + (PortableInstaller.IsSourceBuild
                ? "\n\nThis copy was built from source. The release replaces it until you build again." : ""), "Download and restart"))
        {
            Show($"AudioHQ v{release.Version} is available.");
            return;
        }

        StagedUpdate? staged = null;
        try
        {
            Show("Downloading the update...", true);
            var percent = new Progress<int>(done => Show($"Downloading the update... {done}%", true));
            staged = await _client.StageAsync(release, AppContext.BaseDirectory, _lifetime.Token, percent);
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
