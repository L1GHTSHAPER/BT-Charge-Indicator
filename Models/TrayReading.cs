using BTChargeIndicator.Settings;

namespace BTChargeIndicator.Models;

internal readonly record struct TrayReading(BluetoothBatteryDevice? Device, bool Current, int Threshold)
{
    public static TrayReading For(BluetoothBatteryDevice? device, bool current,
        DevicePreferences? preferences, int globalThreshold) =>
        new(device, current, preferences?.EffectiveThreshold(globalThreshold) ?? globalThreshold);
}
