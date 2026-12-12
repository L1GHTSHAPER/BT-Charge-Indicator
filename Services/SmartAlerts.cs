using BTChargeIndicator.Models;
using BTChargeIndicator.Settings;

namespace BTChargeIndicator.Services;

[Flags]
internal enum AlertReason { None = 0, Runtime = 1, Imbalance = 2 }

internal sealed class SmartAlerts
{
    private readonly Dictionary<string, AlertReason> _sent = new(StringComparer.OrdinalIgnoreCase);

    public void Clear() => _sent.Clear();
    public void Reset(AlertReason reason)
    {
        foreach (var key in _sent.Keys.ToArray())
        {
            var remaining = _sent[key] & ~reason;
            if (remaining == AlertReason.None) Forget(key);
            else _sent[key] = remaining;
        }
    }
    public void Forget(string key) => _sent.Remove(key);
    public void Retain(IEnumerable<string> keys)
    {
        foreach (var key in _sent.Keys.Except(keys, _sent.Comparer).ToArray()) _sent.Remove(key);
    }

    public AlertReason Evaluate(string key, BluetoothBatteryDevice device, TimeSpan? remaining,
        AppSettings settings, bool current, bool muted)
    {
        if (device.IsConnected != true) { Forget(key); return AlertReason.None; }
        if (!current || device.LastKnownOnly || device.ReadFailed) return AlertReason.None;
        var sent = _sent.GetValueOrDefault(key);
        var due = AlertReason.None;
        var parts = device.Components;
        bool charging = parts?.LeftCharging == true || parts?.RightCharging == true;
        if (!settings.RuntimeWarning || charging || remaining?.TotalMinutes > 35)
            sent &= ~AlertReason.Runtime;
        else if (remaining?.TotalMinutes is > 0 and <= 30)
            due |= AlertReason.Runtime;

        if (!settings.BalanceWarning || charging) sent &= ~AlertReason.Imbalance;
        else if (parts is { LeftPercent: int left, RightPercent: int right })
        {
            int gap = Math.Abs(left - right);
            if (gap < 10) sent &= ~AlertReason.Imbalance;
            else if (gap >= 15) due |= AlertReason.Imbalance;
        }
        var notify = muted ? AlertReason.None : due & ~sent;
        sent |= notify;
        if (sent == AlertReason.None) Forget(key);
        else _sent[key] = sent;
        return notify;
    }
}
