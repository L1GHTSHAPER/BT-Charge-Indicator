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

    public int? LowestPercent => Minimum(LeftPercent, RightPercent, CasePercent);

    internal static int? Minimum(int? left, int? right, int? chargingCase)
    {
        var lowest = left;
        if (right.HasValue && (lowest is null || right < lowest)) lowest = right;
        if (chargingCase.HasValue && (lowest is null || chargingCase < lowest)) lowest = chargingCase;
        return lowest;
    }

    public bool HasKnownLevel => LeftPercent.HasValue || RightPercent.HasValue || CasePercent.HasValue;
}
