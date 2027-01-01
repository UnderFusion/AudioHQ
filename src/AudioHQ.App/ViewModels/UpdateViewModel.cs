using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using AudioHQ.App.Updates;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

public sealed class UpdateViewModel : ViewModelBase, IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(30);

    private readonly MixerSettings _settings;
    private readonly Func<bool> _save;
    private readonly ReleaseClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private PortableRelease? _available;
    private bool _busy;
    private bool _announced;
    private Version? _dismissed;
    private DateTime _nextCheck;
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
            _dismissed = _available?.Version;
            OnPropertyChanged(nameof(ShowBanner));
        });
    }

    public string About { get; } = $"AudioHQ v{AppVersion.Display}  /  Windows audio mixer";
    public string Status => _status;
    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }

    /// <summary>Hides the banner for this version until the next start. Options keeps the update.</summary>
    public ICommand DismissCommand { get; }

    /// <summary>The version that ran before this one, when this is the first start of a newer one.</summary>
    internal Version? UpdatedFrom { get; private set; }

    internal Version? AvailableVersion => _available?.Version;
    public bool HasUpdate => _available is not null;
    public string InstallLabel => $"Update to v{_available?.Version}";

    /// <summary>An automatic check found an update and the user has not closed its banner.</summary>
    public bool ShowBanner => _announced && HasUpdate && AvailableVersion != _dismissed;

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

    /// <summary>
    /// Remembers the running version. True on the first start of a newer one. Versions before
    /// 0.6.9 left no record, so then only a restart by the updater tells.
    /// </summary>
    internal bool RecordVersion(bool restartedByUpdater)
    {
        var current = Version.Parse(AppVersion.Display);
        bool known = Version.TryParse(_settings.LastVersion, out var last);
        if (last == current) return false;
        _settings.LastVersion = AppVersion.Display;
        _save();
        if (!known) return restartedByUpdater;
        if (last > current) return false;
        UpdatedFrom = last;
        return true;
    }

    /// <summary>
    /// Checks at startup and then a few times a day, because the app can stay in the tray for
    /// weeks. Runs until the view model is disposed.
    /// </summary>
    internal async Task WatchAsync()
    {
        try
        {
            while (true)
            {
                await CheckIfDueAsync(DateTime.UtcNow);
                await Task.Delay(RetryInterval, _lifetime.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { /* Closing. */ }
    }

    internal async Task CheckIfDueAsync(DateTime now)
    {
        // A failed check, or a release whose download is not ready, is tried again at the next call.
        if (CheckOnStartup && now >= _nextCheck && await CheckAsync(true)) _nextCheck = now + CheckInterval;
    }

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

    private async Task<bool> CheckAsync(bool automatic)
    {
        if (_busy || _lifetime.IsCancellationRequested) return false;
        // A repeated check must not replace the text of a banner the user may be reading.
        string? keep = automatic && HasUpdate ? _status : null;
        Show(keep ?? "Checking GitHub...", true);
        try
        {
            var latest = await _client.LatestAsync(_lifetime.Token);
            if (_lifetime.IsCancellationRequested) return false;
            if (latest.Version <= Version.Parse(AppVersion.Display))
            {
                SetAvailable(null);
                Show("You have the latest version or newer.");
                return true;
            }

            _announced |= automatic;
            SetAvailable(latest);
            Show($"AudioHQ v{latest.Version} is available."
                + (!PortableInstaller.Supported ? " To update from here, name the program AudioHQ.exe."
                : latest.Digest is null ? " Its download is not ready yet." : ""));
            return latest.Digest is not null;
        }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested) return false;
            Log.Write($"Release check failed: {ex.Message}");
            Show(keep ?? "Could not check for updates. Try again later.");
            return false;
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
                : ex is OperationCanceledException or HttpRequestException or HttpIOException
                    ? "The download was interrupted. Check your connection and try again."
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
