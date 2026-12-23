using System.ComponentModel;
using System.Diagnostics;

namespace GolfBayControl.Core;

/// <summary>Asks open programs to close and tracks which ones still are open. Never kills anything on its own.</summary>
public sealed class AppCloser
{
    public sealed class Target
    {
        public required int ProcessId { get; init; }
        public required string Name { get; init; }
        public required List<AppWindow> Windows { get; init; }
        internal Process? Process { get; init; }
        public string Title => Windows[0].Title;
        public bool Blocked { get; internal set; }

        /// <summary>Golf software must really exit, since it holds the launch monitor. Others may live on in the tray.</summary>
        public bool IsClosed
        {
            get
            {
                bool? exited = Exited;
                if (exited == true) return true;
                bool mustExit = exited == false && (GolfBay.IsGsPro(Name) || GolfBay.IsProTee(Name));
                return !mustExit && !Windows.Any(WindowTools.Exists);
            }
        }

        /// <summary>Null when Windows will not say, which happens for programs running as administrator.</summary>
        private bool? Exited
        {
            get
            {
                try { return Process?.HasExited ?? true; }
                catch (Win32Exception) { return null; }
            }
        }
    }

    // Parts of Windows that own titled windows but are not programs someone opened.
    private static readonly HashSet<string> SystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "Idle", "System", "dwm", "csrss", "winlogon", "LogonUI", "LockApp", "sihost", "ShellExperienceHost", "ShellHost",
        "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost", "ctfmon", "Widgets", "NVIDIA Overlay"
    };

    public IReadOnlyList<Target> Targets { get; }

    public AppCloser() : this(WindowTools.GetAppWindows(), Environment.ProcessId) { }

    public AppCloser(IEnumerable<AppWindow> windows, int ownProcessId) =>
        Targets = [.. windows.Where(w => ShouldClose(w, ownProcessId)).GroupBy(w => w.ProcessId).Select(g => new Target
        {
            ProcessId = g.Key, Name = g.First().ProcessName, Windows = [.. g], Process = Open(g.Key)
        })];

    public static bool ShouldClose(AppWindow w, int ownProcessId)
    {
        if (w.ProcessId == ownProcessId || SystemProcesses.Contains(w.ProcessName)) return false;
        // Explorer is the desktop and taskbar too; only its folder windows count as open programs.
        return !w.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase) || w.ClassName == "CabinetWClass";
    }

    public void RequestClose()
    {
        foreach (var t in Targets)
            foreach (var w in t.Windows)
                if (!WindowTools.RequestClose(w) && WindowTools.Exists(w)) t.Blocked = true;
    }

    public List<Target> StillOpen() => [.. Targets.Where(t => !t.IsClosed)];

    /// <summary>Only called after the user chose "Force close".</summary>
    public static void ForceClose(IEnumerable<Target> targets)
    {
        foreach (var t in targets)
        {
            // These host other things (desktop, all Store apps), so they are never ended.
            if (t.Name.Equals("explorer", StringComparison.OrdinalIgnoreCase) ||
                t.Name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                t.Process?.Kill();
                Log.Write("Force closed " + t.Name);
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                Log.Write($"Could not force close {t.Name}: {ex.Message}");
            }
        }
    }

    private static Process? Open(int pid)
    {
        try { return Process.GetProcessById(pid); }
        catch (ArgumentException) { return null; }
    }
}
