using System.ComponentModel;
using System.Diagnostics;

namespace GolfBayControl.Core;

/// <summary>Everything the main screen can do. Methods throw exceptions with messages fit for the user.</summary>
public sealed class GolfBay(AppSettings settings)
{
    /// <summary>GSPro shows its game window only after "Play" is pressed in its launcher, so keep watching for a while.</summary>
    private static readonly TimeSpan PlacementWindow = TimeSpan.FromMinutes(5);

    /// <summary>ProTee Labs moves back to its last position while loading, so new windows are held in place for this long.</summary>
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(45);

    private readonly SemaphoreSlim _switching = new(1, 1);
    private CancellationTokenSource? _placement;

    public AppSettings Settings { get; private set; } = settings;

    public void Update(AppSettings updated)
    {
        updated.Save();
        Settings = updated;
    }

    public BayScreens GetScreens() => BayScreens.Resolve(Settings, DisplayService.GetDisplays());

    public static bool IsGsPro(string process) => process.StartsWith("GSP", StringComparison.OrdinalIgnoreCase);
    /// <summary>The small window that links the launch monitor to GSPro. It belongs on the desk, not over the game.</summary>
    private static bool IsConnector(string process) => process.Equals("GSPconnect", StringComparison.OrdinalIgnoreCase);
    public static bool IsProTee(string process) => process.StartsWith("ProTee", StringComparison.OrdinalIgnoreCase);

    private static bool IsGame(string process) => process.Equals("GSPro", StringComparison.OrdinalIgnoreCase);

    private static DisplayInfo? ScreenFor(string process, BayScreens screens) =>
        IsConnector(process) ? screens.Monitor
        : IsGsPro(process) ? screens.Projector
        : IsProTee(process) && screens.LaunchMonitorSide is { } side ? screens.Tv(side) : null;

    /// <summary>Moves the launch monitor software to the other TV. Returns the side it is on now, or null if a switch was already running.</summary>
    public async Task<TvSide?> SwapAsync()
    {
        if (!await _switching.WaitAsync(0)) return null;
        try
        {
            return await Task.Run(() =>
            {
                var target = GetScreens().LaunchMonitorSide == TvSide.Left ? TvSide.Right : TvSide.Left;
                ApplyKeepingWindows(target);
                return target;
            });
        }
        finally { _switching.Release(); }
    }

    /// <summary>Builds the whole screen layout again, for when Windows has scrambled it.</summary>
    public async Task RepairAsync()
    {
        if (!await _switching.WaitAsync(0)) return;
        try
        {
            await Task.Run(() =>
            {
                var screens = GetScreens();
                var missing = screens.Missing();
                if (missing.Count > 0) throw new DisplayException("Not connected or not assigned: " + string.Join(", ", missing) + ".");
                DisplayService.RebuildLayout(screens, screens.LaunchMonitorSide ?? TvSide.Left);
            });
        }
        finally { _switching.Release(); }
        Arrange();
    }

    /// <summary>Sets up the screens, starts whatever is not running yet and puts each program on its screen.</summary>
    public async Task StartAsync()
    {
        var missing = new[] { Settings.ProTeePath, Settings.GsProPath }.Where(p => !File.Exists(p)).ToList();
        if (missing.Count > 0)
            throw new FileNotFoundException("Program not found:\n" + string.Join("\n", missing) + "\n\nSet the correct location in Settings.");

        if (!await _switching.WaitAsync(0)) return;
        try
        {
            await Task.Run(() =>
            {
                ApplyKeepingWindows(GetScreens().LaunchMonitorSide ?? TvSide.Left);
                var running = Process.GetProcesses().Select(p => { using (p) return p.ProcessName; }).ToList();
                if (!running.Any(IsProTee)) Launch(Settings.ProTeePath);
                if (running.Any(IsGsPro)) return;
                var displays = DisplayService.GetDisplays();
                if (BayScreens.Resolve(Settings, displays).Projector is { Active: true } projector) GsProMonitor.Select(displays, projector);
                Launch(Settings.GsProPath);
            });
        }
        finally { _switching.Release(); }
        Arrange();
    }

