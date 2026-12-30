namespace AudioHQ.App;

/// <summary>
/// Claims global key combinations and reports them when pressed. <see cref="GlobalHotkeys"/>
/// is the real one (user32 RegisterHotKey); tests hand in a fake so the store's bookkeeping
/// can be exercised without touching the OS.
/// </summary>
public interface IHotkeyRegistrar
{
    /// <summary>Claim <paramref name="gesture"/>. False when another app already owns it.</summary>
    bool TryRegister(HotkeyGesture gesture);

    /// <summary>Release every combination this registrar claimed.</summary>
    void UnregisterAll();
}
