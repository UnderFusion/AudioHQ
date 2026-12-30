using System.Collections.ObjectModel;
using System.Windows.Input;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

/// <summary>
/// View model of the Scenes window: one row per saved scene plus the "save current mix" box.
/// Rebuilt when the scene list changes, refreshed when a scene's content changes.
/// </summary>
public sealed class ScenesViewModel : ViewModelBase
{
    private readonly SceneStore _store;
    private string _newName = "";

    public ScenesViewModel(SceneStore store)
    {
        _store = store;
        SaveCurrentCommand = new RelayCommand(_ => SaveCurrent());
        store.ListChanged += Rebuild;
        store.SceneChanged += RefreshRows;
        Rebuild();
    }

    public ObservableCollection<SceneRowViewModel> Rows { get; } = new();

    public ICommand SaveCurrentCommand { get; }

    /// <summary>Name typed into the save box; an existing name overwrites that scene.</summary>
    public string NewName
    {
        get => _newName;
        set
        {
            var next = value ?? "";
            if (_newName == next) return;
            _newName = next;
            OnPropertyChanged();
        }
    }

    /// <summary>True while no scene has been saved yet (shows the empty-state hint).</summary>
    public bool IsEmpty => Rows.Count == 0;

    public SceneStore Store => _store;

    /// <summary>Save the live mix under the typed name (Enter in the box, or the button).</summary>
    public void SaveCurrent()
    {
        if (_store.Save(NewName) is not null) NewName = "";
    }

    /// <summary>Release the global hotkeys so a capture box can record an existing one.</summary>
    public void SuspendHotkeys() => _store.SuspendHotkeys();

    public void ResumeHotkeys() => _store.ResumeHotkeys();

    /// <summary>Stop listening to the store (the window was closed).</summary>
    public void Detach()
    {
        _store.ListChanged -= Rebuild;
        _store.SceneChanged -= RefreshRows;
    }

    private void Rebuild()
    {
        Rows.Clear();
        foreach (var scene in _store.Scenes) Rows.Add(new SceneRowViewModel(_store, scene));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void RefreshRows()
    {
        foreach (var row in Rows) row.Refresh();
    }
}
