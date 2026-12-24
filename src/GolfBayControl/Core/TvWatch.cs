namespace GolfBayControl.Core;

/// <summary>
/// Asks the chosen TVs every few minutes whether they are reachable and logs only the changes, to show when a TV
/// drops off the network. It never presses a key, so a TV that is off stays off.
/// </summary>
public sealed class TvWatch(Func<IReadOnlyCollection<PowerTv>> tvs, Action<string> log)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>Wait between tries. A sleeping TV can miss one question without having dropped off.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, (bool Answers, DateTime Since)> _known = [];
    private DateTime? _last;

    public async Task RunAsync(CancellationToken cancel)
    {
        try
        {
            while (true)
            {
                await CheckAsync(DateTime.Now, cancel);
                await Task.Delay(Interval, cancel);
            }
        }
        catch (OperationCanceledException) { }
    }

    public async Task CheckAsync(DateTime now, CancellationToken cancel = default)
    {
        // Without this, a night in which the PC slept would look like a night without problems.
        if (_last is { } last && now - last > Interval * 2) log($"TV check: paused for {Describe(now - last)}, the PC was probably asleep");
        _last = now;

        var results = await Task.WhenAll(tvs().Select(async tv => (Tv: tv, Info: await AskAsync(tv, cancel))));
        foreach (var (tv, info) in results)
        {
            bool answers = info is not null, first = !_known.TryGetValue(tv.Serial, out var before);
            if (!first && before.Answers == answers) continue;
            _known[tv.Serial] = (answers, now);
            string state = info is null ? "does not answer" : info.IsOn ? "answers, on" : "answers, in standby";
            log($"TV check: {tv.Name} {state}" + (first ? "" : $" (after {Describe(now - before.Since)} {(answers ? "without an answer" : "reachable")})"));
        }
    }

    private async Task<RokuInfo?> AskAsync(PowerTv tv, CancellationToken cancel)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(RetryDelay, cancel);
            if (await TvPower.AskAsync(tv) is { } info) return info;
        }
        return null;
    }

    private static string Describe(TimeSpan time) => time.TotalMinutes < 90 ? $"{time.TotalMinutes:0} min" : $"{time.TotalHours:0.0} hours";
}
