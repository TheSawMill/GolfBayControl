using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GolfBayControl.Core;

/// <summary>A Roku TV that the app may turn on and off. Found by serial number, since its address can change.</summary>
public sealed class PowerTv
{
    public string Serial { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Last known address and port.</summary>
    public string Address { get; set; } = "";
    public string Mac { get; set; } = "";
    /// <summary>HDMI input the PC uses on this TV. 0 leaves the input alone.</summary>
    public int Input { get; set; } = 1;
}

/// <summary>AlreadyOn means nothing had to change; InputSwitched that it was on but showing something else.</summary>
public enum PowerResult { AlreadyOn, InputSwitched, TurnedOn, WrongInput, Refused, NotFound }

/// <summary>What a Roku reports about itself.</summary>
public sealed record RokuInfo(string Serial, string Name, string Model, string Address, string Mac, bool IsTv, bool IsOn, bool AllowsControl)
{
    public PowerTv ToPowerTv() => new() { Serial = Serial, Name = Name, Address = Address, Mac = Mac };

    public static RokuInfo? Parse(string xml, string address)
    {
        XElement? root;
        try { root = XDocument.Parse(xml).Root; }
        catch (XmlException) { return null; }
        string Get(string name) => root?.Element(name)?.Value.Trim() ?? "";
        if (Get("serial-number") == "") return null;
        string First(params string[] names) => names.Select(Get).FirstOrDefault(v => v != "") ?? "";
        return new RokuInfo(Get("serial-number"), First("user-device-name", "friendly-device-name", "model-name"), Get("model-name"), address,
            Get("network-type") == "ethernet" ? First("ethernet-mac", "wifi-mac") : First("wifi-mac", "ethernet-mac"),
            Get("is-tv") == "true", Get("power-mode") == "PowerOn", Get("ecp-setting-mode") is not ("limited" or "disabled"));
    }
}

/// <summary>
/// Turns the chosen Roku TVs on and off over the local network. This is the app's only network use: which TV is
/// left or right is always decided by the graphics card connection.
/// </summary>
public static class TvPower
{
    private const int Port = 8060;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 256 * 1024
    };

    /// <summary>Asks Roku devices on the local network to identify themselves and returns the TVs among them.</summary>
    public static async Task<List<RokuInfo>> FindTvsAsync()
    {
        var answers = await Task.WhenAll(LocalAddresses().Select(SearchAsync));
        var infos = await Task.WhenAll(answers.SelectMany(a => a).Distinct().Select(ip => GetInfoAsync($"{ip}:{Port}")));
        return [.. infos.OfType<RokuInfo>().Where(i => i.IsTv).DistinctBy(i => i.Serial).OrderBy(i => i.Name)];
    }

    /// <summary>Asks one address directly, for a TV that does not answer the search. Null if it is not a Roku TV.</summary>
    public static async Task<RokuInfo?> FindAtAsync(string ip) =>
        IPAddress.TryParse(ip.Trim(), out var address) && address.AddressFamily == AddressFamily.InterNetwork
        && await GetInfoAsync($"{address}:{Port}") is { IsTv: true } tv ? tv : null;

    /// <param name="hdmi">HDMI input to show once the TV is on, or 0 to leave it alone.</param>
    /// <param name="holdTime">How long to keep a TV that was just turned on at that input, in the background.</param>
    public static async Task<PowerResult> TurnOnAsync(PowerTv tv, TimeSpan wakeTime, int hdmi = 0, TimeSpan holdTime = default, CancellationToken cancel = default)
    {
        var info = await LocateAsync(tv, wakeTime, cancel);
        var result = await TurnOnAsync(tv, info, hdmi, holdTime, cancel);
        Log.Write($"TV power: {tv.Name} -> {result}");
        return result;
    }

