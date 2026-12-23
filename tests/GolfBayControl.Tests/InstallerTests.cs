using GolfBayControl.Setup;
using Microsoft.Win32;
using Xunit;

namespace GolfBayControl.Tests;

/// <summary>Runs the real installer against a temporary folder and registry key.</summary>
public sealed class InstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "GolfBayTest-" + Guid.NewGuid().ToString("N"));
    private readonly Installer _installer;
    private readonly string _source;

    public InstallerTests()
    {
        Directory.CreateDirectory(_root);
        _source = Path.Combine(_root, "GolfBayControl-Setup.exe");
        File.WriteAllBytes(_source, new byte[3_000_000]);
        _installer = new Installer
        {
            InstallDir = Path.Combine(_root, "app"), DesktopDir = Path.Combine(_root, "desktop"), StartMenuDir = Path.Combine(_root, "menu"),
            StartupDir = Path.Combine(_root, "startup"), RegistryKey = @"Software\GolfBayControlTests\" + Path.GetFileName(_root), StopRunningApp = false
        };
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\GolfBayControlTests", false);
        Directory.Delete(_root, true);
    }

    private sealed class Recorder : IProgress<InstallProgress>
    {
        public List<float> Values { get; } = [];
        public void Report(InstallProgress p) => Values.Add(p.Fraction);
    }

    private string Link(string dir) => Path.Combine(_root, dir, "Golf Bay Control.lnk");

    private static (string Target, string Arguments) ReadLink(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
        dynamic link = shell.CreateShortcut(path);
        return ((string)link.TargetPath, (string)link.Arguments);
    }

    [Fact]
    public async Task InstallsUpgradesAndUninstalls()
    {
        Directory.CreateDirectory(_installer.InstallDir);
        string prototype = Path.Combine(_installer.InstallDir, "GolfBayControl.ps1");
        File.WriteAllText(prototype, "old");
        var progress = new Recorder();

        await _installer.InstallAsync(_source, "1.2.3", new InstallOptions(), progress);

        Assert.Equal(3_000_000, new FileInfo(_installer.ExePath).Length);
        Assert.False(File.Exists(prototype));
        Assert.True(File.Exists(Link("desktop")) && File.Exists(Link("menu")) && File.Exists(Link("startup")));
        Assert.Equal((_installer.ExePath, ""), ReadLink(Link("startup"))); // opens the window, not hidden
        Assert.Equal(progress.Values.Order(), progress.Values);
        Assert.Equal(1f, progress.Values[^1]);
        using (var key = Registry.CurrentUser.OpenSubKey(_installer.RegistryKey))
        {
            Assert.Equal("1.2.3", key!.GetValue("DisplayVersion"));
            Assert.Equal($"\"{_installer.ExePath}\" --uninstall", key.GetValue("UninstallString"));
        }

        // Installing again over the top honours changed choices.
        await _installer.InstallAsync(_source, "1.2.4", new InstallOptions(DesktopShortcut: false, StartWithWindows: false), progress);
        Assert.False(File.Exists(Link("desktop")) || File.Exists(Link("startup")));
        Assert.True(File.Exists(Link("menu")));

        _installer.Uninstall();
        Assert.False(File.Exists(Link("menu")));
        Assert.Null(Registry.CurrentUser.OpenSubKey(_installer.RegistryKey));
    }
}
