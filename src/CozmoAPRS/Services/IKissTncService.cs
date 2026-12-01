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

    /// <summary>Raised for connect failures and unexpected drops (shown amber in the Log).</summary>
    event EventHandler<string>? ConnectionFailed;

    /// <summary>
    /// Synchronously mark the TNC as Connecting (yellow UI) before any await/TCP/serial work.
    /// </summary>
    void BeginConnecting();

    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync();
    Task SendFrameAsync(ReadOnlyMemory<byte> ax25Frame, CancellationToken cancellationToken = default);
    void SetEnabled(bool enabled);
}
