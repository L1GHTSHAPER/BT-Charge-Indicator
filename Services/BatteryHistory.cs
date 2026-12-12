using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

internal sealed class BatteryHistory
{
    private sealed record Entry(BluetoothBatteryDevice Device, DateTimeOffset SessionStart, BluetoothBatteryDevice? Raw = null);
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

    public void Restore(string key, BluetoothBatteryDevice last)
    {
        _entries.TryAdd(key, new Entry(last with { IsConnected = false, LastKnownOnly = true }, DateTimeOffset.MinValue));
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
        var start = continuing ? previous!.SessionStart : scanStart;
        if (previous is not null && previous.SessionStart > start) start = previous.SessionStart;
        var raw = device;
        var priorRaw = previous?.Raw;
        var last = previous?.Device;
        var time = device.MeasuredAt;
        // Device property snapshots have no measurement timestamp. A change
        // observed within one connection provides evidence of a new value.
        if (!device.ReadFailed && device.BatteryPercent.HasValue && time is null && continuing &&
            device.BatterySource == priorRaw?.BatterySource && priorRaw.BatteryPercent.HasValue)
        {
            if (device.BatteryPercent != priorRaw.BatteryPercent) time = scanStart;
            else if (last?.BatterySource == device.BatterySource && last.BatteryPercent == device.BatteryPercent)
                time = last.MeasuredAt;
        }

        var outcome = device.ReadFailed ? ReadingAttempt.Error :
            !device.BatteryPercent.HasValue ? ReadingAttempt.NoData :
            time is null || time < start || time == last?.MeasuredAt ? ReadingAttempt.Cached : ReadingAttempt.Success;
        // Keep charge, components, source and timestamp together. A cached
        // fallback or failed read must never replace a newer measured sample.
        if (last?.MeasuredAt is { } measured && (device.ReadFailed || time is null || time < measured) ||
            last?.BatteryPercent is not null && !device.BatteryPercent.HasValue)
        {
            device = device with { LastKnownOnly = true, BatteryPercent = last!.BatteryPercent,
                Components = last.Components, BatterySource = last.BatterySource };
            time = last.MeasuredAt;
        }
        device = device with { MeasuredAt = time, Attempt = outcome };
        _entries[key] = new Entry(device, start, raw);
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
            // Allow one default 60 s polling interval plus scan latency. A failed
            // read or session change still invalidates the sample immediately.
            BatteryReadingSource.NothingRfcomm => 75,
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
