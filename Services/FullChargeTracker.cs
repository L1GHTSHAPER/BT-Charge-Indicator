using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

[Flags]
internal enum ChargedPart { None = 0, Device = 1, Left = 2, Right = 4, Case = 8 }

internal sealed class FullChargeTracker
{
    private sealed record State(BatteryReadingSource Source, ChargedPart Below, ChargedPart Pending);
    private readonly Dictionary<string, State> _states = new(StringComparer.OrdinalIgnoreCase);

    public void Clear() => _states.Clear();
    public void Forget(string key) => _states.Remove(key);

    public void Retain(IEnumerable<string> keys)
    {
        foreach (var key in _states.Keys.Except(keys, _states.Comparer).ToArray()) Forget(key);
    }

    // Only a real transition within one connection can produce an alert. A Windows
    // property without a timestamp can establish a baseline, never a completion.
    public void Observe(string key, BluetoothBatteryDevice raw, bool current, bool fresh)
    {
        if (raw.IsConnected != true || raw.ReadFailed || raw.LastKnownOnly ||
            (!current && raw.MeasuredAt.HasValue))
        {
            Forget(key);
            return;
        }

        var below = ChargedPart.None;
        var full = ChargedPart.None;
        void Level(int? value, ChargedPart part)
        {
            if (value is >= 0 and < 100) below |= part;
            if (value == 100) full |= part;
        }
        if (raw.Components is { } parts)
        {
            Level(parts.LeftPercent, ChargedPart.Left);
            Level(parts.RightPercent, ChargedPart.Right);
            Level(parts.CasePercent, ChargedPart.Case);
        }
        else Level(raw.BatteryPercent, ChargedPart.Device);

        var pending = ChargedPart.None;
        if (current && _states.TryGetValue(key, out var prior) && prior.Source == raw.BatterySource)
        {
            pending = prior.Pending & full;
            if (fresh) pending |= prior.Below & full;
        }
        _states[key] = new State(raw.BatterySource, below, pending);
    }

    public ChargedPart Take(string key)
    {
        if (!_states.TryGetValue(key, out var state) || state.Pending == ChargedPart.None)
            return ChargedPart.None;
        _states[key] = state with { Pending = ChargedPart.None };
        return state.Pending;
    }
}
