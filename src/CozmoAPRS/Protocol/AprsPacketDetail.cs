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
            fields.Add(new DetailField { Label = "Msg ID", Value = "{" + message.MessageId });

        AddPath(fields, message.DigipeaterPath, message.HeardDirect);
        AddDestination(fields, message.Destination);
        AddFlags(fields, message.IsOutgoing, message.WasIgated, message.TimestampDisplay);
        return fields;
    }

    public static IReadOnlyList<DetailField> BuildBeaconFields(AprsBeacon beacon)
    {
        var fields = new List<DetailField>
        {
            new() { Label = "From", Value = beacon.Callsign }
        };

        var location = beacon.Location?.Trim();
        if (!string.IsNullOrWhiteSpace(location))
            fields.Add(new DetailField { Label = "Location", Value = location });

        var comment = ExtractBeaconComment(beacon);
        if (!string.IsNullOrWhiteSpace(comment))
            fields.Add(new DetailField { Label = "Comment", Value = comment });

        AddPath(fields, beacon.Path, beacon.HeardDirect);
        AddDestination(fields, beacon.Destination);
        AddFlags(fields, beacon.IsOutgoing, beacon.WasIgated, beacon.TimestampDisplay);
        return fields;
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

    private static void AddFlags(List<DetailField> fields, bool outgoing, bool igated, string timestamp)
    {
        fields.Add(new DetailField { Label = "Time", Value = timestamp });
        var flags = new List<string>();
        if (outgoing)
            flags.Add("TX");
        else
            flags.Add("RX");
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
