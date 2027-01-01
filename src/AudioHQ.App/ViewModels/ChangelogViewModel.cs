using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using AudioHQ.App.Updates;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>
/// What's new window: the history built into the app, plus the notes of an available update,
/// which are fetched only while the window is open.
/// </summary>
public sealed class ChangelogViewModel : ViewModelBase, IDisposable
{
    private readonly ReleaseClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IReadOnlyList<ChangelogEntry> _bundled = Changelog.Bundled();
    private readonly Version _installed = Version.Parse(AppVersion.Display);
    private Version? _loaded;
    private string _notice = "";

    internal ChangelogViewModel(UpdateViewModel updates, ReleaseClient? client = null)
    {
        Updates = updates;
        _client = client ?? ReleaseClient.Default;
        Entries = Changelog.Combine([], _bundled, _installed);
        Updates.PropertyChanged += Updates_PropertyChanged;
    }

    public UpdateViewModel Updates { get; }
    public IReadOnlyList<ChangelogEntry> Entries { get; private set; }

    /// <summary>Progress or failure of fetching the newer notes, empty when there is nothing to say.</summary>
    public string Notice
    {
        get => _notice;
        private set { if (_notice == value) return; _notice = value; OnPropertyChanged(); }
    }

    internal async Task LoadAsync()
    {
        if (Updates.AvailableVersion is not { } version || version == _loaded) return;
        _loaded = version;
        Notice = $"Loading the notes for v{version}...";
        try
        {
            var newer = Changelog.Parse(await _client.ChangelogAsync(version, _lifetime.Token));
            if (_lifetime.IsCancellationRequested || version != _loaded) return;
            Entries = Changelog.Combine(newer, _bundled, _installed);
            OnPropertyChanged(nameof(Entries));
            Notice = "";
        }
        catch (Exception ex)
        {
            if (_lifetime.IsCancellationRequested || version != _loaded) return;
            _loaded = null; // the next check may try again
            Log.Write($"Changelog download failed: {ex.Message}");
            Notice = $"Could not load the notes for v{version}. Older versions are listed below.";
        }
    }

    private void Updates_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UpdateViewModel.AvailableVersion)) _ = LoadAsync();
    }

    public void Dispose()
    {
        Updates.PropertyChanged -= Updates_PropertyChanged;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
