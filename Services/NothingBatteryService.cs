using System.Buffers.Binary;
using System.Collections.Concurrent;
using BTChargeIndicator.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace BTChargeIndicator.Services;

/// <summary>
/// Reads component battery levels from Nothing and CMF earbuds over their
/// RFCOMM companion-app protocol. The protocol is shared across several Nothing
/// and CMF generations; unsupported firmware simply times out and falls back to
/// the regular Windows battery value.
/// </summary>
internal sealed class NothingBatteryService
{
    private const byte StartOfFrame = 0x55;
    private const ushort HostControlWithCrc = 0x0160;
    private const ushort GetProtocolVersion = 0xC001;
    private const ushort SetActivated = 0xF001;
    private const ushort GetBattery = 0xC007;
    private const ushort BatteryEvent = 0xE001;

    private static readonly Guid PreferredServiceUuid = new("DF21FE2C-2515-4FDB-8886-F12C4D67927C");
    // CMF Buds Pro 2 answers framed battery queries on its control channel.
    private static readonly Guid ControlServiceUuid = new("AEAC4A03-DFF5-498F-843A-34487CF133EB");
    private static readonly Guid SerialPortUuid = RfcommServiceId.SerialPort.Uuid;
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(45);

    private readonly Func<ulong, TimeSpan, CancellationToken, Task<TwsBatteryReading?>> _read;

    internal NothingBatteryService(Func<ulong, TimeSpan, CancellationToken, Task<TwsBatteryReading?>>? read = null)
    {
        _read = read ?? ReadFromDeviceAsync;
    }

    private readonly object _syncRoot = new();
    private readonly Dictionary<ulong, CachedReading> _cache = [];
    // Battery scans and companion controls share one RFCOMM session per device.
    private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _deviceLocks = new();

    public async Task<TwsBatteryReading?> GetReadingAsync(
        string? bluetoothAddress,
        TimeSpan timeout)
    {
        var attempt = await ReadWithStatusAsync(bluetoothAddress, timeout);
        return attempt.Reading;
    }

    public async Task<(TwsBatteryReading? Reading, bool Failed)> ReadWithStatusAsync(
        string? bluetoothAddress, TimeSpan timeout, bool forceRefresh = false)
    {
        if (!TryParseAddress(bluetoothAddress, out var address))
        {
            return (null, false);
        }

        lock (_syncRoot)
        {
            if (forceRefresh) _cache.Remove(address);
            if (_cache.TryGetValue(address, out var cached) &&
                CanReuse(cached.Timestamp, DateTimeOffset.UtcNow))
            {
                return (cached.Reading, false);
            }
        }

        using var cancellation = new CancellationTokenSource(timeout);
        var deviceLock = _deviceLocks.GetOrAdd(address, _ => new SemaphoreSlim(1, 1));
        var acquired = false;
        try
        {
            await deviceLock.WaitAsync(cancellation.Token);
            acquired = true;
            var reading = await _read(address, timeout, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (reading is not null)
            {
                lock (_syncRoot)
                {
                    reading = reading with { MeasuredAt = DateTimeOffset.UtcNow };
                    _cache[address] = new CachedReading(reading, DateTimeOffset.UtcNow);
                }
            }

            return (reading, false);
        }
        catch
        {
            return (null, true);
        }
        finally
        {
            if (acquired) deviceLock.Release();
        }
    }

    private static async Task<TwsBatteryReading?> ReadFromDeviceAsync(
        ulong address,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var device = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask(cancellationToken);
        if (device is null)
        {
            return null;
        }

        var result = await device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellationToken);
        try
        {
            if (result.Error != BluetoothError.Success) throw new IOException();
            var services = result.Services
                .Where(service => IsCandidateService(service.ServiceId.Uuid))
                .OrderBy(service => BatteryPriority(service.ServiceId.Uuid))
                .ToArray();
            return await ReadChannelsAsync(services.Length, timeout, cancellationToken,
                (index, token) => TryReadServiceAsync(services[index], timeout, token));
        }
        finally
        {
            foreach (var service in result.Services) service.Dispose();
        }
    }

    internal static int BatteryPriority(Guid uuid) => uuid == ControlServiceUuid ? -1 : ServicePriority(uuid);

