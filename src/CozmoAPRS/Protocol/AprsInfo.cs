using System.Text;
using CozmoAPRS.Models;

namespace CozmoAPRS.Protocol;

public enum AprsInfoKind
{
    Message,
    PositionOrBeacon,
    Other
}

public sealed class AprsInfo
{
    public AprsInfoKind Kind { get; init; }
    public string? MessageAddressee { get; init; }
    public string? MessageText { get; init; }
    public string? MessageId { get; init; }
    public string? PositionOrComment { get; init; }
    public string RawText { get; init; } = string.Empty;
}

public static class AprsCodec
{
    public static byte[] BuildMessageInfo(string addressee, string body, string? messageId)
    {
        var addr = addressee.Trim().ToUpperInvariant().PadRight(9);
        if (addr.Length > 9)
            addr = addr[..9];
        var idPart = string.IsNullOrEmpty(messageId) ? string.Empty : "{" + messageId;
        return Encoding.ASCII.GetBytes($":{addr}:{body}{idPart}");
    }

    public static byte[] BuildPositionInfo(string? location, string? comment)
    {
        // Prefer user-supplied APRS location text; otherwise a null position with comment.
        var loc = string.IsNullOrWhiteSpace(location)
            ? "0000.00N\\00000.00E-"
            : location.Trim();
        var cmt = comment ?? string.Empty;

        // If caller already provided a full info field (starts with position symbol), use as-is with comment.
        if (loc.Length > 0 && loc[0] is '!' or '=' or '/' or '@' or ';' or '`')
            return Encoding.ASCII.GetBytes(loc + cmt);

        return Encoding.ASCII.GetBytes($"={loc}{cmt}");
    }

    public static AprsInfo Parse(ReadOnlySpan<byte> information)
    {
        var text = Encoding.ASCII.GetString(information);
        return Parse(text);
    }

    public static AprsInfo Parse(string text)
    {
        if (text.Length >= 11 && text[0] == ':')
        {
            var addressee = text[1..10].Trim().ToUpperInvariant();
            if (text[10] == ':')
            {
                var rest = text[11..];
                string? msgId = null;
                var brace = rest.LastIndexOf('{');
                if (brace >= 0)
                {
                    msgId = rest[(brace + 1)..];
                    rest = rest[..brace];
                }

                return new AprsInfo
                {
                    Kind = AprsInfoKind.Message,
                    MessageAddressee = addressee,
                    MessageText = rest,
                    MessageId = msgId,
                    RawText = text
                };
            }
        }

        if (text.Length > 0 && text[0] is '!' or '=' or '/' or '@' or ';' or '`' or '\'' or '>' or 'T' or '_')
        {
            // Status '>' and telemetry 'T' treated as beacon-ish for the tree.
            return new AprsInfo
            {
                Kind = AprsInfoKind.PositionOrBeacon,
                PositionOrComment = text.Length > 80 ? text[..80] : text,
                RawText = text
            };
        }

        return new AprsInfo
        {
            Kind = text.Length == 0 ? AprsInfoKind.Other : AprsInfoKind.PositionOrBeacon,
            PositionOrComment = text.Length > 80 ? text[..80] : text,
            RawText = text
        };
    }

    public static AprsMessage? ToMessage(Ax25Frame frame, AprsInfo info)
    {
        if (info.Kind != AprsInfoKind.Message || info.MessageAddressee is null || info.MessageText is null)
            return null;

        var path = frame.PathDisplay;
        return new AprsMessage
        {
            FromCallsign = frame.Source.Display,
            ToCallsign = info.MessageAddressee,
            Body = info.MessageText,
            MessageId = info.MessageId,
            IsOutgoing = false,
            TimestampUtc = UtcTimestamp.Now,
            DigipeaterPath = path,
            HeardDirect = IsDirectPath(path, frame.Digipeaters.Count)
        };
    }

    public static AprsBeacon ToBeacon(Ax25Frame frame, AprsInfo info)
    {
        var path = frame.PathDisplay;
        var raw = info.PositionOrComment ?? info.RawText;
        AprsCoordinate.TryExtractUncompressed(raw, out var location);
        return new AprsBeacon
        {
            Callsign = frame.Source.Display,
            Comment = raw,
            Path = path,
            Location = string.IsNullOrEmpty(location) ? null : location,
            IsOutgoing = false,
            TimestampUtc = UtcTimestamp.Now,
            HeardDirect = IsDirectPath(path, frame.Digipeaters.Count)
        };
    }

    /// <summary>Direct RF: no digipeater vias (empty / via-none path).</summary>
    public static bool IsDirectPath(string? digipeaterPath, int digipeaterCount = -1)
    {
        if (digipeaterCount == 0)
            return true;
        if (digipeaterCount > 0)
            return false;
        return string.IsNullOrWhiteSpace(digipeaterPath);
    }
}
