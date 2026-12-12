using BTChargeIndicator.Models;
using BTChargeIndicator.Services;

internal static class GamingSessionTests
{
    internal static void Run()
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
        }

        var sessions = new GamingModeSessions(d => d.Id);
        var buds = new BluetoothBatteryDevice("buds", "CMF Buds Pro 2", 56, true, "AABBCCDDEEFF", null);
        var mouse = buds with { Id = "mouse", Name = "Mouse" };
        var retained = buds with { IsConnected = null };
        sessions.Observe(BluetoothAvailability.Available, [buds, mouse]);
        Check(sessions.Find("mouse") is null, "No gaming state for unrelated devices");
        foreach (var unavailable in new[] { BluetoothAvailability.TurnedOff, BluetoothAvailability.NotFound })
        {
            var session = sessions.Find("buds")!;
            using var operation = new CancellationTokenSource();
            session.Operation = operation;
            sessions.Observe(BluetoothAvailability.Available, [retained]);
            Check(sessions.Find("BUDS") == session, "Transient unknown connection keeps gaming session");
            sessions.Observe(unavailable, [retained]);
            Check(sessions.Find("buds") is null && operation.IsCancellationRequested, "End and cancel on radio loss");
            sessions.Observe(BluetoothAvailability.Available, [buds]);
            session.Mode = new(true, true);
            Check(sessions.Find("buds") is { Mode: null, RestoreAttempted: false }, "Ignore late result on reconnect");
        }
        sessions.Observe(BluetoothAvailability.Available, []);
        Check(sessions.Find("buds") is null, "Missing device releases session");
        Console.WriteLine("Gaming session tests passed.");
    }
}
