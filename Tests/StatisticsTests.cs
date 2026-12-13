using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class StatisticsTests
{
    public static void Run()
    {
        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
        }
        var t = DateTimeOffset.UnixEpoch;
        ChargeSample S(int minute, int l, int r, bool charging = false, bool start = false) =>
            new(t.AddMinutes(minute), 1, BatteryReadingSource.NothingRfcomm,
                new(l, r, 1, charging, charging), start);
        var result = BatteryStats.Calculate([S(0, 90, 88), S(30, 80, 83), S(60, 70, 78)]);
        Check(result.Left == 20 && result.Right == 10 && result.Drain == 18 &&
              result.LastRun == TimeSpan.FromHours(1), "Weighted earbud rates exclude the case");
        var split = BatteryStats.Calculate([S(0, 90, 90), S(30, 80, 80), S(50, 50, 50, start:true),
            S(60, 45, 45), S(65, 60, 60, true)]);
        Check(split.Drain == 22.5 && split.LastRun == TimeSpan.FromMinutes(10), "No gap or charging time in usage");
        Check(BatteryStats.Calculate([S(0, 90, 90), S(61, 50, 50)]).Drain is null, "Exclude silent gaps");
        ChargeSample[] charging = [S(0,40,45,true), S(5,50,55,true), S(10,60,65,true)];
        Check(BatteryStats.UntilFull(charging, t.AddMinutes(10)) == TimeSpan.FromMinutes(20), "Time to full");
        Check(BatteryStats.UntilFull(charging, t.AddMinutes(21)) is null &&
              BatteryStats.Calculate(charging).Drain is null, "No stale charge estimate or negative drain");
        Check(BatteryStats.UntilFull([S(0,40,45,true),S(5,50,55,true),S(10,60,65)],t.AddMinutes(10)) is null,
            "Stopped charging cancels ETA");
        Check(BatteryStats.UntilFull([S(0,40,45,true),S(5,50,55,true),S(10,60,65,true,true)],t.AddMinutes(10)) is null,
            "No estimate across sessions");
        Console.WriteLine("Charge ETA, run length and discharge rate tests passed.");
    }
}
