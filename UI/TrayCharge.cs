using BTChargeIndicator.Models;

namespace BTChargeIndicator.UI;

internal sealed record TrayCharge(BluetoothBatteryDevice Device, int Percent, string? Component)
{
    public static TrayCharge? Select(IEnumerable<BluetoothBatteryDevice> included, bool includeCase,
        Func<BluetoothBatteryDevice, bool> preferred, Func<BluetoothBatteryDevice, bool>? current = null)
    {
        TrayCharge? lowest = null;
        TrayCharge? lastKnown = null;
        foreach (var device in included.Where(d => d.IsConnected == true))
        {
            var reading = FromDevice(device, includeCase);
            if (reading is null) continue;
            if (preferred(device)) return reading;
            if (current is not null && !current(device))
            {
                if (lastKnown is null || reading.Percent < lastKnown.Percent) lastKnown = reading;
                continue;
            }
            if (lowest is null || reading.Percent < lowest.Percent) lowest = reading;
        }
        return lowest ?? lastKnown;
    }

    internal static TrayCharge? FromDevice(BluetoothBatteryDevice device, bool includeCase)
    {
        if (device.IsConnected != true) return null;
        if (device.Components is not { } parts)
            return device.BatteryPercent is int value ? new(device, value, null) : null;

        TrayCharge? result = null;
        void Consider(int? percent, string name)
        {
            if (percent.HasValue && (result is null || percent < result.Percent))
                result = new(device, percent.Value, name);
        }
        Consider(parts.LeftPercent, "LeftBud");
        Consider(parts.RightPercent, "RightBud");
        if (includeCase) Consider(parts.CasePercent, "BatteryCase");
        return result;
    }
}
