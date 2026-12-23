using System.Text;
using GolfBayControl.Core;
using Xunit;

namespace GolfBayControl.Tests;

public class ScreenTests
{
    private static DisplayInfo Screen(string id, string desktop, string name = "Roku TV", string serial = "") =>
        new(id, name, DisplayInfo.ConnectorFromId(id), serial, desktop, Rectangle.Empty);

    private static readonly AppSettings Settings = new()
    {
        LeftTv = { DisplayId = "RKU#UID30" }, RightTv = { DisplayId = "RKU#UID28" }, ProjectorId = "OTM#UID32", MonitorId = "ELT#UID34"
    };

    private static BayScreens Bay(string left, string right, string projector, string monitor) => BayScreens.Resolve(Settings,
        [Screen("RKU#UID30", left), Screen("RKU#UID28", right), Screen("OTM#UID32", projector), Screen("ELT#UID34", monitor)]);

    [Fact]
    public void ReadsIdentityFromDevicePath()
    {
        string id = DisplayInfo.IdFromPath(@"\\?\DISPLAY#RKU4D59#5&20bb8f3b&0&UID28930#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}");
        Assert.Equal("RKU4D59#5&20bb8f3b&0&UID28930", id);
        Assert.Equal("UID28930", DisplayInfo.ConnectorFromId(id));
        Assert.Equal("", DisplayInfo.IdFromPath(""));
    }

    [Theory]
    [InlineData("a", "b", "c", "b", TvSide.Left)]
    [InlineData("b", "a", "c", "b", TvSide.Right)]
    [InlineData("a", "a", "c", "b", TvSide.Both)]
    public void FindsTheLaunchMonitorTv(string left, string right, string projector, string monitor, TvSide expected) =>
        Assert.Equal(expected, Bay(left, right, projector, monitor).LaunchMonitorSide);

    [Theory]
    [InlineData("a", "b", "c", "d")] // everything extended
    [InlineData("a", "a", "c", "a")] // both TVs mirror the desk
    [InlineData("a", "b", "a", "b")] // projector mirrored
    [InlineData("", "b", "c", "b")]  // a TV is off
    public void RejectsOtherLayouts(string left, string right, string projector, string monitor) =>
        Assert.Null(Bay(left, right, projector, monitor).LaunchMonitorSide);

    [Theory]
    [InlineData(TvSide.Left, TvSide.Left, TvSide.Right, TvSide.Both)]
    [InlineData(TvSide.Right, TvSide.Right, TvSide.Left, TvSide.Both)]
    [InlineData(TvSide.Both, TvSide.Left, TvSide.Right, TvSide.Left)] // back to the TV it was on; Swap goes to the other
    [InlineData(TvSide.Both, TvSide.Right, TvSide.Left, TvSide.Right)]
    [InlineData(null, TvSide.Right, TvSide.Left, TvSide.Both)]
    public void PicksTheNextTv(TvSide? now, TvSide last, TvSide swap, TvSide both) =>
        Assert.Equal((swap, both), (GolfBay.AfterSwap(now, last), GolfBay.AfterToggleBoth(now, last)));

    [Fact]
    public void ReportsMissingScreens()
    {
        var bay = BayScreens.Resolve(Settings, [Screen("RKU#UID30", "a"), Screen("ELT#UID34", "b")]);
        Assert.Equal(["projector", "right TV"], bay.Missing());
    }

    [Fact]
    public void UniqueSerialFollowsTvToAnotherPort()
    {
        var s = new AppSettings { LeftTv = { DisplayId = "RKU#UID30", Serial = "ABC" }, RightTv = { DisplayId = "RKU#UID28", Serial = "XYZ" } };
        var bay = BayScreens.Resolve(s, [Screen("RKU#UID30", "a", serial: "XYZ"), Screen("RKU#UID28", "b", serial: "ABC")]);
        Assert.Equal("RKU#UID28", bay.Left!.Id);
        Assert.Equal("RKU#UID30", bay.Right!.Id);
    }

    [Fact]
    public void SharedSerialFallsBackToPort()
    {
        var s = new AppSettings { LeftTv = { DisplayId = "RKU#UID30", Serial = "17" }, RightTv = { DisplayId = "RKU#UID28", Serial = "17" } };
        var bay = BayScreens.Resolve(s, [Screen("RKU#UID30", "a", serial: "17"), Screen("RKU#UID28", "b", serial: "17")]);
        Assert.Equal("RKU#UID30", bay.Left!.Id);
        Assert.Equal("RKU#UID28", bay.Right!.Id);
    }

