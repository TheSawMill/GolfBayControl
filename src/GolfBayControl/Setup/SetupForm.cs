using System.Diagnostics;
using System.Drawing.Drawing2D;
using GolfBayControl.Core;
using GolfBayControl.UI;

namespace GolfBayControl.Setup;

public enum SetupPage { Welcome, Working, Done }

/// <summary>Branded installer and uninstaller window.</summary>
public sealed class SetupForm : DarkForm
{
    private const int SideWidth = 220;
    private readonly Installer _installer;
    private readonly bool _uninstall;
    private readonly Label _title, _text, _step, _percent;
    private readonly CheckBox _desktop, _startup;
    private readonly SmoothProgress _bar;
    private readonly FlatButton _main, _cancel;
    private SetupPage _page;

    public SetupForm(Installer installer, bool uninstall) : base(uninstall ? "Remove Golf Bay Control" : "Golf Bay Control Setup", 660, 400)
    {
        _installer = installer;
        _uninstall = uninstall;
        MinimizeBox = false;
        const int x = SideWidth + 32, w = 660 - x - 32;

        _title = AddLabel("", x, 40, w, 40, 19, true);
        _text = AddLabel("", x, 84, w, 90, 10.5f, color: Theme.Muted, align: ContentAlignment.TopLeft);
        _desktop = AddCheck("Create a desktop shortcut", 190);
        _startup = AddCheck("Open when Windows starts", 222);
        _step = AddLabel("", x, 190, w - 60, 26, color: Theme.Text);
        _percent = AddLabel("", x + w - 60, 190, 60, 26, 10.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        _bar = Add(new SmoothProgress { AccessibleName = "Progress" }, x, 224, w, 14);
        _main = AddButton("", uninstall ? Theme.Danger : Theme.AccentDark, 660 - 32 - 150, 334, 150, 42, MainClick);
        _cancel = AddButton("Cancel", Theme.PanelLight, 660 - 32 - 150 - 116, 334, 106, 42, Close);
        AcceptButton = _main;
        CancelButton = _cancel;
        FinishLayout();
        ShowPage(SetupPage.Welcome);

        CheckBox AddCheck(string text, int y) => Add(new CheckBox { Text = text, Checked = true, ForeColor = Theme.Text, Font = Theme.Font(10.5f) }, x, y, w, 28);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        base.OnPaintBackground(e);
        var g = e.Graphics;
        float s = DeviceDpi / 96f;
        var side = new Rectangle(0, 0, (int)(SideWidth * s), ClientSize.Height);
        using (var brush = new LinearGradientBrush(side, Color.FromArgb(17, 66, 50), Color.FromArgb(9, 22, 27), 75f))
            g.FillRectangle(brush, side);
        LogoPainter.Draw(g, new RectangleF(40 * s, 76 * s, 140 * s, 140 * s));
        using var name = Theme.Font(13, true);
        using var small = Theme.Font(8.5f);
        TextRenderer.DrawText(g, "Golf Bay Control", name, new Rectangle(0, (int)(232 * s), side.Width, (int)(30 * s)), Theme.Text, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, "Miller Software Solutions", small, new Rectangle(0, (int)(262 * s), side.Width, (int)(22 * s)), Color.FromArgb(175, 205, 192), TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, "Version " + Application.ProductVersion, small, new Rectangle(0, (int)(366 * s), side.Width, (int)(22 * s)), Theme.Muted, TextFormatFlags.HorizontalCenter);
    }

    private void ShowPage(SetupPage page)
    {
        _page = page;
        bool installing = !_uninstall;
        _desktop.Visible = _startup.Visible = page == SetupPage.Welcome && installing;
        _step.Visible = _percent.Visible = _bar.Visible = page == SetupPage.Working;
        _main.Visible = page != SetupPage.Working;
        _cancel.Visible = page != SetupPage.Working && !(page == SetupPage.Done && _uninstall);
        _cancel.Text = page == SetupPage.Done ? "Close" : "Cancel";
        (_title.Text, _text.Text, _main.Text) = (page, installing) switch
        {
            (SetupPage.Welcome, true) => ("Ready to install", "Runs the whole golf bay from one window: programs, screens and shutdown.\n\nInstalls for your account only. No administrator password needed.", "Install"),
            (SetupPage.Working, true) => ("Installing", "This takes a few seconds.", ""),
            (SetupPage.Done, true) => ("Installed", "Golf Bay Control is ready. You can find it in the Start menu.", "Open App"),
            (SetupPage.Welcome, false) => ("Remove the app?", "Removes Golf Bay Control and its shortcuts.\n\nYour screen settings are kept in case you install it again.", "Remove"),
            (SetupPage.Working, false) => ("Removing", "", ""),
            _ => ("Removed", "Golf Bay Control has been removed from this computer.", "Close")
        };
    }

    /// <summary>Also used to render the documentation screenshot.</summary>
    public void ShowProgress(InstallProgress p, bool animate = true)
    {
        if (_page != SetupPage.Working) ShowPage(SetupPage.Working);
        _step.Text = p.Step;
        _percent.Text = $"{p.Fraction * 100:0}%";
        if (animate) _bar.Value = p.Fraction; else _bar.JumpTo(p.Fraction);
    }

    private async void MainClick()
    {
        if (_page == SetupPage.Done)
        {
            if (!_uninstall)
                using (Process.Start(new ProcessStartInfo(_installer.ExePath) { UseShellExecute = true, WorkingDirectory = _installer.InstallDir })) { }
            Close();
            return;
        }

        ShowPage(SetupPage.Working);
        try
        {
            if (_uninstall)
            {
                ShowProgress(new(.3f, "Removing shortcuts"));
                await Task.Run(_installer.Uninstall);
                ShowProgress(new(1, "Finished"));
                FormClosed += (_, _) => _installer.DeleteSelfAfterExit();
            }
            else
            {
                var options = new InstallOptions(_desktop.Checked, _startup.Checked);
                await _installer.InstallAsync(Environment.ProcessPath!, Application.ProductVersion, options, new Progress<InstallProgress>(p => ShowProgress(p)));
            }
            await Task.Delay(900); // let the bar glide to the end
            ShowPage(SetupPage.Done);
        }
        catch (Exception ex)
        {
            ShowPage(SetupPage.Welcome);
            ShowError(ex);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_page == SetupPage.Working && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
    }
}