    internal static async Task<TwsBatteryReading?> ReadChannelsAsync(int count, TimeSpan timeout,
        CancellationToken cancellationToken, Func<int, CancellationToken, Task<TwsBatteryReading?>> read)
    {
        // Reserve time for a second endpoint if the current one accepts the
        // connection but stops replying when one earbud docks.
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (i + 1 < count) attempt.CancelAfter(timeout / 2);
            try
            {
                var reading = await read(i, attempt.Token);
                cancellationToken.ThrowIfCancellationRequested();
                if (reading?.HasKnownLevel == true) return reading;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested && i + 1 < count)
            {
                // Dispose the first session before trying the next one.
            }
        }
        if (count > 0) throw new IOException("No battery report from any RFCOMM channel.");
        return null;
    }

    private static bool IsCandidateService(Guid uuid)
    {
        if (uuid == PreferredServiceUuid || uuid == SerialPortUuid)
        {
            return true;
        }

        // Vendor-specific RFCOMM services are also tried for product generations
        // that do not expose the common BES service UUID. Explicitly skip BESOTA.
        var text = uuid.ToString("D");
        return !text.Equals("66666666-6666-6666-6666-666666666666", StringComparison.OrdinalIgnoreCase) &&
               !text.EndsWith("-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase);
    }

    private static int ServicePriority(Guid uuid)
    {
        if (uuid == PreferredServiceUuid)
        {
            return 0;
        }

        if (uuid == SerialPortUuid)
        {
            return 1;
        }

        return 2;
    }

    private static async Task<TwsBatteryReading?> TryReadServiceAsync(
        RfcommDeviceService service,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var socket = new StreamSocket();
        var connectTimeout = TimeSpan.FromMilliseconds(Math.Min(timeout.TotalMilliseconds, 1500));
        await socket.ConnectAsync(
                service.ConnectionHostName,
                service.ConnectionServiceName,
                SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication)
            .AsTask(cancellationToken)
            .WaitAsync(connectTimeout);

        using var writer = new DataWriter(socket.OutputStream);
        using var reader = new DataReader(socket.InputStream)
        {
            InputStreamOptions = InputStreamOptions.Partial
        };

        byte sequence = 1;
        var probe = BuildFrame(GetProtocolVersion, [], sequence++);
        var legacyProbe = new byte[] { 0x02, 0x03, 0x00, 0x00 };
        var framed = service.ServiceId.Uuid == ControlServiceUuid;
        writer.WriteBytes(framed ? probe : probe.Concat(legacyProbe).ToArray());
        await writer.StoreAsync().AsTask(cancellationToken).WaitAsync(TimeSpan.FromSeconds(1));

        var buffer = new List<byte>();
        var started = DateTimeOffset.UtcNow;
        var deadline = started + timeout;
        var activationSent = false;
        var batteryQuerySent = false;
        var activationSentAt = DateTimeOffset.MinValue;
        Task<uint>? pendingRead = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero) break;
            var readWindow = remaining < TimeSpan.FromMilliseconds(500)
                ? remaining
                : TimeSpan.FromMilliseconds(500);

            try
            {
                // Keep the same read across timer ticks; issuing another LoadAsync
                // while the first is pending causes an illegal concurrent read.
                pendingRead ??= reader.LoadAsync(256).AsTask(cancellationToken);
                var loaded = await pendingRead.WaitAsync(readWindow, cancellationToken);
                pendingRead = null;
                if (loaded == 0) return null; // The remote end closed during a handoff.
                var bytes = new byte[loaded];
                reader.ReadBytes(bytes);
                buffer.AddRange(bytes);
            }
            catch (TimeoutException)
            {
                // Use the timeout tick to send a battery fallback after activation.
            }

            var parsed = ParseIncoming(buffer);
            if (parsed.Battery is not null)
            {
                return parsed.Battery;
            }

            if (parsed.ProtocolVersionReceived && !activationSent)
            {
                writer.WriteBytes(BuildFrame(SetActivated, [], sequence++));
                await writer.StoreAsync().AsTask(cancellationToken).WaitAsync(TimeSpan.FromSeconds(1));
                activationSent = true;
                activationSentAt = DateTimeOffset.UtcNow;
            }

            if (!batteryQuerySent &&
                (parsed.ActivationAcknowledged ||
                 activationSent && DateTimeOffset.UtcNow - activationSentAt >= TimeSpan.FromMilliseconds(700) ||
                 framed && !activationSent && DateTimeOffset.UtcNow - started >= TimeSpan.FromMilliseconds(600)))
            {
                writer.WriteBytes(BuildFrame(GetBattery, [], sequence++));
                await writer.StoreAsync().AsTask(cancellationToken).WaitAsync(TimeSpan.FromSeconds(1));
                batteryQuerySent = true;
            }

        }

        return null;
    }

    public async Task<GamingModeResult> GetLowLatencyModeAsync(
        string? bluetoothAddress,
        bool? requestedMode,
        CancellationToken cancellationToken = default,
        Action<string>? trace = null)
    {
        if (!TryParseAddress(bluetoothAddress, out var address)) return new(null, false);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(8));
        var deviceLock = _deviceLocks.GetOrAdd(address, _ => new SemaphoreSlim(1, 1));
        var acquired = false;
        try
        {
            await deviceLock.WaitAsync(cancellation.Token);
            acquired = true;
            using var device = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask(cancellation.Token);
            if (device is null || device.ConnectionStatus != BluetoothConnectionStatus.Connected)
                return new(null, false);
            var services = await device.GetRfcommServicesAsync(BluetoothCacheMode.Uncached).AsTask(cancellation.Token);
            try
            {
                if (services.Error != BluetoothError.Success) return new(null, false);
                foreach (var service in services.Services
                             .Where(service => IsCandidateService(service.ServiceId.Uuid))
                             .OrderBy(service => service.ServiceId.Uuid == ControlServiceUuid
                                 ? -1 : ServicePriority(service.ServiceId.Uuid)))
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    trace?.Invoke($"RFCOMM service: {service.ServiceId.Uuid:D}");
                    var result = await TryControlServiceAsync(service, requestedMode, cancellation.Token, trace);
                    if (result is not null) return result;
                }
                return new(null, false);
            }
            finally
            {
                foreach (var service in services.Services) service.Dispose();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            // Unsupported firmware, busy companion apps and radio loss are expected.
            return new(null, false);
        }
        finally
        {
            if (acquired) deviceLock.Release();
        }
    }

    private static async Task<GamingModeResult?> TryControlServiceAsync(
        RfcommDeviceService service,
        bool? requestedMode,
        CancellationToken cancellationToken,
        Action<string>? trace)
    {
        using var sessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        sessionCancellation.CancelAfter(TimeSpan.FromMilliseconds(3500));
        var token = sessionCancellation.Token;
        using var socket = new StreamSocket();
        var operation = new NothingLowLatencyProtocol(requestedMode);
        try
        {
            await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(token);
            using var reader = new DataReader(socket.InputStream) { InputStreamOptions = InputStreamOptions.Partial };
            using var writer = new DataWriter(socket.OutputStream);
            var buffer = new List<byte>();
            Task<uint>? pendingRead = null;

            async Task SendAsync(byte[]? frame)
            {
                if (frame is null) return;
                trace?.Invoke($"TX {Convert.ToHexString(frame)}");
                writer.WriteBytes(frame);
                await writer.StoreAsync().AsTask(token);
            }

            // Do not mix the legacy status probe into a control session: some
            // firmware stops accepting writes after a frame without a CRC.
            await SendAsync(operation.Start(DateTimeOffset.UtcNow));
            while (!operation.IsComplete)
            {
                token.ThrowIfCancellationRequested();
                pendingRead ??= reader.LoadAsync(256).AsTask(token);
                if (await Task.WhenAny(pendingRead, Task.Delay(100, token)) == pendingRead)
                {
                    var loaded = await pendingRead;
                    pendingRead = null;
                    if (loaded == 0) break;
                    var bytes = new byte[loaded];
                    reader.ReadBytes(bytes);
                    buffer.AddRange(bytes);
                    while (NothingLowLatencyProtocol.ReadFrame(buffer) is { } frame)
                    {
                        trace?.Invoke($"RX command={frame.Command:X4}; sequence={frame.Sequence}; " +
                                      $"status={frame.ResponseStatus}; payload={Convert.ToHexString(frame.Payload)}");
                        await SendAsync(operation.Receive(frame, DateTimeOffset.UtcNow));
                        if (operation.IsComplete) break;
                    }
                }
                await SendAsync(operation.Tick(DateTimeOffset.UtcNow));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            // Try another service only if this one never answered the mode query.
        }
        // A write is sent only after a recognized state. Never repeat an
        // unconfirmed write on a different service or report its ACK as success.
        return operation.HasRecognizedState ? operation.Result : null;
    }

    internal static byte[] BuildFrame(ushort command, byte[] payload, byte sequence)
    {
        var frame = new byte[8 + payload.Length + 2];
        frame[0] = StartOfFrame;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), HostControlWithCrc);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(3), command);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5), (ushort)payload.Length);
        frame[7] = sequence;
        payload.CopyTo(frame, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(
            frame.AsSpan(8 + payload.Length),
            ComputeCrc16(frame.AsSpan(0, 8 + payload.Length)));
        return frame;
    }

    internal static NothingParseResult ParseIncoming(List<byte> buffer)
    {
        var protocolVersionReceived = false;
        var activationAcknowledged = false;

        while (buffer.Count > 0)
        {
            if (buffer[0] == StartOfFrame)
            {
                if (buffer.Count < 8)
                {
                    break;
                }

                var bytes = buffer.ToArray();
                var control = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1, 2));
                var rawCommand = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(3, 2));
                var payloadLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(5, 2));
                var crcLength = (control & 0x20) != 0 ? 2 : 0;
                var totalLength = 8 + payloadLength + crcLength;
                if (buffer.Count < totalLength)
                {
                    break;
                }

                var payload = bytes.AsSpan(8, payloadLength);
                var command = (ushort)(rawCommand | 0x8000);
                if (command == GetProtocolVersion)
                {
                    protocolVersionReceived = true;
                }
                else if (command == SetActivated)
                {
                    activationAcknowledged = true;
                }
                else if (command is GetBattery or BatteryEvent)
                {
                    var battery = ParseBatteryPayload(payload);
                    buffer.RemoveRange(0, totalLength);
                    if (battery is not null)
                    {
                        return new NothingParseResult(
                            battery,
                            protocolVersionReceived,
                            activationAcknowledged);
                    }

                    continue;
                }

                buffer.RemoveRange(0, totalLength);
                continue;
            }

            if (buffer[0] == 0x03)
            {
                if (buffer.Count < 4)
                {
                    break;
                }

                var payloadLength = (buffer[2] << 8) | buffer[3];
                if (buffer.Count < 4 + payloadLength)
                {
                    break;
                }

                if (buffer[1] == 0x03 && payloadLength >= 2)
                {
                    var left = DecodeLegacyPercentage(buffer[4]);
                    var right = DecodeLegacyPercentage(buffer[5]);
                    var chargingCase = payloadLength >= 3 ? DecodeLegacyPercentage(buffer[6]) : null;
                    buffer.RemoveRange(0, 4 + payloadLength);
                    var reading = new TwsBatteryReading(left, right, chargingCase);
                    if (reading.HasKnownLevel)
                    {
                        return new NothingParseResult(
                            reading,
                            protocolVersionReceived,
                            activationAcknowledged);
                    }

                    continue;
                }

                buffer.RemoveRange(0, 4 + payloadLength);
                continue;
            }

            buffer.RemoveAt(0);
        }

        return new NothingParseResult(
            null,
            protocolVersionReceived,
            activationAcknowledged);
    }

    private static TwsBatteryReading? ParseBatteryPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3)
        {
            return null;
        }

        int? left = null;
        int? right = null;
        int? chargingCase = null;
        bool? leftCharging = null, rightCharging = null, caseCharging = null;
        var count = payload[0];

        for (var index = 1; index + 1 < payload.Length && index < 1 + count * 2; index += 2)
        {
            var type = payload[index];
            var percentage = payload[index + 1] & 0x7F;
            var charging = (payload[index + 1] & 0x80) != 0;
            if (percentage > 100)
            {
                continue;
            }

            switch (type)
            {
                case 2:
                    left = percentage;
                    leftCharging = charging;
                    break;
                case 3:
                    right = percentage;
                    rightCharging = charging;
                    break;
                case 4:
                    chargingCase = percentage;
                    caseCharging = charging;
                    break;
            }
        }

        var reading = new TwsBatteryReading(left, right, chargingCase, leftCharging, rightCharging, caseCharging);
        return reading.HasKnownLevel ? reading : null;
    }

    private static int? DecodeLegacyPercentage(byte value) => value <= 100 ? value : null;

    internal static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (ushort)((crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1);
            }
        }

        return crc;
    }

    private static bool TryParseAddress(string? value, out ulong address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Replace(":", string.Empty).Replace("-", string.Empty);
        return ulong.TryParse(
            normalized,
            System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture,
            out address);
    }

    internal static bool CanReuse(DateTimeOffset measured, DateTimeOffset now) =>
        now >= measured && now - measured <= CacheLifetime;

    private sealed record CachedReading(
        TwsBatteryReading Reading,
        DateTimeOffset Timestamp);
}

internal sealed record NothingParseResult(
    TwsBatteryReading? Battery,
    bool ProtocolVersionReceived,
    bool ActivationAcknowledged);
