using GolfBayControl.Core;
using System.Drawing.Drawing2D;

namespace GolfBayControl.UI;

/// <summary>Picture of the bay: left TV, projector, right TV and the desk monitor, with what each one shows.</summary>
public sealed class BayMap : Control
{
    private BayScreens _screens = new(null, null, null, null);

    public BayMap() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

    public BayScreens Screens
    {
        get => _screens;
        set
        {
            _screens = value;
            AccessibleName = "Launch monitor software is on " + (value.LaunchMonitorSide switch { null => "no TV yet", TvSide.Both => "both TVs", var s => $"the {s} TV" });
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        using (var card = Theme.RoundedRect(new RectangleF(0, 0, Width - 1, Height - 1), 12 * s))
        using (var brush = new SolidBrush(Theme.Panel))
            g.FillPath(brush, card);

        var side = _screens.LaunchMonitorSide;
        DrawScreen(g, s, new RectangleF(20, 28, 178, 104), "LEFT TV", _screens.Left, TvContent(side, TvSide.Left), side is TvSide.Left or TvSide.Both);
        DrawScreen(g, s, new RectangleF(218, 16, 276, 134), "PROJECTOR", _screens.Projector, "GSPro", side is not null);
        DrawScreen(g, s, new RectangleF(514, 28, 178, 104), "RIGHT TV", _screens.Right, TvContent(side, TvSide.Right), side is TvSide.Right or TvSide.Both);
        DrawScreen(g, s, new RectangleF(286, 166, 140, 58), "DESK MONITOR", _screens.Monitor, "Desktop", false);

        // A TV that mirrors the desk monitor is joined to it.
        if (side is null or TvSide.Both) return;
        using var pen = new Pen(Theme.Muted, 1.6f * s) { DashStyle = DashStyle.Dash };
        float x = (side == TvSide.Left ? 603 : 109) * s, monitor = (side == TvSide.Left ? 426 : 286) * s;
        g.DrawLines(pen, [new PointF(x, 132 * s), new PointF(x, 195 * s), new PointF(monitor, 195 * s)]);
        using var font = Theme.Font(8.5f);
        var label = new Rectangle((int)((side == TvSide.Left ? 440 : 116) * s), (int)(198 * s), (int)(156 * s), (int)(20 * s));
        TextRenderer.DrawText(g, "mirrored", font, label, Theme.Muted, TextFormatFlags.HorizontalCenter);
    }

    private static string TvContent(TvSide? active, TvSide side) =>
        active is null ? "Not set up" : active == side || active == TvSide.Both ? "ProTee Labs" : "Desktop";

    private static void DrawScreen(Graphics g, float s, RectangleF r, string title, DisplayInfo? display, string content, bool highlight)
    {
        bool on = display is { Active: true };
        var area = new RectangleF(r.X * s, r.Y * s, r.Width * s, r.Height * s);
        using (var path = Theme.RoundedRect(area, 7 * s))
        {
            using var fill = new LinearGradientBrush(area, highlight ? Theme.AccentDark : Theme.PanelLight, highlight ? Color.FromArgb(14, 72, 54) : Theme.Back, 90f);
            g.FillPath(fill, path);
            using var pen = new Pen(highlight ? Theme.Accent : Theme.Line, (highlight ? 2f : 1.4f) * s);
            g.DrawPath(pen, path);
        }
        bool small = r.Height < 80;
        using var titleFont = Theme.Font(small ? 7.5f : 8.5f, true);
        using var contentFont = Theme.Font(small ? 9.5f : 14, true);
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        var box = Rectangle.Round(area);
        int titleHeight = (int)((small ? 24 : 32) * s);
        TextRenderer.DrawText(g, title, titleFont, box with { Height = titleHeight }, highlight ? Theme.Text : Theme.Muted, flags);
        TextRenderer.DrawText(g, display is null ? "Not connected" : on ? content : "Off", contentFont,
            new Rectangle(box.X, box.Y + titleHeight, box.Width, box.Height - titleHeight - (int)((small ? 4 : 30) * s)), on ? Theme.Text : Theme.Muted, flags);
        if (small || display is null) return;
        using var idFont = Theme.Font(8);
        TextRenderer.DrawText(g, $"{display.Name} · {display.ConnectorId}", idFont,
            new Rectangle(box.X, box.Bottom - (int)(28 * s), box.Width, (int)(24 * s)), highlight ? Color.FromArgb(200, 235, 218) : Theme.Muted, flags);
    }
}