    /// <summary>
    /// Keeps looking for a TV that did not answer, because one that has been off for a long time can take minutes to
    /// come back on Wi-Fi. Cancelled when the screens are turned off, so it cannot turn a TV on after that.
    /// </summary>
    public static async Task<PowerResult> KeepTryingAsync(PowerTv tv, TimeSpan limit, TimeSpan wakeTime, int hdmi, TimeSpan holdTime, CancellationToken cancel)
    {
        Log.Write($"TV power: still trying {tv.Name} for up to {limit.TotalMinutes:0} minutes");
        var start = DateTime.UtcNow;
        var result = PowerResult.NotFound;
        do
        {
            if (await LocateAsync(tv, wakeTime, cancel) is { } info) result = await TurnOnAsync(tv, info, hdmi, holdTime, cancel);
        }
        while (result == PowerResult.NotFound && DateTime.UtcNow - start < limit);
        Log.Write($"TV power: {tv.Name} -> {result} after trying for {(DateTime.UtcNow - start).TotalSeconds:0} more seconds");
        return result;
    }

    private static async Task<PowerResult> TurnOnAsync(PowerTv tv, RokuInfo? info, int hdmi, TimeSpan holdTime, CancellationToken cancel)
    {
        PowerResult result;
        cancel.ThrowIfCancellationRequested();
        if (info is null) result = PowerResult.NotFound;
        else if (info.IsOn) result = PowerResult.AlreadyOn;
        else
        {
            try
            {
                result = await PressAsync(info.Address, "PowerOn") ? PowerResult.TurnedOn : PowerResult.Refused;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { result = PowerResult.NotFound; }
        }
        if (hdmi > 0 && result is (PowerResult.AlreadyOn or PowerResult.TurnedOn))
        {
            if (result == PowerResult.TurnedOn && holdTime > TimeSpan.Zero) _ = HoldInputAsync(tv.Name, info!.Address, hdmi, holdTime, TimeSpan.FromSeconds(2));
            result = await ShowInputAsync(info!.Address, hdmi, result, cancel);
        }
        return result;
    }

    public static async Task<bool> TurnOffAsync(PowerTv tv, CancellationToken cancel = default)
    {
        string outcome = "no answer";
        bool off = false;
        for (int attempt = 0; attempt < 3 && !off && !cancel.IsCancellationRequested; attempt++)
        {
            try
            {
                // Its address may have changed since it was chosen.
                var info = tv.Address == "" ? null : await GetInfoAsync(tv.Address);
                if (info?.Serial != tv.Serial) info = (await FindTvsAsync()).FirstOrDefault(i => i.Serial == tv.Serial);
                if (info is null || cancel.IsCancellationRequested) continue;
                off = !info.IsOn || await PressAsync(info.Address, "PowerOff");
                outcome = !info.IsOn ? "already off" : off ? "turned off" : "refused";
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        }
        Log.Write($"TV power off: {tv.Name} -> {(cancel.IsCancellationRequested ? "cancelled" : outcome)}");
        return off;
    }

    /// <summary>Switches only if needed, and checks that it worked: a TV that is still starting ignores the first request.</summary>
    private static async Task<PowerResult> ShowInputAsync(string address, int hdmi, PowerResult power, CancellationToken cancel)
    {
        for (int attempt = 0; attempt < 8; attempt++)
        {
            cancel.ThrowIfCancellationRequested(); // an input command could turn a TV on again
            try
            {
                string active = await Http.GetStringAsync($"http://{address}/query/active-app");
                if (active.Contains($"\"tvinput.hdmi{hdmi}\"", StringComparison.OrdinalIgnoreCase))
                    return attempt > 0 && power == PowerResult.AlreadyOn ? PowerResult.InputSwitched : power;
                if (!await PressAsync(address, $"InputHDMI{hdmi}")) return PowerResult.Refused;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { } // still starting
            await Task.Delay(1500, cancel);
        }
        return PowerResult.WrongInput;
    }

    /// <summary>
    /// A TV that is waking up first reports the input it had when it was turned off, and only then opens its home
    /// screen. So the input is watched for a while and put back when it changes. Stops if the TV is turned off, since
    /// an input command could turn it on again. Returns how often the input was put back.
    /// </summary>
    public static async Task<int> HoldInputAsync(string name, string address, int hdmi, TimeSpan time, TimeSpan interval)
    {
        int corrections = 0;
        bool wasOn = false;
        var end = DateTime.UtcNow + time;
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(interval);
            try
            {
                if (await GetInfoAsync(address) is not { } info) continue; // still starting
                if (!info.IsOn)
                {
                    if (wasOn) break;
                    continue;
                }
                wasOn = true;
                string active = await Http.GetStringAsync($"http://{address}/query/active-app");
                if (active.Contains($"\"tvinput.hdmi{hdmi}\"", StringComparison.OrdinalIgnoreCase)) continue;
                // It may have been turned off since the first question, and a key press could wake it.
                if (await GetInfoAsync(address) is not { IsOn: true }) continue;
                if (!await PressAsync(address, $"InputHDMI{hdmi}")) break;
                corrections++;
                Log.Write($"TV input: {name} left HDMI {hdmi} while starting, switched it back");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        }
        return corrections;
    }

    private static async Task<bool> PressAsync(string address, string key)
    {
        using var response = await Http.PostAsync($"http://{address}/keypress/{key}", null);
        return response.IsSuccessStatusCode;
    }

    /// <summary>What the TV says about itself at its last known address. Null if it does not answer there.</summary>
    public static async Task<RokuInfo?> AskAsync(PowerTv tv) =>
        tv.Address != "" && await GetInfoAsync(tv.Address) is { } i && i.Serial == tv.Serial ? i : null;

    private static async Task<RokuInfo?> LocateAsync(PowerTv tv, TimeSpan wakeTime, CancellationToken cancel)
    {
        if (await AskAsync(tv) is { } awake) return awake;

        // In deep standby the TV only listens for a wake-up packet, then needs a few seconds.
        var deadline = DateTime.UtcNow + wakeTime;
        while (DateTime.UtcNow < deadline)
        {
            await WakeAsync(tv.Mac);
            if (await AskAsync(tv) is { } woken) return woken;
            await Task.Delay(1000, cancel);
        }
        return (await FindTvsAsync()).FirstOrDefault(i => i.Serial == tv.Serial); // its address may have changed
    }

    private static async Task<RokuInfo?> GetInfoAsync(string address)
    {
        try { return RokuInfo.Parse(await Http.GetStringAsync($"http://{address}/query/device-info"), address); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UriFormatException) { return null; }
    }

    private static async Task<List<IPAddress>> SearchAsync(IPAddress local)
    {
        var found = new List<IPAddress>();
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            byte[] request = Encoding.ASCII.GetBytes(
                "M-SEARCH * HTTP/1.1\r\nHost: 239.255.255.250:1900\r\nMan: \"ssdp:discover\"\r\nST: roku:ecp\r\nMX: 2\r\n\r\n");
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            var asking = AskAsync();
            try { while (true) found.Add((await udp.ReceiveAsync(stop.Token)).RemoteEndPoint.Address); }
            finally { await asking; }

            // Spread out, because TVs on Wi-Fi often sleep through a single request.
            async Task AskAsync()
            {
                for (int i = 0; i < 4; i++)
                {
                    await udp.SendAsync(request, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900));
                    await Task.Delay(900);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException) { }
        return found;
    }

    private static async Task WakeAsync(string mac)
    {
        if (WakePacket(mac) is not { } packet) return;
        foreach (var local in LocalAddresses())
        {
            try
            {
                using var udp = new UdpClient(new IPEndPoint(local, 0)) { EnableBroadcast = true };
                await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, 9));
            }
            catch (SocketException) { }
        }
    }

    /// <summary>Wake-on-LAN: six FF bytes, then the MAC address sixteen times.</summary>
    public static byte[]? WakePacket(string mac)
    {
        string hex = mac.Replace(":", "").Replace("-", "");
        if (hex.Length != 12 || !hex.All(char.IsAsciiHexDigit)) return null;
        byte[] address = Convert.FromHexString(hex);
        return [.. Enumerable.Repeat((byte)0xFF, 6), .. Enumerable.Repeat(address, 16).SelectMany(b => b)];
    }

    private static List<IPAddress> LocalAddresses() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork)];
}
