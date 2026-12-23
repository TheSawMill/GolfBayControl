using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GolfBayControl.Core;

/// <summary>
/// Prepares GSPro's own display settings just before it starts. It must be closed at that point, since it writes
/// them when it exits. GSPro opens on the monitor number Unity saved in the registry, and the number of a screen
/// can change whenever the layout does.
/// </summary>
public static partial class GsProMonitor
{
    private const string SettingsKey = @"Software\GSPro\GSPro";
    private const string MonitorValue = "UnitySelectMonitor_"; // Unity adds a hash

    public static void Select(IReadOnlyList<DisplayInfo> displays, DisplayInfo projector)
    {
        try
        {
            int number = NumberOf(displays, projector);
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey, writable: true);
            string? name = key?.GetValueNames().FirstOrDefault(n => n.StartsWith(MonitorValue, StringComparison.Ordinal));
            if (number < 0 || name is null || key!.GetValue(name) is not int current || current == number) return;
            key.SetValue(name, number, RegistryValueKind.DWord);
            Log.Write($"GSPro monitor: {current} -> {number}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("Could not choose the GSPro monitor: " + ex.Message);
        }
    }

    /// <summary>
    /// Changes GSPro from exclusive to borderless full screen. In exclusive mode Windows minimises it as soon as
    /// anything on another screen is clicked. Unity's own saved mode has no effect, because GSPro applies this file.
    /// </summary>
    public static void UseBorderless(string launcherPath)
    {
        string file = Path.Combine(Path.GetDirectoryName(launcherPath) ?? "", @"Core\GSPv4\GSPro_Data\Settings.GSPro.json");
        try
        {
            if (!File.Exists(file)) return;
            string text = File.ReadAllText(file), changed = ToBorderless(text);
            if (changed == text) return;
            File.WriteAllText(file, changed);
            Log.Write("GSPro window mode: exclusive -> borderless full screen");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("Could not set GSPro to borderless full screen: " + ex.Message);
        }
    }

    /// <summary>Measured with GSPro: 0 is borderless full screen, 1 a normal window, 2 exclusive. Only 2 is changed.</summary>
    public static string ToBorderless(string settings) => ExclusiveMode().Replace(settings, "${1}0");

    [GeneratedRegex("""("ID"\s*:\s*"windowMode"[^{}]*?"IntValues"\s*:\s*\[\s*)2(?=\s*\])""")]
    private static partial Regex ExclusiveMode();

    /// <summary>
    /// The primary desktop (at 0,0) is 0 and the others follow in Windows' display path order, which is how
    /// <see cref="DisplayService.GetDisplays"/> lists them. Mirrored screens share one number.
    /// Measured with GSPro on Unity 6000.3; Unity does not document it.
    /// </summary>
    public static int NumberOf(IReadOnlyList<DisplayInfo> displays, DisplayInfo screen) =>
        displays.Where(d => d.Active).DistinctBy(d => d.Desktop)
            .OrderBy(d => d.Bounds.Location == Point.Empty ? 0 : 1).ToList()
            .FindIndex(d => d.Desktop == screen.Desktop);
}