using BTChargeIndicator.Localization;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.UI;

internal static class TrayToolTip
{
    internal static string Format(BluetoothBatteryDevice device, string name, bool current, bool includeCase)
    {
        var reading = TrayCharge.FromDevice(device, includeCase);
        if (reading is null) return $"{AppText.Get("NoData")} · {name}";
        var status = AppText.Get(current ? "CurrentReading" : "LastKnown");
        var source = SourceName(device.BatterySource);
        var part = reading.Component is null ? "" : " · " + AppText.Get(reading.Component);
        var protocol = source is null ? "" : " · " + source;
        return $"{status} {reading.Percent}%{protocol}{part} · {name}";
    }

    internal static string? SourceName(BatteryReadingSource source) => source switch
        {
            BatteryReadingSource.WindowsDeviceProperty => "Windows",
            BatteryReadingSource.BluetoothHfp => "HFP",
            BatteryReadingSource.BluetoothGatt or BatteryReadingSource.BluetoothGattComponents => "GATT",
            BatteryReadingSource.BluetoothGattStatus => "GATT Status",
            BatteryReadingSource.PlugAndPlay => "PnP",
            BatteryReadingSource.AirPodsAdvertisement => "Continuity",
            BatteryReadingSource.GoogleFastPairAdvertisement => "Fast Pair",
            BatteryReadingSource.NothingRfcomm => "RFCOMM",
            BatteryReadingSource.DualSenseHid => "HID",
            _ => null
        };
}
