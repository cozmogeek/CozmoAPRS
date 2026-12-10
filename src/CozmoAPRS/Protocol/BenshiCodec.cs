namespace CozmoAPRS.Protocol;

/// <summary>
/// Benshi BLE TNC framing for BTECH UV-PRO / UV-50 Pro / Vero VR-N76 / RadioOddity GA-5WB.
/// Reference: RadioChat <c>BenshiLinkCodec</c> / khusmann/benlink. Not KISS.
/// </summary>
public sealed class BenshiCodec
{
    public const int GroupBasic = 2;
    public const int CmdRegisterNotification = 6;
    public const int CmdEventNotification = 9;
    public const int CmdHtSendData = 31;
    public const int EventHtStatusChanged = 1;
    public const int EventDataRxd = 2;
    public const int HeaderBytes = 4;
    public const int MaxReassemblyBytes = 8 * 1024;
    public const int MinFragmentBytes = 8;

    private readonly List<byte> _assembling = [];
    private int _expectNextFragment;

    public void Reset()
    {
        _assembling.Clear();
        _expectNextFragment = 0;
    }

    /// <summary>
    /// REGISTER_NOTIFICATION for HT_STATUS_CHANGED — also enables DATA_RXD (benlink quirk).
    /// </summary>
    public static byte[] BuildRegisterHtStatusChanged() =>
        BuildMessage(CmdRegisterNotification, [(byte)EventHtStatusChanged]);

    /// <summary>
    /// UV-PRO / UV-50 Pro / Benshi sibling names. Normalizes punctuation so
    /// "UV‐PRO" (unicode hyphen), "UV_PRO", "uv pro" all match.
    /// </summary>
    public static bool LooksLikeBenshiName(string? deviceName)
    {
        var raw = (deviceName ?? string.Empty).Trim();
        if (raw.Length == 0)
            return false;

        // Strip every non-alphanumeric so hyphens/dashes/underscores/spaces cannot miss.
        var n = NormalizeAlphanumeric(raw);
        if (n.Length == 0)
            return false;

        return n.Contains("UVPRO", StringComparison.Ordinal) ||
               n.Contains("UV50", StringComparison.Ordinal) ||
               n.Contains("BTECH", StringComparison.Ordinal) ||
               n.Contains("BENSHI", StringComparison.Ordinal) ||
               n.Contains("VRN76", StringComparison.Ordinal) ||
               n.Contains("VRN7500", StringComparison.Ordinal) ||
               n.Contains("GA5WB", StringComparison.Ordinal) ||
               n.Contains("GMRSPRO", StringComparison.Ordinal);
    }

    /// <summary>Uppercase A–Z / 0–9 only (drops unicode dashes, spaces, underscores).</summary>
    public static string NormalizeAlphanumeric(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        Span<char> buf = stackalloc char[value.Length];
        var w = 0;
        foreach (var ch in value)
        {
            if (ch is >= 'a' and <= 'z')
                buf[w++] = (char)(ch - 32);
            else if (ch is >= 'A' and <= 'Z' || ch is >= '0' and <= '9')
                buf[w++] = ch;
        }

        return w == 0 ? string.Empty : new string(buf[..w]);
    }

    /// <summary>Encode one AX.25 UI frame into one or more HT_SEND_DATA GATT messages (atomic).</summary>
    public List<byte[]> Encode(ReadOnlySpan<byte> ax25, int maxWriteBytes)
    {
        if (ax25.Length == 0)
            return [];

        var perFragment = Math.Max(MinFragmentBytes, maxWriteBytes - HeaderBytes - 1);
        var outList = new List<byte[]>();
        var offset = 0;
        var fragmentId = 0;
        while (offset < ax25.Length)
        {
            var end = Math.Min(offset + perFragment, ax25.Length);
            var isFinal = end == ax25.Length;
            var dataLen = end - offset;
            var body = new byte[1 + dataLen];
            var flags = fragmentId & 0x3F;
            if (isFinal)
                flags |= 0x80;
            body[0] = (byte)flags;
            ax25.Slice(offset, dataLen).CopyTo(body.AsSpan(1));
            outList.Add(BuildMessage(CmdHtSendData, body));
            offset = end;
            fragmentId++;
        }

        return outList;
    }

    /// <summary>
    /// Feed one complete indication payload. Returns zero or more reassembled AX.25 frames.
    /// </summary>
    public List<byte[]> Decode(ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length < HeaderBytes)
            return [];

        var group = ReadU16(chunk, 0);
        var word = ReadU16(chunk, 2);
        var command = word & 0x7FFF;
        if (group != GroupBasic || command != CmdEventNotification)
            return [];

        var body = chunk[HeaderBytes..];
        if (body.Length < 2)
            return [];

        var eventType = body[0];
        if (eventType != EventDataRxd)
            return [];

        var flags = body[1];
        var isFinal = (flags & 0x80) != 0;
        var withChannelId = (flags & 0x40) != 0;
        var fragmentId = flags & 0x3F;
        var dataStart = 2;
        var dataEnd = withChannelId ? body.Length - 1 : body.Length;
        if (dataEnd < dataStart)
            return [];

        if (fragmentId != _expectNextFragment)
        {
            Reset();
            if (fragmentId != 0)
                return [];
        }

        for (var i = dataStart; i < dataEnd; i++)
            _assembling.Add(body[i]);

        if (_assembling.Count > MaxReassemblyBytes)
        {
            Reset();
            return [];
        }

        if (!isFinal)
        {
            _expectNextFragment = fragmentId + 1;
            return [];
        }

        var frame = _assembling.ToArray();
        Reset();
        return frame.Length == 0 ? [] : [frame];
    }

    public static byte[] BuildMessage(int command, ReadOnlySpan<byte> body)
    {
        var msg = new byte[HeaderBytes + body.Length];
        WriteU16(msg, 0, GroupBasic);
        WriteU16(msg, 2, command & 0x7FFF);
        body.CopyTo(msg.AsSpan(HeaderBytes));
        return msg;
    }

    private static int ReadU16(ReadOnlySpan<byte> b, int at) =>
        (b[at] << 8) | b[at + 1];

    private static void WriteU16(byte[] b, int at, int value)
    {
        b[at] = (byte)((value >> 8) & 0xFF);
        b[at + 1] = (byte)(value & 0xFF);
    }
}
