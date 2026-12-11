using System.Buffers.Binary;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

// Wire values are documented by ear2ctl and ear (web): C041 reads the mode,
// F040 writes [1, 0] for low latency or [2, 0] for normal playback.
// https://github.com/radiance-project/ear-web/blob/main/res/js/bluetooth_socket.js
internal sealed class NothingLowLatencyProtocol(bool? requestedMode)
{
    internal const ushort GetMode = 0xC041;
    internal const ushort SetMode = 0xF040;
    private const ushort GetVersion = 0xC001;
    private const ushort Activate = 0xF001;
    private Phase _phase;
    private byte _sequence;
    private byte _expectedSequence;
    private DateTimeOffset _nextActionAt;
    private bool _writeSent;

    public bool IsComplete { get; private set; }
    public bool HasRecognizedState { get; private set; }
    public GamingModeResult Result { get; private set; } = new(null, false);

    public byte[] Start(DateTimeOffset now)
    {
        _phase = Phase.Version;
        return Send(GetVersion, [], now);
    }

    public byte[]? Receive(NothingControlFrame frame, DateTimeOffset now)
    {
        if (IsComplete || frame.Sequence != _expectedSequence || frame.ResponseStatus != 0) return null;
        var command = (ushort)(frame.Command | 0x8000);
        if (_phase == Phase.Version && command == GetVersion)
        {
            _phase = Phase.Activation;
            return Send(Activate, [], now);
        }
        if (_phase == Phase.Activation && command == Activate) return Query(now);
        if (_phase == Phase.Write && command == SetMode) return Query(now);
        if (_phase != Phase.Read || command != GetMode) return null;

        var enabled = DecodeMode(frame.Payload);
        if (!enabled.HasValue) return null;
        HasRecognizedState = true;
        Result = new(enabled, !requestedMode.HasValue || enabled == requestedMode);
        if (Result.Verified)
        {
            IsComplete = true;
            return null;
        }
        if (!_writeSent)
        {
            _writeSent = true;
            // The initial reading becomes obsolete as soon as we send the write.
            Result = new(null, false);
            _phase = Phase.Write;
            return Send(SetMode, [requestedMode!.Value ? (byte)1 : (byte)2, 0], now);
        }
        // Some firmware acknowledges before applying. Poll for the actual state.
        _phase = Phase.Retry;
        _nextActionAt = now.AddMilliseconds(250);
        return null;
    }

    public byte[]? Tick(DateTimeOffset now) => !IsComplete && now >= _nextActionAt ? Query(now) : null;

    private byte[] Query(DateTimeOffset now)
    {
        _phase = Phase.Read;
        return Send(GetMode, [], now);
    }

    private byte[] Send(ushort command, byte[] payload, DateTimeOffset now)
    {
        _expectedSequence = ++_sequence;
        _nextActionAt = now.AddMilliseconds(700);
        return NothingBatteryService.BuildFrame(command, payload, _expectedSequence);
    }

    internal static bool? DecodeMode(ReadOnlySpan<byte> payload) =>
        payload.Length is 1 or 2 && (payload.Length == 1 || payload[1] == 0)
            ? payload[0] switch { 1 => true, 2 => false, _ => null }
            : null;

    internal static NothingControlFrame? ReadFrame(List<byte> buffer)
    {
        while (buffer.Count > 0)
        {
            if (buffer[0] != 0x55) { buffer.RemoveAt(0); continue; }
            if (buffer.Count < 8) return null;
            var bytes = buffer.ToArray();
            var control = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1));
            var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(5));
            if (length > 1024) { buffer.RemoveAt(0); continue; }
            var hasCrc = (control & 0x20) != 0;
            var total = 8 + length + (hasCrc ? 2 : 0);
            if (buffer.Count < total) return null;
            if (hasCrc && BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8 + length)) !=
                          NothingBatteryService.ComputeCrc16(bytes.AsSpan(0, 8 + length)))
            {
                buffer.RemoveAt(0);
                continue;
            }
            var frame = new NothingControlFrame(
                BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(3)), bytes[7], bytes[8..(8 + length)],
                (byte)(control & 0x1F));
            buffer.RemoveRange(0, total);
            return frame;
        }
        return null;
    }

    private enum Phase { Version, Activation, Read, Write, Retry }
}

internal sealed record NothingControlFrame(ushort Command, byte Sequence, byte[] Payload, byte ResponseStatus = 0);
