using BTChargeIndicator.Services;
using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;
using System.Buffers.Binary;
using System.Text.Json;

internal static class NothingLowLatencyTests
{
    public static void Run()
    {
        // Independent captured SET packet from the Ear (2) protocol investigation.
        // https://bharadwaj-raju.github.io/posts/nothing-ear-2-on-linux/
        Check(NothingBatteryService.BuildFrame(0xF040, [1, 0], 0x27).SequenceEqual(
            Convert.FromHexString("55600140F0020027010097F7")), "Captured low-latency write and CRC");
        Check(NothingBatteryService.BuildFrame(0xF040, [2, 0], 0x28).SequenceEqual(
            Convert.FromHexString("55600140F00200280200A704")), "Captured normal-mode write and CRC");

        var incoming = Convert.FromHexString("550001414001000401"); // No-CRC device reply: mode 1.
        var buffer = new List<byte>([0xFF, 0x00]);
        buffer.AddRange(incoming[..7]);
        Check(NothingLowLatencyProtocol.ReadFrame(buffer) is null && buffer.Count == 7,
            "Noise skipped and fragmented header retained");
        buffer.AddRange(incoming[7..]);
        var frame = NothingLowLatencyProtocol.ReadFrame(buffer);
        Check(frame?.Command == 0x4041 && frame.Sequence == 4 && frame.Payload.SequenceEqual(new byte[] { 1 }),
            "Device mode reply without CRC parsed");
        Check(buffer.Count == 0, "Reply consumed");
        buffer.AddRange(Convert.FromHexString("550101414001000401"));
        Check(NothingLowLatencyProtocol.ReadFrame(buffer)?.ResponseStatus == 1,
            "Device error status is retained separately from the payload");

        var valid = NothingBatteryService.BuildFrame(0x4041, [2], 9);
        var corrupt = valid.ToArray();
        corrupt[^1] ^= 0x01;
        buffer.AddRange(corrupt);
        buffer.AddRange(valid[..^1]);
        Check(NothingLowLatencyProtocol.ReadFrame(buffer) is null, "Corrupted CRC rejected; partial CRC retained");
        buffer.Add(valid[^1]);
        Check(NothingLowLatencyProtocol.ReadFrame(buffer)?.Payload.Single() == 2,
            "Parser resynchronizes after CRC corruption");
        buffer.AddRange(Convert.FromHexString("5560014140FFFF01"));
        buffer.AddRange(incoming);
        Check(NothingLowLatencyProtocol.ReadFrame(buffer)?.Payload.Single() == 1,
            "Invalid oversized length cannot block following reply");
        foreach (var payload in new byte[][] { [], [0], [3], [1, 1], [2, 0, 0] })
            Check(NothingLowLatencyProtocol.DecodeMode(payload) is null, "Unknown mode payload is not a Boolean");

        var now = DateTimeOffset.UtcNow;
        var operation = new NothingLowLatencyProtocol(true);
        var query = Activate(operation, now);
        Check(Command(query) == 0xC041, "Activation is followed by a mode query");
        Check(operation.Receive(new(0x4041, query[7], [1], 1), now) is null && !operation.HasRecognizedState,
            "Rejected query with a plausible payload cannot confirm mode or permit writes");
        Check(operation.Receive(new(0xE001, query[7], [1]), now) is null && !operation.HasRecognizedState,
            "Battery events cannot be mistaken for mode replies");
        Check(operation.Receive(new(0x4041, query[7], [0]), now) is null && !operation.HasRecognizedState,
            "Unknown firmware mode never permits a write");
        var write = operation.Receive(new(0x4041, query[7], [2]), now)!;
        Check(Command(write) == 0xF040 && write[8..10].SequenceEqual(new byte[] { 1, 0 }),
            "Recognized normal mode permits a low-latency write");
        Check(operation.Result.Enabled is null && !operation.Result.Verified && !operation.IsComplete,
            "Initial state becomes unknown while writing");
        operation.Receive(new(0x4041, 0, [1]), now);
        Check(!operation.IsComplete && operation.Result.Enabled is null,
            "CMF unsolicited mode push does not replace correlated readback");
        var verify = operation.Receive(new(0x7040, write[7], []), now)!;
        Check(Command(verify) == 0xC041 && !operation.Result.Verified, "ACK triggers readback; is not success");
        operation.Receive(new(0x4041, query[7], [1]), now);
        Check(!operation.IsComplete, "Stale pre-write response cannot confirm a write");
        operation.Receive(new(0x4041, verify[7], [2]), now);
        Check(!operation.Result.Verified && !operation.IsComplete && operation.Result.Enabled is false,
            "Firmware retaining normal mode does not produce success");
        Check(operation.Tick(now.AddMilliseconds(249)) is null, "Applying firmware gets time before retry");
        var retry = operation.Tick(now.AddMilliseconds(250))!;
        Check(Command(retry) == 0xC041, "A mismatch retries the query, not the write");
        operation.Receive(new(0x4041, retry[7], [1]), now.AddMilliseconds(251));
        Check(operation.IsComplete && operation.Result is { Verified: true, Enabled: true },
            "Only requested state readback confirms success");
        Check(operation.Tick(now.AddSeconds(10)) is null, "Completed operation sends no further frames");

        var normal = new NothingLowLatencyProtocol(false);
        query = Activate(normal, now);
        write = normal.Receive(new(0x4041, query[7], [1]), now)!;
        Check(write[8..10].SequenceEqual(new byte[] { 2, 0 }), "Disabling uses wire value 2");
        verify = normal.Tick(now.AddMilliseconds(701))!;
        Check(Command(verify) == 0xC041 && !normal.Result.Verified, "Missing ACK still requires readback");
        normal.Receive(new(0x4041, verify[7], [2, 0]), now.AddMilliseconds(702));
        Check(normal.IsComplete && normal.Result is { Verified: true, Enabled: false }, "Disabling verified");

        var readOnly = new NothingLowLatencyProtocol(null);
        readOnly.Start(now);
        query = readOnly.Tick(now.AddMilliseconds(701))!;
        Check(Command(query) == 0xC041, "Firmware without activation handshake can answer a read-only probe");
        Check(readOnly.Receive(new(0x4041, query[7], [2]), now) is null && readOnly.IsComplete &&
              readOnly.Result is { Enabled: false, Verified: true }, "Reading current mode never sends a SET");
        var alreadyOn = new NothingLowLatencyProtocol(true);
        query = Activate(alreadyOn, now);
        Check(alreadyOn.Receive(new(0x4041, query[7], [1]), now) is null && alreadyOn.IsComplete,
            "Restoring an already-enabled mode does not rewrite it");

        Check(!JsonSerializer.Deserialize<DevicePreferences>("{}")!.EnableGamingModeOnConnect,
            "Existing settings do not automatically change headphone mode");
        var saved = JsonSerializer.Serialize(new DevicePreferences { EnableGamingModeOnConnect = true });
        Check(JsonSerializer.Deserialize<DevicePreferences>(saved)!.EnableGamingModeOnConnect,
            "Per-device automatic mode persists");
        Check(!BluetoothBatteryService.CanControlLowLatency(new("other", "Other Buds", 50, true, "AABBCCDDEEFF", null)),
            "Other manufacturers are not sent Nothing control commands");
        Console.WriteLine("Nothing/CMF low-latency protocol tests passed.");
    }

    private static byte[] Activate(NothingLowLatencyProtocol operation, DateTimeOffset now)
    {
        var version = operation.Start(now);
        var activation = operation.Receive(new(0x4001, version[7], [1]), now)!;
        Check(Command(activation) == 0xF001, "Protocol version activates the control session");
        return operation.Receive(new(0x7001, activation[7], []), now)!;
    }

    private static ushort Command(byte[] frame) => BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(3));

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + name);
    }
}
