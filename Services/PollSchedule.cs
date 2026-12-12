using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.Services;

// A transient failure gets one early retry per device. Further failures
// keep the regular cadence and never extend the original measurement time.
internal sealed class PollSchedule(Func<BluetoothBatteryDevice, string> key)
{
    private readonly Dictionary<string, long> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _retry = new(StringComparer.OrdinalIgnoreCase);
    private long? _lastScan;
    private long? _nextScan;

    public void Invalidate() => _nextScan = null;

    private long DueAt(string id, AppSettings settings)
    {
        if (_retry.TryGetValue(id, out var retry) && retry != long.MaxValue) return retry;
        var interval = settings.Devices.TryGetValue(id, out var pref)
            ? pref.Interval(settings.RefreshIntervalSeconds) : settings.RefreshIntervalSeconds;
        return _last.TryGetValue(id, out var last) ? last + interval * 1000L : 0;
    }

    public bool ShouldScan(IReadOnlyList<BluetoothBatteryDevice> devices, AppSettings settings, long now)
    {
        if (!_lastScan.HasValue) return true;
        if (!_nextScan.HasValue)
        {
            var next = _lastScan.Value + settings.RefreshIntervalSeconds * 1000L;
            foreach (var device in devices)
                if (device.IsConnected == true) next = Math.Min(next, DueAt(key(device), settings));
            _nextScan = next;
        }
        return now >= _nextScan.Value;
    }

    public Dictionary<string, BluetoothBatteryDevice> Deferred(
        IEnumerable<BluetoothBatteryDevice> devices, AppSettings settings, long now)
    {
        var prior = new Dictionary<string, BluetoothBatteryDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (device.IsConnected != true) continue;
            var id = key(device);
            if (now < DueAt(id, settings)) prior[id] = device;
        }
        return prior;
    }

    public void Complete(IEnumerable<BluetoothBatteryDevice> devices,
        IReadOnlyDictionary<string, BluetoothBatteryDevice>? deferred, long started)
    {
        Invalidate();
        _lastScan = started;
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices.Where(d => d.IsConnected == true))
        {
            var id = key(device);
            active.Add(id);
            if (deferred?.ContainsKey(id) == true) continue;
            _last[id] = started;
            if (!device.ReadFailed) _retry.Remove(id);
            else _retry[id] = _retry.ContainsKey(id) ? long.MaxValue : started + 8_000;
        }
        foreach (var id in _last.Keys.Except(active, _last.Comparer).ToArray())
        {
            _last.Remove(id);
            _retry.Remove(id);
        }
    }
}
