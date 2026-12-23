using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace GolfBayControl.UI;

public static class Theme
{
    public static readonly Color Back = Color.FromArgb(13, 19, 24);
    public static readonly Color Panel = Color.FromArgb(22, 31, 38);
    public static readonly Color PanelLight = Color.FromArgb(35, 47, 56);
    public static readonly Color Line = Color.FromArgb(48, 63, 73);
    public static readonly Color Text = Color.FromArgb(238, 244, 244);
    public static readonly Color Muted = Color.FromArgb(150, 168, 175);
    public static readonly Color Accent = Color.FromArgb(61, 220, 145);
    public static readonly Color AccentDark = Color.FromArgb(20, 128, 84);
    public static readonly Color Blue = Color.FromArgb(32, 104, 168);
    public static readonly Color Danger = Color.FromArgb(176, 52, 56);

    public static Font Font(float size, bool bold = false) => new(bold ? "Segoe UI Semibold" : "Segoe UI", size);

    public static Icon AppIcon { get; } = LoadIcon();

    private static Icon LoadIcon()
    {
        try { return Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application; }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return SystemIcons.Application; }
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void DarkTitleBar(IntPtr hwnd)
    {
        int on = 1, color = ColorTranslator.ToWin32(Back);
        _ = DwmSetWindowAttribute(hwnd, 20 /* dark mode */, ref on, 4);
        _ = DwmSetWindowAttribute(hwnd, 35 /* caption colour */, ref color, 4);
    }
}

/// <summary>Fixed-size dark window laid out in 96-dpi units; WinForms scales it to each screen.</summary>
public class DarkForm : Form
{
    private readonly Size _design;
    private bool _fitting;

    protected DarkForm(string title, int width, int height)
    {
        _design = new Size(width, height);
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(width, height);
        Text = title;
        Icon = Theme.AppIcon;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Font(10);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
    }

    /// <summary>Call once at the end of the constructor.</summary>
    protected void FinishLayout() { ResumeLayout(false); PerformLayout(); }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
        FitToContents();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); FitToContents(); }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { base.OnDpiChanged(e); FitToContents(); }

    /// <summary>
    /// When the scaling changes while a window is minimised, as switching screens can do, Windows Forms resizes the
    /// contents but not the window. Runs afterwards, so it does not interfere with the change itself.
    /// </summary>
    private void FitToContents()
    {
        if (_fitting || !IsHandleCreated || WindowState != FormWindowState.Normal) return;
        _fitting = true;
        BeginInvoke(() =>
        {
            _fitting = false;
            if (!IsDisposed && WindowState == FormWindowState.Normal) ClientSize = new Size(_design.Width * DeviceDpi / 96, _design.Height * DeviceDpi / 96);
        });
    }

    protected T Add<T>(T control, int x, int y, int width, int height) where T : Control
    {
        control.SetBounds(x, y, width, height);
        Controls.Add(control);
        return control;
    }

    protected Label AddLabel(string text, int x, int y, int width, int height, float size = 10, bool bold = false, Color? color = null,
        ContentAlignment align = ContentAlignment.MiddleLeft) =>
        Add(new Label { Text = text, Font = Theme.Font(size, bold), ForeColor = color ?? Theme.Text, TextAlign = align, UseMnemonic = false }, x, y, width, height);

    protected FlatButton AddButton(string text, Color color, int x, int y, int width, int height, Action click, float size = 10.5f)
    {
        var button = Add(new FlatButton { Text = text, Fill = color, Font = Theme.Font(size, true) }, x, y, width, height);
        button.Click += (_, _) => click();
        return button;
    }

    protected void ShowError(Exception ex)
    {
        Core.Log.Write("Error: " + ex.Message);
        MessageBox.Show(this, ex.Message, "Golf Bay Control", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}

/// <summary>Rounded button with hover, pressed, focus and disabled looks and an optional second line.</summary>
public sealed class FlatButton : Button
{
    private bool _hover, _down;

    public Color Fill { get; set; } = Theme.PanelLight;
    public string Detail { get; set { field = value; Invalidate(); } } = "";

    public FlatButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float scale = DeviceDpi / 96f;
        var fill = !Enabled ? Theme.Panel : _down ? ControlPaint.Dark(Fill, .02f) : _hover ? Blend(Fill, Color.White, .12f) : Fill;
        var area = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var path = Theme.RoundedRect(area, 9 * scale))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(Theme.Text, 2 * scale);
                g.DrawPath(pen, path);
            }
        }

        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        var color = Enabled ? Theme.Text : Theme.Muted;
        if (Detail == "")
        {
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, color, flags);
            return;
        }
        int split = (int)(Height * .58);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, (int)(4 * scale), Width, split - (int)(4 * scale)), color, flags);
        using var small = Theme.Font(9);
        TextRenderer.DrawText(g, Detail, small, new Rectangle(0, split - (int)(4 * scale), Width, Height - split - (int)(2 * scale)),
            Enabled ? Blend(Fill, Color.White, .82f) : Theme.Muted, flags);
    }

    internal static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
}

public sealed class LogoBox : Control
{
    public LogoBox() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Back);
        LogoPainter.Draw(e.Graphics, ClientRectangle);
    }
}

/// <summary>Slim progress bar that glides toward its target value.</summary>
public sealed class SmoothProgress : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private float _shown;
    private float _value;

    public SmoothProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.ProgressBar;
        _timer.Tick += (_, _) =>
        {
            _shown = MathF.Abs(_value - _shown) < .002f ? _value : _shown + (_value - _shown) * .12f;
            if (_shown == _value) _timer.Stop();
            Invalidate();
        };
    }

    /// <summary>0 to 1.</summary>
    public float Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 1); _timer.Start(); }
    }

    public void JumpTo(float value) { _shown = _value = Math.Clamp(value, 0, 1); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var track = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var path = Theme.RoundedRect(track, Height / 2f))
        using (var brush = new SolidBrush(Theme.PanelLight))
            g.FillPath(brush, path);
        float width = track.Width * _shown;
        if (width < 1) return;
        var bar = track with { Width = Math.Max(width, track.Height) };
        using (var path = Theme.RoundedRect(bar, Height / 2f))
        using (var brush = new LinearGradientBrush(track, Theme.AccentDark, Theme.Accent, 0f))
            g.FillPath(brush, path);
    }

    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
}
