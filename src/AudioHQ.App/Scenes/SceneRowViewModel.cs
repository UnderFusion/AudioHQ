using System.Windows.Input;
using AudioHQ.App.ViewModels;

namespace AudioHQ.App;

/// <summary>
/// One row of the Scenes window: the scene's name, its hotkey capture box and the three
/// actions. Everything is read through the <see cref="SceneStore"/> so the row can never hold
/// a stale copy of what the setting file would get.
/// </summary>
public sealed class SceneRowViewModel : ViewModelBase
{
    private readonly SceneStore _store;
    private bool _isEditing;

    public SceneRowViewModel(SceneStore store, SceneDefinition scene)
    {
        _store = store;
        Scene = scene;
        ApplyCommand = new RelayCommand(_ => _store.Apply(Scene));
        UpdateCommand = new RelayCommand(_ => _store.Overwrite(Scene));
        DeleteCommand = new RelayCommand(_ => _store.Delete(Scene));
    }

    public SceneDefinition Scene { get; }

    /// <summary>Inline rename mode: double-click the name, Enter commits, Esc cancels.</summary>
    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (_isEditing == value) return;
            _isEditing = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Editable name, bound by the rename box (UpdateSourceTrigger=LostFocus).</summary>
    public string Name
    {
        get => Scene.Name;
        set => _store.Rename(Scene, value);
    }

    /// <summary>Text of the read-only capture box: the combination, or a prompt.</summary>
    public string HotkeyText => Scene.Hotkey ?? "Set hotkey";

    /// <summary>Non-empty while the combination belongs to another app.</summary>
    public string HotkeyError => _store.HotkeyError(Scene) ?? "";

    public bool HasHotkeyError => HotkeyError.Length > 0;

    public bool IsActive => _store.IsActive(Scene);

    public ICommand ApplyCommand { get; }
    public ICommand UpdateCommand { get; }
    public ICommand DeleteCommand { get; }

    /// <summary>Store a captured combination, or clear the hotkey when null.</summary>
    public void SetHotkey(HotkeyGesture? gesture) => _store.SetHotkey(Scene, gesture);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(HotkeyError));
        OnPropertyChanged(nameof(HasHotkeyError));
        OnPropertyChanged(nameof(IsActive));
    }
}
