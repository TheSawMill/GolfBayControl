using System.Text.Json;
using System.Text.Json.Serialization;

namespace GolfBayControl.Core;

/// <summary>Which TV shows the launch monitor software. With Both, the TVs mirror each other.</summary>
public enum TvSide { Left, Right, Both }

/// <summary>How one wall TV is recognised.</summary>
public sealed class TvConfig
{
    /// <summary>Windows display identity (model + graphics connector), see <see cref="DisplayInfo.Id"/>.</summary>
    public string DisplayId { get; set; } = "";

    /// <summary>Serial the TV reported over its cable when it was picked. Many TVs report none.</summary>
    public string Serial { get; set; } = "";
}

public sealed class AppSettings
{
    public TvConfig LeftTv { get; set; } = new();
    public TvConfig RightTv { get; set; } = new();
    /// <summary>TVs that Start Golf Bay turns on over the network. Not used to tell left from right.</summary>
    public List<PowerTv> PowerTvs { get; set; } = [];
    /// <summary>One input for all TVs, as saved up to version 1.6.0. Now see <see cref="PowerTv.Input"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TvInput { get; set; }
    /// <summary>Projector that Start Golf Bay turns on over Bluetooth, if any.</summary>
    public BluetoothProjector? PowerProjector { get; set; }
    public string ProjectorId { get; set; } = "";
    public string MonitorId { get; set; } = "";
    public string ProTeePath { get; set; } = @"C:\Program Files\ProTee Labs\ProTee Labs.exe";
    public string GsProPath { get; set; } = @"C:\GSProV1\GSPLauncher.exe";
    public Keys SwapHotkey { get; set; } = Keys.Control | Keys.Alt | Keys.T;
    public Keys BothHotkey { get; set; } = Keys.Control | Keys.Alt | Keys.B;

    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("GOLFBAY_DATA_DIR") is { Length: > 0 } dir
            ? dir
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GolfBayControl");

    private static string FilePath => Path.Combine(DataDir, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return Parse(File.ReadAllText(FilePath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Write("Settings could not be read, using defaults: " + ex.Message);
        }
        return new AppSettings();
    }

    public static AppSettings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        if (settings.TvInput is { } shared)
        {
            foreach (var tv in settings.PowerTvs) tv.Input = shared;
            settings.TvInput = null;
        }
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>
    /// Fills in any screen that has not been assigned yet, going by the display names.
    /// Returns true if something changed.
    /// </summary>
    public bool AutoAssign(IReadOnlyList<DisplayInfo> displays, string? legacyLeftUid = null)
    {
        bool changed = false;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { LeftTv.DisplayId, RightTv.DisplayId, ProjectorId, MonitorId };

        DisplayInfo? Take(Func<DisplayInfo, bool> match)
        {
            var found = displays.FirstOrDefault(d => !used.Contains(d.Id) && match(d));
            if (found is null) return null;
            used.Add(found.Id);
            changed = true;
            return found;
        }

        static bool IsTv(DisplayInfo d) => d.Name.Contains("TV", StringComparison.OrdinalIgnoreCase)
                                        || d.Name.Contains("Roku", StringComparison.OrdinalIgnoreCase);
        static bool IsProjector(DisplayInfo d) => new[] { "Optoma", "BenQ", "Epson", "ViewSonic", "Projector" }
            .Any(n => d.Name.Contains(n, StringComparison.OrdinalIgnoreCase));

        if (LeftTv.DisplayId == "")
            LeftTv.DisplayId = (Take(d => IsTv(d) && d.ConnectorId.Equals(legacyLeftUid, StringComparison.OrdinalIgnoreCase))
                                ?? Take(IsTv))?.Id ?? "";
        if (RightTv.DisplayId == "") RightTv.DisplayId = Take(IsTv)?.Id ?? "";
        if (ProjectorId == "") ProjectorId = Take(IsProjector)?.Id ?? "";
        // Only guess the desk monitor once the other three are known: then it is simply what is left.
        if (MonitorId == "" && LeftTv.DisplayId != "" && RightTv.DisplayId != "" && ProjectorId != "")
            MonitorId = Take(_ => true)?.Id ?? "";
        return changed;
    }

    /// <summary>Left TV chosen in the original PowerShell prototype, if it was used on this PC.</summary>
    public static string? LegacyLeftUid()
    {
        try
        {
            string old = Path.Combine(DataDir, "settings.txt");
            return File.Exists(old)
                ? File.ReadLines(old).Where(l => l.StartsWith("LeftTvUid=")).Select(l => l["LeftTvUid=".Length..].Trim()).LastOrDefault()
                : null;
        }
        catch (IOException) { return null; }
    }
}
