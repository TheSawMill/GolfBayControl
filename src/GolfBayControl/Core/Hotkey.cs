namespace GolfBayControl.Core;

/// <summary>One system-wide hotkey bound to a window.</summary>
public sealed class Hotkey(int id)
{
    private const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
    private IntPtr _window;

    public int Id => id;

    /// <summary>Returns false if another program already owns the combination.</summary>
    public bool Register(IntPtr window, Keys keys)
    {
        Unregister();
        uint modifiers = MOD_NOREPEAT;
        if (keys.HasFlag(Keys.Control)) modifiers |= MOD_CONTROL;
        if (keys.HasFlag(Keys.Alt)) modifiers |= MOD_ALT;
        if (keys.HasFlag(Keys.Shift)) modifiers |= MOD_SHIFT;
        if (!WindowTools.RegisterHotKey(window, id, modifiers, (uint)(keys & Keys.KeyCode))) return false;
        _window = window;
        return true;
    }

    public void Unregister()
    {
        if (_window != IntPtr.Zero) WindowTools.UnregisterHotKey(_window, id);
        _window = IntPtr.Zero;
    }

    /// <summary>A usable hotkey has a real key plus Ctrl or Alt, or is a function key.</summary>
    public static bool IsValid(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (key is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return false;
        return (keys & (Keys.Control | Keys.Alt)) != 0 || key is >= Keys.F1 and <= Keys.F24;
    }

    public static string Describe(Keys keys)
    {
        var parts = new List<string>();
        if (keys.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (keys.HasFlag(Keys.Alt)) parts.Add("Alt");
        if (keys.HasFlag(Keys.Shift)) parts.Add("Shift");
        var key = keys & Keys.KeyCode;
        parts.Add(key is >= Keys.D0 and <= Keys.D9 ? ((char)key).ToString() : key.ToString());
        return string.Join(" + ", parts);
    }
}
