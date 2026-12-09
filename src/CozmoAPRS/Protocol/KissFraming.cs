namespace CozmoAPRS.Protocol;

/// <summary>KISS frame wrap/unwrap (FEND escaping). Payload is typically an AX.25 UI frame without flags/FCS.</summary>
public static class KissFraming
{
    public const byte Fend = 0xC0;
    public const byte Fesc = 0xDB;
    public const byte Tfend = 0xDC;
    public const byte Tfesc = 0xDD;

    /// <summary>KISS command: data frame.</summary>
    public const byte CmdData = 0x00;

    /// <summary>KISS command: TX delay (one param byte, units of 10 ms).</summary>
    public const byte CmdTxDelay = 0x01;

    /// <summary>
    /// Default TXDELAY for BLE/Ferrite TNCs (units × 10 ms). Ferrite requires ≥100 ms;
    /// RadioChat <c>encodeTxStream</c> uses 300 ms.
    /// </summary>
    public const int DefaultTxDelayUnits = 30; // 300 ms

    public static byte[] Encode(ReadOnlySpan<byte> ax25Frame, int kissPort = 0) =>
        EncodeCommand(CmdData, ax25Frame, kissPort);

    /// <summary>
    /// KISS TXDELAY frame then data frame. Needed by Ferrite / some handheld TNCs so PTT
    /// and preamble run before the UI frame (no AX.25 FCS — TNC adds FCS).
    /// </summary>
    public static byte[] EncodeWithTxDelay(
        ReadOnlySpan<byte> ax25Frame,
        int txDelayUnits = DefaultTxDelayUnits,
        int kissPort = 0)
    {
        var units = (byte)Math.Clamp(txDelayUnits, 0, 255);
        var delay = EncodeCommand(CmdTxDelay, [units], kissPort);
        var data = Encode(ax25Frame, kissPort);
        var combined = new byte[delay.Length + data.Length];
        delay.CopyTo(combined, 0);
        data.CopyTo(combined, delay.Length);
        return combined;
    }

    public static byte[] EncodeCommand(byte command, ReadOnlySpan<byte> payload, int kissPort = 0)
    {
        var header = (byte)(((kissPort & 0x0F) << 4) | (command & 0x0F));
        using var ms = new MemoryStream(payload.Length + 16);
        ms.WriteByte(Fend);
        ms.WriteByte(header);
        foreach (var b in payload)
        {
            if (b == Fend)
            {
                ms.WriteByte(Fesc);
                ms.WriteByte(Tfend);
            }
            else if (b == Fesc)
            {
                ms.WriteByte(Fesc);
                ms.WriteByte(Tfesc);
            }
            else
            {
                ms.WriteByte(b);
            }
        }
        ms.WriteByte(Fend);
        return ms.ToArray();
    }

    /// <summary>
    /// Split a buffer of one or more FEND…FEND KISS frames (e.g. TXDELAY + data) for paced BLE writes.
    /// </summary>
    public static List<byte[]> SplitFrames(ReadOnlySpan<byte> data)
    {
        var results = new List<byte[]>();
        var frame = new List<byte>();
        var inFrame = false;
        foreach (var b in data)
        {
            if (!inFrame)
            {
                if (b == Fend)
                {
                    inFrame = true;
                    frame.Clear();
                    frame.Add(b);
                }

                continue;
            }

            frame.Add(b);
            if (b == Fend && frame.Count > 1)
            {
                if (frame.Count > 2)
                    results.Add(frame.ToArray());
                inFrame = false;
            }
        }

        return results;
    }

    /// <summary>Incremental KISS deframer for stream reads.</summary>
    public sealed class Deframer
    {
        private readonly List<byte> _frame = [];
        private bool _inFrame;
        private bool _escaped;

        public IEnumerable<byte[]> Push(ReadOnlySpan<byte> data)
        {
            var results = new List<byte[]>();
            for (var i = 0; i < data.Length; i++)
            {
                var b = data[i];
                if (!_inFrame)
                {
                    if (b == Fend)
                    {
                        _inFrame = true;
                        _frame.Clear();
                        _escaped = false;
                    }
                    continue;
                }

                if (b == Fend)
                {
                    if (_frame.Count > 1)
                    {
                        // Skip KISS command/port byte; remainder is AX.25 payload.
                        results.Add(_frame.Skip(1).ToArray());
                    }
                    _frame.Clear();
                    _escaped = false;
                    // Stay in-frame: back-to-back FEND is idle delimiter.
                    continue;
                }

                if (_escaped)
                {
                    _frame.Add(b == Tfend ? Fend : b == Tfesc ? Fesc : b);
                    _escaped = false;
                }
                else if (b == Fesc)
                {
                    _escaped = true;
                }
                else
                {
                    _frame.Add(b);
                }
            }

            return results;
        }

        public void Reset()
        {
            _frame.Clear();
            _inFrame = false;
            _escaped = false;
        }
    }
}
