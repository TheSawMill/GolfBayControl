using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace GolfBayControl.Core;

/// <summary>The projector that Start Golf Bay turns on, and Shut Down &amp; Lock turns off, over Bluetooth.</summary>
public sealed class BluetoothProjector
{
    /// <summary>What the projector calls itself, normally its serial number.</summary>
    public string Name { get; set; } = "";
    public ulong Address { get; set; }
    /// <summary>Bluetooth has two kinds of address, and connecting needs to know which one this is.</summary>
    public bool RandomAddress { get; set; }
}

public enum ProjectorResult { Accepted, Refused, NotFound, NotChosen }

/// <summary>
/// Turns an Optoma projector on and off through its Bluetooth adapter, which passes on whatever it receives as if it
/// came in over the RS-232 control port. HDMI cannot do this: a projector in standby looks unplugged to the PC.
/// </summary>
public static class ProjectorPower
{
    private static readonly Guid SerialService = BluetoothUuidHelper.FromShortId(0xFFF0);
    private static readonly Guid Replies = BluetoothUuidHelper.FromShortId(0xFFF1);
    private static readonly Guid Commands = BluetoothUuidHelper.FromShortId(0xFFF2);
    private static readonly TimeSpan StepTime = TimeSpan.FromSeconds(8);

    /// <summary>Listens for devices that offer the serial service. Does not connect to any of them.</summary>
    public static async Task<List<BluetoothProjector>> FindAsync(TimeSpan time)
    {
        var found = new Dictionary<ulong, BluetoothProjector>();
        var watcher = Listen(e =>
        {
            lock (found)
            {
                // The name and the service can arrive in separate packets.
                if (!found.TryGetValue(e.BluetoothAddress, out var p) && !e.Advertisement.ServiceUuids.Contains(SerialService)) return;
                p ??= found[e.BluetoothAddress] = new BluetoothProjector { Address = e.BluetoothAddress, RandomAddress = e.BluetoothAddressType == BluetoothAddressType.Random };
                if (e.Advertisement.LocalName != "") p.Name = e.Advertisement.LocalName;
            }
        });
        try { await Task.Delay(time); }
        finally { watcher.Stop(); }
        lock (found) return [.. found.Values.Where(p => p.Name != "").OrderBy(p => p.Name)];
    }

    /// <summary>Keeps trying for a while: the projector can miss a call, and refuses to start while it is cooling down.</summary>
    public static async Task<ProjectorResult> SwitchAsync(BluetoothProjector projector, bool on, TimeSpan limit, CancellationToken cancel = default)
    {
        var result = ProjectorResult.NotFound;
        var end = DateTime.UtcNow + limit;
        while (result != ProjectorResult.Accepted && DateTime.UtcNow < end && !cancel.IsCancellationRequested)
        {
            try
            {
                if (await SendAsync(projector, on ? "~0000 1\r" : "~0000 0\r", cancel) is { } accepted)
                    result = accepted ? ProjectorResult.Accepted : ProjectorResult.Refused;
                if (result != ProjectorResult.Accepted) await Task.Delay(1500, cancel);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) when (IsBluetoothProblem(ex))
            {
                Log.Write("Projector: " + ex.Message.Trim());
                try { await Task.Delay(1500, cancel); } catch (OperationCanceledException) { break; }
            }
        }
        Log.Write($"Projector power {(on ? "on" : "off")} -> {(cancel.IsCancellationRequested ? "cancelled" : result)}");
        return result;
    }

    public static bool IsBluetoothProblem(Exception ex) =>
        ex is COMException or TimeoutException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException or IOException;

    /// <summary>True or false is the projector's own answer; null means it was not reached or did not answer.</summary>
    private static async Task<bool?> SendAsync(BluetoothProjector projector, string command, CancellationToken cancel)
    {
        // Windows can only connect to a device it has heard from recently.
        var heard = new TaskCompletionSource();
        var watcher = Listen(e => { if (e.BluetoothAddress == projector.Address) heard.TrySetResult(); });
        try { await heard.Task.WaitAsync(TimeSpan.FromSeconds(15), cancel); }
        finally { watcher.Stop(); }

        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(projector.Address,
            projector.RandomAddress ? BluetoothAddressType.Random : BluetoothAddressType.Public).AsTask(cancel).WaitAsync(StepTime, cancel);
        if (device is null) return null;
        var services = await device.GetGattServicesForUuidAsync(SerialService, BluetoothCacheMode.Uncached).AsTask(cancel).WaitAsync(StepTime, cancel);
        if (services.Services.Count == 0) return null;
        using var service = services.Services[0];
        var characteristics = (await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(cancel).WaitAsync(StepTime, cancel)).Characteristics;
        var replies = characteristics.FirstOrDefault(c => c.Uuid == Replies);
        var commands = characteristics.FirstOrDefault(c => c.Uuid == Commands);
        if (replies is null || commands is null) return null;

        var answer = new TaskCompletionSource<bool>();
        var text = new StringBuilder();
        replies.ValueChanged += (_, e) =>
        {
            lock (text)
            {
                text.Append(Encoding.ASCII.GetString(e.CharacteristicValue.ToArray()));
                if (ParseReply(text.ToString()) is { } accepted) answer.TrySetResult(accepted);
            }
        };
        await replies.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(cancel).WaitAsync(StepTime, cancel);
        var sent = await commands.WriteValueAsync(Encoding.ASCII.GetBytes(command).AsBuffer()).AsTask(cancel).WaitAsync(StepTime, cancel);
        if (sent != GattCommunicationStatus.Success) return null;
        return await Task.WhenAny(answer.Task, Task.Delay(4000, cancel)) == answer.Task ? await answer.Task : null;
    }

    /// <summary>P means accepted and F refused. Status messages such as INFO51 can arrive in between.</summary>
    public static bool? ParseReply(string received)
    {
        foreach (string line in received.Split('\r')[..^1]) // the last part is not complete yet
            if (line.Trim() is "P" or "F") return line.Trim() == "P";
        return null;
    }

    private static BluetoothLEAdvertisementWatcher Listen(Action<BluetoothLEAdvertisementReceivedEventArgs> received)
    {
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) => received(e);
        watcher.Start();
        return watcher;
    }
}
