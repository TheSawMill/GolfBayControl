using GolfBayControl.Core;

namespace GolfBayControl.UI;

/// <summary>Lets the user pick the projector that Start Golf Bay turns on over Bluetooth.</summary>
public sealed class ProjectorPowerForm : DarkForm
{
    private readonly ListBox _list;
    private readonly Label _status;
    private readonly FlatButton _search;
    private readonly BluetoothProjector? _saved;

    /// <summary>Null when no projector should be turned on.</summary>
    public BluetoothProjector? Selected { get; private set; }

    public ProjectorPowerForm(BluetoothProjector? saved) : base("Projector Power", 600, 400)
    {
        _saved = saved;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AddLabel("Turn on this projector with Start Golf Bay", 24, 16, 552, 30, 14, true);
        _status = AddLabel("", 24, 48, 552, 24, color: Theme.Muted);
        _list = Add(new ListBox
        {
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = Theme.Font(10), AccessibleName = "Projectors"
        }, 24, 82, 552, 110);
        AddLabel("Shut Down & Lock turns it off again.", 24, 204, 552, 28, 9.5f);
        AddLabel("On an Optoma projector: plug in its Bluetooth adapter, then set Network Setup > Control >\nBT Control to On, BT Authorization to Off, and Power Mode (Standby) to Active.\nIt is listed by its serial number.",
            24, 242, 552, 66, 9.5f, color: Theme.Muted, align: ContentAlignment.TopLeft);
        _search = AddButton("Search Again", Theme.PanelLight, 24, 340, 140, 40, Search);
        AddButton("OK", Theme.AccentDark, 336, 340, 115, 40, () =>
        {
            Selected = (_list.SelectedItem as Entry)?.Projector;
            DialogResult = DialogResult.OK;
        });
        CancelButton = AddButton("Cancel", Theme.PanelLight, 461, 340, 115, 40, Close);
        FinishLayout();
        ShowProjectors([]);
    }

    private sealed record Entry(BluetoothProjector? Projector, string Text) { public override string ToString() => Text; }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Search(); }

    private void ShowProjectors(List<BluetoothProjector> found)
    {
        ulong? chosen = _list.SelectedItem is Entry current ? current.Projector?.Address : _saved?.Address;
        _list.Items.Clear();
        _list.Items.Add(new Entry(null, "None (use the projector's remote)"));
        foreach (var p in found) _list.Items.Add(new Entry(p, p.Name));
        if (_saved is not null && found.All(p => p.Address != _saved.Address)) _list.Items.Add(new Entry(_saved, _saved.Name + "  (not answering now)"));
        _list.SelectedItem = _list.Items.OfType<Entry>().FirstOrDefault(e => e.Projector?.Address == chosen) ?? _list.Items[0];
    }

    private async void Search()
    {
        _search.Enabled = false;
        _status.Text = "Listening for Bluetooth projectors...";
        try
        {
            var found = await ProjectorPower.FindAsync(TimeSpan.FromSeconds(12));
            if (IsDisposed) return;
            ShowProjectors(found);
            _status.Text = found.Count == 0 ? "No projector found. Check the steps below." : "Pick the projector in the golf bay.";
        }
        catch (Exception ex) when (ProjectorPower.IsBluetoothProblem(ex))
        {
            if (IsDisposed) return;
            _status.Text = "Bluetooth is not available on this PC. Check that it is turned on in Windows.";
            Log.Write("Projector search: " + ex.Message.Trim());
        }
        _search.Enabled = true;
    }
}
