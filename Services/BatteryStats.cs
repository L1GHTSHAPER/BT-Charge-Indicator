namespace BTChargeIndicator.Services;

internal readonly record struct BatteryStats(double? Drain, double? Left, double? Right, TimeSpan? LastRun)
{
    private struct Rate
    {
        private int _drop;
        private double _minutes;
        public void Add(int? start, int? end, double minutes, bool charging)
        {
            if (start is not int a || end is not int b || charging || b > a) return;
            _drop += a - b;
            _minutes += minutes;
        }
        public readonly double? Value => _minutes >= 5 ? _drop * 60 / _minutes : null;
    }

    internal static bool Linked(ChargeSample a, ChargeSample b) =>
        !b.Start && a.Source == b.Source && a.Time < b.Time && b.Time - a.Time <= TimeSpan.FromHours(1);

    private static bool SameParts(ChargeSample a, ChargeSample b) =>
        a.Parts?.LeftPercent.HasValue == b.Parts?.LeftPercent.HasValue &&
        a.Parts?.RightPercent.HasValue == b.Parts?.RightPercent.HasValue;

    internal static BatteryStats Calculate(IReadOnlyList<ChargeSample> samples)
    {
        Rate overall = new(), left = new(), right = new();
        var run = TimeSpan.Zero;
        TimeSpan? last = null;
        for (int i = 1; i < samples.Count; i++)
        {
            var a = samples[i-1];
            var b = samples[i];
            if (!Linked(a, b) || !SameParts(a, b))
            {
                run = TimeSpan.Zero;
                continue;
            }
            var elapsed = b.Time - a.Time;
            var l = a.Parts?.LeftCharging == true || b.Parts?.LeftCharging == true;
            var r = a.Parts?.RightCharging == true || b.Parts?.RightCharging == true;
            left.Add(a.Parts?.LeftPercent, b.Parts?.LeftPercent, elapsed.TotalMinutes, l);
            right.Add(a.Parts?.RightPercent, b.Parts?.RightPercent, elapsed.TotalMinutes, r);
            if (l || r || a.RemainingLevel is not int start || b.RemainingLevel is not int end ||
                end > start || b.Parts?.LeftPercent > a.Parts?.LeftPercent ||
                b.Parts?.RightPercent > a.Parts?.RightPercent)
            {
                run = TimeSpan.Zero;
                continue;
            }
            overall.Add(start, end, elapsed.TotalMinutes, false);
            run += elapsed;
            last = run;
        }
        return new(overall.Value, left.Value, right.Value, last);
    }

    // Require a continuous rise. For earbuds, predict the lower earbud level
    // reaching 100%. Case-only changes cannot predict playback or earbud charge.
    internal static TimeSpan? UntilFull(IReadOnlyList<ChargeSample> samples, DateTimeOffset now)
    {
        if (samples.Count < 3) return null;
        var end = samples[^1];
        if (end.RemainingLevel is not int percent || percent >= 100 || end.Time > now ||
            now - end.Time > TimeSpan.FromMinutes(10)) return null;
        var first = end;
        var rises = 0;
        for (int i = samples.Count-2; i >= 0; i--)
        {
            var p = samples[i];
            if (!Linked(p, first) || !SameParts(p, first) || end.Time - p.Time > TimeSpan.FromHours(4) ||
                p.RemainingLevel is not int level || level > first.RemainingLevel ||
                p.Parts?.LeftPercent > first.Parts?.LeftPercent || p.Parts?.RightPercent > first.Parts?.RightPercent ||
                StopsCharging(first) || StopsCharging(p)) break;
            if (level < first.RemainingLevel) rises++;
            first = p;
        }
        var gain = percent - first.RemainingLevel!.Value;
        var minutes = (end.Time - first.Time).TotalMinutes;
        if (gain < 3 || rises < 2 || minutes < 5) return null;
        var remaining = minutes * (100 - percent) / gain - (now - end.Time).TotalMinutes;
        return remaining >= 1 ? TimeSpan.FromMinutes(Math.Round(remaining)) : null;
    }

    private static bool StopsCharging(ChargeSample sample) =>
        sample.Parts is { } p && (p.LeftPercent < 100 && p.LeftCharging == false ||
                                   p.RightPercent < 100 && p.RightCharging == false);
}
