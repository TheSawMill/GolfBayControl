using Microsoft.Win32;

namespace GolfBayControl.Core;

/// <summary>
/// GSPro is a Unity game in exclusive full screen: it opens on the monitor number saved in its own
/// settings and pulls its window back there if it is moved. The number of a screen can change
/// whenever the layout does, so it is worked out and stored just before GSPro starts.
/// </summary>
public static class GsProMonitor
{
    private const string SettingsKey = @"Software\GSPro\GSPro";
    private const string ValuePrefix = "UnitySelectMonitor_";

    /// <summary>Must be called while GSPro is closed, since it writes its settings when it exits.</summary>
    public static void Select(IReadOnlyList<DisplayInfo> displays, DisplayInfo projector)
    {
        try
        {
            int number = NumberOf(displays, projector);
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey, writable: true);
            // Missing until GSPro has been run once; it then opens on the primary screen.
            string? name = key?.GetValueNames().FirstOrDefault(n => n.StartsWith(ValuePrefix, StringComparison.Ordinal));
            if (number < 0 || key is null || name is null || key.GetValue(name) is not int current || current == number) return;
            key.SetValue(name, number, RegistryValueKind.DWord);
            Log.Write($"GSPro monitor setting: {current} -> {number} (projector)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("Could not choose the GSPro monitor: " + ex.Message);
        }
    }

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