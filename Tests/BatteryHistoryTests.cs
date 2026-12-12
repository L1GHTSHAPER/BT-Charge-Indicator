using System.Text.Json;
using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;

internal static class BatteryHistoryTests
{
    public static void Run()
    {
        var history = new BatteryHistory();
        var t = DateTimeOffset.UnixEpoch;
        BluetoothBatteryDevice Sample(string id, int? value, BatteryReadingSource source) =>
            new(id, "PRIVATE-NAME", value, true, "AA:BB:CC:DD:EE:FF", Guid.NewGuid())
            { BatterySource = source, MeasuredAt = t };
        var a = Sample("a", 62, BatteryReadingSource.BluetoothGatt);
        var b = Sample("b", 35, BatteryReadingSource.DualSenseHid);
        var devices = new[] { a, b };
        BluetoothBatteryDevice? Pick(string? key = null) => BatteryHistory.Select(
            devices.Where(d => history.IsCurrent(d.Id, t)), key, d => d.Id);
        history.Observe("a", a, t);
        history.Observe("b", b, t);
        Check(Pick() == b, "62/35 minimum");
        history.Observe("b", b with { IsConnected = false }, t);
        Check(Pick() == a && Pick("b") is null, "Disconnect minimum and selected device");
        history.Observe("a", a with { IsConnected = false }, t);
        Check(Pick() is null, "Disconnect both");
        var later = t.AddSeconds(5);
        history.Observe("b", b, later);
        Check(!history.IsCurrent("b", later), "Reconnect before a new sample");
        history.Observe("b", b with { MeasuredAt = later }, later);
        Check(history.IsCurrent("b", later), "New report after reconnect");
        foreach (var transition in new[] { "resume", "radio on" })
        {
            history.EndSessions();
            later = later.AddSeconds(1);
            history.Observe("b", b, later);
            Check(!history.IsCurrent("b", later), transition + " rejects cache");
            history.Observe("b", b with { MeasuredAt = later }, later);
            Check(history.IsCurrent("b", later), transition + " accepts new report");
        }
        foreach (var (source, ttl) in new[] {
            (BatteryReadingSource.NothingRfcomm, 75), (BatteryReadingSource.GoogleFastPairAdvertisement, 120),
            (BatteryReadingSource.AirPodsAdvertisement, 600), (BatteryReadingSource.BluetoothGatt, 300) })
        {
            var sample = Sample("ttl", 12, source);
            history.Observe("ttl", sample, t);
            var window = new BatteryHistory();
            window.Observe("ttl", sample, t);
            var end = t.AddSeconds(ttl);
            Check(window.NextTransition(t) == end.AddTicks(1) && window.NextTransition(end) == end.AddTicks(1)
                && window.NextTransition(end.AddTicks(1)) == DateTimeOffset.MaxValue, "Next expiry " + source);
            window.EndSessions();
            Check(window.NextTransition(t) == DateTimeOffset.MaxValue, "Ended sessions never trigger a redraw");
            Check(history.IsCurrent("ttl", t.AddSeconds(ttl)), "Freshness inclusive boundary " + source);
            var replay = history.Observe("ttl", sample, t.AddSeconds(ttl + 1));
            Check(replay.MeasuredAt == t && !history.IsCurrent("ttl", t.AddSeconds(ttl + 1)), "Cache TTL " + source);
        }
        var polls = 0;
        var service = new NothingBatteryService((_, _, _) =>
            Task.FromResult<TwsBatteryReading?>(new TwsBatteryReading(++polls, null, null)));
        TwsBatteryReading? Read(bool force) => service.ReadWithStatusAsync("AABBCCDDEEFF",
            TimeSpan.FromSeconds(1), force).GetAwaiter().GetResult().Reading;
        var initial = Read(true);
        Check(initial?.LeftPercent == 1 && Read(false) == initial && polls == 1,
            "Event burst reuses original time and charge");
        Check(Read(true)?.LeftPercent == 2 && polls == 2, "Scheduled poll bypasses the burst cache");
        var buds = Sample("buds", 12, BatteryReadingSource.NothingRfcomm);
        history.Observe("buds", buds, t);
        Check(!NothingBatteryService.CanReuse(t, t.AddSeconds(60)) &&
            history.IsCurrent("buds", t.AddSeconds(60)), "Refresh due before display expires");
        history.Observe("buds", buds with { ReadFailed = true }, t.AddSeconds(61));
        Check(!history.IsCurrent("buds", t.AddSeconds(61)), "Failed poll cancels grace period");
        var profile = JsonSerializer.Deserialize<AppSettings>(
            """{"SelectedTrayDevice":"buds","TraySelectionMissing":true}""")!;
        Check(!profile.IsPreferred("other") && profile.IsPreferred("BUDS"),
            "Returning device regains priority even with the legacy missing flag");
        var prop = Sample("p", 40, BatteryReadingSource.BluetoothHfp) with { MeasuredAt = null };
        history.Observe("p", prop, t);
        Check(!history.IsCurrent("p", t), "Undated baseline");
        prop = prop with { BatteryPercent = 39 };
        history.Observe("p", prop, later);
        Check(history.IsCurrent("p", later), "Changed Windows property");
        Check(history.Observe("p", prop, later.AddMinutes(1)).MeasuredAt == later, "Repeated property");
        foreach (var failed in new[] { true, false })
        {
            var result = history.Observe("p", prop with { BatteryPercent = null, ReadFailed = failed }, later);
            Check(result.MeasuredAt == later && result.BatteryPercent == 39 && result.ReadFailed == failed &&
                !history.IsCurrent("p", later), "Error and missing data retain last success");
        }
        history.ForgetMissing([]);
        Check(!history.IsCurrent("b", later), "Unpaired device");
        history.Restore("a", a);
        history.Observe("a", a with { BatteryPercent = null, MeasuredAt = null }, later);
        Check(!history.IsCurrent("a", later), "Persisted reading after restart stays stale");
        foreach (var source in new[] { BatteryReadingSource.BluetoothHfp, BatteryReadingSource.WindowsDeviceProperty })
        {
            var stable = Sample("stable", 62, source) with { MeasuredAt = null };
            var baseline = new BatteryHistory();
            for (var scan = 0; scan < 5; scan++)
            {
                if (scan == 2 || scan == 3) baseline.EndSessions(); // resume and radio on
                if (scan == 4) baseline.EndSession("stable", later);
                var observed = baseline.Observe("stable", stable, later.AddMinutes(scan));
                Check(observed.BatteryPercent == 62 && observed.MeasuredAt is null &&
                    !baseline.IsCurrent("stable", later.AddMinutes(scan)), "Stable undated 62% " + source);
            }
        }
        var charge45 = a with { BatteryPercent = 45 };
        var override50 = new DevicePreferences { LowBatteryThreshold = 50 };
        var lowIcon = TrayReading.For(charge45, true, override50, 20);
        var inheritedIcon = TrayReading.For(charge45, true, new DevicePreferences(), 20);
        Check(lowIcon.Threshold == 50 && inheritedIcon.Threshold == 20 && lowIcon != inheritedIcon,
            "45% uses device threshold and invalidates the rendered icon when it changes");
        Check(lowIcon != TrayReading.For(charge45 with { Id = "other" }, true, override50, 20),
            "Device swap at equal charge invalidates the rendered icon");
        Check(!TrayReading.For(charge45, false, override50, 20).Current &&
            TrayReading.For(null, false, null, 20).Device is null, "Stale and empty icon states");

        VerifyGattScans(a with { BatterySource = BatteryReadingSource.WindowsDeviceProperty, MeasuredAt = null }, t)
            .GetAwaiter().GetResult();
        var old = JsonSerializer.Deserialize<AppSettings>(
            """{"Language":1,"LowBatteryThreshold":15,"IconStyle":8,"Devices":{"H":{"CustomName":"Mine","IsHidden":true,"IncludeInTrayIcon":false}}}""")!;
        old.Normalize();
        Check(old.SelectedTrayDevice is null && old.Language == AppLanguage.Russian && old.LowBatteryThreshold == 15 &&
            old.IconStyle == TrayIconStyle.Gradient && old.Devices["h"] is { CustomName: "Mine", IsHidden: true,
                IncludeInTrayIcon: false }, "1.8 settings migration");
        Check(!old.SeparateTrayIcons && old.TrayDeviceKeys.Count == 0, "Existing profiles use one icon");
        old.SeparateTrayIcons = true;
        old.TrayDeviceKeys = ["a", "A", "b", "c", "d"];
        old.Normalize();
        var savedIcons = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!;
        Check(savedIcons.SeparateTrayIcons && savedIcons.TrayDeviceKeys.SequenceEqual(new[] { "a", "b", "c" }),
            "Three distinct selected icons persist");
        var prefs = old.Devices["h"];
        Check(prefs.LowBatteryThreshold is null && prefs.ShouldWarn(15, true, 15) &&
            !prefs.ShouldWarn(16, true, 15), "Legacy profiles inherit the global threshold");
        prefs.LowBatteryThreshold = 30;
        Check(prefs.ShouldWarn(30, true, 10) && !prefs.ShouldWarn(2, false, 50), "Override requires fresh sample");
        Check(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!.Devices["H"].LowBatteryThreshold == 30,
            "Device threshold survives restart");
        prefs.LowBatteryNotifications = false;
        Check(!prefs.ShouldWarn(2, true, 50), "Disabled device remains quiet");
        old.SelectedTrayDevice = "a";
        Check(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(old))!.SelectedTrayDevice == "a",
            "Selected key survives restart");

