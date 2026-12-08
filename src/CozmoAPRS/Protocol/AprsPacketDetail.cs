using System.Globalization;
using System.Text;
using CozmoAPRS.Models;

namespace CozmoAPRS.Protocol;

/// <summary>Builds structured center-panel fields + raw TNC-2 text for a selected packet.</summary>
public static class AprsPacketDetail
{
    public static IReadOnlyList<DetailField> BuildMessageFields(AprsMessage message)
    {
        var fields = new List<DetailField>
        {
            new() { Label = "From", Value = message.FromCallsign },
            new() { Label = "To", Value = message.ToCallsign.Trim() }
        };

        if (!string.IsNullOrWhiteSpace(message.Body))
            fields.Add(new DetailField { Label = "Message", Value = message.Body });

        if (!string.IsNullOrWhiteSpace(message.MessageId))
            fields.Add(new DetailField { Label = "Msg ID", Value = message.MessageId });

        AddPath(fields, message.DigipeaterPath, message.HeardDirect);
        AddDestination(fields, message.Destination);
        AddFlags(
            fields,
            message.IsOutgoing,
            message.WasIgated,
            message.TimestampDisplay,
            message.Acknowledged,
            message.Digipeated);
        return fields;
    }

    public static IReadOnlyList<DetailField> BuildBeaconFields(AprsBeacon beacon)
    {
        var fields = new List<DetailField>
        {
            new() { Label = "From", Value = beacon.Callsign }
        };

        if (AprsPositionDecoder.TryDecodeBeacon(beacon, out var pos) && pos is not null)
        {
            // Prefer decoded comment; fall back to beacon Comment when Location alone was decoded.
            if (string.IsNullOrWhiteSpace(pos.Comment))
            {
                var fallback = ExtractBeaconComment(beacon);
                if (!string.IsNullOrWhiteSpace(fallback))
                {
                    pos = new AprsPositionReport
                    {
                        Format = pos.Format,
                        Latitude = pos.Latitude,
                        Longitude = pos.Longitude,
                        SymbolTable = pos.SymbolTable,
                        SymbolCode = pos.SymbolCode,
                        CourseDegrees = pos.CourseDegrees,
                        SpeedKnots = pos.SpeedKnots,
                        AltitudeFeet = pos.AltitudeFeet,
                        Comment = fallback,
                        MicEMessageType = pos.MicEMessageType
                    };
                }
            }

            AddPositionFields(fields, pos);
        }
        else
        {
            var location = beacon.Location?.Trim();
            if (!string.IsNullOrWhiteSpace(location))
                fields.Add(new DetailField { Label = "Location", Value = location });

            var comment = ExtractBeaconComment(beacon);
            if (!string.IsNullOrWhiteSpace(comment))
                fields.Add(new DetailField { Label = "Comment", Value = comment });
        }

        AddPath(fields, beacon.Path, beacon.HeardDirect);
        AddDestination(fields, beacon.Destination);
        AddFlags(fields, beacon.IsOutgoing, beacon.WasIgated, beacon.TimestampDisplay, acknowledged: false, digipeated: false);
        return fields;
    }

    /// <summary>Symbol table/code for the detail header icon when a position decodes.</summary>
    public static bool TryGetBeaconSymbol(AprsBeacon beacon, out char table, out char code, out string caption)
    {
        table = AprsCodec.DefaultSymbolTable;
        code = AprsCodec.DefaultSymbolCode;
        caption = string.Empty;
        if (!AprsPositionDecoder.TryDecodeBeacon(beacon, out var pos) || pos is null)
            return false;

        table = pos.SymbolTable;
        code = pos.SymbolCode;
        // Table/code only — friendly names stay out of the icon chrome.
        caption = $"{table}{code}";
        return true;
    }

