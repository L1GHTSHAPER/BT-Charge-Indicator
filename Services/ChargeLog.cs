using System.Text.Json;
using BTChargeIndicator.Models;

namespace BTChargeIndicator.Services;

internal sealed record ChargeSample(DateTimeOffset Time, int Level, BatteryReadingSource Source,
    BatteryComponents? Parts, bool Start)
{
    // Case charge cannot predict playback time.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? RemainingLevel => Parts is null ? Level : (Parts.LeftPercent, Parts.RightPercent) switch
    {
        (int left, int right) => Math.Min(left, right),
        _ => Parts.LeftPercent ?? Parts.RightPercent
    };
}

internal sealed class ChargeLog
{
    internal const int RetentionDays = 90;
    private const int SampleLimit = RetentionDays * 24 * 120 + 1;
    private readonly string _path;
    private readonly Dictionary<string, List<ChargeSample>> _series = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _active = new(StringComparer.OrdinalIgnoreCase);
    private bool _dirty;

    public ChargeLog(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BT Charge Indicator", "history.json");
        if (!File.Exists(_path)) return;
        try
        {
            using var stream = File.OpenRead(_path);
            var saved = JsonSerializer.Deserialize<Dictionary<string, List<ChargeSample>>>(stream);
            if (saved is null) return;
            foreach (var (key, values) in saved)
            {
                if (values is null) continue;
                _series[key] = values.Where(v => v is { Level: >= 0 and <= 100 } &&
                    Valid(v.Parts?.LeftPercent) && Valid(v.Parts?.RightPercent) && Valid(v.Parts?.CasePercent))
                    .OrderBy(v => v.Time).TakeLast(SampleLimit).ToList();
            }
            Prune(DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLogger.Error("Could not load charge history.", ex);
        }
    }

    private static bool Valid(int? n) => n is null or >= 0 and <= 100;
    public IReadOnlyList<ChargeSample> Samples(string key) => _series.TryGetValue(key, out var values) ? values : [];
    public IEnumerable<string> Keys => _series.Keys;
    public void EndSession(string key) => _active.Remove(key);
    public void EndAll() => _active.Clear();

    public void Record(string key, BluetoothBatteryDevice device, DateTimeOffset now)
    {
        if (device.IsConnected != true) { EndSession(key); return; }
        if (device.Attempt != ReadingAttempt.Success || device.LastKnownOnly || device.ReadFailed ||
            device.MeasuredAt is not { } time || time > now || time < now.AddDays(-RetentionDays) ||
            device.BatteryPercent is not (>= 0 and <= 100)) return;
        if (!_series.TryGetValue(key, out var series)) _series[key] = series = [];
        var last = series.LastOrDefault();
        if (last is not null && time <= last.Time) return;
        var start = !_active.Contains(key) || last is null || last.Source != device.BatterySource ||
            time - last.Time > TimeSpan.FromMinutes(60);
        if (!start && last!.Level == device.BatteryPercent && last.Parts == device.Components &&
            time - last.Time < TimeSpan.FromMinutes(5)) return;
        series.Add(new(time, device.BatteryPercent.Value, device.BatterySource, device.Components, start));
        if (series.Count > SampleLimit) series.RemoveRange(0, series.Count - SampleLimit);
        _active.Add(key);
        _dirty = true;
    }

    public TimeSpan? UntilFull(string key, DateTimeOffset now) =>
        _active.Contains(key) && _series.TryGetValue(key, out var samples)
            ? BatteryStats.UntilFull(samples, now) : null;

    // Use only a continuous discharge segment with two distinct drops.
    public TimeSpan? Estimate(string key, DateTimeOffset now)
    {
        if (!_active.Contains(key) || !_series.TryGetValue(key, out var samples) || samples.Count < 3) return null;
        var end = samples[^1];
        if (end.Parts?.LeftCharging == true || end.Parts?.RightCharging == true ||
            end.RemainingLevel is not int remaining || remaining == 0 || end.Time > now ||
            now - end.Time > TimeSpan.FromMinutes(10)) return null;
        var first = end;
        var drops = 0;
        for (int i = samples.Count-2; i >= 0 && !first.Start; i--)
        {
            var prior = samples[i];
            if (!BatteryStats.Linked(prior, first) || prior.Parts?.LeftCharging == true || prior.Parts?.RightCharging == true ||
                end.Time - prior.Time > TimeSpan.FromHours(4) || prior.RemainingLevel is not int previous ||
                previous < first.RemainingLevel || prior.Parts?.LeftPercent.HasValue != first.Parts?.LeftPercent.HasValue ||
                prior.Parts?.RightPercent.HasValue != first.Parts?.RightPercent.HasValue ||
                prior.Parts?.LeftPercent < first.Parts?.LeftPercent || prior.Parts?.RightPercent < first.Parts?.RightPercent)
                break;
            if (previous > first.RemainingLevel) drops++;
            first = prior;
        }
        var used = first.RemainingLevel!.Value - remaining;
        var minutes = (end.Time - first.Time).TotalMinutes;
        if (drops < 2 || used < 3 || minutes < 15) return null;
        var estimate = minutes * remaining / used - (now - end.Time).TotalMinutes;
        return estimate >= 1 ? TimeSpan.FromMinutes(Math.Round(estimate)) : null;
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, values) in _series.ToArray())
        {
            // Lists are chronological. Avoid a full 90-day traversal on every scan.
            var cutoff = now.AddDays(-RetentionDays);
            if (values.Count > 0 && (values[0].Time < cutoff || values[^1].Time > now))
                _dirty |= values.RemoveAll(v => v.Time < cutoff || v.Time > now) > 0;
            if (values.Count == 0) { _series.Remove(key); EndSession(key); }
        }
    }

    public void Save(DateTimeOffset now)
    {
        Prune(now);
        if (_dirty) TrySave(_series);
    }

    public bool TryClear(string key)
    {
        if (!_series.ContainsKey(key)) return true;
        // Commit the new snapshot before touching the active session or its forecast.
        var remaining = new Dictionary<string, List<ChargeSample>>(_series, _series.Comparer);
        remaining.Remove(key);
        if (!TrySave(remaining)) return false;
        _series.Remove(key);
        EndSession(key);
        return true;
    }

    private bool TrySave(Dictionary<string, List<ChargeSample>> series)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var stream = File.Create(_path + ".tmp")) JsonSerializer.Serialize(stream, series);
            File.Move(_path + ".tmp", _path, true);
            _dirty = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error("Could not save charge history.", ex);
            return false;
        }
    }
}
