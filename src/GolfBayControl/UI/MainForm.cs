using GolfBayControl.Core;

namespace GolfBayControl.UI;

public sealed class MainForm : DarkForm
{
    private readonly GolfBay _bay;
    private readonly Hotkey _hotkey = new(1);
    private readonly BayMap _map;
    private readonly Label _status;
    private readonly FlatButton _start, _swap;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _traySwap;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 700 };
    private bool _startHidden, _exiting, _toldAboutTray;

    public MainForm(GolfBay bay, bool startHidden = false) : base("Golf Bay Control", 760, 604)
    {
        _bay = bay;
        _startHidden = startHidden;

        Add(new LogoBox(), 24, 16, 60, 60);
        AddLabel("Golf Bay Control", 98, 16, 440, 34, 19, true);
        _status = AddLabel("", 99, 50, 630, 24, 10, color: Theme.Muted);

        _map = Add(new BayMap(), 24, 92, 712, 238);

        _start = AddButton("Start Golf Bay", Theme.AccentDark, 24, 348, 712, 66, () => Run(_bay.StartAsync, "Starting ProTee Labs and GSPro..."), 15);
        _start.Detail = "ProTee Labs on the TV, GSPro on the projector";
        _swap = AddButton("Swap TVs", Theme.Blue, 24, 426, 350, 66, Swap, 13);
        var shutdown = AddButton("Shut Down & Lock", Theme.Danger, 386, 426, 350, 66, ShutDown, 13);
        shutdown.Detail = "Closes every program, then locks the computer";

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
        _traySwap = new ToolStripMenuItem("Swap TVs", null, (_, _) => Swap());
        menu.Items.Add(_traySwap);
        menu.Items.Add("Shut Down && Lock", null, (_, _) => ShutDown());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        _tray = new NotifyIcon { Icon = Icon, Text = "Golf Bay Control", ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => ShowMain();
        _refresh.Tick += (_, _) => { _refresh.Stop(); RefreshScreens(); };
        ShowHotkey();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _tray.Visible = true;
        RefreshScreens();
    }

    protected override void SetVisibleCore(bool value)
    {
        // At Windows start-up only the tray icon appears, but the window handle must exist for the hotkey.
        if (_startHidden && value)
        {
            _startHidden = false;
            if (!IsHandleCreated) CreateHandle();
            _tray.Visible = true;
            RefreshScreens();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotkey();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _hotkey.Unregister();
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WindowTools.WM_HOTKEY && m.WParam == _hotkey.Id) Swap();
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
        if (disposing) { _tray?.Dispose(); _refresh.Dispose(); }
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
            var missing = screens.Missing();
            SetStatus(missing.Count > 0 ? $"Not found: {string.Join(", ", missing)}. Check Settings."
                : screens.LaunchMonitorSide is { } side ? $"Launch monitor software is on the {side.ToString().ToLowerInvariant()} TV."
                : "The screens are not in the golf bay layout yet. Start Golf Bay sets them up.");
        }
        catch (DisplayException ex) { SetStatus(ex.Message); }
    }

    private async void Run(Func<Task> action, string status)
    {
        _start.Enabled = _swap.Enabled = false;
        SetStatus(status);
        try { await action(); RefreshScreens(); }
        catch (Exception ex) { RefreshScreens(); ShowMain(); ShowError(ex); }
        finally { _start.Enabled = _swap.Enabled = true; }
    }

    private void Swap()
    {
        if (!_swap.Enabled) return;
        Run(async () =>
        {
            if (await _bay.SwapAsync() is { } side) Overlay.Toast($"Launch monitor on {side.ToString().ToLowerInvariant()} TV", _bay.GetScreens().Tv(side)!.Bounds);
        }, "Swapping TVs...");
    }

    private void Identify()
    {
        try { Overlay.Identify(_bay.GetScreens()); }
        catch (DisplayException ex) { ShowError(ex); }
    }

    private void OpenSettings()
    {
        _hotkey.Unregister(); // so the current combination can be typed into the hotkey box
        try
        {
            using var form = new SettingsForm(_bay);
            form.ShowDialog(this);
        }
        catch (DisplayException ex) { ShowError(ex); }
        RegisterHotkey();
        ShowHotkey();
        RefreshScreens();
    }

    private void RegisterHotkey()
    {
        if (_hotkey.Register(Handle, _bay.Settings.SwapHotkey)) return;
        Log.Write("Hotkey is already in use: " + Hotkey.Describe(_bay.Settings.SwapHotkey));
        BeginInvoke(() => _swap.Detail = "Hotkey is used by another program. Change it in Settings.");
    }

    private void ShowHotkey()
    {
        string keys = Hotkey.Describe(_bay.Settings.SwapHotkey);
        _swap.Detail = "Hotkey: " + keys;
        _traySwap.ShortcutKeyDisplayString = keys;
    }

    private void ShutDown()
    {
        if (Application.OpenForms.OfType<ShutdownForm>().FirstOrDefault() is { } open) { open.Activate(); return; }
        _bay.StopArranging();
        new ShutdownForm(new AppCloser()).Show();
    }
}
