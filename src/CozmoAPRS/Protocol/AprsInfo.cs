using System.Text;
using System.Text.RegularExpressions;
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

/// <summary>
/// APRS Information Field builders/parsers per APRS Protocol Reference 1.0.1
/// (messages <c>:ADDRESSEE:text{id</c>; position reports with optional comment).
/// </summary>
public static partial class AprsCodec
{
    public const int MessageAddresseeWidth = 9;
    /// <summary>APRS 1.0.1 message text maximum (excludes <c>{msgid</c>).</summary>
    public const int MessageTextMaxLength = 67;
    public const int MessageIdMaxLength = 5;
    /// <summary>
    /// Position/beacon comment maximum. Matches the Mic-E / widely used APRS comment limit
    /// so digipeaters and clients accept the free-text field after the symbol.
    /// </summary>
    public const int CommentMaxLength = 43;
    public const char DefaultSymbolTable = '/';
    /// <summary>
    /// Default symbol code after lon when none is configured
    /// (<c>=LAT/LONdcomment</c> — table between lat/lon, code after lon).
    /// </summary>
    public const char DefaultSymbolCode = 'd';

    /// <summary>
    /// Build a Message Information Field: <c>:ADDRESSEE:text{id</c>
    /// (addressee exactly 9 chars, space-padded; optional 1–5 char msg id).
    /// </summary>
    public static byte[] BuildMessageInfo(string addressee, string body, string? messageId)
    {
        var addr = NormalizeAddressee(addressee);
        var text = SanitizeMessageText(body);
        var id = NormalizeMessageId(messageId);
        var idPart = id.Length == 0 ? string.Empty : "{" + id;
        return Encoding.ASCII.GetBytes($":{addr}:{text}{idPart}");
    }

    /// <summary>
    /// APRS message acknowledgement text for <paramref name="messageId"/>
    /// (e.g. <c>ack01</c>). Empty when the id is unusable.
    /// </summary>
    public static string BuildMessageAckBody(string? messageId)
    {
        var id = NormalizeMessageId(messageId);
        return id.Length == 0 ? string.Empty : "ack" + id;
    }

    /// <summary>
    /// True when <paramref name="body"/> is an APRS <c>ack</c>/<c>rej</c> payload
    /// (<c>ackNNNN</c> / <c>rejNNNN</c>, 1–5 alphanumeric id). Never auto-ACK these.
    /// </summary>
    public static bool IsAckOrRejectBody(string? body)
    {
        var text = (body ?? string.Empty).Trim();
        if (text.Length < 4)
            return false;

        ReadOnlySpan<char> rest;
        if (text.StartsWith("ack", StringComparison.OrdinalIgnoreCase))
            rest = text.AsSpan(3);
        else if (text.StartsWith("rej", StringComparison.OrdinalIgnoreCase))
            rest = text.AsSpan(3);
        else
            return false;

        if (rest.Length is < 1 or > MessageIdMaxLength)
            return false;

        foreach (var c in rest)
        {
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9')))
                return false;
        }

        return true;
    }

