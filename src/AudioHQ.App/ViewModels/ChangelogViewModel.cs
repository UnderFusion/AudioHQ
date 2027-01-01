using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using AudioHQ.App.Updates;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>
/// What's new window: the history built into the app, plus the notes of an available update,
/// which are fetched only while the window is open. Starts with the latest versions; older ones
/// are added on request.
/// </summary>
public sealed class ChangelogViewModel : ViewModelBase, IDisposable
{
    private const int FirstPage = 8;
    private const int NextPage = 20;

    private readonly ReleaseClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly IReadOnlyList<ChangelogEntry> _bundled = Changelog.Bundled();
    private readonly Version _installed = Version.Parse(AppVersion.Display);
    private IReadOnlyList<ChangelogEntry> _all = [];
    private Version? _loaded;
    private string _notice = "";

    internal ChangelogViewModel(UpdateViewModel updates, ReleaseClient? client = null)
    {
        Updates = updates;
        _client = client ?? ReleaseClient.Default;
        ShowOlderCommand = new RelayCommand(_ => Append(NextPage));
        Fill([]);
        Updates.PropertyChanged += Updates_PropertyChanged;
    }

    public UpdateViewModel Updates { get; }
    public ObservableCollection<ChangelogEntry> Entries { get; } = [];
    public ICommand ShowOlderCommand { get; }
    public bool HasOlder => Entries.Count < _all.Count;

    /// <summary>A finished update, or the progress of fetching newer notes. Empty when there is nothing to say.</summary>
    public string Notice
    {
        get => _notice;
        internal set { if (_notice == value) return; _notice = value; OnPropertyChanged(); }
    }

    private void Fill(IReadOnlyList<ChangelogEntry> newer)
    {
        _all = Changelog.Combine(newer, _bundled, _installed, Updates.UpdatedFrom);
        Entries.Clear();
        Append(FirstPage);
    }

    private void Append(int count)
    {
        // Added to the list instead of replacing it, so open versions and the scroll position stay.
        foreach (var entry in _all.Skip(Entries.Count).Take(count).ToList()) Entries.Add(entry);
        OnPropertyChanged(nameof(HasOlder));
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
            Fill(newer);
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
