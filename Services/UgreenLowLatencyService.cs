using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using BTChargeIndicator.Models;
using Windows.Devices.Bluetooth;

namespace BTChargeIndicator.Services;

internal sealed class UgreenLowLatencyService
{
    private readonly ConcurrentDictionary<ulong, SemaphoreSlim> _deviceLocks = new();

    internal static bool IsSupported(BluetoothBatteryDevice device) =>
        !string.IsNullOrWhiteSpace(device.Address) &&
        device.Name.Trim().Equals("UGREEN Studio Pro", StringComparison.OrdinalIgnoreCase);

    public async Task<GamingModeResult> GetLowLatencyModeAsync(
        string? bluetoothAddress, bool? requestedMode, CancellationToken cancellationToken = default,
        Action<string>? trace = null)
    {
        var operation = new UgreenLowLatencyProtocol(requestedMode);
        await ExchangeAsync(bluetoothAddress, operation, 8, cancellationToken, trace);
        return operation.Result;
    }

    internal async Task<BluetoothBatteryDevice> ReadBatteryAsync(BluetoothBatteryDevice device)
    {
        if (device.IsConnected != true || !IsSupported(device)) return device;
        var operation = new UgreenLowLatencyProtocol(null);
        await ExchangeAsync(device.Address, operation, 4, CancellationToken.None, null);
        return ApplyBattery(device, operation);
    }

    internal static BluetoothBatteryDevice ApplyBattery(BluetoothBatteryDevice device, UgreenLowLatencyProtocol operation) =>
        operation.Battery is { } level
            ? device with { BatteryPercent = level.Percent, MeasuredAt = level.ReceivedAt,
                BatterySource = BatteryReadingSource.UgreenRfcomm, Components = null, ReadFailed = false }
            : device.BatteryPercent.HasValue ? device : device with { ReadFailed = true };

    private async Task ExchangeAsync(string? bluetoothAddress, UgreenLowLatencyProtocol operation,
        int timeoutSeconds, CancellationToken cancellationToken, Action<string>? trace)
    {
        if (!TryParseAddress(bluetoothAddress, out var address)) return;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var token = cancellation.Token;
        var deviceLock = _deviceLocks.GetOrAdd(address, _ => new SemaphoreSlim(1, 1));
        var acquired = false;
        try
        {
            await deviceLock.WaitAsync(token);
            acquired = true;
            using var device = await BluetoothDevice.FromBluetoothAddressAsync(address).AsTask(token);
            if (device is null || device.ConnectionStatus != BluetoothConnectionStatus.Connected ||
                !device.Name.Trim().Equals("UGREEN Studio Pro", StringComparison.OrdinalIgnoreCase)) return;

            // HP206 exposes its companion protocol on RFCOMM channel 1 even
            // when Windows SDP does not enumerate an SPP service for it.
            using var socket = new Socket((AddressFamily)32, SocketType.Stream, (ProtocolType)3);
            using var abort = token.Register(socket.Dispose);
            trace?.Invoke("UGREEN Studio Pro RFCOMM channel 1");
            // Bluetooth providers need not implement ConnectEx. A blocking
            // connect on a worker uses the ordinary Winsock connect API.
            await Task.Run(() => socket.Connect(new BluetoothRfcommEndPoint(address, 1)), token);
            using var stream = new NetworkStream(socket, ownsSocket: false);
            var buffer = new List<byte>();
            var readBuffer = new byte[256];
            Task<int>? pendingRead = null;

            async Task SendAsync(byte[]? frame)
            {
                if (frame is null) return;
                trace?.Invoke($"TX {Convert.ToHexString(frame)}");
                await stream.WriteAsync(frame, token);
            }

            await SendAsync(operation.Start(DateTimeOffset.UtcNow));
            while (!operation.IsComplete)
            {
                token.ThrowIfCancellationRequested();
                pendingRead ??= stream.ReadAsync(readBuffer, token).AsTask();
                if (await Task.WhenAny(pendingRead, Task.Delay(100, token)) == pendingRead)
                {
                    var count = await pendingRead;
                    pendingRead = null;
                    if (count == 0) break;
                    buffer.AddRange(readBuffer.AsSpan(0, count).ToArray());
                    while (UgreenLowLatencyProtocol.ReadFrame(buffer) is { } frame)
                    {
                        trace?.Invoke($"RX instruction={frame.Instruction:X2}; success={frame.Succeeded}; " +
                                      $"payload={Convert.ToHexString(frame.Payload)}");
                        await SendAsync(operation.Receive(frame, DateTimeOffset.UtcNow));
                        if (operation.IsComplete) break;
                    }
                }
                await SendAsync(operation.Tick(DateTimeOffset.UtcNow));
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex)
        {
            trace?.Invoke($"UGREEN control unavailable: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (acquired) deviceLock.Release();
        }
    }

    private static bool TryParseAddress(string? value, out ulong address)
    {
        address = 0;
        var normalized = value?.Replace(":", string.Empty).Replace("-", string.Empty).Trim();
        return normalized?.Length == 12 && ulong.TryParse(normalized,
            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out address);
    }
}

// SDK SOCKADDR_BTH is packed: family@0, address@2, service GUID@10, port@26.
internal sealed class BluetoothRfcommEndPoint(ulong address, uint channel) : EndPoint
{
    public override AddressFamily AddressFamily => (AddressFamily)32;

    public override SocketAddress Serialize()
    {
        var socketAddress = new SocketAddress(AddressFamily, 30);
        for (var index = 0; index < 8; index++) socketAddress[2 + index] = (byte)(address >> (8 * index));
        for (var index = 0; index < 4; index++) socketAddress[26 + index] = (byte)(channel >> (8 * index));
        return socketAddress;
    }
}
