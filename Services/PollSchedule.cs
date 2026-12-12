using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.Services;

// Keep scheduling time separate from the measurement time. A failed poll
// still consumes its interval, but never extends the life of a battery value.
internal sealed class PollSchedule(Func<BluetoothBatteryDevice, string> key)
{
    private readonly Dictionary<string, long> _last = new(StringComparer.OrdinalIgnoreCase);
    private long? _lastScan;

    private bool Due(BluetoothBatteryDevice device, AppSettings settings, long now)
    {
        var id = key(device);
        var interval = settings.Devices.TryGetValue(id, out var pref)
            ? pref.Interval(settings.RefreshIntervalSeconds) : settings.RefreshIntervalSeconds;
        return !_last.TryGetValue(id, out var last) || now - last >= interval * 1000L;
    }

    public bool ShouldScan(IReadOnlyList<BluetoothBatteryDevice> devices, AppSettings settings, long now) =>
        !_lastScan.HasValue || now - _lastScan >= settings.RefreshIntervalSeconds * 1000L ||
        devices.Any(d => d.IsConnected == true && Due(d, settings, now));

    public Dictionary<string, BluetoothBatteryDevice> Deferred(
        IEnumerable<BluetoothBatteryDevice> devices, AppSettings settings, long now)
    {
        var prior = new Dictionary<string, BluetoothBatteryDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
            if (device.IsConnected == true && !Due(device, settings, now)) prior[key(device)] = device;
        return prior;
    }

    public void Complete(IEnumerable<BluetoothBatteryDevice> devices,
        IReadOnlyDictionary<string, BluetoothBatteryDevice>? deferred, long started)
    {
        _lastScan = started;
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices.Where(d => d.IsConnected == true))
        {
            var id = key(device);
            active.Add(id);
            if (deferred is null || !deferred.ContainsKey(id)) _last[id] = started;
        }
        foreach (var id in _last.Keys.Except(active, _last.Comparer).ToArray()) _last.Remove(id);
    }
}