    private static void AddPositionFields(List<DetailField> fields, AprsPositionReport pos)
    {
        fields.Add(new DetailField { Label = "Lat", Value = pos.LatitudeDisplay });
        fields.Add(new DetailField { Label = "Lon", Value = pos.LongitudeDisplay });
        fields.Add(new DetailField { Label = "Coords", Value = pos.DecimalDisplay });
        fields.Add(new DetailField
        {
            Label = "Symbol",
            Value = $"{pos.SymbolTable}{pos.SymbolCode}"
        });
        fields.Add(new DetailField
        {
            Label = "Format",
            Value = pos.Format switch
            {
                AprsPositionFormat.MicE => "Mic-E",
                AprsPositionFormat.Compressed => "Compressed",
                _ => "Uncompressed"
            }
        });

        if (pos.CourseDegrees is { } course)
            fields.Add(new DetailField { Label = "Course", Value = $"{course:0}°" });

        if (pos.SpeedKnots is { } knots)
        {
            var mph = knots * 1.15078;
            var kmh = knots * 1.852;
            fields.Add(new DetailField
            {
                Label = "Speed",
                Value = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{knots:0.0} kt ({mph:0.0} mph / {kmh:0.0} km/h)")
            });
        }

        if (pos.AltitudeFeet is { } alt)
        {
            var meters = alt * 0.3048;
            fields.Add(new DetailField
            {
                Label = "Altitude",
                Value = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{alt:0} ft ({meters:0} m)")
            });
        }

        if (!string.IsNullOrWhiteSpace(pos.MicEMessageType))
            fields.Add(new DetailField { Label = "Mic-E", Value = pos.MicEMessageType });

        if (!string.IsNullOrWhiteSpace(pos.Comment))
            fields.Add(new DetailField { Label = "Comment", Value = pos.Comment });
    }

    public static string BuildMessageRaw(AprsMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.RawPacket))
            return message.RawPacket.TrimEnd('\r', '\n');

        var dest = string.IsNullOrWhiteSpace(message.Destination) ? "APRS" : message.Destination.Trim();
        var info = Encoding.ASCII.GetString(
            AprsCodec.BuildMessageInfo(message.ToCallsign, message.Body, message.MessageId));
        return FormatTnc2(message.FromCallsign, dest, message.DigipeaterPath, info);
    }

    public static string BuildBeaconRaw(AprsBeacon beacon)
    {
        if (!string.IsNullOrWhiteSpace(beacon.RawPacket))
            return beacon.RawPacket.TrimEnd('\r', '\n');

        var dest = string.IsNullOrWhiteSpace(beacon.Destination) ? "APRS" : beacon.Destination.Trim();
        var info = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo(beacon.Location, ExtractBeaconComment(beacon) ?? beacon.Comment));
        return FormatTnc2(beacon.Callsign, dest, beacon.Path, info);
    }

    /// <summary>Comment text after the position payload, when separable.</summary>
    public static string? ExtractBeaconComment(AprsBeacon beacon)
    {
        var raw = beacon.Comment?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var loc = beacon.Location?.Trim();
        if (string.IsNullOrWhiteSpace(loc))
            return raw;

        var idx = raw.IndexOf(loc, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return raw;

        var after = raw[(idx + loc.Length)..];
        return string.IsNullOrWhiteSpace(after) ? null : after;
    }

    private static void AddPath(List<DetailField> fields, string? path, bool heardDirect)
    {
        if (!string.IsNullOrWhiteSpace(path))
            fields.Add(new DetailField { Label = "Path", Value = path.Trim() });
        else if (heardDirect)
            fields.Add(new DetailField { Label = "Path", Value = "(direct)" });
    }

    private static void AddDestination(List<DetailField> fields, string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination))
            return;
        fields.Add(new DetailField
        {
            Label = "App ID",
            Value = AprsTocallLookup.Format(destination)
        });
    }

    private static void AddFlags(
        List<DetailField> fields,
        bool outgoing,
        bool igated,
        string timestamp,
        bool acknowledged,
        bool digipeated)
    {
        fields.Add(new DetailField { Label = "Time", Value = timestamp });
        var flags = new List<string>();
        if (outgoing)
            flags.Add("TX");
        else
            flags.Add("RX");
        if (outgoing && acknowledged)
            flags.Add("Acknowledged");
        else if (outgoing && digipeated)
            flags.Add("Digipeated");
        if (igated)
            flags.Add("iGated");
        fields.Add(new DetailField { Label = "Flags", Value = string.Join(", ", flags) });
    }

    private static string FormatTnc2(string source, string dest, string? digiPath, string info)
    {
        if (string.IsNullOrWhiteSpace(digiPath))
            return $"{source}>{dest}:{info}";
        return $"{source}>{dest},{digiPath.Trim()}:{info}";
    }
}
