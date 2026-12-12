using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class FullChargeTests
{
    public static void Run()
    {
        var tracker = new FullChargeTracker();
        var sample = new BluetoothBatteryDevice("id", "Mouse", 90, true, null, null)
        {
            BatterySource = BatteryReadingSource.BluetoothGatt,
            MeasuredAt = DateTimeOffset.UnixEpoch
        };
        var full = sample with { BatteryPercent = 100 };
        void Read(BluetoothBatteryDevice d, bool current = true, bool fresh = true) =>
            tracker.Observe("key", d, current, fresh);
        void Expect(ChargedPart expected, string scenario)
        {
            if (tracker.Take("KEY") != expected) throw new InvalidOperationException(scenario);
        }

        Read(full);
        Expect(ChargedPart.None, "Quiet startup at 100%");
        Read(sample);
        Read(full);
        Read(full, fresh: false);
        Expect(ChargedPart.Device, "Deferred completion survives a repeated current reading");
        Read(full);
        Expect(ChargedPart.None, "One notification per transition");
        Read(sample);
        Read(full);
        Read(sample);
        Expect(ChargedPart.None, "A drop cancels a deferred alert");
        Read(full, current: false, fresh: false);
        Read(full);
        Expect(ChargedPart.None, "Stale measurements cannot trigger alerts");
        Read(sample);
        Read(full with { ReadFailed = true }, false, false);
        Read(full);
        Expect(ChargedPart.None, "Read failure resets baseline");
        Read(sample);
        Read(sample with { IsConnected = false });
        Read(full);
        Expect(ChargedPart.None, "No cross-connection transition");
        Read(sample);
        tracker.Retain([]);
        Read(full);
        Expect(ChargedPart.None, "A missing device cannot trigger a notification on return");
        Read(sample);
        tracker.Clear();
        Read(full);
        Expect(ChargedPart.None, "New session starts quietly");
        Read(sample);
        Read(full with { BatterySource = BatteryReadingSource.DualSenseHid });
        Expect(ChargedPart.None, "Source changes do not count as charging");

        var hfp = sample with { MeasuredAt = null, BatterySource = BatteryReadingSource.BluetoothHfp };
        Read(hfp, false, false);
        Read(hfp with { BatteryPercent = 100 });
        Expect(ChargedPart.Device, "A live HFP change from the undated baseline");
        Read(sample with { Components = new(99, 93, 50) });
        Read(sample with { Components = new(100, 100, 50) });
        Expect(ChargedPart.Left | ChargedPart.Right, "Buds complete independently of case");
        Read(sample with { Components = new(null, 100, 100) });
        Expect(ChargedPart.Case, "Case completes independently of buds");
        Read(full with { Components = new(100, 100, null) });
        Expect(ChargedPart.None, "A newly visible component is not a transition");
        Console.WriteLine("Full charge notification tests passed.");
    }
}
