namespace CozmoAPRS.Protocol;

/// <summary>Decoded AX.25 UI frame (no HDLC flags / FCS — as carried over KISS).</summary>
public sealed class Ax25Frame
{
    public const byte UiControl = 0x03;
    public const byte PidNoLayer3 = 0xF0;

    public required Ax25Address Destination { get; init; }
    public required Ax25Address Source { get; init; }
    public IReadOnlyList<Ax25Address> Digipeaters { get; init; } = [];
    public byte Control { get; init; } = UiControl;
    public byte Pid { get; init; } = PidNoLayer3;
    public required byte[] Information { get; init; }

    public string PathDisplay
    {
        get
        {
            if (Digipeaters.Count == 0)
                return string.Empty;
            return string.Join(',', Digipeaters.Select(d => d.HasBeenRepeated ? d.Display + "*" : d.Display));
        }
    }

    /// <summary>TNC-2 monitor format used by APRS-IS: SOURCE&gt;DEST[,VIA]:info</summary>
    public string ToTnc2()
    {
        var info = System.Text.Encoding.ASCII.GetString(Information);
        if (Digipeaters.Count == 0)
            return $"{Source.Display}>{Destination.Display}:{info}";

        var vias = string.Join(',', Digipeaters.Select(d => d.HasBeenRepeated ? d.Display + "*" : d.Display));
        return $"{Source.Display}>{Destination.Display},{vias}:{info}";
    }
}
