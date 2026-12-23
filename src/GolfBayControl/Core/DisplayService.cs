using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static GolfBayControl.Core.DisplayNative;

namespace GolfBayControl.Core;

/// <param name="Id">Stable identity: monitor model plus the graphics connector it is plugged into.</param>
/// <param name="ConnectorId">Short connector label, e.g. UID28930.</param>
/// <param name="Serial">Serial number the screen reports over its cable, or empty.</param>
/// <param name="Desktop">Which desktop the screen shows. Screens that share one are mirrored. Empty if inactive.</param>
/// <param name="Bounds">Desktop area in physical pixels.</param>
public sealed partial record DisplayInfo(string Id, string Name, string ConnectorId, string Serial, string Desktop, Rectangle Bounds)
{
    public bool Active => Desktop != "";

    public override string ToString() =>
        $"{(Name == "" ? "Display" : Name)}  ·  {ConnectorId}" + (Serial == "" ? "" : $"  ·  S/N {Serial}") + (Active ? "" : "  (off)");

    /// <summary>\\?\DISPLAY#RKU4D59#5&amp;20bb8f3b&amp;0&amp;UID28928#{guid}  ->  RKU4D59#5&amp;20bb8f3b&amp;0&amp;UID28928</summary>
    public static string IdFromPath(string devicePath)
    {
        string[] parts = devicePath.Split('#');
        return parts.Length >= 3 ? $"{parts[1]}#{parts[2]}" : "";
    }

    public static string ConnectorFromId(string id) =>
        ConnectorRegex().Match(id) is { Success: true } m ? m.Value.ToUpperInvariant() : id;

    [GeneratedRegex(@"UID\d+", RegexOptions.IgnoreCase)] private static partial Regex ConnectorRegex();
}

/// <summary>The four screens of the bay, resolved from settings. Any of them may be missing.</summary>
public sealed record BayScreens(DisplayInfo? Projector, DisplayInfo? Monitor, DisplayInfo? Left, DisplayInfo? Right)
{
    /// <summary>With Both, the TVs share one desktop, so either of them stands for it.</summary>
    public DisplayInfo? Tv(TvSide side) => side == TvSide.Right ? Right : Left;

    /// <summary>Where the launch monitor desktop (ProTee Labs) is shown, or null if the layout is not one of ours.</summary>
    public TvSide? LaunchMonitorSide
    {
        get
        {
            if (Projector is not { Active: true } || Monitor is not { Active: true } ||
                Left is not { Active: true } || Right is not { Active: true }) return null;
            if (Projector.Desktop == Monitor.Desktop || Projector.Desktop == Left.Desktop || Projector.Desktop == Right.Desktop) return null;
            bool leftMirrored = Left.Desktop == Monitor.Desktop, rightMirrored = Right.Desktop == Monitor.Desktop;
            if (!leftMirrored && Left.Desktop == Right.Desktop) return TvSide.Both;
            if (leftMirrored == rightMirrored) return null;
            return leftMirrored ? TvSide.Right : TvSide.Left;
        }
    }

    /// <summary>
    /// With the projector off, Windows picks its own main screen. That can be a TV that is off too, because the PC
    /// still sees a Roku TV in standby. The main screen is always the one at 0,0.
    /// </summary>
    public bool DeskShouldBecomeMain =>
        Projector is not { Active: true } && Monitor is { Active: true } monitor && monitor.Bounds.Location != Point.Empty;

    public IReadOnlyList<string> Missing()
    {
        var list = new List<string>();
        if (Projector is null) list.Add("projector");
        if (Monitor is null) list.Add("desk monitor");
        if (Left is null) list.Add("left TV");
        if (Right is null) list.Add("right TV");
        return list;
    }

    public static BayScreens Resolve(AppSettings s, IReadOnlyList<DisplayInfo> displays)
    {
        DisplayInfo? ById(string id) => id == "" ? null : displays.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        // A serial the screen itself reports follows the TV even if its cable moves to another
        // port, so it wins. Roku TVs often report none; then the connector decides.
        DisplayInfo? Tv(TvConfig tv)
        {
            var bySerial = tv.Serial == "" ? [] : displays.Where(d => d.Serial == tv.Serial).ToList();
            return bySerial.Count == 1 ? bySerial[0] : ById(tv.DisplayId);
        }

        return new BayScreens(ById(s.ProjectorId), ById(s.MonitorId), Tv(s.LeftTv), Tv(s.RightTv));
    }
}

