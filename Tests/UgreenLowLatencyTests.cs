using System.Text;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class UgreenLowLatencyTests
{
    public static void Run()
    {
        Check(UgreenLowLatencyProtocol.BuildRequest(0x04, [0]).SequenceEqual(
            Convert.FromHexString("AABBCC0401003191")), "Captured HP206 device-info query");
        Check(UgreenLowLatencyProtocol.ComputeResponseCrc(Encoding.ASCII.GetBytes("123456789")) == 0x29B1,
            "Response CRC uses CCITT-FALSE rather than request MODBUS");

        // Independent Studio Pro capture from the reference protocol test runner.
        // https://github.com/sanild/ugreen-studio-controller-macos/blob/main/Tests/ProtocolTestRunner/main.swift
        var captured = Convert.FromHexString(
            "DDEEFF04011E14FFFFA000010000080B00070000000002000009000004050000000C0D0ED0E3");
        var buffer = new List<byte>(captured[..5]);
        Check(UgreenLowLatencyProtocol.ReadFrame(buffer) is null && buffer.Count == 5,
            "Fragmented UGREEN header is retained");
        buffer.AddRange(captured[5..^1]);
        Check(UgreenLowLatencyProtocol.ReadFrame(buffer) is null, "Partial response checksum is retained");
        buffer.Add(captured[^1]);
        var response = UgreenLowLatencyProtocol.ReadFrame(buffer)!;
        Check(response is { Instruction: 4, Succeeded: true } && response.Payload.Length == 30,
            "Captured device-info CRC and payload accepted");
        Check(UgreenLowLatencyProtocol.DecodeMode(response.Payload) is false && buffer.Count == 0,
            "Captured gaming mode is read from payload offset 6");

        var corrupt = captured.ToArray();
        corrupt[^1] ^= 1;
        buffer.AddRange(new byte[] { 0x85, 0x86, 0x87, 2, 5, 0 });
        buffer.AddRange(UgreenLowLatencyProtocol.BuildRequest(0x04, [0]));
        buffer.AddRange(corrupt);
        buffer.AddRange(captured);
        Check(UgreenLowLatencyProtocol.ReadFrame(buffer)?.Payload.SequenceEqual(response.Payload) is true,
            "Notifications, host echoes and corrupted CRC do not become mode responses");
        Check(buffer.Count == 0, "Valid response consumed after resynchronization");
        var unknown = response.Payload.ToArray();
        unknown[6] = 2;
        Check(UgreenLowLatencyProtocol.DecodeMode(unknown) is null &&
              UgreenLowLatencyProtocol.DecodeMode(response.Payload[..7]) is null,
            "Unknown mode values and truncated info do not permit writes");

        var now = DateTimeOffset.UtcNow;
        var operation = new UgreenLowLatencyProtocol(true);
        operation.Start(now);
        Check(operation.Receive(new(4, false, response.Payload), now) is null && operation.Result.Enabled is null,
            "Rejected query is not a valid preflight");
        Check(operation.Receive(new(8, true, [1]), now) is null && operation.Result.Enabled is null,
            "Unrelated acknowledgement is not a preflight");
        var write = operation.Receive(response, now)!;
        Check(write[3] == 8 && write[4] == 1 && write[5] == 1,
            "Studio Pro enables gaming with command 08 and value 01");
        Check(operation.Result is { Enabled: null, Verified: false } && !operation.IsComplete,
            "Sending a write is not confirmation");
        var onPayload = response.Payload.ToArray();
        onPayload[6] = 1;
        operation.Receive(new(4, true, onPayload), now);
        Check(!operation.IsComplete, "A reply before acknowledgement cannot confirm the write");
        var verify = operation.Receive(new(8, true, [1]), now)!;
        Check(verify[3] == 4 && !operation.Result.Verified, "Write ACK triggers a fresh device-info query");
        operation.Receive(response, now);
        Check(operation.Result is { Enabled: false, Verified: false } && !operation.IsComplete,
            "Firmware retaining normal mode is not reported as a successful change");
        Check(operation.Tick(now.AddMilliseconds(249)) is null, "Firmware gets time to apply the write");
        Check(operation.Tick(now.AddMilliseconds(250))![3] == 4, "Retry is a read, never another write");
        operation.Receive(new(4, true, onPayload), now);
        Check(operation.IsComplete && operation.Result is { Enabled: true, Verified: true },
            "Requested mode is confirmed by readback");
        Check(operation.Tick(now.AddSeconds(10)) is null, "Completed operation stops querying");

        var normal = new UgreenLowLatencyProtocol(false);
        normal.Start(now);
        write = normal.Receive(new(4, true, onPayload), now)!;
        Check(write[3] == 8 && write[5] == 0, "Disabling uses value 00");
        normal.Receive(new(8, false, [0]), now);
        Check(!normal.Result.Verified, "Rejected write is never acknowledged as success");
        Check(normal.Tick(now.AddMilliseconds(701))![3] == 4,
            "Missing or rejected ACK still requires an actual state query");
        normal.Receive(response, now);
        Check(normal.IsComplete && normal.Result is { Enabled: false, Verified: true }, "Normal mode readback confirmed");

        var readOnly = new UgreenLowLatencyProtocol(null);
        readOnly.Start(now);
        Check(readOnly.Receive(response, now) is null && readOnly.IsComplete && readOnly.Result.Verified,
            "Background reading never sends a mode write");
        Check(readOnly.Battery == (20, now), "Captured HP206 battery and receipt time");
        var studio = Device("UGREEN Studio Pro");
        var query = new UgreenLowLatencyProtocol(null);
        query.Start(now);
        var payload = Convert.FromHexString("3CFFFFA006010000080B00070000000002000009000004050000000C0D0E");
        Check(query.Receive(new(4, true, payload), now) is null && query.IsComplete, "Battery query never writes");
        var direct = UgreenLowLatencyService.ApplyBattery(studio, query);
        Check(direct.BatteryPercent == 60 && direct.MeasuredAt == now &&
            direct.BatterySource == BatteryReadingSource.UgreenRfcomm, "Studio Pro direct level overrides Windows");
        var history = new BatteryHistory();
        history.Observe(studio.Id, direct, now);
        var fallback = history.Observe(studio.Id, studio with { BatterySource = BatteryReadingSource.PlugAndPlay },
            now.AddSeconds(1));
        Check(fallback.HasWindowsReading && fallback.BatteryPercent == 80 && fallback.MeasuredAt is null &&
            !history.IsCurrent(studio.Id, now.AddSeconds(1)), "Windows fallback does not reuse the RFCOMM time");
        foreach (var invalid in new UgreenResponse[] { new(4, false, payload), new(8, true, payload),
            new(4, true, payload[..7]), new(4, true, new byte[8]), new(4, true, [101, .. payload[1..]]) })
        {
            var failed = new UgreenLowLatencyProtocol(null);
            failed.Start(now);
            failed.Receive(invalid, now);
            Check(failed.Battery is null && UgreenLowLatencyService.ApplyBattery(studio, failed) == studio &&
                UgreenLowLatencyService.ApplyBattery(studio with { BatteryPercent = null }, failed).ReadFailed,
                "Invalid responses preserve the Windows fallback and never create a measurement");
        }
        var alreadyOn = new UgreenLowLatencyProtocol(true);
        alreadyOn.Start(now);
        Check(alreadyOn.Receive(new(4, true, onPayload), now) is null && alreadyOn.IsComplete,
            "Restoring an already-enabled mode does not rewrite it");

        var endpoint = new BluetoothRfcommEndPoint(0xAABBCCDDEEFF, 1).Serialize();
        Check(endpoint.Size == 30 && (int)endpoint.Family == 32 &&
              Enumerable.Range(0, 8).Select(index => endpoint[2 + index]).SequenceEqual(
                  new byte[] { 0xFF, 0xEE, 0xDD, 0xCC, 0xBB, 0xAA, 0, 0 }) && endpoint[26] == 1 &&
              Enumerable.Range(10, 16).All(index => endpoint[index] == 0),
            "Bluetooth endpoint matches packed Windows SOCKADDR_BTH layout");
        Check(BluetoothBatteryService.CanControlLowLatency(Device("UGREEN Studio Pro")), "Studio Pro gets a gaming switch");
        Check(!BluetoothBatteryService.CanControlLowLatency(Device("UGREEN HiTune Max5c")) &&
              !BluetoothBatteryService.CanControlLowLatency(Device("UGREEN Studio Max2")),
            "Other UGREEN models cannot receive colliding HP206 commands");
        Console.WriteLine("UGREEN Studio Pro low-latency protocol tests passed.");
    }

    private static BluetoothBatteryDevice Device(string name) => new(name, name, 80, true, "AABBCCDDEEFF", null);

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + name);
    }
}
