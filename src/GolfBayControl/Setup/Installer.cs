using System.Diagnostics;
using System.Runtime.InteropServices;
using GolfBayControl.Core;
using Microsoft.Win32;

namespace GolfBayControl.Setup;

public sealed record InstallOptions(bool DesktopShortcut = true, bool StartWithWindows = true);

public readonly record struct InstallProgress(float Fraction, string Step);

/// <summary>Per-user install: no administrator rights needed. All locations can be replaced for tests.</summary>
public sealed class Installer
{
    public const string AppName = "Golf Bay Control";
    public const string ExeName = "GolfBayControl.exe";
    private const string LinkName = AppName + ".lnk";

    // Left behind in the same folder by the original PowerShell version.
    private static readonly string[] PrototypeFiles =
    [
        "DisplayController.cs", "GolfBayApp.cs", "GolfBayControl.ps1", "golf-logo.ico", "golf-logo.png",
        "make_logo.ps1", "README.txt", "install.ps1", "uninstall.ps1"
    ];

    public string InstallDir { get; init; } = Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "GolfBayControl");
    public string DesktopDir { get; init; } = Folder(Environment.SpecialFolder.DesktopDirectory);
    public string StartMenuDir { get; init; } = Folder(Environment.SpecialFolder.Programs);
    public string StartupDir { get; init; } = Folder(Environment.SpecialFolder.Startup);
    public string RegistryKey { get; init; } = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\GolfBayControl";
    public bool StopRunningApp { get; init; } = true;

    public string ExePath => Path.Combine(InstallDir, ExeName);
    private static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    public async Task InstallAsync(string sourceExe, string version, InstallOptions options, IProgress<InstallProgress> progress)
    {
        progress.Report(new(.03f, "Closing the running version"));
        if (StopRunningApp) await Task.Run(StopApp);

        progress.Report(new(.08f, "Copying files"));
        Directory.CreateDirectory(InstallDir);
        string temp = ExePath + ".new";
        await CopyAsync(sourceExe, temp, f => progress.Report(new(.08f + f * .72f, "Copying files")));
        await ReplaceAsync(temp, ExePath);
        foreach (string name in PrototypeFiles) TryDelete(Path.Combine(InstallDir, name));

        progress.Report(new(.86f, "Creating shortcuts"));
        CreateShortcut(Path.Combine(StartMenuDir, LinkName), "");
        SetShortcut(options.DesktopShortcut, Path.Combine(DesktopDir, LinkName), "");
        SetShortcut(options.StartWithWindows, Path.Combine(StartupDir, LinkName), "--tray");

        progress.Report(new(.95f, "Registering with Windows"));
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryKey))
        {
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", version);
            key.SetValue("Publisher", "Miller Software Solutions");
            key.SetValue("DisplayIcon", ExePath);
            key.SetValue("InstallLocation", InstallDir);
            key.SetValue("UninstallString", $"\"{ExePath}\" --uninstall");
            key.SetValue("EstimatedSize", (int)(new FileInfo(ExePath).Length / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        progress.Report(new(1, "Finished"));
    }

    /// <summary>Removes everything except the program file itself, which is still running; see <see cref="DeleteSelfAfterExit"/>.</summary>
    public void Uninstall()
    {
        if (StopRunningApp) StopApp();
        foreach (string dir in new[] { DesktopDir, StartMenuDir, StartupDir }) TryDelete(Path.Combine(dir, LinkName));
        Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, throwOnMissingSubKey: false);
    }

    /// <summary>A program cannot delete its own file, so a hidden command does it a few seconds after exit.</summary>
    public void DeleteSelfAfterExit()
    {
        // "rd" without /s only removes the folder if nothing else is in it.
        string command = $"/d /c ping -n 4 127.0.0.1 >nul & del /q \"{ExePath}\" & rd \"{InstallDir}\"";
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", command)
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
        });
    }

    private void StopApp()
    {
        // The new app listens for this and exits normally.
        if (EventWaitHandle.TryOpenExisting(Program.ExitSignal, out var signal))
            using (signal) signal.Set();

        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || !ExePath.Equals(p.MainModule?.FileName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.WaitForExit(5000)) p.Kill();
                    p.WaitForExit(3000);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
        StopPrototype();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? cls, string title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);

    /// <summary>The PowerShell version holds the same hotkey. It hides instead of closing, so it has to be ended.</summary>
    private static void StopPrototype()
    {
        IntPtr hwnd = IntPtr.Zero;
        while ((hwnd = FindWindowExW(IntPtr.Zero, hwnd, null, AppName)) != IntPtr.Zero)
        {
            _ = GetWindowThreadProcessId(hwnd, out int pid);
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.ProcessName.Equals("powershell", StringComparison.OrdinalIgnoreCase)) continue;
                p.Kill();
                p.WaitForExit(3000);
                hwnd = IntPtr.Zero; // that handle is gone: start over
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return; }
        }
    }

    private static async Task CopyAsync(string from, string to, Action<float> report)
    {
        await using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        await using var target = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read));
            done += read;
            report((float)done / source.Length);
        }
    }

    private static async Task ReplaceAsync(string from, string to)
    {
        // Antivirus or the exiting app can hold the old file for a moment.
        for (int attempt = 1; ; attempt++)
        {
            try { File.Move(from, to, overwrite: true); return; }
            catch (Exception ex) when (attempt < 10 && (ex is IOException or UnauthorizedAccessException)) { await Task.Delay(500); }
        }
    }

    private void SetShortcut(bool wanted, string path, string arguments)
    {
        if (wanted) CreateShortcut(path, arguments);
        else TryDelete(path);
    }

    private void CreateShortcut(string path, string arguments)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var type = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = ExePath;
            link.Arguments = arguments;
            link.WorkingDirectory = InstallDir;
            link.IconLocation = ExePath + ",0";
            link.Description = AppName;
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write($"Could not delete {file}: {ex.Message}"); }
    }
}
