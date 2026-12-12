using System.Buffers.Binary;

namespace BTChargeIndicator.Services;

// Bluetooth GATT Specification Supplement §3.31. Power state and identifier
// are little-endian. Charge state alone never implies a percentage.
internal readonly record struct GattLevelStatus(int Percent, ushort? Identifier, bool? Charging)
{
    internal static readonly Guid Uuid = new("00002bed-0000-1000-8000-00805f9b34fb");

    public static GattLevelStatus? Parse(ReadOnlySpan<byte> packet)
    {
        const byte identifier = 1, level = 2, additionalStatus = 4;
        if (packet.Length < 4 || (packet[0] & level) == 0 || (packet[1] & 1) == 0) return null;

        var hasId = (packet[0] & identifier) != 0;
        int offset = hasId ? 5 : 3;
        var required = offset + 1 + ((packet[0] & additionalStatus) != 0 ? 1 : 0);
        if (packet.Length < required || packet[offset] > 100) return null;

        ushort? id = hasId ? BinaryPrimitives.ReadUInt16LittleEndian(packet[3..]) : null;
        bool? charging = ((packet[1] >> 5) & 3) switch
        {
            1 => true,
            2 or 3 => false,
            _ => null
        };
        return new GattLevelStatus(packet[offset], id, charging);
    }
}
