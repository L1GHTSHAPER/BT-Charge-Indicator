namespace BTChargeIndicator.Models;

internal sealed record BluetoothBatteryDevice(
    string Id,
    string Name,
    int? BatteryPercent,
    bool? IsConnected,
    string? Address,
    Guid? ContainerId)
{
    public DateTimeOffset? MeasuredAt { get; init; }
    public ReadingAttempt Attempt { get; init; }
    public bool LastKnownOnly { get; init; }
    public bool ReadFailed { get; init; }

    public bool HasWindowsReading => IsConnected == true && BatteryPercent.HasValue && !LastKnownOnly && !ReadFailed &&
        BatterySource is BatteryReadingSource.PlugAndPlay or BatteryReadingSource.WindowsDeviceProperty
            or BatteryReadingSource.BluetoothHfp;

    public BatteryReadingSource BatterySource { get; init; }

    public BatteryComponents? Components { get; init; }

    public IReadOnlyList<string> Categories { get; init; } = [];

    // Set only from a decoded protocol model code. Device display names are user-editable.
    public string? ProtocolModel { get; init; }
    public ushort? VendorId { get; init; }
    public ushort? ProductId { get; init; }

    public ushort? BluetoothClassMajor { get; init; }
}

internal sealed record BatteryComponents(
    int? LeftPercent,
    int? RightPercent,
    int? CasePercent,
    bool? LeftCharging = null,
    bool? RightCharging = null,
    bool? CaseCharging = null);

internal enum BatteryReadingSource
{
    None,
    WindowsDeviceProperty,
    BluetoothHfp,
    BluetoothGatt,
    BluetoothGattComponents,
    PlugAndPlay,
    AirPodsAdvertisement,
    GoogleFastPairAdvertisement,
    NothingRfcomm,
    DualSenseHid,
    BluetoothGattStatus,
    UgreenRfcomm
}

internal enum ReadingAttempt { NoData, Success, Cached, Error }

internal enum BluetoothAvailability
{
    Available,
    TurnedOff,
    NotFound,
    AccessDenied,
    Error
}

internal sealed record BluetoothScanResult(
    IReadOnlyList<BluetoothBatteryDevice> Devices,
    BluetoothAvailability Availability,
    string? ErrorMessage = null);