    /// <summary>
    /// When <paramref name="body"/> is an APRS <c>ackNNNN</c> (not <c>rej</c>), returns the
    /// acknowledged message id. Used to mark local Sent rows as acknowledged.
    /// </summary>
    public static bool TryGetAckedMessageId(string? body, out string messageId)
    {
        messageId = string.Empty;
        var text = (body ?? string.Empty).Trim();
        if (!text.StartsWith("ack", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!IsAckOrRejectBody(text))
            return false;

        messageId = NormalizeMessageId(text[3..]);
        return messageId.Length > 0;
    }

    /// <summary>
    /// Build a position beacon Information Field with trailing comment (APRS 1.0.1).
    /// Supports:
    /// - uncompressed lat/long → <c>=DDMM.mmN/DDDMM.mmWsymcomment</c>
    ///   (symbol table between lat/lon: <c>/</c> primary or <c>\</c> alternate; symbol code after lon)
    /// - already-complete reports starting with <c>!</c>/<c>=</c>/<c>/</c>/<c>@</c>/Mic-E/` → pass-through + comment
    /// - compressed body (symbol-table + 8 base-91 + symbol…) → <c>=</c> + body + comment
    /// When <paramref name="symbolTable"/> / <paramref name="symbolCode"/> are set, they override
    /// the uncompressed table/code used for TX (replacing omitted or embedded defaults).
    /// </summary>
    public static byte[] BuildPositionInfo(
        string? location,
        string? comment,
        char? symbolTable = null,
        char? symbolCode = null)
    {
        var table = NormalizeSymbolTable(symbolTable);
        var code = NormalizeSymbolCode(symbolCode);
        var cmt = SanitizeComment(comment);
        var loc = (location ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(loc))
            loc = $"0000.00N{table}00000.00E{code}";

        // Complete report with DTI (! = ; ` ' ). '/' and '@' may also be DTIs (timestamped)
        // but can collide with a compressed body that begins with symbol table '/' — check that next.
        if (loc.Length > 0 && loc[0] is '!' or '=' or ';' or '`' or '\'')
            return Encoding.ASCII.GetBytes(AppendComment(loc, cmt));

        // Compressed position body (symbol table + 8× base-91 + symbol…), with or without DTI.
        if (LooksLikeCompressedBody(loc))
            return Encoding.ASCII.GetBytes(AppendComment("=" + loc, cmt));

        // Timestamped position reports (/… or @…) or other complete DTI forms.
        if (loc.Length > 0 && loc[0] is '/' or '@')
            return Encoding.ASCII.GetBytes(AppendComment(loc, cmt));

        // Uncompressed lat/long — use '=' (messaging capable, no timestamp).
        // Force configured table/code only when the caller passed explicit overrides (TX from settings).
        var forceSymbol = symbolTable.HasValue || symbolCode.HasValue;
        if (TryNormalizeUncompressed(loc, out var normalized, table, code, forceSymbol))
            return Encoding.ASCII.GetBytes("=" + normalized + cmt);

        // Last resort: treat as raw position payload after '='.
        return Encoding.ASCII.GetBytes("=" + loc + cmt);
    }

    public static string NormalizeAddressee(string addressee)
    {
        var raw = (addressee ?? string.Empty).Trim().ToUpperInvariant();
        // Keep callsign-SSID / bulletin names; strip illegal chars for the 9-char field.
        var sb = new StringBuilder(MessageAddresseeWidth);
        foreach (var c in raw)
        {
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-')
                sb.Append(c);
            if (sb.Length == MessageAddresseeWidth)
                break;
        }

        return sb.ToString().PadRight(MessageAddresseeWidth);
    }

    /// <summary>
    /// UI/input form of an APRS message addressee: uppercase A–Z/0–9/- only, max
    /// <see cref="MessageAddresseeWidth"/> (9) including SSID — no space padding.
    /// </summary>
    public static string ClampAddresseeInput(string? addressee) =>
        NormalizeAddressee(addressee ?? string.Empty).TrimEnd();

    public static string SanitizeMessageText(string? body)
    {
        if (string.IsNullOrEmpty(body))
            return string.Empty;

        var sb = new StringBuilder(Math.Min(body.Length, MessageTextMaxLength));
        foreach (var c in body)
        {
            // Spec: printable ASCII except | ~ { (TNC switch / msg-id introducer).
            if (c is < (char)0x20 or > (char)0x7E)
                continue;
            if (c is '|' or '~' or '{')
                continue;
            sb.Append(c);
            if (sb.Length >= MessageTextMaxLength)
                break;
        }

        return sb.ToString();
    }

    public static string NormalizeMessageId(string? messageId)
    {
        if (string.IsNullOrWhiteSpace(messageId))
            return string.Empty;

        var sb = new StringBuilder(MessageIdMaxLength);
        foreach (var c in messageId.Trim().ToUpperInvariant())
        {
            if (c is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
                sb.Append(c);
            if (sb.Length >= MessageIdMaxLength)
                break;
        }

        return sb.ToString();
    }

    public static string SanitizeComment(string? comment)
    {
        if (string.IsNullOrEmpty(comment))
            return string.Empty;

        var sb = new StringBuilder(Math.Min(comment.Length, CommentMaxLength));
        foreach (var c in comment)
        {
            if (c is < (char)0x20 or > (char)0x7E)
                continue;
            if (c is '|' or '~')
                continue;
            sb.Append(c);
            if (sb.Length >= CommentMaxLength)
                break;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Normalize uncompressed coords to <c>DDMM.mmN/DDDMM.mmWsym</c>.
    /// Layout: lat, symbol table (<c>/</c> or <c>\</c>), lon, symbol code.
    /// </summary>
    /// <param name="forceSymbol">
    /// When true, <paramref name="symbolTable"/> / <paramref name="symbolCode"/> replace any table/code
    /// already present in <paramref name="location"/> (used for TX from APRS Config).
    /// </param>
    public static bool TryNormalizeUncompressed(
        string location,
        out string normalized,
        char? symbolTable = null,
        char? symbolCode = null,
        bool forceSymbol = false)
    {
        normalized = string.Empty;
        var m = UncompressedLatLon().Match(location.Trim());
        if (!m.Success)
            return false;

        var lat = m.Groups[1].Value.ToUpperInvariant();
        var lon = m.Groups[3].Value.ToUpperInvariant();
        var table = forceSymbol
            ? NormalizeSymbolTable(symbolTable)
            : m.Groups[2].Value[0];
        if (table is not ('/' or '\\'))
            table = NormalizeSymbolTable(symbolTable);

        char symbol;
        if (forceSymbol)
            symbol = NormalizeSymbolCode(symbolCode);
        else if (m.Groups[4].Success && m.Groups[4].Value.Length > 0)
            symbol = m.Groups[4].Value[0];
        else
            symbol = NormalizeSymbolCode(symbolCode);

        // Symbol must be printable ASCII; reject TNC switches.
        if (symbol is '|' or '~' or '{' or '}')
            symbol = DefaultSymbolCode;

        normalized = $"{lat}{table}{lon}{symbol}";
        return true;
    }

    public static char NormalizeSymbolTable(char? table) =>
        table is '/' or '\\' ? table.Value : DefaultSymbolTable;

    public static char NormalizeSymbolCode(char? code)
    {
        if (code is null)
            return DefaultSymbolCode;
        var c = code.Value;
        if (c is < '!' or > '~' or '|' or '~' or '{' or '}')
            return DefaultSymbolCode;
        return c;
    }

    public static bool LooksLikeCompressedBody(string body)
    {
        // Compressed: SymbolTable (/ or \) + 8 base-91 chars + SymbolCode (+ optional csT…).
        if (body.Length < 10)
            return false;
        if (body[0] is not ('/' or '\\'))
            return false;
        for (var i = 1; i <= 8; i++)
        {
            if (body[i] is < '!' or > 'z')
                return false;
        }

        return true;
    }

    private static string AppendComment(string report, string comment)
    {
        if (comment.Length == 0)
            return report;
        // Avoid duplicating an identical trailing comment already present.
        if (report.EndsWith(comment, StringComparison.Ordinal))
            return report;
        return report + comment;
    }

    public static AprsInfo Parse(ReadOnlySpan<byte> information)
    {
        var text = Encoding.ASCII.GetString(information);
        return Parse(text);
    }

    public static AprsInfo Parse(string text)
    {
        // AX.25 / TNC info often ends with CR; strip before classifying fields.
        text = text.TrimEnd('\r', '\n');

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
                    msgId = NormalizeMessageId(rest[(brace + 1)..]);
                    if (msgId.Length == 0)
                        msgId = null;
                    rest = rest[..brace];
                }

                return new AprsInfo
                {
                    Kind = AprsInfoKind.Message,
                    MessageAddressee = addressee,
                    // Strip CR/LF/controls so list rows stay single-line (e.g. ack95).
                    MessageText = SanitizeMessageText(rest),
                    MessageId = msgId,
                    RawText = text
                };
            }
        }

        if (text.Length > 0 && text[0] is '!' or '=' or '/' or '@' or ';' or '`' or '\'' or '>' or 'T' or '_')
        {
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
            Body = SanitizeMessageText(info.MessageText),
            MessageId = string.IsNullOrEmpty(info.MessageId) ? null : NormalizeMessageId(info.MessageId),
            IsOutgoing = false,
            TimestampUtc = UtcTimestamp.Now,
            DigipeaterPath = path,
            HeardDirect = IsDirectPath(path, frame.Digipeaters.Count),
            Destination = frame.Destination.Display,
            RawPacket = frame.ToTnc2()
        };
    }

    public static AprsBeacon ToBeacon(Ax25Frame frame, AprsInfo info)
    {
        var path = frame.PathDisplay;
        var raw = info.PositionOrComment ?? info.RawText;
        AprsCoordinate.TryExtractUncompressed(raw, out var location);
        var destination = frame.Destination.Display;
        var tnc2 = frame.ToTnc2();
        // Prefer decoded lat/lon text for compressed / Mic-E so the tree and detail share coords.
        if (AprsPositionDecoder.TryDecode(raw, destination, out var pos) && pos is not null)
            location = pos.LatitudeDisplay + pos.SymbolTable + pos.LongitudeDisplay + pos.SymbolCode;

        return new AprsBeacon
        {
            Callsign = frame.Source.Display,
            Comment = raw,
            Path = path,
            Location = string.IsNullOrEmpty(location) ? null : location,
            IsOutgoing = false,
            TimestampUtc = UtcTimestamp.Now,
            HeardDirect = IsDirectPath(path, frame.Digipeaters.Count),
            Destination = destination,
            RawPacket = tnc2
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

    // lat + /|\ + lon + optional symbol code
    [GeneratedRegex(@"^(\d{4}\.\d{2}[NnSs])([/\\])(\d{5}\.\d{2}[EeWw])(.?)", RegexOptions.CultureInvariant)]
    private static partial Regex UncompressedLatLon();
}
