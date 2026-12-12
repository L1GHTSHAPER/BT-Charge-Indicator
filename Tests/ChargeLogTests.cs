using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class ChargeLogTests
{
    public static void Run()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        var now = DateTimeOffset.UtcNow;
        var file = Path.Combine(Path.GetTempPath(), $"bt-charge-{Guid.NewGuid():N}.json");
        var log = new ChargeLog(file);
        BluetoothBatteryDevice Sample(int ago, int level) =>
            new("a", "Test", level, true, null, null)
            {
                Attempt = ReadingAttempt.Success, MeasuredAt = now.AddMinutes(-ago),
                BatterySource = BatteryReadingSource.BluetoothGatt
            };
        try
        {
            var archive = new ChargeLog(file);
            for (int i=5000; i>0; i--) archive.Record("archive", Sample(i * 25, 75), now);
            archive.Save(now);
            var migrated = new ChargeLog(file);
            Check(migrated.Samples("archive").Count == 5000, "90-day archive no longer truncated at 4096 samples");
            Check(migrated.TryClear("archive"), "Archive remains clearable");
            log.Record("a", Sample(35,95) with { Attempt = ReadingAttempt.Cached }, now);
            log.Record("a", Sample(33,91) with { ReadFailed = true }, now);
            log.Record("a", Sample(31,90) with { LastKnownOnly = true }, now);
            Check(log.Samples("a").Count == 0, "No cached or failed observations in chart");
            log.Record("a",Sample(30,90),now);
            log.Record("a",Sample(29,90),now);
            log.Record("a",Sample(15,85),now);
            Check(log.Estimate("a",now) is null && log.Samples("a").Count == 2, "Sparse measurements");
            log.Record("a",Sample(0,80),now);
            Check(log.Estimate("a",now) == TimeSpan.FromHours(4), "Discharge slope");
            Check(log.Estimate("a",now.AddMinutes(11)) is null, "No forecast after readings stop");
            log.Save(now);
            var restored = new ChargeLog(file);
            Check(restored.Samples("A").Count == 3 && restored.Estimate("a", now) is null, "Persistence without stale forecast");
            restored.Save(now.AddDays(89));
            Check(restored.Samples("a").Count == 3, "Older readings retained across the 30-day range");
            restored.Save(now.AddDays(91));
            Check(restored.Samples("a").Count == 0, "Ninety-day retention");
            log.Record("a",Sample(0,81) with { MeasuredAt = now.AddMinutes(1) },now.AddMinutes(1));
            Check(log.Estimate("a",now.AddMinutes(1)) is null, "Rising charge resets slope");
            foreach (var age in new[] { 30, 15, 0 })
                log.Record("buds", Sample(age,10) with { Components = new(85, 80 + age/3, 10) },now);
            Check(log.Estimate("buds",now) is null, "One distinct drop is insufficient");
            foreach (var age in new[] { 30, 15, 0 })
                log.Record("headset", Sample(age,10) with { Components = new(98, 80 + age/3, 10) },now);
            Check(log.Estimate("headset",now) == TimeSpan.FromHours(4), "Case does not predict listening time");
            log.Record("headset", Sample(0,10) with { MeasuredAt = now.AddMinutes(1),
                Components = new(98,80,10,true,false,false) }, now.AddMinutes(1));
            Check(log.Estimate("headset",now.AddMinutes(1)) is null, "Charging pauses prediction");
            using var csv = new StringWriter();
            HistoryCsv.Write(csv, log.Samples("headset").TakeLast(1));
            var lines = csv.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Length == 2 && lines[1].EndsWith("Z,10,98,80,10,True,False,False,BluetoothGatt,False")
                && !lines[1].Contains("headset"), "CSV uses UTC, component flags and no device key");
            Check(log.TryClear("BUDS") && log.Samples("buds").Count == 0, "Clear only selected series");
            var reloaded = new ChargeLog(file);
            Check(!reloaded.Keys.Contains("buds") && reloaded.Samples("a").Count > 0,
                "Clear persists without losing other devices");
            log.Record("buds", Sample(0,45), now);
            Check(log.Samples("buds").Single().Start, "New reading starts a session after clearing");
            log.EndAll();
            log.Record("headset", Sample(-3,10) with { Components = new(98,78,10) },now.AddMinutes(3));
            Check(log.Samples("headset")[^1].Start && log.Estimate("headset",now.AddMinutes(3)) is null, "Reconnect gap");
        }
        finally { File.Delete(file); }

        var fast = FastPairBatteryService.ParseServiceData([0x2C,0xFE,0,0xAA,0xBB,0x33,0xD7,0x41,0xFF]);
        Check(fast?.Battery.Components is { LeftCharging: true, RightCharging: false, CaseCharging: null },
            "Fast Pair independent charging flags and invalid case");
        var cmf = NothingBatteryService.ParseIncoming(new List<byte>(NothingBatteryService.BuildFrame(
            0x4007, [3,2,45,3,0xB2,4,0xDB], 1)));
        Check(cmf.Battery?.Components is { LeftCharging: false, RightCharging: true, RightPercent: 50, CaseCharging: true, CasePercent: 91 },
            "Nothing charging bits preserve percentages");
        var airPods = AirPodsBatteryService.ParseAdvertisementPayload([7,0,0,0,0,0x20,0x85,0x53]);
        var flipped = AirPodsBatteryService.ParseAdvertisementPayload([7,0,0,0,0,0,0x85,0x1F]);
        Check(airPods is { LeftCharging: true, RightCharging: false, CaseCharging: true } &&
            flipped is { LeftCharging: false, RightCharging: true, CaseCharging: null }, "AirPods charging flags follow orientation");
        Console.WriteLine("Charge history, estimates and TWS charging tests passed.");
    }
}