    [Fact]
    public void AssignsKnownScreensAndHonoursPrototypeChoice()
    {
        DisplayInfo[] displays = [Screen("ELT#UID34", "b", "ES-22X3"), Screen("RKU#UID28", "a"), Screen("RKU#UID30", "b"), Screen("OTM#UID32", "c", "Optoma 1080P")];
        var s = new AppSettings();
        Assert.True(s.AutoAssign(displays, "UID30"));
        Assert.Equal(("RKU#UID30", "RKU#UID28", "OTM#UID32", "ELT#UID34"), (s.LeftTv.DisplayId, s.RightTv.DisplayId, s.ProjectorId, s.MonitorId));
        Assert.False(s.AutoAssign(displays));
    }

    [Fact]
    public void DoesNotGuessDeskMonitorWhileOthersAreUnknown()
    {
        var s = new AppSettings();
        s.AutoAssign([Screen("X#UID1", "a", "Something")]);
        Assert.Equal("", s.MonitorId);
    }

    /// <summary>Both orders were measured on a real bay with GSPro.</summary>
    [Theory]
    [InlineData("projector,desk,mirror,tv", 1)]
    [InlineData("desk,mirror,tv,projector", 2)]
    public void NumbersScreensTheWayGsProDoes(string pathOrder, int expected)
    {
        var screens = new Dictionary<string, DisplayInfo>
        {
            ["projector"] = Screen("OTM#UID32", "p") with { Bounds = new(-1920, 0, 1920, 1080) },
            ["desk"] = Screen("ELT#UID34", "d") with { Bounds = new(0, 0, 1920, 1080) },
            ["mirror"] = Screen("RKU#UID28", "d") with { Bounds = new(0, 0, 1920, 1080) },
            ["tv"] = Screen("RKU#UID30", "t") with { Bounds = new(1920, 0, 1920, 1080) }
        };
        DisplayInfo[] displays = [.. pathOrder.Split(",").Select(n => screens[n])];
        Assert.Equal(expected, GsProMonitor.NumberOf(displays, screens["projector"]));
        Assert.Equal(0, GsProMonitor.NumberOf(displays, screens["mirror"]));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(1, 1)] // a normal window is the user's choice
    [InlineData(0, 0)]
    public void MakesGsProBorderless(int before, int after)
    {
        static string Settings(int mode) =>
            $$"""{"Fields":[{"ID":"resolution","Type":7,"IntValues":[2]},{"ID":"windowMode","Type":7,"IntValues":[{{mode}}],"FloatValues":[]},{"ID":"gfxQuality","Type":7,"IntValues":[2]}]}""";
        Assert.Equal(Settings(after), GsProMonitor.ToBorderless(Settings(before)));
    }

    [Fact]
    public void ParsesEdidSerials()
    {
        var edid = new byte[128];
        Assert.Equal("", DisplayService.ParseEdidSerial(edid)); // what the Roku TVs report
        BitConverter.GetBytes(6772u).CopyTo(edid, 12);
        Assert.Equal("6772", DisplayService.ParseEdidSerial(edid));
        edid[54 + 3] = 0xFF;
        Encoding.ASCII.GetBytes("ABC1234567\n  ").CopyTo(edid, 54 + 5);
        Assert.Equal("ABC1234567", DisplayService.ParseEdidSerial(edid));
        Assert.Equal("", DisplayService.ParseEdidSerial([1, 2, 3]));
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData(Keys.Control | Keys.Alt | Keys.T, true)]
    [InlineData(Keys.F9, true)]
    [InlineData(Keys.T, false)]
    [InlineData(Keys.Shift | Keys.T, false)]
    [InlineData(Keys.Control | Keys.ControlKey, false)]
    public void ValidatesCombinations(Keys keys, bool valid) => Assert.Equal(valid, Hotkey.IsValid(keys));

    [Fact]
    public void DescribesCombinations()
    {
        Assert.Equal("Ctrl + Alt + T", Hotkey.Describe(Keys.Control | Keys.Alt | Keys.T));
        Assert.Equal("Ctrl + 1", Hotkey.Describe(Keys.Control | Keys.D1));
    }
}

public class ShouldCloseTests
{
    private static AppWindow Window(string process, string cls = "X", int pid = 5) => new(1, pid, process, "Title", cls);

    [Theory]
    [InlineData("chrome", "X", true)]
    [InlineData("GSPro", "UnityWndClass", true)]
    [InlineData("explorer", "CabinetWClass", true)]
    [InlineData("explorer", "Progman", false)]
    [InlineData("explorer", "Shell_TrayWnd", false)]
    [InlineData("LockApp", "X", false)]
    public void PicksOnlyUserPrograms(string process, string cls, bool expected) =>
        Assert.Equal(expected, AppCloser.ShouldClose(Window(process, cls), ownProcessId: 1));

    [Fact]
    public void NeverClosesItself() => Assert.False(AppCloser.ShouldClose(Window("GolfBayControl", pid: 1), ownProcessId: 1));
}
