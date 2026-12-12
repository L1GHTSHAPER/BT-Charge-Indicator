using BTChargeIndicator.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace BTChargeIndicator.Services;

internal static class GattBatteryProvider
{
    internal static async Task<BluetoothBatteryDevice> ReadAsync(BluetoothBatteryDevice device)
    {
        GattBatteryReading? battery;
        var failed = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            battery = await TryReadGattBatteryAsync(device.Id, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (Exception)
        {
            failed = true;
            battery = null;
        }

        return device with
        {
            ReadFailed = failed,
            MeasuredAt = battery is null ? null : DateTimeOffset.UtcNow,
            BatteryPercent = battery?.BatteryPercent ?? device.BatteryPercent,
            Components = battery?.Components ?? device.Components,
            BatterySource = battery is null
                ? device.BatterySource
                : battery.Components is null
                    ? BatteryReadingSource.BluetoothGatt
                    : BatteryReadingSource.BluetoothGattComponents
        };
    }

    private static async Task<GattBatteryReading?> TryReadGattBatteryAsync(string deviceId, CancellationToken token)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(deviceId).AsTask(token);
        if (device is null)
        {
            return null;
        }

        var servicesResult = await device.GetGattServicesForUuidAsync(
            GattServiceUuids.Battery,
            BluetoothCacheMode.Cached).AsTask(token);

        if (servicesResult.Status != GattCommunicationStatus.Success)
        {
            throw new IOException();
        }

        var levels = new List<GattComponentReading>();
        var communicationFailed = false;
        foreach (var service in servicesResult.Services)
        {
            using (service)
            {
                var characteristicsResult = await service.GetCharacteristicsForUuidAsync(
                    GattCharacteristicUuids.BatteryLevel,
                    BluetoothCacheMode.Cached).AsTask(token);

                if (characteristicsResult.Status != GattCommunicationStatus.Success)
                {
                    communicationFailed = true;
                    continue;
                }

                foreach (var characteristic in characteristicsResult.Characteristics)
                {
                    var readResult = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
                    if (readResult.Status != GattCommunicationStatus.Success || readResult.Value.Length == 0)
                    {
                        communicationFailed |= readResult.Status != GattCommunicationStatus.Success;
                        continue;
                    }

                    using var reader = DataReader.FromBuffer(readResult.Value);
                    var percentage = reader.ReadByte();
                    if (percentage <= 100)
                    {
                        levels.Add(new GattComponentReading(
                            percentage,
                            Classify(characteristic)));
                    }
                }
            }
        }

        if (levels.Count == 0)
        {
            if (communicationFailed) throw new IOException();
            return null;
        }

        var components = CreateGattComponents(levels);
        var aggregate = components is null
            ? levels.Min(level => level.Percentage)
            : new TwsBatteryReading(
                    components.LeftPercent,
                    components.RightPercent,
                    components.CasePercent)
                .LowestPercent ?? levels.Min(level => level.Percentage);
        return new GattBatteryReading(aggregate, components);
    }

    private static BatteryComponentKind Classify(GattCharacteristic characteristic)
    {
        var label = characteristic.UserDescription;
        try
        {
            var formats = characteristic.PresentationFormats;
            if (formats.Count == 1)
                return Classify(label, formats[0].Namespace, formats[0].Description);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Optional metadata must not discard an otherwise valid Battery Level.
        }
        return Classify(label);
    }

    internal static BatteryComponentKind Classify(string? description, byte ns = 0, ushort code = 0)
    {
        // Bluetooth SIG Assigned Numbers, GATT Namespace Descriptors.
        if (ns == 1)
        {
            if (code == 0x010D) return BatteryComponentKind.Left;
            if (code == 0x010E) return BatteryComponentKind.Right;
        }
        if (string.IsNullOrWhiteSpace(description))
        {
            return BatteryComponentKind.Unknown;
        }

        if (description.Contains("left", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("лев", StringComparison.OrdinalIgnoreCase))
        {
            return BatteryComponentKind.Left;
        }

        if (description.Contains("right", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("прав", StringComparison.OrdinalIgnoreCase))
        {
            return BatteryComponentKind.Right;
        }

        if (description.Contains("case", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("box", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("кейс", StringComparison.OrdinalIgnoreCase) ||
            description.Contains("cradle", StringComparison.OrdinalIgnoreCase))
        {
            return BatteryComponentKind.Case;
        }

        return BatteryComponentKind.Unknown;
    }

    private static BatteryComponents? CreateGattComponents(IReadOnlyList<GattComponentReading> readings)
    {
        var left = readings.FirstOrDefault(reading => reading.Kind == BatteryComponentKind.Left)?.Percentage;
        var right = readings.FirstOrDefault(reading => reading.Kind == BatteryComponentKind.Right)?.Percentage;
        var chargingCase = readings.FirstOrDefault(reading => reading.Kind == BatteryComponentKind.Case)?.Percentage;

        // Service order alone cannot identify a component.
        return left.HasValue || right.HasValue || chargingCase.HasValue
            ? new BatteryComponents(left, right, chargingCase)
            : null;
    }

    private sealed record GattBatteryReading(
        int BatteryPercent,
        BatteryComponents? Components);

    private sealed record GattComponentReading(
        int Percentage,
        BatteryComponentKind Kind);

    internal enum BatteryComponentKind
    {
        Unknown,
        Left,
        Right,
        Case
    }
}
