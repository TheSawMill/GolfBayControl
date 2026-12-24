using System.Net;
using System.Net.Sockets;
using System.Text;
using GolfBayControl.Core;
using Xunit;

namespace GolfBayControl.Tests;

public class TvPowerTests
{
    private static string Info(string power, string control = "enabled") =>
        $"<device-info><serial-number>S1</serial-number><user-device-name>Bay TV</user-device-name><model-name>M</model-name><is-tv>true</is-tv>" +
        $"<network-type>wifi</network-type><wifi-mac>aa:bb:cc:dd:ee:ff</wifi-mac><power-mode>{power}</power-mode><ecp-setting-mode>{control}</ecp-setting-mode></device-info>";

    /// <summary>A pretend TV on this computer. Records what it was asked.</summary>
    private sealed class FakeTv : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public List<string> Requests { get; } = [];
        public volatile string Input = "home";
        public volatile string Info = "";
        public string Address => _listener.LocalEndpoint.ToString()!;

        public FakeTv(string info, string powerStatus)
        {
            Info = info;
            _listener.Start();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using var client = await _listener.AcceptTcpClientAsync();
                        var buffer = new byte[4096];
                        int n = await client.GetStream().ReadAsync(buffer);
                        string line = Encoding.ASCII.GetString(buffer, 0, n).Split("\r\n")[0];
                        lock (Requests) Requests.Add(line);
                        bool post = line.StartsWith("POST");
                        if (post && line.Contains("/keypress/InputHDMI")) Input = "tvinput.hdmi" + line.Split("InputHDMI")[1][0];
                        string body = post ? "" : line.Contains("active-app") ? $"<active-app><app id=\"{Input}\"/></active-app>" : Info;
                        await client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(
                            $"HTTP/1.1 {(post ? powerStatus : "200 OK")}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException) { }
            });
        }

        public void Dispose() => _listener.Stop();
    }

    [Theory]
    [InlineData("Ready", "200 OK", PowerResult.TurnedOn, true)]
    [InlineData("Ready", "403 Forbidden", PowerResult.Refused, true)]
    [InlineData("PowerOn", "200 OK", PowerResult.AlreadyOn, false)] // a TV that is on is left alone
    public async Task TurnsOnOnlyWhatIsOff(string power, string reply, PowerResult expected, bool asked)
    {
        using var tv = new FakeTv(Info(power), reply);
        var result = await TvPower.TurnOnAsync(new PowerTv { Serial = "S1", Name = "Bay TV", Address = tv.Address }, TimeSpan.Zero);
        Assert.Equal(expected, result);
        Assert.Equal(asked, tv.Requests.Any(r => r.StartsWith("POST /keypress/PowerOn ")));
    }

    [Theory]
    [InlineData("PowerOn", "200 OK", true, true)]
    [InlineData("PowerOn", "403 Forbidden", false, true)]
    [InlineData("Ready", "200 OK", true, false)] // already off: a key press could wake it
    public async Task TurnsOffOnlyWhatIsOn(string power, string reply, bool expected, bool asked)
    {
        using var tv = new FakeTv(Info(power), reply);
        Assert.Equal(expected, await TvPower.TurnOffAsync(new PowerTv { Serial = "S1", Name = "Bay TV", Address = tv.Address }));
        Assert.Equal(asked, tv.Requests.Any(r => r.StartsWith("POST /keypress/PowerOff ")));
    }

    [Theory]
    [InlineData("PowerOn", "home", PowerResult.InputSwitched, true)]
    [InlineData("PowerOn", "tvinput.hdmi1", PowerResult.AlreadyOn, false)] // already right: not touched
    [InlineData("Ready", "tvinput.hdmi2", PowerResult.TurnedOn, true)]
    public async Task ShowsThePcInput(string power, string input, PowerResult expected, bool switched)
    {
        using var tv = new FakeTv(Info(power), "200 OK") { Input = input };
        Assert.Equal(expected, await TvPower.TurnOnAsync(new PowerTv { Serial = "S1", Address = tv.Address }, TimeSpan.Zero, hdmi: 1));
        Assert.Equal("tvinput.hdmi1", tv.Input);
        Assert.Equal(switched, tv.Requests.Any(r => r.Contains("InputHDMI1")));
    }

    /// <summary>The real fault: the TV says HDMI 1 at first, then opens its home screen.</summary>
    [Fact]
    public async Task PutsInputBackWhenTvOpensHomeScreen()
    {
        using var tv = new FakeTv(TvPowerTests.Info("PowerOn"), "200 OK") { Input = "tvinput.hdmi1" };
        var hold = TvPower.HoldInputAsync("Bay TV", tv.Address, 1, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(50));
        await Task.Delay(400);
        Assert.DoesNotContain(tv.Requests.ToArray(), r => r.StartsWith("POST"));
        tv.Input = "562859";
        Assert.Equal(1, await hold);
        Assert.Equal("tvinput.hdmi1", tv.Input);
    }

    [Fact]
    public async Task LeavesTvAloneOnceTurnedOff()
    {
        using var tv = new FakeTv(TvPowerTests.Info("PowerOn"), "200 OK") { Input = "tvinput.hdmi1" };
        var hold = TvPower.HoldInputAsync("Bay TV", tv.Address, 1, TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(50));
        await Task.Delay(400);
        tv.Info = TvPowerTests.Info("Ready");
        tv.Input = "home";
        Assert.Equal(0, await hold.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.DoesNotContain(tv.Requests.ToArray(), r => r.StartsWith("POST"));
    }

    /// <summary>The real fault: a TV that was off all night answered only after Start had given up.</summary>
    [Fact]
    public async Task KeepsTryingUntilTvAnswers()
    {
        using var tv = new FakeTv("", "200 OK");
        var trying = TvPower.KeepTryingAsync(new PowerTv { Serial = "S1", Name = "Bay TV", Address = tv.Address },
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), 1, TimeSpan.Zero, default);
        await Task.Delay(500);
        Assert.False(trying.IsCompleted);
        tv.Info = TvPowerTests.Info("Ready");
        Assert.Equal(PowerResult.TurnedOn, await trying.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("tvinput.hdmi1", tv.Input);
    }

    [Fact]
    public async Task ShuttingDownStopsTheTrying()
    {
        using var tv = new FakeTv("", "200 OK");
        using var shutDown = new CancellationTokenSource();
        var trying = TvPower.KeepTryingAsync(new PowerTv { Serial = "S1", Name = "Bay TV", Address = tv.Address },
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), 1, TimeSpan.Zero, shutDown.Token);
        await Task.Delay(300);
        shutDown.Cancel();
        tv.Info = TvPowerTests.Info("Ready");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => trying.WaitAsync(TimeSpan.FromSeconds(10)));
        await Task.Delay(1200);
        Assert.DoesNotContain(tv.Requests.ToArray(), r => r.StartsWith("POST"));
    }

    [Fact]
    public async Task LogsOnlyWhenTvDropsOffOrReturns()
    {
        using var tv = new FakeTv(TvPowerTests.Info("Ready"), "200 OK");
        var log = new List<string>();
        var watch = new TvWatch(() => [new PowerTv { Serial = "S1", Name = "Bay TV", Address = tv.Address }], log.Add) { RetryDelay = TimeSpan.Zero };
        var start = new DateTime(2026, 1, 1, 22, 0, 0);

        await watch.CheckAsync(start);
        await watch.CheckAsync(start.AddMinutes(5));
        tv.Info = "";
        await watch.CheckAsync(start.AddMinutes(10));
        await watch.CheckAsync(start.AddMinutes(15));
        tv.Info = TvPowerTests.Info("PowerOn");
        await watch.CheckAsync(start.AddMinutes(20));
        await watch.CheckAsync(start.AddMinutes(80));

        Assert.Equal(["TV check: Bay TV answers, in standby",
            "TV check: Bay TV does not answer (after 10 min reachable)",
            "TV check: Bay TV answers, on (after 10 min without an answer)",
            "TV check: paused for 60 min, the PC was probably asleep"], log);
        Assert.DoesNotContain(tv.Requests.ToArray(), r => r.StartsWith("POST")); // it must never wake a TV
    }

    [Fact]
    public void ReadsDeviceInfo()
    {
        var info = RokuInfo.Parse(Info("Ready", "limited"), "1.2.3.4:8060")!;
        Assert.Equal(("S1", "Bay TV", "aa:bb:cc:dd:ee:ff"), (info.Serial, info.Name, info.Mac));
        Assert.True(info.IsTv);
        Assert.False(info.IsOn || info.AllowsControl);
        Assert.Null(RokuInfo.Parse("not xml", ""));
        Assert.Null(RokuInfo.Parse("<device-info/>", ""));
    }

    [Fact]
    public void BuildsWakePacket()
    {
        byte[] packet = TvPower.WakePacket("aa:bb:cc:dd:ee:ff")!;
        Assert.Equal(102, packet.Length);
        Assert.Equal([0xFF, 0xAA, 0xBB], packet[5..8]);
        Assert.Null(TvPower.WakePacket(""));
        Assert.Null(TvPower.WakePacket("zz:bb:cc:dd:ee:ff"));
    }

    [Theory]
    [InlineData("P\r", true)]
    [InlineData("F\r", false)]
    [InlineData("INFO51\rP\r", true)]
    [InlineData("INFO51\r", null)]
    [InlineData("P", null)] // not complete yet
    [InlineData("", null)]
    public void ReadsProjectorReplies(string received, bool? expected) => Assert.Equal(expected, ProjectorPower.ParseReply(received));

    [Fact]
    public void SaysHowToLetStartTurnOnTheProjector()
    {
        Assert.Contains("Choose Projector", GolfBay.ProjectorNote(ProjectorResult.NotChosen));
        Assert.Equal("", GolfBay.ProjectorNote(ProjectorResult.Accepted));
        Assert.Equal("", GolfBay.ProjectorNote(null));
    }

    [Fact]
    public void RemembersTheInputOfEachTv()
    {
        var tvs = new AppSettings { PowerTvs = [new() { Serial = "S1", Input = 3 }, new() { Serial = "S2", Input = 0 }] }.Clone().PowerTvs;
        Assert.Equal([3, 0], tvs.Select(t => t.Input));
    }

    [Theory]
    [InlineData("\"TvInput\":2,", 2)] // saved by 1.6.0 or older: one input for all TVs
    [InlineData("\"TvInput\":0,", 0)]
    [InlineData("", 1)]
    public void KeepsTheInputChosenInOlderVersions(string saved, int expected)
    {
        var settings = AppSettings.Parse($"{{{saved}\"PowerTvs\":[{{\"Serial\":\"S1\"}},{{\"Serial\":\"S2\"}}]}}");
        Assert.Equal([expected, expected], settings.PowerTvs.Select(t => t.Input));
        settings.PowerTvs[1].Input = 4; // must not be overwritten the next time
        Assert.Equal([expected, 4], AppSettings.Parse(System.Text.Json.JsonSerializer.Serialize(settings)).PowerTvs.Select(t => t.Input));
    }

    [Fact]
    public void RemembersTheProjector()
    {
        var copy = new AppSettings { PowerProjector = new() { Name = "P1", Address = 0xDD0011223344, RandomAddress = true } }.Clone().PowerProjector!;
        Assert.Equal(("P1", 0xDD0011223344UL, true), (copy.Name, copy.Address, copy.RandomAddress));
        Assert.Null(new AppSettings().Clone().PowerProjector);
    }

    [Fact]
    public void ExplainsPowerProblems()
    {
        Assert.Equal("", GolfBay.PowerNote([PowerResult.TurnedOn, PowerResult.AlreadyOn]));
        Assert.StartsWith("2 TVs refused", GolfBay.PowerNote([PowerResult.Refused, PowerResult.Refused]));
        Assert.Contains("may still be off", GolfBay.PowerNote([PowerResult.TurnedOn, PowerResult.NotFound]));
        Assert.Contains("Still trying", GolfBay.PowerNote([PowerResult.TurnedOn, PowerResult.NotFound], stillTrying: true));
    }

    [Theory]
    [InlineData(false, "L", "R", true)]
    [InlineData(false, "M", "R", true)]
    [InlineData(false, "M", "M", false)] // done already
    [InlineData(false, "", "", false)] // Windows does not use the TVs
    [InlineData(true, "L", "M", false)] // the bay is in use
    public void PutsEverythingOnTheDeskOnlyWhileTheProjectorIsOff(bool projectorOn, string left, string right, bool expected)
    {
        static DisplayInfo Screen(string id, string desktop) => new(id, id, id, "", desktop, Rectangle.Empty);
        var screens = new BayScreens(Screen("P", projectorOn ? "P" : ""), Screen("M", "M"), Screen("L", left), Screen("R", right));
        Assert.Equal(expected, screens.NeedsDeskLayout);
        Assert.Equal(left == "L" || right == "R", (screens with { Projector = null }).NeedsDeskLayout);
        Assert.False((screens with { Monitor = null }).NeedsDeskLayout);
    }
}
