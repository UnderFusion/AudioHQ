using System;
using System.Windows.Media;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>
/// One row in the slide-out per-app mixer: an application's name, icon and its own Windows
/// volume + mute. Backed by a live <see cref="AppSession"/> that the mixer swaps in on each
/// refresh (<see cref="Update"/>), so writes always reach the current session object.
/// </summary>
public sealed class AppSessionViewModel : ViewModelBase, IAppMixerRow
{
    private AppSession _session;
    private bool _isPinned;
    private float _volume;
    private bool _muted;

    public AppSessionViewModel(AppSession session, bool isPinned = false)
    {
        _session = session;
        _isPinned = isPinned;
        _volume = session.Volume;
        _muted = session.Muted;
        Icon = AppIcon.ForSession(session);
    }

    /// <summary>Pinned rows are kept at the top of the list (toggled via the pin button).</summary>
    public bool IsPinned
    {
        get => _isPinned;
        set { if (_isPinned == value) return; _isPinned = value; OnPropertyChanged(); }
    }

    /// <summary>Stable key used by the mixer to match this row across refreshes.</summary>
    public string Key => _session.AppKey;

    /// <summary>True for the aggregate "System sounds" row.</summary>
    public bool IsSystemSounds => _session.IsSystemSounds;

    public string Name => _session.FriendlyName;

    public ImageSource? Icon { get; private set; }

    /// <summary>App volume 0..1 (bound to the row's horizontal slider).</summary>
    public double Volume
    {
        get => _volume;
        set
        {
            _session.Volume = (float)Math.Clamp(value, 0, 1);
            _volume = _session.Volume;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VolumePercent));
        }
    }

    public string VolumePercent => FormatPercent(_volume);

    public bool Muted
    {
        get => _muted;
        set { _session.Muted = value; _muted = _session.Muted; OnPropertyChanged(); }
    }

    /// <summary>Adopt the fresh session from a refresh, keeping this row instance so the
    /// slider does not flicker. A refresh runs every 2 s, so only properties whose value
    /// actually changed are re-notified, and the icon is re-read only when the executable
    /// behind the row changed (a renamed app keeps its icon).</summary>
    public void Update(AppSession session)
    {
        var previous = _session;

        // Both COM handles see the same external changes. Compare with the last UI snapshot.
        string oldName = previous.FriendlyName;
        string oldExe = previous.ExecutablePath;

        _session = session;

        if (!string.Equals(session.ExecutablePath, oldExe, StringComparison.Ordinal))
        {
            var icon = AppIcon.ForSession(session);
            if (!ReferenceEquals(icon, Icon))
            {
                Icon = icon;
                OnPropertyChanged(nameof(Icon));
            }
        }

        if (!string.Equals(session.FriendlyName, oldName, StringComparison.Ordinal))
            OnPropertyChanged(nameof(Name));

        float newVolume = session.Volume;
        if (newVolume != _volume)
        {
            bool percentChanged = Math.Round(newVolume * 100) != Math.Round(_volume * 100);
            _volume = newVolume;
            OnPropertyChanged(nameof(Volume));
            if (percentChanged)
                OnPropertyChanged(nameof(VolumePercent));
        }

        bool muted = session.Muted;
        if (muted != _muted)
        {
            _muted = muted;
            OnPropertyChanged(nameof(Muted));
        }
    }

    private static string FormatPercent(float volume) => $"{Math.Round(volume * 100)}";
}
