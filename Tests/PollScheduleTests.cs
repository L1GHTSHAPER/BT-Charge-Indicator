using BTChargeIndicator.Models;
using BTChargeIndicator.Services;
using BTChargeIndicator.Settings;
using System.Text.Json;

internal static class PollScheduleTests
{
    internal static void Run()
    {
        static void Check(bool ok, string step)
        {
            if (!ok) throw new InvalidOperationException(step);
        }
        BluetoothBatteryDevice Device(string id) => new(id, id, 75, true, null, null);
        BluetoothBatteryDevice[] devices = [Device("mouse"), Device("buds"), Device("pad")];
        var settings = new AppSettings();
        settings.Devices["Mouse"] = new() { RefreshIntervalSeconds = 300 };
        settings.Devices["buds"] = new() { RefreshIntervalSeconds = 30 };
        var saved = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        saved.Normalize();
        Check(!saved.HotkeysEnabled && !saved.InstallUpdatesAutomatically, "Opt-in features default off");
        var schedule = new PollSchedule(d => d.Id);
        schedule.Complete(devices, null, 0);
        Check(!schedule.ShouldScan(devices, saved, 29999) && schedule.ShouldScan(devices, saved, 30000),
            "Fast interval wakes scanner");
        for (int i = 1; i <= 10; i++)
        {
            long now = i * 30000;
            var paused = schedule.Deferred(devices, saved, now);
            Check(paused.ContainsKey("mouse") == (i < 10) && !paused.ContainsKey("buds") &&
                paused.ContainsKey("pad") == (i % 2 == 1), "Independent poll deadlines");
            schedule.Complete(devices, paused, now);
        }
        Check(!schedule.ShouldScan(devices, saved, 320000), "No premature scan");
        saved.Devices["buds"].RefreshIntervalSeconds = 300;
        schedule.Invalidate();
        Check(!schedule.ShouldScan(devices, saved, 330000) && schedule.ShouldScan(devices, saved, 360000),
            "Interval changes invalidate the old deadline");
        schedule.Complete([], null, 301000);
        Check(schedule.Deferred(devices, saved, 302000).Count == 0, "Reconnect clears deadlines");
        Check(new DevicePreferences { RefreshIntervalSeconds = -10 }.Interval(60) == 60,
            "Bad interval inherits global value");
        var failure = new[] { devices[1] with { ReadFailed = true }, devices[0] };
        schedule.Complete(failure, null, 400000);
        Check(!schedule.ShouldScan(failure, saved, 407999) && schedule.ShouldScan(failure, saved, 408000),
            "A channel handoff gets one early retry");
        var pausedOthers = schedule.Deferred(failure, saved, 408000);
        Check(pausedOthers.ContainsKey("mouse") && !pausedOthers.ContainsKey("buds"), "Only failed buds retry");
        schedule.Complete(failure, pausedOthers, 408000);
        Check(!schedule.ShouldScan(failure, saved, 416000), "Persistent errors do not loop");
        Console.WriteLine("Polling schedule tests passed.");
    }
}
