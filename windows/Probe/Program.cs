// Embarr Bluetooth test for Windows (phase 1 of the Windows port).
// Finds an Ember mug, reads everything Embarr reads, listens for the mug's push events, and writes the mug's own
// target temperature back unchanged to prove writes work. It changes nothing on the mug.
// Everything it prints also goes to "Embarr Bluetooth Test log.txt" next to the program, to send back.

using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

static class Probe
{
    const string ServiceUuid = "FC543622-236C-4C94-8FA9-944A3E5353FA";
    static Guid Char(int n) => Guid.Parse($"FC54{n:X4}-236C-4C94-8FA9-944A3E5353FA");
    static bool IsEmberService(Guid g)
    {
        var u = g.ToString().ToUpperInvariant();
        return u.StartsWith("FC54") && u.EndsWith("-236C-4C94-8FA9-944A3E5353FA");
    }

    static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "Embarr Bluetooth Test log.txt");
    static readonly StringBuilder Log = new();

    static void Say(string line = "")
    {
        var stamped = line.Length == 0 ? "" : $"{DateTime.Now:HH:mm:ss}  {line}";
        Console.WriteLine(stamped);
        Log.AppendLine(stamped);
        try { File.WriteAllText(LogPath, Log.ToString()); } catch { /* a read-only folder still shows the console */ }
    }

    static async Task<int> Main()
    {
        Say("Embarr Bluetooth Test 0.1.0");
        Say($"Windows {Environment.OSVersion.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
        Say("Quit Ember's own app on your phone and computers first: only one device can talk to the mug at a time.");
        Say();
        int result;
        try { result = await Run(); }
        catch (Exception e) { Say($"FAILED: {e.GetType().Name}: {e.Message}"); result = 1; }
        Say();
        Say(result == 0 ? "RESULT: everything worked." : "RESULT: something failed (see above).");
        Say($"Log saved to: {LogPath}");
        Console.WriteLine();
        Console.WriteLine("Press Enter to close.");
        Console.ReadLine();
        return result;
    }

    static async Task<int> Run()
    {
        // 1. The Bluetooth adapter.
        var adapter = await BluetoothAdapter.GetDefaultAsync();
        if (adapter == null) { Say("No Bluetooth adapter found. Is Bluetooth turned on in Settings?"); return 1; }
        Say($"Bluetooth adapter: low energy {(adapter.IsLowEnergySupported ? "supported" : "NOT supported")}, " +
            $"central role {(adapter.IsCentralRoleSupported ? "supported" : "NOT supported")}");
        if (!adapter.IsLowEnergySupported) return 1;

        // 2. Scan for mugs (20 seconds, or until one is heard 3 times).
        Say("Scanning for Ember mugs for up to 20 seconds. Tap the mug or lift it off the charger to wake it.");
        var seen = new Dictionary<ulong, (string name, short rssi, int count)>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        var found = new TaskCompletionSource<ulong>();
        watcher.Received += (_, a) =>
        {
            var name = a.Advertisement.LocalName ?? "";
            bool ember = name.StartsWith("Ember") || a.Advertisement.ServiceUuids.Any(IsEmberService);
            lock (seen)
            {
                if (!ember && !seen.ContainsKey(a.BluetoothAddress)) return;
                var prev = seen.TryGetValue(a.BluetoothAddress, out var p) ? p : ("", (short)0, 0);
                var best = name.Length > 0 ? name : prev.Item1;
                seen[a.BluetoothAddress] = (best, a.RawSignalStrengthInDBm, prev.Item3 + 1);
                if (prev.Item3 == 0)
                    Say($"  heard {(best.Length > 0 ? best : "(no name)")} at {Addr(a.BluetoothAddress)}, signal {a.RawSignalStrengthInDBm} dBm" +
                        $", services: {string.Join(", ", a.Advertisement.ServiceUuids)}");
                if (prev.Item3 + 1 >= 3) found.TrySetResult(a.BluetoothAddress);
            }
        };
        watcher.Start();
        await Task.WhenAny(found.Task, Task.Delay(20_000));
        watcher.Stop();
        if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Aborted)
            Say("The scan was stopped by Windows (Bluetooth off, or the app has no Bluetooth permission).");
        ulong address;
        lock (seen)
        {
            if (seen.Count == 0)
            {
                Say("No mug heard. Wake the mug (tap it or lift it off the charger) and run the test again.");
                return 1;
            }
            address = found.Task.IsCompleted ? found.Task.Result : seen.OrderByDescending(s => s.Value.rssi).First().Key;
        }
        Say($"Using {seen[address].name} at {Addr(address)}");
        Say();

        // 3. Connect and find Ember's service.
        var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
        if (device == null) { Say("Windows couldn't open the mug as a Bluetooth device."); return 1; }
        Say($"Device: {device.Name}, paired with Windows: {device.DeviceInformation.Pairing.IsPaired}, " +
            $"can pair: {device.DeviceInformation.Pairing.CanPair}");
        var service = await FindService(device);
        if (service == null)
        {
            Say("Ember's service wasn't found. Trying to pair the mug with Windows, then looking again.");
            var pr = await device.DeviceInformation.Pairing.PairAsync();
            Say($"  pairing: {pr.Status}");
            service = await FindService(device);
            if (service == null) return 1;
        }

        var chars = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
        Say($"Characteristics: {chars.Status}, {chars.Characteristics.Count} found");
        if (chars.Status != GattCommunicationStatus.Success) return 1;
        var byUuid = chars.Characteristics.ToDictionary(c => c.Uuid);
        foreach (var c in chars.Characteristics)
            Say($"  {c.Uuid.ToString().ToUpperInvariant()[4..8]}  {c.CharacteristicProperties}");
        Say();

        // 4. Read everything Embarr reads.
        int failures = 0;
        async Task<byte[]?> Read(int n, string what)
        {
            if (!byUuid.TryGetValue(Char(n), out var c)) { Say($"{what}: not on this mug"); failures++; return null; }
            var r = await c.ReadValueAsync(BluetoothCacheMode.Uncached);
            if (r.Status != GattCommunicationStatus.Success)
            {
                Say($"{what}: read failed ({r.Status}{(r.ProtocolError is byte pe ? $", protocol error {pe}" : "")})");
                failures++;
                return null;
            }
            return Bytes(r.Value);
        }

        var name = await Read(0x01, "Name");
        if (name != null) Say($"Name: {Encoding.ASCII.GetString(name.TakeWhile(b => b != 0).ToArray())}");
        var cur = await Read(0x02, "Drink temperature");
        if (cur != null) Say($"Drink temperature: {Temp(cur)}");
        var target = await Read(0x03, "Target");
        if (target != null) Say($"Target: {(U16(target) == 0 ? "heater off" : Temp(target))}  (raw {Hex(target)})");
        var unit = await Read(0x04, "Unit");
        if (unit != null) Say($"Mug's unit: {(unit.Length > 0 && unit[0] == 1 ? "F" : "C")}");
        var level = await Read(0x05, "Liquid level");
        if (level != null) Say($"Liquid level: {(level.Length > 0 ? level[0] : -1)} of 30");
        var batt = await Read(0x07, "Battery");
        if (batt != null && batt.Length >= 2) Say($"Battery: {batt[0]}%, {(batt[1] != 0 ? "on the charger" : "off the charger")}  (raw {Hex(batt)})");
        var state = await Read(0x08, "Drink state");
        if (state != null) Say($"Drink state: {State(state.Length > 0 ? state[0] : (byte)0)}");
        var fw = await Read(0x0C, "Firmware");
        if (fw != null && fw.Length >= 6) Say($"Firmware {fw[0] | fw[1] << 8}, hardware {fw[2] | fw[3] << 8}");
        var led = await Read(0x14, "Light color");
        if (led != null && led.Length >= 3) Say($"Light color: #{led[0]:X2}{led[1]:X2}{led[2]:X2}");
        Say();

        // 5. Write test: the target the mug already has, written back unchanged.
        if (target != null && byUuid.TryGetValue(Char(0x03), out var targetChar))
        {
            var w = await targetChar.WriteValueWithResultAsync(Buffer(target), GattWriteOption.WriteWithResponse);
            Say($"Write test (target written back unchanged): {w.Status}{(w.ProtocolError is byte pe ? $", protocol error {pe}" : "")}");
            if (w.Status != GattCommunicationStatus.Success) failures++;
        }

        // 6. Push events for 30 seconds.
        if (byUuid.TryGetValue(Char(0x12), out var events))
        {
            var sub = await events.WriteClientCharacteristicConfigurationDescriptorAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify);
            Say($"Listening for the mug's events: {sub}");
            if (sub == GattCommunicationStatus.Success)
            {
                int count = 0;
                events.ValueChanged += (_, e) =>
                {
                    var b = Bytes(e.CharacteristicValue);
                    Interlocked.Increment(ref count);
                    Say($"  event {(b.Length > 0 ? b[0] : -1)}: {Event(b.Length > 0 ? b[0] : (byte)0)}  (raw {Hex(b)})");
                };
                Say("For the next 30 seconds, lift the mug off the charger and put it back, or pour something in.");
                await Task.Delay(30_000);
                Say($"{count} event(s) heard.");
            }
            else failures++;
        }
        else { Say("Events: not on this mug"); failures++; }

        device.Dispose();
        return failures == 0 ? 0 : 1;
    }

    static async Task<GattDeviceService?> FindService(BluetoothLEDevice device)
    {
        var r = await device.GetGattServicesForUuidAsync(Guid.Parse(ServiceUuid), BluetoothCacheMode.Uncached);
        Say($"Ember service: {r.Status}, {r.Services.Count} found" +
            (r.ProtocolError is byte pe ? $", protocol error {pe}" : ""));
        if (r.Status == GattCommunicationStatus.Success && r.Services.Count > 0) return r.Services[0];
        var all = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached);
        Say($"  all services: {all.Status}: {string.Join(", ", all.Services.Select(s => s.Uuid))}");
        var other = all.Services.FirstOrDefault(s => IsEmberService(s.Uuid));
        if (other != null) Say($"  using {other.Uuid}");
        return other;
    }

    static byte[] Bytes(IBuffer b)
    {
        var bytes = new byte[b.Length];
        using var r = DataReader.FromBuffer(b);
        r.ReadBytes(bytes);
        return bytes;
    }

    static IBuffer Buffer(byte[] bytes)
    {
        using var w = new DataWriter();
        w.WriteBytes(bytes);
        return w.DetachBuffer();
    }

    static int U16(byte[] b) => b.Length >= 2 ? b[0] | b[1] << 8 : -1;
    static string Temp(byte[] b)
    {
        var c = U16(b) / 100.0;
        return $"{c:0.0} °C / {c * 9 / 5 + 32:0} °F";
    }
    static string Hex(byte[] b) => b.Length == 0 ? "empty" : BitConverter.ToString(b);
    static string Addr(ulong a) => string.Join(":", BitConverter.GetBytes(a).Take(6).Reverse().Select(x => x.ToString("X2")));

    static string State(byte s) => s switch
    {
        1 => "Empty", 2 => "Filling", 3 => "Cold", 4 => "Cooling", 5 => "Heating", 6 => "Holding", 7 => "Warm",
        _ => $"Unknown ({s})",
    };

    static string Event(byte e) => e switch
    {
        1 => "battery changed", 2 => "placed on the charger", 3 => "taken off the charger",
        4 => "target changed", 5 => "drink temperature changed", 6 => "auth info not found",
        7 => "liquid level changed", 8 => "drink state changed", 9 => "battery voltage changed",
        _ => "unknown",
    };
}
