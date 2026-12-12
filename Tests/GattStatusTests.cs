using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using static BTChargeIndicator.Services.GattBatteryProvider;

internal static class GattStatusTests
{
    internal static void Run()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        Check(GattLevelStatus.Parse([2, 1, 0, 0]) == new GattLevelStatus(0, null, null), "Zero is valid");
        Check(GattLevelStatus.Parse([2, 0x61, 0, 100]) == new GattLevelStatus(100, null, false), "Inactive discharge");
        byte[] packet = [7, 0x21, 0, 0x0D, 1, 67, 0];
        var status = GattLevelStatus.Parse(packet);
        Check(status == new GattLevelStatus(67, 0x010D, true), "Identifier and additional status");
        for (int length = 0; length < packet.Length; length++)
            Check(GattLevelStatus.Parse(packet.AsSpan(0, length)) is null, "Truncated optional fields");
        Check(GattLevelStatus.Parse([1, 1, 0, 13, 1]) is null &&
              GattLevelStatus.Parse([2, 0, 0, 89]) is null &&
              GattLevelStatus.Parse([2, 1, 0, 101]) is null, "No level, absent battery or invalid percent");
        var left = new GattComponentReading(67, Classify(null, 1, 0x010D), true, true);
        var right = new GattComponentReading(83, BatteryComponentKind.Right);
        var combined = Combine([right, left]);
        Check(combined.BatteryPercent == 67 && combined.Source == BatteryReadingSource.BluetoothGattStatus &&
              combined.Components is { LeftCharging: true, RightCharging: null, RightPercent: 83 },
            "Mixed status and normal levels preserve component flags");
        var unknown = new GattComponentReading(3, BatteryComponentKind.Unknown);
        Check(Combine([right, unknown]) is { BatteryPercent: 3, Components: null } &&
              Combine([left, left]) is { Components: null }, "Ambiguous layout uses the overall minimum");
        Check(Combine([right]).Source == BatteryReadingSource.BluetoothGattComponents &&
              Combine([unknown]).Source == BatteryReadingSource.BluetoothGatt, "Legacy sources stay stable");
        Console.WriteLine("GATT battery status and component tests passed.");
    }
}
