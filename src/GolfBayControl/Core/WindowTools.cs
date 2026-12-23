using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GolfBayControl.Core;

public sealed record AppWindow(IntPtr Handle, int ProcessId, string ProcessName, string Title, string ClassName);

public static class WindowTools
{
    public const int WM_CLOSE = 0x10, WM_HOTKEY = 0x312, WM_DISPLAYCHANGE = 0x7E;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    private const long WS_MAXIMIZEBOX = 0x10000, WS_THICKFRAME = 0x40000, WS_DLGFRAME = 0x400000, WS_EX_TOOLWINDOW = 0x80;
    private const int SW_SHOWMAXIMIZED = 3, SW_RESTORE = 9;
    private const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_ASYNCWINDOWPOS = 0x4000, SWP_NOSIZE = 0x1;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostMessageW(IntPtr hwnd, uint message, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

    /// <summary>Titled top-level windows a person would recognise as an open program.</summary>
    public static List<AppWindow> GetAppWindows()
    {
        var names = new Dictionary<int, string>();
        var result = new List<AppWindow>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            if ((GetWindowLongPtrW(hwnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) return true;
            // Suspended Store apps keep an invisible ("cloaked") window around.
            if (DwmGetWindowAttribute(hwnd, 14 /* DWMWA_CLOAKED */, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var title = new StringBuilder(256);
            if (GetWindowText(hwnd, title, title.Capacity) == 0) return true;
            GetWindowThreadProcessId(hwnd, out int pid);
            if (!names.TryGetValue(pid, out string? name)) names[pid] = name = ProcessName(pid);
            var cls = new StringBuilder(256);
            _ = GetClassName(hwnd, cls, cls.Capacity);
            result.Add(new AppWindow(hwnd, pid, name, title.ToString(), cls.ToString()));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return ""; }
    }

    public static bool Exists(AppWindow w)
    {
        if (!IsWindow(w.Handle)) return false;
        GetWindowThreadProcessId(w.Handle, out int pid); // handles get reused
        // A window that is only hidden has closed as far as the user is concerned (e.g. close-to-tray).
        return pid == w.ProcessId && IsWindowVisible(w.Handle);
    }

    /// <summary>Same as clicking the X. Returns false if Windows blocks it (program running as administrator).</summary>
    public static bool RequestClose(AppWindow w) => PostMessageW(w.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    /// <summary>
    /// Moves a window to a screen: resizable windows are maximised, borderless ones fill the screen,
    /// fixed-size ones (launchers, dialogs) are centred. Returns false if Windows refuses.
    /// </summary>
    public static bool PlaceOn(AppWindow w, Rectangle screen, bool maximize = true)
    {
        long style = GetWindowLongPtrW(w.Handle, GWL_STYLE);
        const uint flags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS;

        if (maximize && (style & WS_MAXIMIZEBOX) != 0 && (style & WS_THICKFRAME) != 0)
        {
            // Twice, because a window that was maximised before it was minimised first comes back maximised. Resizing it
            // in that state would leave it shrunken while Windows still calls it maximised.
            if (IsIconic(w.Handle)) ShowWindowAsync(w.Handle, SW_RESTORE);
            ShowWindowAsync(w.Handle, SW_RESTORE);
            var inner = Rectangle.Inflate(screen, -screen.Width / 10, -screen.Height / 10);
            bool moved = SetWindowPos(w.Handle, IntPtr.Zero, inner.X, inner.Y, inner.Width, inner.Height, flags);
            ShowWindowAsync(w.Handle, SW_SHOWMAXIMIZED);
            return moved;
        }

        if (IsIconic(w.Handle) || (!maximize && IsZoomed(w.Handle))) ShowWindowAsync(w.Handle, SW_RESTORE);
        if (maximize && (style & WS_DLGFRAME) == 0 && IsLarge(w.Handle))
            return SetWindowPos(w.Handle, IntPtr.Zero, screen.X, screen.Y, screen.Width, screen.Height, flags);

        GetWindowRect(w.Handle, out var r);
        return SetWindowPos(w.Handle, IntPtr.Zero,
            screen.X + Math.Max(0, (screen.Width - (r.Right - r.Left)) / 2),
            screen.Y + Math.Max(0, (screen.Height - (r.Bottom - r.Top)) / 2), 0, 0, flags | SWP_NOSIZE);
    }

    /// <summary>Tells a borderless game window from a borderless splash screen or launcher.</summary>
    private static bool IsLarge(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) && Screen.AllScreens.Any(s => r.Right - r.Left >= s.Bounds.Width * 0.9 && r.Bottom - r.Top >= s.Bounds.Height * 0.9);

    public static bool IsOn(AppWindow w, Rectangle screen)
    {
        if (IsIconic(w.Handle) || !GetWindowRect(w.Handle, out var r)) return false;
        return screen.Contains((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
    }

    /// <summary>Moves windows that are not on the only desktop there is back to it.</summary>
    public static void BringBackLost(Rectangle screen)
    {
        foreach (var w in GetAppWindows().Where(w => !IsMinimized(w) && !IsOn(w, screen)))
        {
            Log.Write($"Brought back {w.ProcessName}, which was outside the screens");
            PlaceOn(w, screen, maximize: IsMaximized(w));
        }
    }

    public static bool IsMinimized(AppWindow w) => IsIconic(w.Handle);
    public static bool IsMaximized(AppWindow w) => IsZoomed(w.Handle);
    public static void Restore(AppWindow w, bool maximized) => ShowWindowAsync(w.Handle, maximized ? SW_SHOWMAXIMIZED : SW_RESTORE);
}
