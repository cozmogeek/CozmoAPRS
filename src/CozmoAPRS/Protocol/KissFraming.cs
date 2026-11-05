namespace CozmoAPRS.Protocol;

/// <summary>KISS frame wrap/unwrap (FEND escaping). Payload is typically an AX.25 UI frame without flags/FCS.</summary>
public static class KissFraming
{
    public const byte Fend = 0xC0;
    public const byte Fesc = 0xDB;
    public const byte Tfend = 0xDC;
    public const byte Tfesc = 0xDD;

    public static byte[] Encode(ReadOnlySpan<byte> ax25Frame, int kissPort = 0)
    {
        var command = (byte)((kissPort & 0x0F) << 4); // data frame on port
        using var ms = new MemoryStream(ax25Frame.Length + 16);
        ms.WriteByte(Fend);
        ms.WriteByte(command);
        foreach (var b in ax25Frame)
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
