using GolfBayControl.Core;
using Microsoft.Win32;

namespace GolfBayControl.UI;

public sealed class MainForm : DarkForm
{
    private const string ShowBoth = "Show on Both TVs", ShowOne = "Back to One TV";
    private readonly GolfBay _bay;
    private readonly Hotkey _hotkey = new(1), _bothHotkey = new(2);
    private readonly BayMap _map;
    private readonly Label _status;
    private readonly FlatButton _start, _swap, _both;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _traySwap, _trayBoth;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 700 };
    private string _note = "";
    private bool _exiting, _toldAboutTray;

    public MainForm(GolfBay bay) : base("Golf Bay Control", 760, 604)
    {
        _bay = bay;

        Add(new LogoBox(), 24, 16, 60, 60);
        AddLabel("Golf Bay Control", 98, 16, 440, 34, 19, true);
        _status = AddLabel("", 99, 50, 630, 24, 10, color: Theme.Muted);

        _map = Add(new BayMap(), 24, 92, 712, 238);

        _start = AddButton("Start Golf Bay", Theme.AccentDark, 24, 348, 712, 66, () => Run(async () => _note = await _bay.StartAsync(SetStatus), "Starting..."), 15);
        _start.Detail = "ProTee Labs on the TV, GSPro on the projector";
        _swap = AddButton("Swap TVs", Theme.Blue, 24, 426, 229, 66, () => Switch(_bay.SwapAsync), 13);
        _both = AddButton(ShowBoth, Theme.Blue, 265, 426, 229, 66, () => Switch(_bay.ToggleBothAsync), 13);
        var shutdown = AddButton("Shut Down & Lock", Theme.Danger, 506, 426, 230, 66, ShutDown, 13);
        shutdown.Detail = "Closes everything, screens off";

        AddButton("Identify Screens", Theme.PanelLight, 24, 508, 170, 42, Identify);
        AddButton("Arrange Windows", Theme.PanelLight, 205, 508, 170, 42, () => { _bay.Arrange(); SetStatus("Golf windows are being moved to their screens."); });
        AddButton("Settings", Theme.PanelLight, 386, 508, 170, 42, OpenSettings);
        AddButton("Help", Theme.PanelLight, 567, 508, 169, 42, () => { using var f = new HelpForm(_bay.Settings); f.ShowDialog(this); });
        AddLabel($"Version {Application.ProductVersion}   ·   Miller Software Solutions", 24, 562, 712, 26, 8.5f, color: Theme.Muted, align: ContentAlignment.MiddleCenter);
        FinishLayout();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Golf Bay Control", null, (_, _) => ShowMain());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Start Golf Bay", null, (_, _) => _start.PerformClick());
        _traySwap = new ToolStripMenuItem("Swap TVs", null, (_, _) => Switch(_bay.SwapAsync));
        _trayBoth = new ToolStripMenuItem(ShowBoth, null, (_, _) => Switch(_bay.ToggleBothAsync));
        menu.Items.AddRange([_traySwap, _trayBoth]);
        menu.Items.Add("Shut Down && Lock", null, (_, _) => ShutDown());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray = new NotifyIcon { Icon = Icon, Text = "Golf Bay Control", ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => ShowMain();
        _refresh.Tick += async (_, _) =>
        {
            _refresh.Stop();
            if (!_start.Enabled) return;
            RefreshScreens();
            if (await _bay.KeepDeskLayoutAsync() && !IsDisposed) RefreshScreens();
        };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        _bay.NoteChanged += OnNoteChanged;
        ShowHotkey();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _tray.Visible = true;
        RefreshScreens();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotkeys();
        _refresh.Start();
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock && IsHandleCreated) BeginInvoke(_refresh.Start);
    }

    /// <summary>Comes from the background, possibly while Start is still running, which then shows the note itself.</summary>
    private void OnNoteChanged(string note)
    {
        if (IsHandleCreated) BeginInvoke(() => { _note = note; if (_start.Enabled) RefreshScreens(); });
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotkeys();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WindowTools.WM_HOTKEY && m.WParam == _hotkey.Id) Switch(_bay.SwapAsync);
        else if (m.Msg == WindowTools.WM_HOTKEY && m.WParam == _bothHotkey.Id) Switch(_bay.ToggleBothAsync);
        else if (m.Msg == WindowTools.WM_DISPLAYCHANGE) { _refresh.Stop(); _refresh.Start(); }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !_exiting)
        {
            e.Cancel = true;
            Hide();
            if (!_toldAboutTray)
                _tray.ShowBalloonTip(3000, "Golf Bay Control", $"Still running here. {Hotkey.Describe(_bay.Settings.SwapHotkey)} swaps the TVs.", ToolTipIcon.None);
            _toldAboutTray = true;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { SystemEvents.SessionSwitch -= OnSessionSwitch; _bay.NoteChanged -= OnNoteChanged; _tray?.Dispose(); _refresh.Dispose(); }
        base.Dispose(disposing);
    }

    public void ShowMain()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        WindowTools.SetForegroundWindow(Handle);
        RefreshScreens();
    }

    public void ExitApp() { _exiting = true; _bay.StopArranging(); Close(); Application.Exit(); }

    private void SetStatus(string text) => _status.Text = text;

    private void RefreshScreens()
    {
        try
        {
            var screens = _bay.GetScreens();
            _map.Screens = screens;
            _both.Text = _trayBoth.Text = screens.LaunchMonitorSide == TvSide.Both ? ShowOne : ShowBoth;
            var missing = screens.Missing();
            SetStatus(_note != "" ? _note
                : screens is { Projector: not { Active: true }, Monitor.Active: true, NeedsDeskLayout: false } ? "The projector is off, so everything is on the desk monitor."
                : missing.Count > 0 ? $"Not found: {string.Join(", ", missing)}. Check Settings."
                : screens.LaunchMonitorSide is { } side ? $"Launch monitor software is on {Describe(side)}."
                : "The screens are not in the golf bay layout yet. Start Golf Bay sets them up.");
        }
        catch (DisplayException ex) { SetStatus(ex.Message); }
    }

    private static string Describe(TvSide side) => side == TvSide.Both ? "both TVs" : $"the {side.ToString().ToLowerInvariant()} TV";

    private async void Run(Func<Task> action, string status)
    {
        _start.Enabled = _swap.Enabled = _both.Enabled = false;
        _note = "";
        SetStatus(status);
        try { await action(); RefreshScreens(); }
        catch (Exception ex) { RefreshScreens(); ShowMain(); ShowError(ex); }
        finally { _start.Enabled = _swap.Enabled = _both.Enabled = true; }
    }

    private void Switch(Func<Task<TvSide?>> change)
    {
        if (!_swap.Enabled) return;
        Run(async () =>
        {
            if (await change() is { } side) Overlay.Toast("Launch monitor on " + Describe(side), _bay.GetScreens().Tv(side)!.Bounds);
        }, "Switching the TVs...");
    }

    private void Identify()
    {
        try { Overlay.Identify(_bay.GetScreens()); }
        catch (DisplayException ex) { ShowError(ex); }
    }

    private void OpenSettings()
    {
        UnregisterHotkeys(); // so the current combinations can be typed into the hotkey boxes
        try
        {
            using var form = new SettingsForm(_bay);
            form.ShowDialog(this);
        }
        catch (DisplayException ex) { ShowError(ex); }
        ShowHotkey();
        RegisterHotkeys();
        RefreshScreens();
    }

    private void RegisterHotkeys()
    {
        Register(_hotkey, _bay.Settings.SwapHotkey, _swap);
        Register(_bothHotkey, _bay.Settings.BothHotkey, _both);

        void Register(Hotkey hotkey, Keys keys, FlatButton button)
        {
            if (hotkey.Register(Handle, keys)) return;
            Log.Write("Hotkey is already in use: " + Hotkey.Describe(keys));
            BeginInvoke(() => button.Detail = "Hotkey in use. See Settings.");
        }
    }

    private void UnregisterHotkeys()
    {
        _hotkey.Unregister();
        _bothHotkey.Unregister();
    }

    private void ShowHotkey()
    {
        _traySwap.ShortcutKeyDisplayString = Hotkey.Describe(_bay.Settings.SwapHotkey);
        _trayBoth.ShortcutKeyDisplayString = Hotkey.Describe(_bay.Settings.BothHotkey);
        _swap.Detail = "Hotkey: " + _traySwap.ShortcutKeyDisplayString;
        _both.Detail = "Hotkey: " + _trayBoth.ShortcutKeyDisplayString;
    }

    private void ShutDown()
    {
        if (Application.OpenForms.OfType<ShutdownForm>().FirstOrDefault() is { } open) { open.Activate(); return; }
        _bay.StopArranging();
        new ShutdownForm(new AppCloser(), () => _bay.TurnOffScreens()).Show();
    }
}
