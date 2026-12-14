using System.Buffers.Binary;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

// Studio Pro / HP206 wire format and captured response:
// https://github.com/nglmercer/ugreen-studio-cli/blob/main/docs/protocol.md
// Game mode is instruction 08 and device-info payload offset 6. Other UGREEN
// models assign these commands differently and must not use this adapter.
internal sealed class UgreenLowLatencyProtocol(bool? requestedMode)
{
    internal const byte GetDeviceInfo = 0x04;
    internal const byte SetGameMode = 0x08;
    private bool _writeSent;
    private bool _waitingForWrite;
    private DateTimeOffset _nextActionAt;

    public (int Percent, DateTimeOffset ReceivedAt)? Battery { get; private set; }
    public bool IsComplete { get; private set; }
    public GamingModeResult Result { get; private set; } = new(null, false);

    public byte[] Start(DateTimeOffset now) => Query(now);

    public byte[]? Receive(UgreenResponse frame, DateTimeOffset now)
    {
        if (IsComplete || !frame.Succeeded) return null;
        if (_waitingForWrite)
        {
            return frame.Instruction == SetGameMode ? Query(now) : null;
        }
        if (frame.Instruction != GetDeviceInfo) return null;
        // HP206 device info, offset 0. Zero and out-of-range bytes mean unavailable.
        if (frame.Payload is [>= 1 and <= 100, ..] && frame.Payload.Length >= 8)
            Battery = (frame.Payload[0], now);
        var enabled = DecodeMode(frame.Payload);
        if (!enabled.HasValue) return null;
        Result = new(enabled, !requestedMode.HasValue || enabled == requestedMode);
        if (Result.Verified)
        {
            IsComplete = true;
            return null;
        }
        if (!_writeSent)
        {
            _writeSent = true;
            _waitingForWrite = true;
            Result = new(null, false);
            _nextActionAt = now.AddMilliseconds(700);
            return BuildRequest(SetGameMode, [requestedMode!.Value ? (byte)1 : (byte)0]);
        }
        // Wait for firmware to apply the write, without repeating the write.
        _nextActionAt = now.AddMilliseconds(250);
        return null;
    }

    public byte[]? Tick(DateTimeOffset now) => !IsComplete && now >= _nextActionAt ? Query(now) : null;

    private byte[] Query(DateTimeOffset now)
    {
        _waitingForWrite = false;
        _nextActionAt = now.AddMilliseconds(700);
        return BuildRequest(GetDeviceInfo, [0]);
    }

    internal static bool? DecodeMode(ReadOnlySpan<byte> payload) => payload.Length >= 8
        ? payload[6] switch { 0 => false, 1 => true, _ => null } : null;

    internal static byte[] BuildRequest(byte instruction, byte[] payload)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, byte.MaxValue);
        var frame = new byte[7 + payload.Length];
        frame[0] = 0xAA;
        frame[1] = 0xBB;
        frame[2] = 0xCC;
        frame[3] = instruction;
        frame[4] = (byte)payload.Length;
        payload.CopyTo(frame, 5);
        // Requests use the same MODBUS CRC as the Nothing companion protocol.
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5 + payload.Length),
            NothingBatteryService.ComputeCrc16(frame.AsSpan(3, 2 + payload.Length)));
        return frame;
    }

    internal static UgreenResponse? ReadFrame(List<byte> buffer)
    {
        while (buffer.Count >= 3)
        {
            if (buffer[0] != 0xDD || buffer[1] != 0xEE || buffer[2] != 0xFF)
            {
                buffer.RemoveAt(0);
                continue;
            }
            if (buffer.Count < 6) return null;
            var length = buffer[5];
            var total = 8 + length;
            if (buffer.Count < total) return null;
            var bytes = buffer.ToArray();
            // Response CRC differs from request CRC: CCITT-FALSE, stored LE.
            if (BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6 + length)) !=
                ComputeResponseCrc(bytes.AsSpan(3, 3 + length)))
            {
                buffer.RemoveAt(0);
                continue;
            }
            var response = new UgreenResponse(bytes[3], bytes[4] != 0, bytes[6..(6 + length)]);
            buffer.RemoveRange(0, total);
            return response;
        }
        return null;
    }

    internal static ushort ComputeResponseCrc(ReadOnlySpan<byte> bytes)
    {
        ushort crc = 0xFFFF;
        foreach (var value in bytes)
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return crc;
    }
}

internal sealed record UgreenResponse(byte Instruction, bool Succeeded, byte[] Payload);
