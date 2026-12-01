using System.Text;

namespace CozmoAPRS.Protocol;

/// <summary>AX.25 address (callsign + SSID) as used in UI frames.</summary>
public sealed class Ax25Address : IEquatable<Ax25Address>
{
    public string Callsign { get; }
    public int Ssid { get; }
    public bool HasBeenRepeated { get; }
    public bool IsLastAddress { get; }

    public Ax25Address(string callsign, int ssid = 0, bool hasBeenRepeated = false, bool isLastAddress = false)
    {
        Callsign = NormalizeCallsign(callsign);
        Ssid = Math.Clamp(ssid, 0, 15);
        HasBeenRepeated = hasBeenRepeated;
        IsLastAddress = isLastAddress;
    }

    public string Display => Ssid == 0 ? Callsign : $"{Callsign}-{Ssid}";

    public static Ax25Address Parse(string text, bool isLastAddress = false)
    {
        text = text.Trim().ToUpperInvariant();
        var star = text.EndsWith('*');
        if (star)
            text = text[..^1];

        var dash = text.LastIndexOf('-');
        if (dash > 0 && int.TryParse(text[(dash + 1)..], out var ssid))
            return new Ax25Address(text[..dash], ssid, star, isLastAddress);

        return new Ax25Address(text, 0, star, isLastAddress);
    }

    public static Ax25Address Decode(ReadOnlySpan<byte> sevenBytes)
    {
        if (sevenBytes.Length < 7)
            throw new ArgumentException("AX.25 address requires 7 bytes.", nameof(sevenBytes));

        var chars = new char[6];
        for (var i = 0; i < 6; i++)
            chars[i] = (char)(sevenBytes[i] >> 1);

        var call = new string(chars).Trim();
        var last = sevenBytes[6];
        var ssid = (last >> 1) & 0x0F;
        var repeated = (last & 0x80) != 0;
        var isLast = (last & 0x01) != 0;
        return new Ax25Address(call, ssid, repeated, isLast);
    }

    public byte[] Encode()
    {
        var bytes = new byte[7];
        var padded = Callsign.PadRight(6);
        for (var i = 0; i < 6; i++)
            bytes[i] = (byte)(padded[i] << 1);

        // C/R + reserved bits typically 0110 for command/response in APRS UI; use 0x60 base.
        byte last = 0x60;
        last |= (byte)((Ssid & 0x0F) << 1);
        if (HasBeenRepeated)
            last |= 0x80;
        if (IsLastAddress)
            last |= 0x01;
        bytes[6] = last;
        return bytes;
    }

    public Ax25Address WithFlags(bool hasBeenRepeated, bool isLastAddress) =>
        new(Callsign, Ssid, hasBeenRepeated, isLastAddress);

    public static string NormalizeCallsign(string callsign)
    {
        var sb = new StringBuilder(6);
        foreach (var c in callsign.Trim().ToUpperInvariant())
        {
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9')
                sb.Append(c);
            if (sb.Length == 6)
                break;
        }
        return sb.ToString();
    }

    public bool Equals(Ax25Address? other) =>
        other is not null &&
        string.Equals(Callsign, other.Callsign, StringComparison.Ordinal) &&
        Ssid == other.Ssid;

    public override bool Equals(object? obj) => obj is Ax25Address a && Equals(a);
    public override int GetHashCode() => HashCode.Combine(Callsign, Ssid);
    public override string ToString() => Display;
}
