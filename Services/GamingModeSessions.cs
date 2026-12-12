using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

// Each connection owns its pending request and readback. A previous connection
// can finish asynchronously, but its result cannot reach the new session.
internal sealed class GamingModeSessions(Func<BluetoothBatteryDevice, string> keyOf)
{
    internal sealed class Session
    {
        public GamingModeResult? Mode;
        public bool? Requested;
        public bool RestoreAttempted;
        public long NextPoll;
        public CancellationTokenSource? Operation;
        public Task? Running;
    }

    private readonly Dictionary<string, Session> _sessions = new(StringComparer.OrdinalIgnoreCase);
    public Session? Find(string key) => _sessions.GetValueOrDefault(key);

    public void End(string key)
    {
        if (_sessions.Remove(key, out var previous)) previous.Operation?.Cancel();
    }

    public void Clear()
    {
        foreach (var key in _sessions.Keys.ToArray()) End(key);
    }

    public void Observe(BluetoothAvailability availability, IReadOnlyList<BluetoothBatteryDevice> devices)
    {
        if (availability is BluetoothAvailability.TurnedOff or BluetoothAvailability.NotFound) Clear();
        if (availability != BluetoothAvailability.Available) return;

        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (device.IsConnected == false) continue;
            var key = keyOf(device);
            if (_sessions.ContainsKey(key))
            {
                retained.Add(key);
                continue;
            }
            if (device.IsConnected is null || !BluetoothBatteryService.CanControlLowLatency(device)) continue;
            _sessions.Add(key, new Session());
            retained.Add(key);
        }
        foreach (var key in _sessions.Keys.Where(k => !retained.Contains(k)).ToArray()) End(key);
    }
}
