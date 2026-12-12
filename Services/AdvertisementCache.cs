namespace BTChargeIndicator.Services;

// The watcher and the scanner run on different threads. Bound memory even
// when many nearby accessories rotate their advertising addresses.
internal sealed class AdvertisementCache<T>(TimeSpan lifetime) where T : class
{
    private const int Capacity = 64;
    private readonly record struct Entry(T Reading, DateTimeOffset Time, short Signal);
    private readonly Dictionary<ulong, Entry> _entries = [];
    private DateTimeOffset _nextSweep;

    private void Sweep(DateTimeOffset now)
    {
        if (now < _nextSweep) return;
        foreach (var (key, entry) in _entries)
            if (entry.Time > now || now - entry.Time > lifetime) _entries.Remove(key);
        _nextSweep = now.AddSeconds(5);
    }

    public void Put(ulong address, T reading, DateTimeOffset now, short signal)
    {
        lock (_entries)
        {
            Sweep(now);
            if (_entries.Count >= Capacity && !_entries.ContainsKey(address))
            {
                ulong oldest = 0;
                var min = DateTimeOffset.MaxValue;
                foreach (var (id, value) in _entries)
                    if (value.Time <= min) { min = value.Time; oldest = id; }
                _entries.Remove(oldest);
            }
            _entries[address] = new Entry(reading, now, signal);
        }
    }

    public void Remove(ulong address) { lock (_entries) _entries.Remove(address); }
    public void Clear() { lock (_entries) _entries.Clear(); }

    public T? Get(DateTimeOffset now, ulong? address = null)
    {
        lock (_entries)
        {
            if (address is ulong id)
            {
                if (!_entries.TryGetValue(id, out var exact)) return null;
                if (exact.Time <= now && now - exact.Time <= lifetime) return exact.Reading;
                _entries.Remove(id);
                return null;
            }

            var newest = DateTimeOffset.MinValue;
            foreach (var (key, entry) in _entries)
            {
                if (entry.Time > now || now - entry.Time > lifetime) _entries.Remove(key);
                else if (entry.Time > newest) newest = entry.Time;
            }
            // Prefer the strongest signal among reports within 5 s of the latest.
            Entry? best = null;
            foreach (var entry in _entries.Values)
            {
                if (newest - entry.Time > TimeSpan.FromSeconds(5)) continue;
                if (best is not { } prior || entry.Signal > prior.Signal ||
                    entry.Signal == prior.Signal && entry.Time > prior.Time) best = entry;
            }
            return best?.Reading;
        }
    }
}
