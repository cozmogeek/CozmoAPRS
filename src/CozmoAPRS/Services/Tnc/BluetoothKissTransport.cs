using System.Net.Sockets;
using CozmoAPRS.Models.Settings;
using InTheHand.Net;
using InTheHand.Net.Bluetooth;
using InTheHand.Net.Sockets;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Bluetooth Classic RFCOMM / SPP KISS transport. Same byte stream as serial KISS;
/// connects to the Serial Port Profile UUID on the selected device address.
/// </summary>
public sealed class BluetoothKissTransport : IKissTransport
{
    private readonly TncSettings _settings;
    private BluetoothClient? _client;
    private Stream? _stream;

    public BluetoothKissTransport(TncSettings settings)
    {
        _settings = settings;
    }

    public string EndpointDescription
    {
        get
        {
            var addr = (_settings.BluetoothAddress ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(addr))
                return "bluetooth (no device)";

            var name = (_settings.BluetoothDeviceName ?? string.Empty).Trim();
            return string.IsNullOrEmpty(name) || string.Equals(name, addr, StringComparison.OrdinalIgnoreCase)
                ? $"bt:{addr}"
                : $"bt:{name} ({addr})";
        }
    }

    public bool IsOpen => _client?.Connected == true && _stream is not null;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        await CloseAsync().ConfigureAwait(false);

        var raw = (_settings.BluetoothAddress ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("Bluetooth device address is required for Bluetooth KISS.");

        if (!BluetoothAddress.TryParse(raw, out var address) || address is null)
            throw new InvalidOperationException($"Invalid Bluetooth address: '{raw}'.");

        cancellationToken.ThrowIfCancellationRequested();

        var client = new BluetoothClient();
        try
        {
            // ConnectAsync blocks on radio I/O; wrap so cancellation can abort the wait.
            var connectTask = client.ConnectAsync(address, BluetoothService.SerialPort);
            var completed = await Task.WhenAny(connectTask, Task.Delay(Timeout.Infinite, cancellationToken))
                .ConfigureAwait(false);
            if (completed != connectTask)
            {
                try { client.Dispose(); } catch { /* ignore */ }
                cancellationToken.ThrowIfCancellationRequested();
            }

            await connectTask.ConfigureAwait(false);
        }
        catch
        {
            try { client.Dispose(); } catch { /* ignore */ }
            throw;
        }

        _client = client;
        _stream = client.GetStream();
    }

    public Task CloseAsync()
    {
        try { _stream?.Dispose(); } catch { /* ignore */ }
        _stream = null;
        try { _client?.Dispose(); } catch { /* ignore */ }
        _client = null;
        return Task.CompletedTask;
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Bluetooth KISS transport is not open.");
        await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Bluetooth KISS transport is not open.");
        return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public bool ProbeHealthy()
    {
        var client = _client;
        if (client is null || !client.Connected || _stream is null)
            return false;

        try
        {
            // Mirror TCP probe when the underlying socket is available.
            if (client.Client is { } socket)
            {
                if (socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0)
                    return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);
}