public static class DisplayService
{
    /// <summary>Every connected screen, including ones Windows is not currently using.</summary>
    public static IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var (active, modes) = Query(QDC_ONLY_ACTIVE_PATHS);
        var result = new Dictionary<string, DisplayInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in active)
        {
            var mode = modes.FirstOrDefault(m => m.Type == MODE_SOURCE && m.Id == p.Source.Id && Same(m.AdapterId, p.Source.AdapterId));
            Add(p, DesktopKey(p), new Rectangle(mode.X, mode.Y, mode.Width, mode.Height));
        }
        foreach (var p in Query(QDC_ALL_PATHS).Paths)
            if (p.Target.Available != 0) Add(p, "", Rectangle.Empty);
        return [.. result.Values];

        void Add(PathInfo p, string desktop, Rectangle bounds)
        {
            var (name, path) = GetTargetName(p.Target);
            string id = DisplayInfo.IdFromPath(path);
            if (id != "" && !result.ContainsKey(id))
                result[id] = new DisplayInfo(id, name, DisplayInfo.ConnectorFromId(id), ReadEdidSerial(id), desktop, bounds);
        }
    }

    /// <summary>
    /// Gives <paramref name="side"/> its own desktop for ProTee Labs and keeps the projector separate. A TV that is
    /// not part of it mirrors the desk monitor.
    /// </summary>
    public static void ApplyLayout(AppSettings settings, TvSide side)
    {
        var screens = BayScreens.Resolve(settings, GetDisplays());
        var missing = screens.Missing();
        if (missing.Count > 0)
            throw new DisplayException($"Not connected or not assigned: {string.Join(", ", missing)}.\n\n" +
                "Check that the screen is switched on, or pick it in Settings.");
        if (new[] { screens.Projector!.Id, screens.Monitor!.Id, screens.Left!.Id, screens.Right!.Id }.Distinct().Count() != 4)
            throw new DisplayException("The same screen is assigned twice. Fix the screen assignments in Settings.");

        var current = screens.LaunchMonitorSide;
        if (current == side) return;
        if (current is { } from && (from == TvSide.Both || side == TvSide.Both))
        {
            Log.Write($"Switch: launch monitor {from} -> {side}");
            RepointTv(screens, from, side);
        }
        else if (current is not null)
        {
            Log.Write($"Swap: launch monitor -> {side} TV");
            SwapTargets(screens.Left!.Id, screens.Right!.Id);
        }
        else
        {
            Log.Write($"Build layout: launch monitor -> {side}");
            RebuildLayout(screens, side);
        }
        if (BayScreens.Resolve(settings, GetDisplays()).LaunchMonitorSide != side)
            throw new DisplayException("Windows accepted the change but the screens did not switch. Try again.");
    }

    /// <summary>
    /// Exchanges only the two physical TVs. Desktops keep their coordinates and modes, so every
    /// window stays where it is and running games are not disturbed.
    /// </summary>
    private static void SwapTargets(string leftId, string rightId)
    {
        var (paths, modes) = Query(QDC_ONLY_ACTIVE_PATHS);
        int l = IndexOf(paths, leftId), r = IndexOf(paths, rightId);
        (paths[l].Target, paths[r].Target) = (paths[r].Target, paths[l].Target);
        Check(SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_APPLY | SDC_USE_SUPPLIED | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES), "swap the TVs");
    }

    /// <summary>
    /// Adds a TV to the launch monitor desktop, or gives it back to the desk. Like a swap this changes only which
    /// desktop the TV shows: a full rebuild would cut its signal, shift every window and make a Roku TV leave the input.
    /// </summary>
    private static void RepointTv(BayScreens screens, TvSide from, TvSide to)
    {
        var (paths, modes) = Query(QDC_ONLY_ACTIVE_PATHS);
        // The one TV that changes, and a screen that already shows what it should show.
        var changing = screens.Tv((from == TvSide.Both ? to : from) == TvSide.Left ? TvSide.Right : TvSide.Left)!;
        var example = to == TvSide.Both ? screens.Tv(from)! : screens.Monitor!;
        paths[IndexOf(paths, changing.Id)].Source = paths[IndexOf(paths, example.Id)].Source;
        Check(SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_APPLY | SDC_USE_SUPPLIED | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES), "switch the TV");
    }

    /// <summary>Makes a screen the main one and keeps the arrangement. Windows remembers it for the screens connected now.</summary>
    public static void MakeMain(DisplayInfo screen)
    {
        var (paths, modes) = Query(QDC_ONLY_ACTIVE_PATHS);
        var source = paths[IndexOf(paths, screen.Id)].Source;
        var origin = modes.First(m => m.Type == MODE_SOURCE && m.Id == source.Id && Same(m.AdapterId, source.AdapterId));
        for (int i = 0; i < modes.Length; i++)
            if (modes[i].Type == MODE_SOURCE) (modes[i].X, modes[i].Y) = (modes[i].X - origin.X, modes[i].Y - origin.Y);
        Check(SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_APPLY | SDC_USE_SUPPLIED | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES), "change the main screen");
    }

    /// <summary>Creates the bay layout from any starting point, e.g. after a TV was off or Windows extended everything.</summary>
    public static void RebuildLayout(BayScreens screens, TvSide side)
    {
        var other = side == TvSide.Left ? TvSide.Right : TvSide.Left;
        uint otherGroup = side == TvSide.Both ? 2u : 1u;
        var main = side == TvSide.Both ? TvSide.Right : side;
        // This order decides how programs number the screens, so it is always the same.
        (DisplayInfo Screen, uint Group)[] wanted =
        [
            (screens.Projector!, 0), (screens.Monitor!, 1), (screens.Tv(other)!, otherGroup), (screens.Tv(main)!, 2)
        ];

        var all = Query(QDC_ALL_PATHS | QDC_VIRTUAL_MODE_AWARE).Paths;
        var chosen = new List<PathInfo>();
        foreach (var (screen, group) in wanted)
        {
            // Each path needs its own source on its adapter; the clone group is what mirrors them.
            int index = Array.FindIndex(all, p => p.Target.Available != 0 && IdOf(p) == screen.Id &&
                !chosen.Any(c => c.Source.Id == p.Source.Id && Same(c.Source.AdapterId, p.Source.AdapterId)));
            if (index < 0) throw new DisplayException($"The graphics card has no free output for {screen.Name}.");
            var path = all[index];
            path.Flags |= PATH_ACTIVE;
            path.Source.ModeIndex = 0xFFFF0000 | group;
            path.Target.ModeIndex = INVALID_INDEX;
            chosen.Add(path);
        }

        PathInfo[] result = [.. chosen];
        const uint common = SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES | SDC_VIRTUAL_MODE_AWARE;
        Check(SetDisplayConfig((uint)result.Length, result, 0, null, common | SDC_VALIDATE), "build the bay layout");
        Check(SetDisplayConfig((uint)result.Length, result, 0, null, common | SDC_APPLY | SDC_SAVE_TO_DATABASE), "apply the bay layout");
        ArrangeDesktops(screens, side);
    }

    /// <summary>
    /// Puts the desktops side by side in a fixed order: projector, desk monitor, launch monitor TV.
    /// Windows would otherwise pick its own order, and games remember where their screen was.
    /// </summary>
    private static void ArrangeDesktops(BayScreens screens, TvSide side)
    {
        var (paths, modes) = Query(QDC_ONLY_ACTIVE_PATHS);
        int monitor = SourceMode(screens.Monitor!), projector = SourceMode(screens.Projector!), tv = SourceMode(screens.Tv(side)!);
        (modes[monitor].X, modes[monitor].Y) = (0, 0);
        (modes[projector].X, modes[projector].Y) = (-modes[projector].Width, 0);
        (modes[tv].X, modes[tv].Y) = (modes[monitor].Width, 0);
        Check(SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes,
            SDC_APPLY | SDC_USE_SUPPLIED | SDC_SAVE_TO_DATABASE | SDC_ALLOW_CHANGES), "arrange the screens");

        int SourceMode(DisplayInfo screen)
        {
            var source = paths[IndexOf(paths, screen.Id)].Source;
            int i = Array.FindIndex(modes, m => m.Type == MODE_SOURCE && m.Id == source.Id && Same(m.AdapterId, source.AdapterId));
            return i >= 0 ? i : throw new DisplayException($"Windows reported no desktop for {screen.Name}.");
        }
    }

    private static int IndexOf(PathInfo[] paths, string id)
    {
        int i = Array.FindIndex(paths, p => IdOf(p).Equals(id, StringComparison.OrdinalIgnoreCase));
        return i >= 0 ? i : throw new DisplayException("A TV disappeared while switching. Try again.");
    }

    private static string IdOf(in PathInfo p) => DisplayInfo.IdFromPath(GetTargetName(p.Target).DevicePath);
    private static string DesktopKey(in PathInfo p) => $"{p.Source.AdapterId.High}:{p.Source.AdapterId.Low}:{p.Source.Id}";
    private static bool Same(Luid a, Luid b) => a.Low == b.Low && a.High == b.High;

    private static string ReadEdidSerial(string id)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{id.Replace('#', '\\')}\Device Parameters");
            return key?.GetValue("EDID") is byte[] edid ? ParseEdidSerial(edid) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return "";
        }
    }

    /// <summary>Reads the text serial (descriptor 0xFF) or, failing that, the numeric one. Zero means "none".</summary>
    public static string ParseEdidSerial(byte[] edid)
    {
        if (edid.Length < 128) return "";
        for (int i = 54; i <= 108; i += 18)
        {
            if (edid[i] != 0 || edid[i + 1] != 0 || edid[i + 3] != 0xFF) continue;
            string text = Encoding.ASCII.GetString(edid, i + 5, 13).Split('\n')[0].Trim('\0', ' ');
            if (text.Trim('0') != "") return text;
        }
        uint number = BitConverter.ToUInt32(edid, 12);
        return number == 0 ? "" : number.ToString();
    }
}
