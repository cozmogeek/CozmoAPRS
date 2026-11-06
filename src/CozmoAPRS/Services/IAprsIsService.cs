using CozmoAPRS.Models;

namespace CozmoAPRS.Services;

/// <summary>
/// APRS-IS connection used only for RF→iGate of packets heard on the TNC.
/// Never surfaces APRS-IS traffic into the messaging UI.
/// </summary>
public interface IAprsIsService : IAsyncDisposable
{
    ConnectionState State { get; }
    string StatusText { get; }
    bool IsEnabled { get; }
    string? ConnectedServer { get; }

    event EventHandler? StateChanged;

    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync();

    /// <summary>
    /// Forward a packet that was heard over RF (TNC) to APRS-IS when Enable RF to iGate is on.
    /// Must not be used for the user's own local TX path.
    /// </summary>
    /// <returns>True when the packet was written to APRS-IS.</returns>
    Task<bool> IgateRfHeardPacketAsync(string aprsPacket, CancellationToken cancellationToken = default);

    void SetEnabled(bool enabled);
}
