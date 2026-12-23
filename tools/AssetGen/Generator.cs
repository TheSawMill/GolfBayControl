using System.Drawing.Imaging;
using GolfBayControl.Core;
using GolfBayControl.Setup;
using GolfBayControl.UI;

namespace AssetGen;

/// <summary>Draws the logo, the icon and the README pictures. Run from the repository root.</summary>
internal static class Generator
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        string assets = Path.Combine(root, "assets"), docs = Path.Combine(root, "docs");
        Directory.CreateDirectory(assets);
        Directory.CreateDirectory(docs);

        using (var logo = LogoPainter.Render(512)) logo.Save(Path.Combine(assets, "logo.png"), ImageFormat.Png);
        WriteIcon(Path.Combine(assets, "golfbay.ico"), [16, 20, 24, 32, 40, 48, 64, 128, 256]);

        var settings = new AppSettings();
        var bay = new GolfBay(settings);
        using (var main = new MainForm(bay))
            Capture(main, Path.Combine(docs, "main.png"), () =>
            {
                main.Controls.OfType<BayMap>().Single().Screens = Sample();
                main.Controls.OfType<Label>().ElementAt(1).Text = "Launch monitor software is on the left TV.";
                foreach (var b in main.Controls.OfType<FlatButton>())
                    b.Detail = b.Text switch { "Swap TVs" => "Hotkey: Ctrl + Alt + T", "Show on Both TVs" or "Back to One TV" => "Hotkey: Ctrl + Alt + B", _ => b.Detail };
            });
        using (var help = new HelpForm(settings)) Capture(help, Path.Combine(docs, "help.png"));
        using (var setup = new SetupForm(new Installer(), uninstall: false))
            Capture(setup, Path.Combine(docs, "installer.png"), () => setup.ShowProgress(new InstallProgress(.64f, "Copying files"), animate: false));
        Console.WriteLine("Assets written to " + root);
    }

    private static BayScreens Sample() => new(
        new("p", "Projector", "UID3", "", "1", Rectangle.Empty), new("m", "Monitor", "UID4", "", "2", Rectangle.Empty),
        new("l", "Roku TV", "UID1", "", "3", Rectangle.Empty), new("r", "Roku TV", "UID2", "", "2", Rectangle.Empty));

    private static void Capture(Form form, string file, Action? prepare = null)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = Screen.PrimaryScreen!.WorkingArea.Location;
        form.Show();
        Application.DoEvents();
        prepare?.Invoke();
        Application.DoEvents();
        using var full = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(full, new Rectangle(Point.Empty, form.Size));
        // Only the content: the title bar cannot be captured faithfully this way.
        var content = form.RectangleToScreen(form.ClientRectangle);
        content.Offset(-form.Left, -form.Top);
        using var cropped = full.Clone(content, PixelFormat.Format32bppArgb);
        cropped.Save(file, ImageFormat.Png);
        form.Hide();
    }

    private static void WriteIcon(string file, int[] sizes)
    {
        var images = sizes.Select(size =>
        {
            using var bitmap = LogoPainter.Render(size);
            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }).ToList();
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            writer.Write((byte)(sizes[i] % 256));
            writer.Write((byte)(sizes[i] % 256));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }
        foreach (byte[] image in images) writer.Write(image);
    }
}
