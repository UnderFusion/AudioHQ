namespace AudioHQ.App;

/// <summary>What the tray Scenes submenu needs to draw one entry.</summary>
public sealed record TraySceneItem(string Name, string? Hotkey, bool IsActive);
