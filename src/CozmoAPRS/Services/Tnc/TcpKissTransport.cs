using System.Net.Sockets;
using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Services.Tnc;

public sealed class TcpKissTransport : IKissTransport
{
    private readonly TncSettings _settings;
    private TcpClient? _client;
    private NetworkStream? _stream;

    public TcpKissTransport(TncSettings settings)
    {
        _settings = settings;
    }

    public string EndpointDescription => $"{_settings.Host}:{_settings.Port}";

    public bool IsOpen => _client?.Connected == true && _stream is not null;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        await CloseAsync().ConfigureAwait(false);

        var client = new TcpClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        await client.ConnectAsync(_settings.Host, _settings.Port, linked.Token).ConfigureAwait(false);
        client.NoDelay = true;
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        }
        catch
        {
            // optional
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
        var stream = _stream ?? throw new InvalidOperationException("TCP KISS transport is not open.");
        await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("TCP KISS transport is not open.");
        return await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
    }

    public bool ProbeHealthy()
    {
        var client = _client;
        if (client is null || !client.Connected || _stream is null)
            return false;

        try
        {
            if (client.Client.Poll(0, SelectMode.SelectRead) && client.Available == 0)
                return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);
}
