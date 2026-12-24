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

    private static readonly TimeSpan ScreenWait = TimeSpan.FromSeconds(45);
    /// <summary>A projector that was just turned on needs about a minute before the PC sees it.</summary>
    private static readonly TimeSpan ProjectorWait = TimeSpan.FromSeconds(100);
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan InputHold = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TvWake = TimeSpan.FromSeconds(10), TvRetry = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _switching = new(1, 1);
    private CancellationTokenSource? _placement, _settling, _screensOff, _tvRetry;
    private TvSide _lastSingle = TvSide.Left;
    private int _deskFailures;
    private volatile string? _finalNote;

    public AppSettings Settings { get; private set; } = settings;

    /// <summary>Raised in the background with a new note for the user (or "") once a missing TV was found or given up on.</summary>
    public event Action<string>? NoteChanged;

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

    /// <summary>Moves the launch monitor software to the other TV. Returns where it is now, or null if a switch was already running.</summary>
    public Task<TvSide?> SwapAsync() => SwitchAsync(AfterSwap);

    /// <summary>Shows the launch monitor software on both TVs, or goes back to the one it was on before.</summary>
    public Task<TvSide?> ToggleBothAsync() => SwitchAsync(AfterToggleBoth);

    /// <param name="last">The single TV that had the software most recently.</param>
    public static TvSide AfterSwap(TvSide? now, TvSide last) =>
        now is null ? TvSide.Left : (now == TvSide.Both ? last : now) == TvSide.Left ? TvSide.Right : TvSide.Left;

    public static TvSide AfterToggleBoth(TvSide? now, TvSide last) => now == TvSide.Both ? last : TvSide.Both;

    private async Task<TvSide?> SwitchAsync(Func<TvSide?, TvSide, TvSide> next)
    {
        if (!await _switching.WaitAsync(0)) return null;
        try
        {
            return await Task.Run(() =>
            {
                var now = GetScreens().LaunchMonitorSide;
                if (now is TvSide.Left or TvSide.Right) _lastSingle = now.Value;
                var target = next(now, _lastSingle);
                ApplyKeepingWindows(target);
                KeepGolfWindowsVisible();
                return target;
            });
        }
        finally { _switching.Release(); }
    }

    /// <summary>Puts everything on the desk monitor while the projector is off. Returns whether anything changed.</summary>
    public async Task<bool> KeepDeskLayoutAsync()
    {
        if (Settings.ProjectorId == "" || _deskFailures >= 3 || !await _switching.WaitAsync(0)) return false;
        try
        {
            return await Task.Run(() =>
            {
                var screens = GetScreens();
                if (!screens.NeedsDeskLayout) return false;
                Log.Write("The projector is off: the TVs now mirror the desk monitor");
                DisplayService.ApplyDeskLayout(screens);
                Thread.Sleep(800); // Windows moves the windows itself, but not always all of them
                WindowTools.BringBackLost(GetScreens().Monitor!.Bounds);
                // Every attempt makes Windows report a change, which leads back here, so failures must not repeat forever.
                _deskFailures = GetScreens().NeedsDeskLayout ? _deskFailures + 1 : 0;
                return true;
            });
        }
        catch (DisplayException ex)
        {
            // Windows can refuse this while the computer is locked. It is tried again after unlocking.
            Log.Write("Desk layout: " + ex.Message);
            return false;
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

    /// <summary>
    /// Turns on the TVs, sets up the screens, starts whatever is not running yet and puts each program on its screen.
    /// Returns a note for the user if a TV could not be turned on, otherwise an empty string.
    /// </summary>
    public async Task<string> StartAsync(Action<string> status)
    {
        var missing = new[] { Settings.ProTeePath, Settings.GsProPath }.Where(p => !File.Exists(p)).ToList();
        if (missing.Count > 0)
            throw new FileNotFoundException("Program not found:\n" + string.Join("\n", missing) + "\n\nSet the correct location in Settings.");

        if (!await _switching.WaitAsync(0)) return "";
        string note = "";
        try
        {
            _screensOff?.Cancel();
            _tvRetry?.Cancel();
            _finalNote = null;
            if (Settings.PowerTvs.Count > 0 || Settings.PowerProjector is not null) status("Turning on the screens...");
            var projector = TurnOnProjectorAsync();
            var tvs = Settings.PowerTvs.ToList();
            var results = await Task.WhenAll(tvs.Select(tv => TvPower.TurnOnAsync(tv, TvWake, Settings.TvInput, InputHold)));
            if (results.Contains(PowerResult.NotFound)) KeepTryingTvs(tvs, results, projector);
            var projectorResult = await projector;
            note = JoinNotes(PowerNote(results, stillTrying: true), ProjectorNote(projectorResult));
            bool projectorStarting = projectorResult == ProjectorResult.Accepted;
            await WaitForScreensAsync(justTurnedOn: projectorStarting || results.Any(r => r is PowerResult.TurnedOn or PowerResult.InputSwitched or PowerResult.WrongInput),
                projectorStarting ? ProjectorWait : ScreenWait, status);

            status("Starting ProTee Labs and GSPro...");
            await Task.Run(() =>
            {
                ApplyKeepingWindows(GetScreens().LaunchMonitorSide ?? TvSide.Left);
                var running = Process.GetProcesses().Select(p => { using (p) return p.ProcessName; }).ToList();
                if (!running.Any(IsProTee)) Launch(Settings.ProTeePath);
                if (running.Any(IsGsPro)) return;
                var displays = DisplayService.GetDisplays();
                if (BayScreens.Resolve(Settings, displays).Projector is { Active: true } projector) GsProMonitor.Select(displays, projector);
                GsProMonitor.UseBorderless(Settings.GsProPath);
                Launch(Settings.GsProPath);
            });
        }
        catch (DisplayException ex) when ((_finalNote ?? note) is { Length: > 0 } hint) { throw new DisplayException(ex.Message + "\n\n" + hint); }
        finally { _switching.Release(); }
        Arrange();
        return _finalNote ?? note;
    }

    /// <summary>Looks for missing TVs in the background, so that the programs can start in the meantime.</summary>
    private void KeepTryingTvs(IReadOnlyList<PowerTv> tvs, PowerResult[] results, Task<ProjectorResult?> projector)
    {
        var token = (_tvRetry = new CancellationTokenSource()).Token;
        int input = Settings.TvInput;
        _ = Task.Run(async () =>
        {
            try
            {
                var final = await Task.WhenAll(tvs.Select((tv, i) => results[i] != PowerResult.NotFound ? Task.FromResult(results[i])
                    : TvPower.KeepTryingAsync(tv, TvRetry, TvWake, input, InputHold, token)));
                string note = JoinNotes(PowerNote(final), ProjectorNote(await projector));
                if (token.IsCancellationRequested) return;
                _finalNote = note; // Start may still be running and return its own note after this
                NoteChanged?.Invoke(note);
            }
            catch (OperationCanceledException) { Log.Write("TV power: stopped trying"); }
        });
    }

    private static string JoinNotes(params string[] notes) => string.Join(" ", notes.Where(n => n != ""));

    /// <summary>Null if there is nothing to do because it is on already.</summary>
    private async Task<ProjectorResult?> TurnOnProjectorAsync()
    {
        if (await Task.Run(() => GetScreens().Projector) is not null) return null;
        if (Settings.PowerProjector is not { } projector) return ProjectorResult.NotChosen;
        return await ProjectorPower.SwitchAsync(projector, on: true, TimeSpan.FromSeconds(45));
    }

    /// <summary>Turns off the chosen TVs and projector in the background. Starting the bay again cancels what is not done yet.</summary>
    public Task TurnOffScreens()
    {
        _screensOff?.Cancel();
        _tvRetry?.Cancel(); // or it would turn a TV on again
        var token = (_screensOff = new CancellationTokenSource()).Token;
        var tasks = Settings.PowerTvs.Select(tv => Task.Run(() => TvPower.TurnOffAsync(tv, token))).ToList<Task>();
        if (Settings.PowerProjector is { } projector)
            tasks.Add(Task.Run(() => ProjectorPower.SwitchAsync(projector, on: false, TimeSpan.FromSeconds(45), token)));
        return Task.WhenAll(tasks);
    }

    public static string ProjectorNote(ProjectorResult? result) => result switch
    {
        ProjectorResult.NotFound => "The projector did not answer over Bluetooth. Use its remote.",
        ProjectorResult.NotChosen => "The projector was off. Pick it once in Settings > Choose Projector and Start can turn it on.",
        ProjectorResult.Refused => "The projector refused to turn on. It may still be cooling down.",
        _ => ""
    };

    public static string PowerNote(IReadOnlyCollection<PowerResult> results, bool stillTrying = false)
    {
        static string Tvs(int n) => n == 1 ? "A TV" : $"{n} TVs";
        int refused = results.Count(r => r == PowerResult.Refused), lost = results.Count(r => r == PowerResult.NotFound),
            wrong = results.Count(r => r == PowerResult.WrongInput);
        return refused > 0 ? $"{Tvs(refused)} refused the command. On the TV, set Control by mobile apps to Enabled."
            : lost > 0 && stillTrying ? $"{Tvs(lost)} did not answer yet. Still trying for a few minutes."
            : lost > 0 ? $"{Tvs(lost)} did not answer on the network and may still be off."
            : wrong > 0 ? $"{Tvs(wrong)} did not switch to the PC input. Switch with the TV remote." : "";
    }

    /// <summary>
    /// Gives screens time to appear, whether the app or a person turned them on. A TV that was just turned on can
    /// drop off and return, so the list must also hold still for a moment.
    /// </summary>
    private async Task WaitForScreensAsync(bool justTurnedOn, TimeSpan limit, Action<string> status)
    {
        var start = DateTime.UtcNow;
        var steadySince = start;
        string last = "";
        while (DateTime.UtcNow - start < limit)
        {
            var (missing, state) = await Task.Run(() =>
            {
                var displays = DisplayService.GetDisplays();
                return (BayScreens.Resolve(Settings, displays).Missing(), string.Join("|", displays.Select(d => d.Id + d.Desktop).Order()));
            });
            if (state != last) (last, steadySince) = (state, DateTime.UtcNow);
            bool steady = !justTurnedOn || (DateTime.UtcNow - start > TimeSpan.FromSeconds(8) && DateTime.UtcNow - steadySince > TimeSpan.FromSeconds(3));
            if (missing.Count == 0 && steady) return;
            status(missing.Count > 0 ? $"Waiting for: {string.Join(", ", missing)}. Turn it on if it is off." : "Waiting for the screens to finish starting...");
            await Task.Delay(500);
        }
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
                // While the screens change, windows are briefly in odd places. Moving them then only makes it worse.
                try { if (_switching.CurrentCount > 0) PlaceNewWindows(placed); }
                catch (DisplayException ex) { Log.Write("Arrange: " + ex.Message); }
                try { await Task.Delay(1000, token); }
                catch (OperationCanceledException) { return; }
            }
        });
    }

    public void StopArranging()
    {
        _placement?.Cancel();
        _settling?.Cancel();
    }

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
                // It opens in the right place by itself (see GsProMonitor). If it was started elsewhere in exclusive
                // full screen, Windows minimises it when its connector window opens. Limited, so it cannot fight someone at the desk.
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

    /// <summary>
    /// Windows can minimise or shrink a program some seconds after the screens changed, so the golf programs are
    /// watched for a while. Limited, so it cannot fight someone who minimises one on purpose.
    /// </summary>
    private void KeepGolfWindowsVisible()
    {
        _settling?.Cancel();
        var token = (_settling = new CancellationTokenSource(SettleTime)).Token;
        _ = Task.Run(async () =>
        {
            var repairs = new Dictionary<IntPtr, int>();
            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(500, token); }
                catch (OperationCanceledException) { return; }
                try
                {
                    if (_switching.CurrentCount == 0) continue;
                    var screens = GetScreens();
                    foreach (var w in WindowTools.GetAppWindows().Where(w => IsGame(w.ProcessName) || IsProTee(w.ProcessName)))
                    {
                        bool minimized = WindowTools.IsMinimized(w);
                        if (ScreenFor(w.ProcessName, screens) is not { Active: true } screen || (!minimized && WindowTools.IsOn(w, screen.Bounds))) continue;
                        int count = repairs[w.Handle] = repairs.GetValueOrDefault(w.Handle) + 1;
                        if (count > 2) continue;
                        Log.Write($"After switching, {w.ProcessName} was {(minimized ? "minimised" : "on the wrong screen")}; put back");
                        if (IsGame(w.ProcessName)) WindowTools.Restore(w, maximized: false);
                        else WindowTools.PlaceOn(w, screen.Bounds);
                    }
                }
                catch (DisplayException ex) { Log.Write("After switching: " + ex.Message); }
            }
        });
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
