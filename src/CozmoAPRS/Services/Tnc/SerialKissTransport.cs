using System.IO.Ports;
using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Services.Tnc;

/// <summary>
/// Serial KISS transport using configured COM port, baud, data bits, parity, stop bits, and flow control.
/// KISS framing remains binary (FEND); EOL is retained for future ASCII command helpers / TNC quirks.
/// RF speed is TNC-side in most setups; exposed in endpoint text for operator visibility.
/// </summary>
public sealed class SerialKissTransport : IKissTransport
{
    private readonly TncSettings _settings;
    private SerialPort? _port;
    private readonly byte _eolByte;

    public SerialKissTransport(TncSettings settings)
    {
        _settings = settings;
        _eolByte = settings.EolChar == EolCharOption.LF ? (byte)0x0A : (byte)0x0D;
    }

    public string EndpointDescription =>
        string.IsNullOrWhiteSpace(_settings.ComPort)
            ? "serial (no port)"
            : $"{_settings.ComPort}@{_settings.BaudRate} RF{_settings.RfSpeed}";

    public bool IsOpen => _port?.IsOpen == true;

    public byte EolByte => _eolByte;

    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.ComPort))
            throw new InvalidOperationException("COM port is required for Serial KISS.");

        ClosePort();

        var port = new SerialPort
        {
            PortName = _settings.ComPort.Trim(),
            BaudRate = _settings.BaudRate,
            DataBits = _settings.DataBits,
            Parity = MapParity(_settings.Parity),
            StopBits = MapStopBits(_settings.StopBits),
            Handshake = MapHandshake(_settings.FlowControl),
            ReadTimeout = 500,
            WriteTimeout = 2000,
            DtrEnable = true,
            RtsEnable = _settings.FlowControl is SerialFlowControlOption.Hardware
                or SerialFlowControlOption.XonXoffAndHardware
        };

        cancellationToken.ThrowIfCancellationRequested();
        port.Open();
        port.DiscardInBuffer();
        port.DiscardOutBuffer();
        _port = port;
        return Task.CompletedTask;
    }

    public Task CloseAsync()
    {
        ClosePort();
        return Task.CompletedTask;
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial KISS transport is not open.");
        if (!port.IsOpen)
            throw new InvalidOperationException("Serial KISS port is closed.");

        var buffer = data.ToArray();
        await port.BaseStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        await port.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var port = _port ?? throw new InvalidOperationException("Serial KISS transport is not open.");
        if (!port.IsOpen)
            return 0;

        // Wait until data is available or cancelled, then read what is ready.
        while (port.IsOpen && port.BytesToRead == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await Task.Delay(40, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }

            if (!ProbeHealthy())
                return 0;
        }

        if (!port.IsOpen)
            return 0;

        var toRead = Math.Min(buffer.Length, port.BytesToRead);
        if (toRead <= 0)
            return 0;

        var tmp = new byte[toRead];
        var read = await port.BaseStream.ReadAsync(tmp.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
        tmp.AsSpan(0, read).CopyTo(buffer.Span);
        return read;
    }

    public bool ProbeHealthy()
    {
        try
        {
            var port = _port;
            return port is not null && port.IsOpen;
        }
        catch
        {
            return false;
        }
    }

    private void ClosePort()
    {
        var port = _port;
        _port = null;
        if (port is null)
            return;

        try
        {
            if (port.IsOpen)
                port.Close();
        }
        catch
        {
            // ignore
        }

        try { port.Dispose(); } catch { /* ignore */ }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    private static Parity MapParity(SerialParityOption parity) => parity switch
    {
        SerialParityOption.Odd => Parity.Odd,
        SerialParityOption.Even => Parity.Even,
        SerialParityOption.Mark => Parity.Mark,
        SerialParityOption.Space => Parity.Space,
        _ => Parity.None
    };

    private static StopBits MapStopBits(int stopBits) => stopBits switch
    {
        2 => StopBits.Two,
        _ => StopBits.One
    };

    private static Handshake MapHandshake(SerialFlowControlOption flow) => flow switch
    {
        SerialFlowControlOption.Hardware => Handshake.RequestToSend,
        SerialFlowControlOption.XonXoff => Handshake.XOnXOff,
        SerialFlowControlOption.XonXoffAndHardware => Handshake.RequestToSendXOnXOff,
        _ => Handshake.None
    };
}
