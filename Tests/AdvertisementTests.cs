using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class AdvertisementTests
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }
        var t = DateTimeOffset.UnixEpoch;
        var cache = new AdvertisementCache<string>(TimeSpan.FromMinutes(2));
        cache.Put(1, "old", t, -10);
        cache.Put(2, "recent", t.AddSeconds(6), -80);
        Check(cache.Get(t.AddSeconds(6)) == "recent", "Only the latest five seconds compete");
        cache.Put(3, "strong", t.AddSeconds(7), -40);
        Check(cache.Get(t.AddSeconds(7)) == "strong" && cache.Get(t.AddSeconds(7), 2) == "recent",
            "Address match wins over stronger signals");
        cache.Put(4, "newer", t.AddSeconds(8), -40);
        Check(cache.Get(t.AddSeconds(8)) == "newer", "Recency breaks ties");
        cache.Remove(4);
        Check(cache.Get(t.AddSeconds(8), 4) is null, "Hide packet evicts only its address");
        Check(cache.Get(t.AddSeconds(120), 1) == "old" && cache.Get(t.AddSeconds(121), 1) is null,
            "Exact match obeys inclusive expiry");
        Check(cache.Get(t.AddMinutes(3)) is null, "No expired fallback");
        for (ulong i = 1; i <= 65; i++) cache.Put(i, "reading", t.AddSeconds(i), -10);
        Check(cache.Get(t.AddSeconds(65), 1) is null && cache.Get(t.AddSeconds(65), 2) == "reading",
            "The 65th address evicts the oldest entry");
        cache.Clear();
        Check(cache.Get(t.AddSeconds(65)) is null, "Watcher stopped");

        BluetoothBatteryDevice Buds(string id, string? address) =>
            new(id, "Buds", null, true, address, null);
        var first = Buds("a", "addr1");
        var second = Buds("b", "addr2");
        var third = Buds("c", null);
        FastPairBatteryReading? Lookup(string? address) => address switch
        {
            "addr1" => new(new(53, 76, 25) { MeasuredAt = t }, true),
            "addr2" => new(new(95, 84, null) { MeasuredAt = t.AddSeconds(1) }, true),
            null => new(new(18, null, null), true),
            _ => null
        };
        var both = BluetoothBatteryService.ApplyFastPairBatteryReadings([first, second, third], Lookup);
        Check(both[0].BatteryPercent == 25 && both[0].MeasuredAt == t &&
              both[1].BatteryPercent == 84 && both[1].MeasuredAt == t.AddSeconds(1) &&
              both[2] == third, "Apply every exact match, never broadcast one reading to several devices");
        var other = first with { Components = new(60, 40, 80) };
        Check(BluetoothBatteryService.ApplyFastPairBatteryReadings([other, third], Lookup)[1] == third,
            "An already-resolved pair may be advertising the unknown packet");
        Check(BluetoothBatteryService.ApplyFastPairBatteryReadings([first with { IsConnected = false }, third], Lookup)[1] == third,
            "A second paired device rules out addressless fallback");
        Check(BluetoothBatteryService.ApplyFastPairBatteryReadings([third], Lookup)[0].BatteryPercent == 18,
            "Single-device fallback remains available");
        Check(BluetoothBatteryService.ApplyFastPairBatteryReadings([first], _ => new(new(38, 93, null), false))[0] == first,
            "Hidden packet is not a measurement");
        Check(TwsBatteryReading.Minimum(null, null, null) is null &&
            TwsBatteryReading.Minimum(7, 0, null) == 0, "Missing levels differ from zero");
        Console.WriteLine("Advertisement cache and multi-device Fast Pair tests passed.");
    }
}
