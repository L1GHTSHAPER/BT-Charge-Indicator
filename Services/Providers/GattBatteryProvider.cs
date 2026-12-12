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
            BatterySource = battery?.Source ?? device.BatterySource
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
        try
        {
            foreach (var service in servicesResult.Services)
            {
                var result = await service.GetCharacteristicsAsync(BluetoothCacheMode.Cached).AsTask(token);
                if (result.Status != GattCommunicationStatus.Success)
                {
                    communicationFailed = true;
                    continue;
                }

                // Keep every valid legacy level, even if a peripheral exposes
                // several in one service. Status is a fallback per service.
                var before = levels.Count;
                var kind = BatteryComponentKind.Unknown;
                var levelCount = 0;
                foreach (var level in result.Characteristics)
                {
                    if (level.Uuid != GattCharacteristicUuids.BatteryLevel) continue;
                    levelCount++;
                    kind = Classify(level);
                    var value = await ReadValueAsync(level, token);
                    if (value is { Length: 1 })
                    {
                        using var reader = DataReader.FromBuffer(value);
                        var percent = reader.ReadByte();
                        if (percent <= 100)
                        {
                            levels.Add(new GattComponentReading(percent, kind));
                            continue;
                        }
                    }
                    communicationFailed |= value is null;
                }

                if (levels.Count != before) continue;
                if (levelCount > 1) kind = BatteryComponentKind.Unknown;
                var status = result.Characteristics.FirstOrDefault(c => c.Uuid == GattLevelStatus.Uuid);
                if (status is null) continue;
                var buffer = await ReadValueAsync(status, token);
                if (buffer is null) { communicationFailed = true; continue; }
                if (buffer.Length < 4) continue;
                // Seven bytes cover all currently defined fields, including optional ones.
                var bytes = new byte[Math.Min(buffer.Length, 7u)];
                using var statusReader = DataReader.FromBuffer(buffer);
                statusReader.ReadBytes(bytes);
                if (GattLevelStatus.Parse(bytes) is not { } parsed) continue;
                if (kind == BatteryComponentKind.Unknown)
                    kind = Classify(null, 1, parsed.Identifier ?? 0);
                if (kind == BatteryComponentKind.Unknown) kind = Classify(status);
                levels.Add(new GattComponentReading(parsed.Percent, kind, parsed.Charging, FromStatus: true));
            }
        }
        finally
        {
            foreach (var service in servicesResult.Services) service.Dispose();
        }

        if (levels.Count == 0)
        {
            if (communicationFailed) throw new IOException();
            return null;
        }

        return Combine(levels);
    }

    private static async Task<IBuffer?> ReadValueAsync(GattCharacteristic characteristic, CancellationToken token)
    {
        try
        {
            var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
            return read.Status == GattCommunicationStatus.Success ? read.Value : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static BatteryComponentKind Classify(GattCharacteristic characteristic)
    {
        string? label = null;
        try
        {
            label = characteristic.UserDescription;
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

    internal static GattBatteryReading Combine(IReadOnlyList<GattComponentReading> readings)
    {
        var left = readings.FirstOrDefault(r => r.Kind == BatteryComponentKind.Left);
        var right = readings.FirstOrDefault(r => r.Kind == BatteryComponentKind.Right);
        var chargingCase = readings.FirstOrDefault(r => r.Kind == BatteryComponentKind.Case);
        var aggregate = readings.Min(r => r.Percentage);
        BatteryComponents? parts = null;
        // An unlabeled or duplicate instance could hold the lowest reading.
        // Preserve that value without inventing a component assignment.
        var labeled = (left is null ? 0 : 1) + (right is null ? 0 : 1) + (chargingCase is null ? 0 : 1);
        if (labeled == readings.Count)
            parts = new BatteryComponents(left?.Percentage, right?.Percentage, chargingCase?.Percentage,
                left?.Charging, right?.Charging, chargingCase?.Charging);
        var source = readings.Any(r => r.FromStatus) ? BatteryReadingSource.BluetoothGattStatus :
            parts is null ? BatteryReadingSource.BluetoothGatt : BatteryReadingSource.BluetoothGattComponents;
        return new GattBatteryReading(aggregate, parts, source);
    }

    internal sealed record GattBatteryReading(int BatteryPercent, BatteryComponents? Components, BatteryReadingSource Source);

    internal sealed record GattComponentReading(int Percentage, BatteryComponentKind Kind,
        bool? Charging = null, bool FromStatus = false);

    internal enum BatteryComponentKind
    {
        Unknown,
        Left,
        Right,
        Case
    }
}
