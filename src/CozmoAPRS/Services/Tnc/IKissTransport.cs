namespace CozmoAPRS.Services.Tnc;

/// <summary>Byte stream to a KISS TNC (TCP, serial, or Bluetooth Classic SPP).</summary>
public interface IKissTransport : IAsyncDisposable
{
    string EndpointDescription { get; }
    bool IsOpen { get; }

    Task OpenAsync(CancellationToken cancellationToken = default);
    Task CloseAsync();
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
    Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

    /// <summary>Returns false when the underlying link looks broken.</summary>
    bool ProbeHealthy();
}
