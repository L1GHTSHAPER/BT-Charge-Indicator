using System.Collections.Concurrent;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

// Only for connected BLE endpoints which also expose a Windows battery property.
// Connection/startup/manual scans discover Battery Service. Once discovered,
// scheduled scans keep using it. Bursts reuse a sample without re-dating it.
internal sealed class GattProbeHistory
{
    private sealed record Probe(DateTimeOffset At, bool Known, BluetoothBatteryDevice Result);
    private readonly ConcurrentDictionary<string, Probe> _probes = new(StringComparer.OrdinalIgnoreCase);

    public void Retain(IEnumerable<string> connectedIds)
    {
        foreach (var id in _probes.Keys.Except(connectedIds, StringComparer.OrdinalIgnoreCase).ToArray())
            _probes.TryRemove(id, out _);
    }

    public async Task<BluetoothBatteryDevice> ReadAsync(BluetoothBatteryDevice snapshot, bool discover,
        DateTimeOffset now, Func<BluetoothBatteryDevice, Task<BluetoothBatteryDevice>> read)
    {
        _probes.TryGetValue(snapshot.Id, out var prior);
        if (prior is not null && now - prior.At < TimeSpan.FromSeconds(5))
        {
            var result = prior.Result;
            return result.MeasuredAt.HasValue ? snapshot with
            {
                BatteryPercent = result.BatteryPercent, Components = result.Components,
                BatterySource = result.BatterySource, MeasuredAt = result.MeasuredAt
            } : snapshot with { ReadFailed = result.ReadFailed };
        }
        if (!discover && prior?.Known != true) return snapshot;

        var observed = await read(snapshot);
        _probes[snapshot.Id] = new Probe(now, observed.MeasuredAt.HasValue || prior?.Known == true, observed);
        return observed;
    }
}
