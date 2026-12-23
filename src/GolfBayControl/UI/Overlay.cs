using GolfBayControl.Core;

namespace GolfBayControl.UI;

/// <summary>Borderless message that appears over other programs without taking focus from them.</summary>
public sealed class Overlay : Form
{
    private Overlay(string text, string detail, Rectangle bounds, Color back, int milliseconds, float textSize)
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = back;
        ForeColor = Theme.Text;
        Bounds = bounds;
        // Pixel sizes: the bounds are physical pixels, so point sizes would vary with each screen's scaling.
        var title = new Label
        {
            Text = text, Dock = DockStyle.Fill, UseMnemonic = false, Font = new Font("Segoe UI Semibold", textSize, GraphicsUnit.Pixel),
            TextAlign = detail == "" ? ContentAlignment.MiddleCenter : ContentAlignment.BottomCenter
        };
        title.Click += (_, _) => Close();
        Controls.Add(title);
        if (detail != "")
        {
            var sub = new Label
            {
                Text = detail, Dock = DockStyle.Bottom, Height = bounds.Height / 2, UseMnemonic = false,
                Font = new Font("Segoe UI", textSize * .45f, GraphicsUnit.Pixel), TextAlign = ContentAlignment.TopCenter
            };
            sub.Click += (_, _) => Close();
            Controls.Add(sub);
        }
        var timer = new System.Windows.Forms.Timer { Interval = milliseconds };
        timer.Tick += (_, _) => Close();
        FormClosed += (_, _) => timer.Dispose();
        timer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            return cp;
        }
    }

    public static void Toast(string text, Rectangle screen)
    {
        int width = screen.Width * 2 / 5, height = screen.Height / 10;
        new Overlay(text, "", new Rectangle(screen.X + (screen.Width - width) / 2, screen.Y + screen.Height / 20, width, height),
            Theme.AccentDark, 2200, height * .34f).Show();
    }

    public static void Identify(BayScreens screens)
    {
        var labels = new (string Name, DisplayInfo? Screen)[]
        {
            ("Left TV", screens.Left), ("Right TV", screens.Right), ("Projector", screens.Projector), ("Desk monitor", screens.Monitor)
        };
        // Mirrored screens show the same picture, so they share one label.
        foreach (var group in labels.Where(l => l.Screen is { Active: true }).GroupBy(l => l.Screen!.Desktop))
        {
            var bounds = group.First().Screen!.Bounds;
            new Overlay(string.Join(" + ", group.Select(l => l.Name)), string.Join("   |   ", group.Select(l => l.Screen!.ToString())),
                bounds, group.Count() > 1 ? Theme.Blue : Theme.AccentDark, 6000, bounds.Height / 11f).Show();
        }
    }
}
