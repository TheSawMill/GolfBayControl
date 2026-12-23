using GolfBayControl.Core;

namespace GolfBayControl.UI;

/// <summary>Confirms, closes every program with visible progress, asks about stuck ones, then locks Windows.</summary>
public sealed class ShutdownForm : DarkForm
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly AppCloser _closer;
    private readonly Action _lock;
    private readonly Action? _locked;
    private readonly Label _title, _detail;
    private readonly ListBox _list;
    private readonly SmoothProgress _progress;
    private readonly FlatButton _go, _cancel, _wait, _force, _lockAnyway;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private DateTime _askAt;

    /// <param name="locked">Runs after the computer was locked, so never when the user cancels.</param>
    /// <param name="lockAction">Replaces the real lock in tests.</param>
    public ShutdownForm(AppCloser closer, Action? locked = null, Action? lockAction = null) : base("Shut Down & Lock", 560, 400)
    {
        _closer = closer;
        _locked = locked;
        _lock = lockAction ?? (() => WindowTools.LockWorkStation());
        TopMost = true;
        MinimizeBox = false;
        int count = closer.Targets.Count;

        Add(new LogoBox(), 24, 18, 52, 52);
        _title = AddLabel("Shut down and lock?", 92, 16, 444, 30, 15, true);
        _detail = AddLabel(count == 0 ? "No programs are open. The computer will be locked."
            : $"{count} open program{(count == 1 ? "" : "s")} will be asked to close.", 92, 46, 444, 24, color: Theme.Muted);
        _list = Add(new ListBox
        {
            BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, IntegralHeight = false,
            SelectionMode = SelectionMode.None, Font = Theme.Font(10)
        }, 24, 88, 512, 200);
        _progress = Add(new SmoothProgress(), 24, 304, 512, 14);

        _go = AddButton("Shut Down & Lock", Theme.Danger, 246, 340, 170, 42, Begin);
        _cancel = AddButton("Cancel", Theme.PanelLight, 426, 340, 110, 42, Close);
        _wait = AddButton("Keep Waiting", Theme.AccentDark, 24, 340, 130, 42, KeepWaiting);
        _force = AddButton("Force Close", Theme.Danger, 164, 340, 122, 42, Force);
        _lockAnyway = AddButton("Lock Anyway", Theme.PanelLight, 296, 340, 120, 42, LockNow);
        CancelButton = _cancel;
        ShowStuckButtons(false);
        FinishLayout();
        ShowList(closer.Targets);
        _timer.Tick += (_, _) => Check();
    }

    private void ShowStuckButtons(bool show) => _wait.Visible = _force.Visible = _lockAnyway.Visible = show;

    private void ShowList(IEnumerable<AppCloser.Target> targets)
    {
        var lines = targets.Select(t => "  " + (t.Title.Length > 60 ? t.Title[..57] + "..." : t.Title) + $"   ({t.Name})").ToArray<object>();
        if (lines.SequenceEqual(_list.Items.Cast<object>())) return;
        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Items.AddRange(lines);
        _list.EndUpdate();
    }

    public void Begin()
    {
        Log.Write($"Shut down and lock: closing {_closer.Targets.Count} program(s)");
        _go.Visible = false;
        TopMost = false; // a program's own "save changes?" question must be able to come to the front
        _title.Text = "Closing programs";
        _closer.RequestClose();
        KeepWaiting();
    }

    private void KeepWaiting()
    {
        ShowStuckButtons(false);
        _askAt = DateTime.UtcNow + Patience;
        _timer.Start();
        Check();
    }

    private void Check()
    {
        var open = _closer.StillOpen();
        int total = _closer.Targets.Count;
        _progress.Value = total == 0 ? 1 : (float)(total - open.Count) / total;
        ShowList(open);
        if (open.Count == 0) { LockNow(); return; }
        if (!_wait.Visible) _detail.Text = $"{total - open.Count} of {total} closed. Answer any \"save changes\" questions.";
        if (_wait.Visible || (DateTime.UtcNow < _askAt && open.Any(t => !t.Blocked))) return;

        _title.Text = open.Count == 1 ? "1 program is still open" : $"{open.Count} programs are still open";
        _detail.Text = "Force closing loses anything not saved in them.";
        ShowStuckButtons(true);
        TopMost = true;
        Activate();
    }

    private void Force()
    {
        ShowStuckButtons(false);
        AppCloser.ForceClose(_closer.StillOpen());
        // Whatever survives (e.g. a program running as administrator) brings the question back quickly.
        _askAt = DateTime.UtcNow.AddSeconds(4);
    }

    private async void LockNow()
    {
        _timer.Stop();
        ShowStuckButtons(false);
        _cancel.Visible = false;
        _title.Text = "Locking the computer";
        _detail.Text = "";
        _progress.Value = 1;
        Log.Write("Locking the computer");
        await Task.Delay(900);
        if (IsDisposed) return;
        _lock();
        _locked?.Invoke();
        Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e) { _timer.Dispose(); base.OnFormClosed(e); }
}