        var adapter = DiagnosticReport.ProductCode([@"USB\VID_1234&PID_ABCD\PRIVATE-SERIAL"]);
        var report = DiagnosticReport.Build(a, adapter, "Current", "Connected",
            "{0} {1} {2} {3} {4} {5} {6} {7} {8}", "unknown");
        Check(adapter == "1234:ABCD" && report.Contains("62%") && !report.Contains(a.Address!) &&
            !report.Contains(a.ContainerId.ToString()!) && !report.Contains("PRIVATE"), "Redacted diagnostics");
    }

    private static async Task VerifyGattScans(BluetoothBatteryDevice snapshot, DateTimeOffset start)
    {
        var probes = new GattProbeHistory();
        var history = new BatteryHistory();
        var reads = 0;
        var clock = start;
        Task<BluetoothBatteryDevice> Measure(BluetoothBatteryDevice device)
        {
            reads++;
            return Task.FromResult(device with { BatterySource = BatteryReadingSource.BluetoothGatt,
                MeasuredAt = clock, BatteryPercent = 45 });
        }
        async Task<BluetoothBatteryDevice> Scan(int seconds, bool discover)
        {
            clock = start.AddSeconds(seconds);
            var result = await probes.ReadAsync(snapshot, discover, clock, Measure);
            return history.Observe(snapshot.Id, result, clock);
        }
        await Scan(0, true); // connection event
        Check((await Scan(1, false)).MeasuredAt == start && reads == 1 && history.IsCurrent(snapshot.Id, clock),
            "Rapid regular scan retains GATT measurement without advancing its time");
        Check((await Scan(30, false)).MeasuredAt == clock && reads == 2 && history.IsCurrent(snapshot.Id, clock),
            "Scheduled scan remeasures discovered GATT despite Windows property");
        Check((await Scan(36, true)).MeasuredAt == clock && reads == 3, "Manual scan obtains a new GATT value");
        history.EndSessions();
        await Scan(37, false);
        Check(!history.IsCurrent(snapshot.Id, clock), "Burst cache cannot cross a session boundary");
        probes.Retain([]);
        await Scan(38, false);
        Check(!history.IsCurrent(snapshot.Id, clock) && reads == 3, "Disconnected device loses discovery state");
        await Scan(39, true);
        Check(history.IsCurrent(snapshot.Id, clock) && reads == 4, "Reconnect requires a new measurement");
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(scenario);
    }
}
