using CozmoAPRS.Models;

namespace CozmoAPRS.Services;

/// <summary>
/// APRS-IS connection used only for RF→iGate of packets heard on the TNC.
/// Never surfaces APRS-IS traffic packets into the messaging inbox (errors may appear in history).
/// </summary>
public interface IAprsIsService : IAsyncDisposable
{
    ConnectionState State { get; }
    string StatusText { get; }
    bool IsEnabled { get; }
    string? ConnectedServer { get; }

    event EventHandler? StateChanged;

    /// <summary>
    /// Raised when any APRS-IS <c>#</c> server/control line arrives (logresp, keepalive, errors).
    /// Used to briefly flash the APRS-IS stoplight; does not imply a Log entry.
    /// </summary>
    event EventHandler? ServerActivity;

    /// <summary>Raised for login rejects, # logresp failures, connect/write/iGate errors (user-visible).</summary>
    event EventHandler<string>? ServerError;

    /// <summary>
    /// Optional debug lines (connect/disconnect, verified # logresp, iGate submits).
    /// Raised only when AprsIsSettings.LogDebugToHistory is on.
    /// Periodic <c># aprsc</c>-style keepalives are not raised here.
    /// </summary>
    event EventHandler<string>? DebugLog;

    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync();

    /// <summary>
    /// Whether a connect may be attempted (usable station callsign + passcode present).
    /// </summary>
    bool CanAttemptConnect(out string? reason);

    /// <summary>
    /// Forward a packet that was heard over RF (TNC) to APRS-IS when Enable RF to iGate is on.
    /// Must not be used for the user's own local TX path.
    /// </summary>
    /// <returns>True when the packet was written to APRS-IS.</returns>
    Task<bool> IgateRfHeardPacketAsync(string aprsPacket, CancellationToken cancellationToken = default);

    void SetEnabled(bool enabled);
}
