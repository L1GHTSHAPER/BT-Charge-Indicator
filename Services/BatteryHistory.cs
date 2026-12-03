using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

internal sealed class BatteryHistory
{
    private sealed record Entry(BluetoothBatteryDevice Device, DateTimeOffset SessionStart);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public static BluetoothBatteryDevice? Select(IEnumerable<BluetoothBatteryDevice> current,
        string? selectedKey, Func<BluetoothBatteryDevice, string> key) =>
        current.Where(d => selectedKey is null || StringComparer.OrdinalIgnoreCase.Equals(selectedKey, key(d)))
            .MinBy(d => d.BatteryPercent);

    public void EndSession(string key, DateTimeOffset at)
    {
        if (_entries.TryGetValue(key, out var entry))
            _entries[key] = new Entry(entry.Device with { IsConnected = false }, at);
    }

    public void EndSessions()
    {
        foreach (var (key, entry) in _entries.ToArray())
            _entries[key] = entry with { Device = entry.Device with { IsConnected = false } };
    }

    public BluetoothBatteryDevice Observe(string key, BluetoothBatteryDevice device, DateTimeOffset scanStart)
    {
        _entries.TryGetValue(key, out var previous);
        var continuing = previous?.Device.IsConnected == true && device.IsConnected == true;
        var start = continuing ? previous!.SessionStart : previous?.SessionStart > scanStart ? previous.SessionStart : scanStart;
        var last = previous?.Device;
        var time = device.MeasuredAt;
        // OS property bags have no sample timestamp. Only a changed value observed
        // during the same connection provides evidence of an update.
        if (device.BatteryPercent.HasValue && time is null && continuing &&
            device.BatterySource == last!.BatterySource && last.BatteryPercent.HasValue)
            time = device.BatteryPercent != last.BatteryPercent ? scanStart : last.MeasuredAt;

        if (!device.BatteryPercent.HasValue && last is not null)
            device = device with { LastKnownOnly = true, BatteryPercent = last.BatteryPercent, Components = last.Components,
                BatterySource = last.BatterySource };
        device = device with { MeasuredAt = time ?? (device.BatteryPercent == last?.BatteryPercent &&
            device.BatterySource == last?.BatterySource ? last?.MeasuredAt : null) };
        _entries[key] = new Entry(device, start);
        return device;
    }

    public bool IsCurrent(string key, DateTimeOffset now)
    {
        if (!_entries.TryGetValue(key, out var entry) || entry.Device.IsConnected != true ||
            entry.Device.LastKnownOnly || entry.Device.ReadFailed || entry.Device.MeasuredAt is not { } time ||
            time < entry.SessionStart || time > now)
            return false;
        var seconds = entry.Device.BatterySource switch
        {
            BatteryReadingSource.NothingRfcomm => 45,
            BatteryReadingSource.GoogleFastPairAdvertisement => 120,
            BatteryReadingSource.AirPodsAdvertisement => 600,
            _ => 300
        };
        return now - time <= TimeSpan.FromSeconds(seconds);
    }

    public void ForgetMissing(IEnumerable<string> keys)
    {
        foreach (var key in _entries.Keys.Except(keys, StringComparer.OrdinalIgnoreCase).ToArray())
            _entries.Remove(key);
    }
}
