namespace BTChargeIndicator.Models;

internal sealed record TwsBatteryReading(
    int? LeftPercent,
    int? RightPercent,
    int? CasePercent,
    bool? LeftCharging = null,
    bool? RightCharging = null,
    bool? CaseCharging = null)
{
    public DateTimeOffset? MeasuredAt { get; init; }

    public BatteryComponents Components => new(LeftPercent, RightPercent, CasePercent,
        LeftCharging, RightCharging, CaseCharging);

    public int? LowestPercent
    {
        get
        {
            var known = new[] { LeftPercent, RightPercent, CasePercent }
                .OfType<int>()
                .ToArray();
            return known.Length == 0 ? null : known.Min();
        }
    }

    public bool HasKnownLevel => LeftPercent.HasValue || RightPercent.HasValue || CasePercent.HasValue;
}