    /// <summary>Places golf windows that are open now and any that open in the next few minutes. After a short hold they can be moved freely.</summary>
    public void Arrange()
    {
        StopArranging();
        var source = _placement = new CancellationTokenSource(PlacementWindow);
        var token = source.Token;
        _ = Task.Run(async () =>
        {
            var placed = new Dictionary<IntPtr, Placement>();
            while (!token.IsCancellationRequested)
            {
                try { PlaceNewWindows(placed); }
                catch (DisplayException ex) { Log.Write("Arrange: " + ex.Message); }
                try { await Task.Delay(1000, token); }
                catch (OperationCanceledException) { return; }
            }
        });
    }

    public void StopArranging() => _placement?.Cancel();

    private sealed class Placement
    {
        public DateTime FirstSeen { get; } = DateTime.UtcNow;
        public int Restores { get; set; }
    }

    private void PlaceNewWindows(Dictionary<IntPtr, Placement> placed)
    {
        var due = WindowTools.GetAppWindows().Where(w => (IsGsPro(w.ProcessName) || IsProTee(w.ProcessName)) &&
            (!placed.TryGetValue(w.Handle, out var p) || DateTime.UtcNow - p.FirstSeen < HoldTime)).ToList();
        if (due.Count == 0) return;
        var screens = GetScreens();
        foreach (var w in due)
        {
            if (ScreenFor(w.ProcessName, screens) is not { Active: true } screen) continue; // retried on the next pass
            bool isNew = !placed.TryGetValue(w.Handle, out var placement);
            if (isNew) placed[w.Handle] = placement = new Placement();

            if (IsGame(w.ProcessName))
            {
                // Exclusive full screen: it opens in the right place by itself (see GsProMonitor), but Windows
                // minimises it when its connector window opens. Limited, so it cannot fight someone at the desk.
                if (WindowTools.IsMinimized(w))
                {
                    if (placement!.Restores++ < 3) RestoreGame(w);
                    continue;
                }
                if (!isNew || WindowTools.IsOn(w, screen.Bounds)) continue;
            }
            else if (!isNew && (WindowTools.IsMinimized(w) || WindowTools.IsOn(w, screen.Bounds))) continue;

            bool ok = WindowTools.PlaceOn(w, screen.Bounds, maximize: !IsConnector(w.ProcessName));
            Log.Write($"{(ok ? "Placed" : "Could not move (runs as administrator?)")}: {w.ProcessName} \"{w.Title}\" -> {screen.Name} {screen.ConnectorId}");
        }
    }

    private static void RestoreGame(AppWindow w)
    {
        WindowTools.Restore(w, maximized: false);
        Log.Write("Brought GSPro back after Windows minimised it");
    }

    private static void Launch(string path)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) });
            Log.Write("Started " + Path.GetFileName(path));
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"{Path.GetFileName(path)} did not start: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Windows may minimise full-screen programs while the screens change, sometimes a moment
    /// later. Anything that was open before is brought back.
    /// </summary>
    private void ApplyKeepingWindows(TvSide target)
    {
        if (GetScreens().LaunchMonitorSide == target) return;
        var before = WindowTools.GetAppWindows()
            .Where(w => !WindowTools.IsMinimized(w))
            .Select(w => (Window: w, Maximized: WindowTools.IsMaximized(w))).ToList();

        DisplayService.ApplyLayout(Settings, target);

        foreach (int delay in new[] { 400, 800 })
        {
            Thread.Sleep(delay);
            foreach (var (w, maximized) in before)
                if (WindowTools.Exists(w) && (WindowTools.IsMinimized(w) || (maximized && !WindowTools.IsMaximized(w))))
                    WindowTools.Restore(w, maximized);
        }

        // Clicking anything outside full-screen GSPro minimises it, including this app's own Swap button.
        if (WindowTools.GetAppWindows().FirstOrDefault(w => IsGame(w.ProcessName)) is { } game && WindowTools.IsMinimized(game)) RestoreGame(game);

        var screens = GetScreens();
        foreach (var (w, _) in before)
        {
            if (!IsGame(w.ProcessName) && ScreenFor(w.ProcessName, screens) is { Active: true } screen && WindowTools.Exists(w) && !WindowTools.IsOn(w, screen.Bounds))
                WindowTools.PlaceOn(w, screen.Bounds, maximize: !IsConnector(w.ProcessName));
        }
    }
}
