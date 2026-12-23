using GolfBayControl.Core;
using GolfBayControl.Setup;
using GolfBayControl.UI;

namespace GolfBayControl;

internal static class Program
{
    public const string ExitSignal = @"Local\GolfBayControl.Exit";
    private const string ShowSignal = @"Local\GolfBayControl.Show";
    private const string InstanceMutex = @"Local\GolfBayControl.Instance";

    /// <summary>
    /// The same file is the app and its installer. It installs when its name contains "Setup"
    /// (as the release download does, even renamed to "... (1).exe") or with --install.
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool Has(string option) => args.Contains(option, StringComparer.OrdinalIgnoreCase);

        if (Has("--uninstall"))
            Application.Run(new SetupForm(new Installer(), uninstall: true));
        else if (Has("--install") || Path.GetFileName(Environment.ProcessPath ?? "").Contains("setup", StringComparison.OrdinalIgnoreCase))
            Application.Run(new SetupForm(new Installer(), uninstall: false));
        else
            RunApp(startHidden: Has("--tray"));
    }

    private static void RunApp(bool startHidden)
    {
        using var mutex = new Mutex(true, InstanceMutex, out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignal);
        if (!first) { show.Set(); return; }
        using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignal);

        var settings = AppSettings.Load();
        try
        {
            if (settings.AutoAssign(DisplayService.GetDisplays(), AppSettings.LegacyLeftUid())) settings.Save();
        }
        catch (Exception ex) when (ex is DisplayException or IOException or UnauthorizedAccessException)
        {
            Log.Write("First-time screen detection failed: " + ex.Message);
        }

        using var form = new MainForm(new GolfBay(settings), startHidden);
        var showWait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Post(form.ShowMain), null, -1, false);
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => Post(form.ExitApp), null, -1, false);
        Application.Run(form);
        showWait.Unregister(null);
        exitWait.Unregister(null);

        void Post(Action action)
        {
            try { form.BeginInvoke(action); }
            catch (InvalidOperationException) { } // closing
        }
    }
}
