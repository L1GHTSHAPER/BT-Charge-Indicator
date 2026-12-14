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
        // A live Windows fallback for Studio Pro must not inherit the previous RFCOMM timestamp.
        var windowsFallback = last?.BatterySource == BatteryReadingSource.UgreenRfcomm &&
            device.HasWindowsReading && time is null;
        if (!windowsFallback && last?.MeasuredAt is { } measured && (device.ReadFailed || time is null || time < measured) ||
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

    public bool IsCurrent(string key, DateTimeOffset now) =>
        _entries.TryGetValue(key, out var entry) && ValidWindow(entry, out var start, out var end) &&
        start <= now && now <= end;

    // The same inclusive time window drives both the freshness label and its next redraw.
    public DateTimeOffset NextTransition(DateTimeOffset now)
    {
        var next = DateTimeOffset.MaxValue;
        foreach (var entry in _entries.Values)
        {
            if (!ValidWindow(entry, out var start, out var end) || end < now) continue;
            var at = start > now ? start : end < DateTimeOffset.MaxValue ? end.AddTicks(1) : end;
            if (at < next) next = at;
        }
        return next;
    }

    private static bool ValidWindow(Entry entry, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = end = default;
        var device = entry.Device;
        if (device.IsConnected != true || device.LastKnownOnly || device.ReadFailed ||
            device.MeasuredAt is not { } time || time < entry.SessionStart) return false;

        var seconds = device.BatterySource switch
        {
            BatteryReadingSource.NothingRfcomm => 75,
            BatteryReadingSource.GoogleFastPairAdvertisement => 120,
            BatteryReadingSource.AirPodsAdvertisement => 600,
            _ => 300
        };
        start = time;
        var duration = TimeSpan.FromSeconds(seconds);
        end = DateTimeOffset.MaxValue - time < duration ? DateTimeOffset.MaxValue : time.ToUniversalTime() + duration;
        return true;
    }

    public void ForgetMissing(IEnumerable<string> keys)
    {
        foreach (var key in _entries.Keys.Except(keys, StringComparer.OrdinalIgnoreCase).ToArray())
            _entries.Remove(key);
    }
}
