using BTChargeIndicator.Services;
using BTChargeIndicator.Models;

internal static class CmfHandoffTests
{
    public static async Task RunAsync()
    {
        if (NothingBatteryService.BatteryPriority(new("AEAC4A03-DFF5-498F-843A-34487CF133EB")) >=
            NothingBatteryService.BatteryPriority(new("DF21FE2C-2515-4FDB-8886-F12C4D67927C")))
            throw new InvalidOperationException("CMF control channel must take precedence");

        var calls = 0;
        async Task<TwsBatteryReading?> Read(int index, CancellationToken token)
        {
            calls++;
            if (index == 0) await Task.Delay(Timeout.Infinite, token);
            var packet = NothingBatteryService.BuildFrame(0x4007, [3, 2, 0xA3, 3, 30, 4, 75], 1);
            return NothingBatteryService.ParseIncoming(new List<byte>(packet)).Battery;
        }
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var result = await NothingBatteryService.ReadChannelsAsync(2, TimeSpan.FromMilliseconds(100), limit.Token, Read);
        if (calls != 2 || result is not { LeftCharging: true, LeftPercent: 35, RightPercent: 30, CasePercent: 75 })
            throw new InvalidOperationException("Recover from a silent channel with one earbud docked");
        var count = 0;
        var service = new NothingBatteryService((_, _, _) => ++count switch
        {
            1 => Task.FromResult<TwsBatteryReading?>(result),
            2 => throw new IOException(),
            _ => Task.FromResult<TwsBatteryReading?>(new(null, 28, 74))
        });
        async Task<(TwsBatteryReading? Reading, bool Failed)> Poll() =>
            await service.ReadWithStatusAsync("AABBCCDDEEFF", TimeSpan.FromSeconds(1), true);
        var first = await Poll();
        var failed = await Poll();
        var recovered = await Poll();
        if (first.Failed || !failed.Failed || failed.Reading != null ||
            recovered.Reading is not { LeftPercent: null, RightPercent: 28, CasePercent: 74 })
            throw new InvalidOperationException("New one-sided reading must not retain old components");
        Console.WriteLine("CMF channel fallback and single-earbud recovery passed.");
    }
}
