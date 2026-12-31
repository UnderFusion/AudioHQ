using System;
using AudioHQ.Core;

namespace AudioHQ.App.ViewModels;

/// <summary>How the app looks: which of the two headers every window uses.</summary>
public sealed class AppearanceViewModel : ViewModelBase
{
    private readonly MixerSettings _settings;
    private readonly Action _save;
    private readonly Action<bool> _applyHeader;

    public AppearanceViewModel(MixerSettings settings, Action save, Action<bool>? applyHeader = null)
    {
        _settings = settings;
        _save = save;
        _applyHeader = applyHeader ?? HeaderTheme.Apply;
        _applyHeader(settings.RaisedHeader);
    }

    public bool IsHeaderSeamless
    {
        get => !_settings.RaisedHeader;
        set => SetRaised(!value);
    }

    public bool IsHeaderRaised
    {
        get => _settings.RaisedHeader;
        set => SetRaised(value);
    }

    private void SetRaised(bool raised)
    {
        if (_settings.RaisedHeader == raised) return;
        _settings.RaisedHeader = raised;
        Log.Write($"Window header -> {(raised ? "raised" : "seamless")}");
        _applyHeader(raised);
        OnPropertyChanged(nameof(IsHeaderSeamless));
        OnPropertyChanged(nameof(IsHeaderRaised));
        _save();
    }
}
