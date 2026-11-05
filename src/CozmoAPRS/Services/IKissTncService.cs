using CozmoAPRS.Models;

namespace CozmoAPRS.Services;

/// <summary>Abstraction for KISS TNC transports (Network KISS TCP and Serial KISS).</summary>
public interface IKissTncService : IAsyncDisposable
{
    ConnectionState State { get; }
    string StatusText { get; }
    bool IsEnabled { get; }

    event EventHandler? StateChanged;
    event EventHandler<byte[]>? FrameReceived;

    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync();
    Task SendFrameAsync(ReadOnlyMemory<byte> ax25Frame, CancellationToken cancellationToken = default);
    void SetEnabled(bool enabled);
}
