using GolfBayControl.Core;

namespace GolfBayControl.UI;

/// <summary>Lets the user pick which Roku TVs on the network Start Golf Bay turns on, and the input the PC uses on each.</summary>
public sealed class TvPowerForm : DarkForm
{
    private const int RowHeight = 50, RowWidth = 532;
    private readonly Panel _rows;
    private readonly Label _status;
    private readonly FlatButton _search;
    private readonly TextBox _ip;
    private readonly List<PowerTv> _saved;
    private readonly HashSet<string> _ticked;
    private readonly Dictionary<string, int> _inputs;
    private List<RokuInfo> _found = [];
    private List<Row> _shown = [];
    private bool _searched;

    public List<PowerTv> Selected { get; private set; } = [];

    public TvPowerForm(List<PowerTv> saved) : base("TV Power", 600, 430)
    {
        _saved = saved;
        _ticked = [.. saved.Select(t => t.Serial)];
        _inputs = saved.ToDictionary(t => t.Serial, t => Math.Clamp(t.Input, 0, 4));
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AddLabel("Turn these TVs on and off with the golf bay", 24, 16, 552, 30, 14, true);
        _status = AddLabel("", 24, 48, 552, 24, color: Theme.Muted);
        _rows = Add(new Panel { BackColor = Theme.Panel, AutoScroll = true, AccessibleName = "TVs" }, 24, 82, 552, 180);
        AddLabel("On each TV, turn on Fast TV Start in the power settings, and set\nSystem > Advanced system settings > Control by mobile apps to Enabled.",
            24, 272, 552, 44, 9.5f, color: Theme.Muted, align: ContentAlignment.TopLeft);
        AddLabel("TV missing? IP address:", 24, 322, 170, 28, 9.5f, color: Theme.Muted);
        _ip = Add(new TextBox { BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = "TV IP address" }, 198, 323, 150, 28);
        AddButton("Add", Theme.PanelLight, 358, 320, 80, 30, AddByIp, 9.5f);
        _search = AddButton("Search Again", Theme.PanelLight, 24, 370, 140, 40, Search);
        AddButton("OK", Theme.AccentDark, 336, 370, 115, 40, () =>
        {
            Selected = [.. _shown.Where(r => _ticked.Contains(r.Tv.Serial)).Select(r => r.Tv)];
            foreach (var tv in Selected) tv.Input = InputOf(tv);
            DialogResult = DialogResult.OK;
        });
        CancelButton = AddButton("Cancel", Theme.PanelLight, 461, 370, 115, 40, Close);
        FinishLayout();
    }

    private sealed record Row(PowerTv Tv, string Details);

    private int InputOf(PowerTv tv) => _inputs.GetValueOrDefault(tv.Serial, 1);

    // The rows are made here because the scaling of the screen is not known earlier.
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); ShowTvs(); }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Search(); }

    private void ShowTvs()
    {
        static string Describe(string serial, string mac, string note) => $"S/N {serial}  ·  {mac}{note}";
        List<Row> rows = [.. _found.Select(f => new Row(f.ToPowerTv(), Describe(f.Serial, f.Mac, f.AllowsControl ? "" : "  (blocked on TV)"))),
            // TVs that are off may not answer; keep them so they are not lost by pressing OK.
            .. _saved.Where(s => _found.All(f => f.Serial != s.Serial)).Select(s => new Row(s, Describe(s.Serial, s.Mac, _searched ? "  (no answer)" : "")))];
        rows = [.. rows.OrderBy(r => r.Tv.Name)];
        // Rebuilding would close a list the user has just opened, so only do it if something looks different.
        bool same = rows.Select(r => (r.Tv.Serial, r.Tv.Name, r.Details)).SequenceEqual(_shown.Select(r => (r.Tv.Serial, r.Tv.Name, r.Details)));
        _shown = rows;
        if (same) return;

        _rows.SuspendLayout();
        while (_rows.Controls.Count > 0) _rows.Controls[0].Dispose();
        _rows.AutoScrollPosition = Point.Empty;
        for (int i = 0; i < rows.Count; i++) AddRow(rows[i], i * RowHeight);
        _rows.ResumeLayout();
    }

    private void AddRow(Row row, int y)
    {
        string serial = row.Tv.Serial;
        var tick = new CheckBox { Text = $"{row.Tv.Name}\n{row.Details}", Checked = _ticked.Contains(serial), UseMnemonic = false, AccessibleName = row.Tv.Name };
        tick.CheckedChanged += (_, _) => { if (tick.Checked) _ticked.Add(serial); else _ticked.Remove(serial); };

        var input = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = "Input of " + row.Tv.Name
        };
        input.Items.AddRange(["Leave as is", "HDMI 1", "HDMI 2", "HDMI 3", "HDMI 4"]);
        input.SelectedIndex = InputOf(row.Tv);
        input.SelectedIndexChanged += (_, _) => _inputs[serial] = input.SelectedIndex;

        Place(tick, 12, y + 2, 384, RowHeight - 4);
        Place(input, 404, y + 11, RowWidth - 404 - 8, 28);

        void Place(Control control, int x, int top, int width, int height)
        {
            int Scaled(int value) => value * DeviceDpi / 96;
            control.SetBounds(Scaled(x), Scaled(top), Scaled(width), Scaled(height));
            _rows.Controls.Add(control);
        }
    }

    private void Merge(IEnumerable<RokuInfo> tvs) => _found = [.. tvs.Concat(_found).DistinctBy(t => t.Serial)];

    private async void Search()
    {
        _search.Enabled = false;
        _status.Text = "Searching the local network...";
        // Saved TVs are asked directly as well, since they may not answer the search.
        var known = _saved.Select(t => TvPower.FindAtAsync(t.Address.Split(':')[0]));
        var search = TvPower.FindTvsAsync();
        Merge((await Task.WhenAll(known)).OfType<RokuInfo>());
        Merge(await search);
        if (IsDisposed) return;
        _searched = true;
        ShowTvs();
        _status.Text = _found.Count == 0 ? "No Roku TVs answered. Check that they are on and use the same network as this PC."
            : _found.Any(f => !f.AllowsControl) ? "TVs marked \"blocked on TV\" need the setting below before this works."
            : "Tick the TVs in the golf bay and pick the input the PC uses on each.";
        _search.Enabled = true;
    }

    private async void AddByIp()
    {
        _status.Text = "Asking " + _ip.Text.Trim() + "...";
        var tv = await TvPower.FindAtAsync(_ip.Text);
        if (IsDisposed) return;
        if (tv is null) { _status.Text = "No Roku TV answered there. The TV shows its address under Settings > Network > About."; return; }
        Merge([tv]);
        _ticked.Add(tv.Serial);
        _shown = []; // show the tick even if the TV was listed already
        ShowTvs();
        _status.Text = "Added " + tv.Name + ".";
        _ip.Clear();
    }
}
