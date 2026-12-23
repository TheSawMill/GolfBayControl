using GolfBayControl.Core;

namespace GolfBayControl.UI;

public sealed class SettingsForm : DarkForm
{
    private readonly GolfBay _bay;
    private readonly AppSettings _edit;
    private readonly ComboBox _left, _right, _projector, _monitor;
    private readonly TextBox _proTee, _gsPro;
    private readonly Label _power;
    private Keys _swapKeys, _bothKeys;

    public SettingsForm(GolfBay bay) : base("Settings", 680, 660)
    {
        _bay = bay;
        _edit = bay.Settings.Clone();
        (_swapKeys, _bothKeys) = (_edit.SwapHotkey, _edit.BothHotkey);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        var displays = DisplayService.GetDisplays();
        var now = BayScreens.Resolve(_edit, displays);

        AddLabel("Screens", 24, 16, 400, 30, 14, true);
        AddLabel("Each screen is recognised by its graphics card connection (UID) and serial number, if it has one.", 24, 46, 632, 22, 9, color: Theme.Muted);
        _left = AddScreen("Left TV", 78, now.Left);
        _right = AddScreen("Right TV", 114, now.Right);
        _projector = AddScreen("Projector", 150, now.Projector);
        _monitor = AddScreen("Desk monitor", 186, now.Monitor);
        AddButton("Identify Screens", Theme.PanelLight, 150, 226, 160, 36, Identify, 9.5f);
        AddButton("Reverse Left / Right", Theme.PanelLight, 320, 226, 160, 36, () =>
            (_left.SelectedIndex, _right.SelectedIndex) = (_right.SelectedIndex, _left.SelectedIndex), 9.5f);
        AddButton("Repair Layout", Theme.PanelLight, 490, 226, 166, 36, Repair, 9.5f);

        AddLabel("Power", 24, 280, 400, 30, 14, true);
        _power = AddLabel("", 24, 310, 290, 48, 9.5f, color: Theme.Muted);
        _power.AutoEllipsis = true;
        AddButton("Choose TVs", Theme.PanelLight, 320, 316, 160, 36, ChooseTvs, 9.5f);
        AddButton("Choose Projector", Theme.PanelLight, 490, 316, 166, 36, ChooseProjector, 9.5f);
        ShowPower();

        AddLabel("Hotkeys", 24, 364, 120, 30, 14, true);
        AddLabel("Click a box, then press the combination.", 150, 366, 506, 28, 9, color: Theme.Muted);
        AddHotkey("Swap TVs", 24, 150, _swapKeys, k => _swapKeys = k);
        AddHotkey("Both TVs", 360, 456, _bothKeys, k => _bothKeys = k);

        AddLabel("Programs", 24, 446, 400, 30, 14, true);
        _proTee = AddProgram("ProTee Labs", 484, _edit.ProTeePath);
        _gsPro = AddProgram("GSPro", 522, _edit.GsProPath);

        AddButton("Save", Theme.AccentDark, 416, 600, 115, 40, Save);
        var cancel = AddButton("Cancel", Theme.PanelLight, 541, 600, 115, 40, Close);
        CancelButton = cancel;
        FinishLayout();

        ComboBox AddScreen(string name, int y, DisplayInfo? selected)
        {
            AddLabel(name, 24, y, 120, 28, color: Theme.Muted);
            var box = Add(new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = name
            }, 150, y, 506, 28);
            foreach (var d in displays) box.Items.Add(d);
            box.SelectedItem = selected;
            return box;
        }

        TextBox AddTextBox(string text, int y, int width) => Add(new TextBox
        {
            Text = text, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.PanelLight, ForeColor = Theme.Text
        }, 150, y, width, 28);

        void AddHotkey(string name, int labelX, int x, Keys current, Action<Keys> changed)
        {
            AddLabel(name, labelX, 402, 96, 28, color: Theme.Muted);
            var box = Add(new TextBox
            {
                Text = Hotkey.Describe(current), ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = name + " hotkey"
            }, x, 402, 200, 28);
            box.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Tab && !e.Control && !e.Alt) return;
                e.SuppressKeyPress = true;
                if (!Hotkey.IsValid(e.KeyData)) return;
                changed(e.KeyData);
                box.Text = Hotkey.Describe(e.KeyData);
            };
        }

        TextBox AddProgram(string name, int y, string path)
        {
            AddLabel(name, 24, y, 120, 28, color: Theme.Muted);
            var box = AddTextBox(path, y, 400);
            box.AccessibleName = name;
            AddButton("Browse", Theme.PanelLight, 560, y - 2, 96, 30, () =>
            {
                using var dialog = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose " + name };
                if (File.Exists(box.Text)) dialog.InitialDirectory = Path.GetDirectoryName(box.Text);
                if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.FileName;
            }, 9.5f);
            return box;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ActiveControl = null;
    }

    private void ShowPower()
    {
        var names = _edit.PowerTvs.Select(t => t.Name).Concat(_edit.PowerProjector is null ? [] : ["projector"]).ToList();
        _power.Text = names.Count == 0 ? "No screens are turned on or off." : "Turned on and off: " + string.Join(", ", names);
    }

    private void ChooseProjector()
    {
        using var form = new ProjectorPowerForm(_edit.PowerProjector);
        if (form.ShowDialog(this) != DialogResult.OK) return;
        _edit.PowerProjector = form.Selected;
        ShowPower();
    }

    private void ChooseTvs()
    {
        using var form = new TvPowerForm(_edit.PowerTvs, _edit.TvInput);
        if (form.ShowDialog(this) != DialogResult.OK) return;
        _edit.PowerTvs = form.Selected;
        _edit.TvInput = form.SelectedInput;
        ShowPower();
    }

    private static DisplayInfo? Picked(ComboBox box) => box.SelectedItem as DisplayInfo;

    private void Identify() => Overlay.Identify(new BayScreens(Picked(_projector), Picked(_monitor), Picked(_left), Picked(_right)));

    private bool Apply()
    {
        var picked = new[] { _left, _right, _projector, _monitor }.Select(Picked).OfType<DisplayInfo>().ToList();
        if (picked.DistinctBy(d => d.Id).Count() != picked.Count)
        {
            MessageBox.Show(this, "The same screen is picked more than once.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        if (_swapKeys == _bothKeys)
        {
            MessageBox.Show(this, "Pick a different hotkey for each action.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        // An empty box means the screen is off right now, so its saved assignment is kept.
        if (Picked(_left) is { } l) (_edit.LeftTv.DisplayId, _edit.LeftTv.Serial) = (l.Id, l.Serial);
        if (Picked(_right) is { } r) (_edit.RightTv.DisplayId, _edit.RightTv.Serial) = (r.Id, r.Serial);
        if (Picked(_projector) is { } p) _edit.ProjectorId = p.Id;
        if (Picked(_monitor) is { } m) _edit.MonitorId = m.Id;
        (_edit.SwapHotkey, _edit.BothHotkey) = (_swapKeys, _bothKeys);
        _edit.ProTeePath = _proTee.Text.Trim().Trim('"');
        _edit.GsProPath = _gsPro.Text.Trim().Trim('"');
        try { _bay.Update(_edit.Clone()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowError(ex); return false; }
        return true;
    }

    private void Save()
    {
        if (Apply()) DialogResult = DialogResult.OK;
    }

    private async void Repair()
    {
        if (!Apply()) return;
        Enabled = false;
        try { await _bay.RepairAsync(); }
        catch (Exception ex) { ShowError(ex); }
        finally { Enabled = true; }
    }
}
