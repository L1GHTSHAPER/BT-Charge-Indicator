using BTChargeIndicator.Models;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace BTChargeIndicator.Services;

internal sealed class AirPodsBatteryService : IDisposable
{
    private const ushort AppleCompanyId = 0x004C;
    private const byte ProximityPairingMessageType = 0x07;

    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(10);

    private readonly BluetoothLEAdvertisementWatcher _watcher;
    private readonly AdvertisementCache<AirPodsBatteryReading> _readings = new(CacheLifetime);

    private bool _disposed;

    public AirPodsBatteryService()
    {
        _watcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Passive
        };
        _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(
            new BluetoothLEManufacturerData { CompanyId = AppleCompanyId });
        _watcher.Received += Watcher_Received;
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (enabled)
        {
            EnsureStarted();
            return;
        }

        try
        {
            if (_watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
            {
                _watcher.Stop();
            }
        }
        catch
        {
            // Stopping an already-aborted watcher is harmless for this optional fallback.
        }

        _readings.Clear();
    }

    public async Task<AirPodsBatteryReading?> GetReadingAsync(TimeSpan timeout)
    {
        var cached = GetLatestReading();
        if (cached is not null)
        {
            return cached;
        }

        var completion = new TaskCompletionSource<AirPodsBatteryReading>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void ReadingReceived(AirPodsBatteryReading reading) => completion.TrySetResult(reading);

        ReadingAvailable += ReadingReceived;
        try
        {
            cached = GetLatestReading();
            if (cached is not null)
            {
                return cached;
            }

            EnsureStarted();

            try
            {
                return await completion.Task.WaitAsync(timeout);
            }
            catch (TimeoutException)
            {
                return GetLatestReading();
            }
        }
        finally
        {
            ReadingAvailable -= ReadingReceived;
        }
    }

    internal static AirPodsBatteryReading? ParseAdvertisementPayload(byte[] payload)
    {
        // ManufacturerData.Data starts after Apple's 0x004C company identifier.
        // Battery nibbles are in the first eight bytes of a proximity-pairing message.
        if (payload.Length < 8 || payload[0] != ProximityPairingMessageType)
        {
            return null;
        }

        var isFlipped = (((payload[5] >> 4) & 0x02) == 0);
        var firstPod = DecodeBatteryNibble((payload[6] >> 4) & 0x0F);
        var secondPod = DecodeBatteryNibble(payload[6] & 0x0F);
        var left = isFlipped ? firstPod : secondPod;
        var right = isFlipped ? secondPod : firstPod;
        var chargingCase = DecodeBatteryNibble(payload[7] & 0x0F);

        var lowest = TwsBatteryReading.Minimum(left, right, chargingCase);
        if (lowest is null) return null;

        return new AirPodsBatteryReading(
            ReadModelName(payload[3] & 0x0F),
            lowest.Value,
            left,
            right,
            chargingCase,
            left.HasValue ? (payload[7] & (isFlipped ? 0x20 : 0x10)) != 0 : null,
            right.HasValue ? (payload[7] & (isFlipped ? 0x10 : 0x20)) != 0 : null,
            chargingCase.HasValue ? (payload[7] & 0x40) != 0 : null);
    }

    private event Action<AirPodsBatteryReading>? ReadingAvailable;

    private void EnsureStarted()
    {
        if (_disposed || _watcher.Status is BluetoothLEAdvertisementWatcherStatus.Started or BluetoothLEAdvertisementWatcherStatus.Stopping)
        {
            return;
        }

        try
        {
            _watcher.Start();
        }
        catch
        {
            // Bluetooth may be unavailable or access may be denied. The main scan handles both.
        }
    }

    private void Watcher_Received(
        BluetoothLEAdvertisementWatcher sender,
        BluetoothLEAdvertisementReceivedEventArgs args)
    {
        try
        {
            foreach (var manufacturerData in args.Advertisement.ManufacturerData)
            {
                if (manufacturerData.CompanyId != AppleCompanyId || manufacturerData.Data.Length == 0)
                {
                    continue;
                }

                var payload = new byte[manufacturerData.Data.Length];
                using var reader = DataReader.FromBuffer(manufacturerData.Data);
                reader.ReadBytes(payload);

                var reading = ParseAdvertisementPayload(payload);
                if (reading is null)
                {
                    continue;
                }

                reading = reading with { MeasuredAt = args.Timestamp };
                _readings.Put(args.BluetoothAddress, reading, DateTimeOffset.UtcNow, args.RawSignalStrengthInDBm);

                ReadingAvailable?.Invoke(reading);
            }
        }
        catch
        {
            // Malformed or concurrently removed advertisements are ignored.
        }
    }

    private AirPodsBatteryReading? GetLatestReading() => _readings.Get(DateTimeOffset.UtcNow);

    private static int? DecodeBatteryNibble(int value)
    {
        return value <= 10 ? value * 10 : null;
    }

    private static string ReadModelName(int modelCode)
    {
        return modelCode switch
        {
            0x02 => "AirPods (1st gen)",
            0x0F => "AirPods (2nd gen)",
            0x03 => "AirPods (3rd gen)",
            0x0E => "AirPods Pro",
            0x04 => "AirPods Pro 2",
            0x0A => "AirPods Max",
            _ => "AirPods"
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watcher.Received -= Watcher_Received;

        try
        {
            _watcher.Stop();
        }
        catch
        {
            // The watcher can already be stopped or aborted during shutdown.
        }
    }
}

internal sealed record AirPodsBatteryReading(
    string ModelName,
    int BatteryPercent,
    int? LeftBatteryPercent,
    int? RightBatteryPercent,
    int? CaseBatteryPercent,
    bool? LeftCharging, bool? RightCharging, bool? CaseCharging)
{
    public DateTimeOffset? MeasuredAt { get; init; }
}
