namespace CozmoAPRS.Protocol;

public static class Ax25Codec
{
    public static byte[] EncodeUiFrame(
        Ax25Address destination,
        Ax25Address source,
        IReadOnlyList<Ax25Address> digipeaters,
        ReadOnlySpan<byte> information)
    {
        digipeaters ??= Array.Empty<Ax25Address>();
        if (digipeaters.Count > 8)
            throw new ArgumentException("AX.25 supports at most 8 digipeaters.", nameof(digipeaters));

        using var ms = new MemoryStream(16 + digipeaters.Count * 7 + information.Length);

        var dest = destination.WithFlags(false, false);
        var srcIsLast = digipeaters.Count == 0;
        var src = source.WithFlags(false, srcIsLast);

        ms.Write(dest.Encode());
        ms.Write(src.Encode());

        for (var i = 0; i < digipeaters.Count; i++)
        {
            var digi = digipeaters[i].WithFlags(digipeaters[i].HasBeenRepeated, i == digipeaters.Count - 1);
            ms.Write(digi.Encode());
        }

        ms.WriteByte(Ax25Frame.UiControl);
        ms.WriteByte(Ax25Frame.PidNoLayer3);
        ms.Write(information);
        return ms.ToArray();
    }

    public static bool TryDecode(ReadOnlySpan<byte> kissPayload, out Ax25Frame? frame)
    {
        frame = null;
        // Minimum: dest(7)+src(7)+ctrl+pid = 16
        if (kissPayload.Length < 16)
            return false;

        try
        {
            var offset = 0;
            var destination = Ax25Address.Decode(kissPayload.Slice(offset, 7));
            offset += 7;
            var source = Ax25Address.Decode(kissPayload.Slice(offset, 7));
            offset += 7;

            var digis = new List<Ax25Address>();
            if (!source.IsLastAddress)
            {
                while (offset + 7 <= kissPayload.Length)
                {
                    var digi = Ax25Address.Decode(kissPayload.Slice(offset, 7));
                    offset += 7;
                    digis.Add(digi);
                    if (digi.IsLastAddress)
                        break;
                    if (digis.Count > 8)
                        return false;
                }
            }

            if (offset + 2 > kissPayload.Length)
                return false;

            var control = kissPayload[offset++];
            var pid = kissPayload[offset++];
            var info = kissPayload[offset..].ToArray();

            // Accept UI frames; also tolerate UI+poll bit 0x13 used by some stacks.
            if (control is not (Ax25Frame.UiControl or 0x13))
                return false;

            frame = new Ax25Frame
            {
                Destination = destination,
                Source = source,
                Digipeaters = digis,
                Control = control,
                Pid = pid,
                Information = info
            };
            return true;
        }
        catch
        {
            frame = null;
            return false;
        }
    }

    public static IReadOnlyList<Ax25Address> ParsePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return [];

        return path.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => Ax25Address.Parse(p))
            .ToList();
    }
}
