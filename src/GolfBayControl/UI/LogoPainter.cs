using System.Drawing.Drawing2D;

namespace GolfBayControl.UI;

/// <summary>
/// The Golf Bay Control logo: a dimpled ball in flight on a dark badge. Drawn as vectors on a
/// 256-unit grid so it is sharp at any size; also the source of the icon (see tools/AssetGen).
/// </summary>
public static class LogoPainter
{
    public static Bitmap Render(int size)
    {
        var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        Draw(g, new RectangleF(0, 0, size, size));
        return bitmap;
    }

    public static void Draw(Graphics g, RectangleF area)
    {
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TranslateTransform(area.X, area.Y);
        g.ScaleTransform(area.Width / 256f, area.Height / 256f);
        bool detailed = area.Width >= 40;

        using (var badge = Theme.RoundedRect(new RectangleF(6, 6, 244, 244), 58))
        {
            using var fill = new LinearGradientBrush(new PointF(0, 0), new PointF(256, 256), Color.FromArgb(18, 58, 48), Color.FromArgb(7, 16, 22));
            g.FillPath(fill, badge);
            g.SetClip(badge);
            DrawTrail(g);
            g.ResetClip();
            using var rim = new Pen(Color.FromArgb(42, 168, 112), detailed ? 5 : 10);
            g.DrawPath(rim, badge);
        }
        DrawBall(g, new RectangleF(98, 42, 116, 116), detailed);
        g.Restore(saved);
    }

    /// <summary>Three tapered streaks sweeping up from the lower left to the ball.</summary>
    private static void DrawTrail(Graphics g)
    {
        (PointF Start, PointF Control, PointF TopEnd, PointF BottomEnd, int Alpha)[] streaks =
        [
            (new(20, 178), new(66, 158), new(122, 72), new(112, 98), 130),
            (new(24, 212), new(92, 190), new(118, 104), new(134, 138), 255),
            (new(58, 236), new(132, 212), new(146, 136), new(174, 152), 170)
        ];
        foreach (var s in streaks)
        {
            using var path = new GraphicsPath();
            path.AddBezier(s.Start, s.Control, s.Control, s.TopEnd);
            path.AddLine(s.TopEnd, s.BottomEnd);
            path.AddBezier(s.BottomEnd, new PointF(s.Control.X + 14, s.Control.Y + 8), new PointF(s.Control.X, s.Control.Y + 10), s.Start);
            using var brush = new LinearGradientBrush(new PointF(16, 240), new PointF(170, 90), Color.FromArgb(0, Theme.Accent), Color.FromArgb(s.Alpha, Theme.Accent));
            brush.WrapMode = WrapMode.TileFlipXY;
            g.FillPath(brush, path);
        }
    }

    private static void DrawBall(Graphics g, RectangleF ball, bool detailed)
    {
        using var circle = new GraphicsPath();
        circle.AddEllipse(ball);
        using (var shade = new PathGradientBrush(circle)
        {
            CenterPoint = new PointF(ball.X + ball.Width * .36f, ball.Y + ball.Height * .30f),
            CenterColor = Color.White,
            SurroundColors = [Color.FromArgb(168, 190, 188)],
            FocusScales = new PointF(.25f, .25f)
        })
            g.FillPath(shade, circle);
        if (!detailed) return;

        var clip = g.Save();
        g.SetClip(circle, CombineMode.Intersect);
        float cx = ball.X + ball.Width / 2, cy = ball.Y + ball.Height / 2, radius = ball.Width / 2;
        const float step = 19;
        for (int row = -3; row <= 3; row++)
            for (int col = -4; col <= 4; col++)
            {
                float x = (col + (row % 2 == 0 ? 0 : .5f)) * step, y = row * step * .866f;
                float edge = MathF.Sqrt(x * x + y * y) / radius;
                if (edge > .9f) continue;
                // Dimples shrink toward the rim, which makes the flat circle read as a sphere.
                float size = 11.5f * MathF.Sqrt(1 - edge * edge * .72f);
                var spot = new RectangleF(cx + x - size / 2, cy + y - size / 2, size, size);
                using var dark = new SolidBrush(Color.FromArgb(58, 38, 74, 72));
                using var light = new SolidBrush(Color.FromArgb(120, 255, 255, 255));
                g.FillEllipse(light, spot.X + 1.2f, spot.Y + 1.4f, size, size);
                g.FillEllipse(dark, spot);
            }
        g.Restore(clip);
    }
}
