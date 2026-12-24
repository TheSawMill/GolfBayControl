using GolfBayControl.Core;

namespace GolfBayControl.UI;

public sealed class HelpForm : DarkForm
{
    public HelpForm(AppSettings settings) : base("Help", 640, 625)
    {
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        Add(new LogoBox(), 24, 18, 72, 72);
        AddLabel("Golf Bay Control", 112, 22, 500, 36, 19, true);
        AddLabel("Version " + Application.ProductVersion, 113, 58, 500, 24, color: Theme.Muted);

        int y = 108;
        Topic("Start Golf Bay", "Turns on the TVs and projector chosen in Settings, sets up the screens and opens ProTee Labs and GSPro if they are not open yet. A TV that does not answer is tried for 5 more minutes.");
        Topic("Swap TVs", $"Moves the launch monitor software to the other TV. The TV it leaves mirrors the desk monitor. {Hotkey.Describe(settings.SwapHotkey)} does the same from any program.");
        Topic("Show on Both TVs", $"Shows the launch monitor software on both TVs; the desk monitor is then on its own. Press again to go back to one TV. {Hotkey.Describe(settings.BothHotkey)} does the same.");
        Topic("Shut Down & Lock", "Asks every open program to close, locks the computer, then turns off the TVs and projector chosen in Settings. If a program stays open, you choose what happens.");
        Topic("Left and right reversed?", "Open Settings and use Identify Screens, then Reverse Left / Right. Do the same after moving a TV to another port.");
        Topic("Screens mixed up?", "Make sure both TVs and the projector are on, then use Repair Layout in Settings.");

        Add(new Panel { BackColor = Theme.Line }, 24, 505, 592, 1);
        AddLabel("Authored and Developed by Nicholas Miller", 24, 515, 592, 26, 11.5f, true, Theme.Accent);
        AddLabel("CEO/Lead Engineer of Miller Software Solutions", 24, 539, 592, 24, 10.5f);
        AddButton("Open Log", Theme.PanelLight, 24, 573, 110, 38, () =>
        {
            if (!File.Exists(Log.File)) return;
            using var p = System.Diagnostics.Process.Start("notepad.exe", [Log.File]);
        });
        CancelButton = AddButton("Close", Theme.AccentDark, 506, 573, 110, 38, Close);
        FinishLayout();

        void Topic(string title, string text)
        {
            AddLabel(title, 24, y, 170, 24, 10.5f, true);
            AddLabel(text, 200, y + 1, 416, 60, 9.75f, color: Theme.Muted, align: ContentAlignment.TopLeft);
            y += 65;
        }
    }
}
