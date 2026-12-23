using GolfBayControl.Core;

namespace GolfBayControl.UI;

/// <summary>Lets the user pick which Roku TVs on the network Start Golf Bay turns on.</summary>
public sealed class TvPowerForm : DarkForm
{
    private readonly CheckedListBox _list;
    private readonly Label _status;
    private readonly FlatButton _search;
    private readonly TextBox _ip;
    private readonly ComboBox _input;
    private List<RokuInfo> _found = [];
    private readonly List<PowerTv> _saved;

    public List<PowerTv> Selected { get; private set; } = [];
    public int SelectedInput => _input.SelectedIndex;

    public TvPowerForm(List<PowerTv> saved, int input) : base("TV Power", 600, 430)
    {
        _saved = saved;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AddLabel("Turn these TVs on and off with the golf bay", 24, 16, 552, 30, 14, true);
        _status = AddLabel("", 24, 48, 552, 24, color: Theme.Muted);
        _list = Add(new CheckedListBox
        {
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, CheckOnClick = true, IntegralHeight = false, AccessibleName = "TVs"
        }, 24, 82, 552, 140);
        AddLabel("On each TV, turn on Fast TV Start in the power settings, and set\nSystem > Advanced system settings > Control by mobile apps to Enabled.",
            24, 232, 552, 44, 9.5f, color: Theme.Muted, align: ContentAlignment.TopLeft);
        AddLabel("TV missing? IP address:", 24, 280, 170, 28, 9.5f, color: Theme.Muted);
        _ip = Add(new TextBox { BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = "TV IP address" }, 198, 281, 150, 28);
        AddButton("Add", Theme.PanelLight, 358, 278, 80, 30, AddByIp, 9.5f);
        AddLabel("PC is connected to:", 24, 320, 170, 28, 9.5f, color: Theme.Muted);
        _input = Add(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.PanelLight, ForeColor = Theme.Text, AccessibleName = "TV input" }, 198, 320, 240, 28);
        _input.Items.AddRange(["Do not change the input", "HDMI 1", "HDMI 2", "HDMI 3", "HDMI 4"]);
        _input.SelectedIndex = Math.Clamp(input, 0, 4);
        _search = AddButton("Search Again", Theme.PanelLight, 24, 370, 140, 40, Search);
        AddButton("OK", Theme.AccentDark, 336, 370, 115, 40, () =>
        {
            Selected = [.. _list.CheckedItems.OfType<Entry>().Select(e => e.Tv)];
            DialogResult = DialogResult.OK;
        });
        CancelButton = AddButton("Cancel", Theme.PanelLight, 461, 370, 115, 40, Close);
        FinishLayout();
        ShowTvs();
    }

    private sealed record Entry(PowerTv Tv, string Text) { public override string ToString() => Text; }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Search(); }

    private void ShowTvs(string? alsoTick = null)
    {
        var ticked = _list.CheckedItems.OfType<Entry>().Select(e => e.Tv.Serial).ToHashSet();
        if (_list.Items.Count == 0) ticked.UnionWith(_saved.Select(t => t.Serial));
        if (alsoTick is not null) ticked.Add(alsoTick);
        _list.Items.Clear();
        foreach (var tv in _found) _list.Items.Add(new Entry(tv.ToPowerTv(), tv.ToString()), ticked.Contains(tv.Serial));
        // TVs that are off may not answer; keep them so they are not lost by pressing OK.
        foreach (var tv in _saved.Where(s => _found.All(f => f.Serial != s.Serial)))
            _list.Items.Add(new Entry(tv, $"{tv.Name}  ·  S/N {tv.Serial}  (not answering now)"), ticked.Contains(tv.Serial));
    }

    private void Merge(IEnumerable<RokuInfo> tvs) => _found = [.. tvs.Concat(_found).DistinctBy(t => t.Serial).OrderBy(t => t.Name)];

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
        ShowTvs();
        _status.Text = _found.Count == 0 ? "No Roku TVs answered. Check that they are on and use the same network as this PC."
            : _found.Any(f => !f.AllowsControl) ? "TVs marked \"blocked on TV\" need the setting below before this works."
            : "Tick the TVs in the golf bay.";
        _search.Enabled = true;
    }

    private async void AddByIp()
    {
        _status.Text = "Asking " + _ip.Text.Trim() + "...";
        var tv = await TvPower.FindAtAsync(_ip.Text);
        if (IsDisposed) return;
        if (tv is null) { _status.Text = "No Roku TV answered there. The TV shows its address under Settings > Network > About."; return; }
        Merge([tv]);
        ShowTvs(alsoTick: tv.Serial);
        _status.Text = "Added " + tv.Name + ".";
        _ip.Clear();
    }
}