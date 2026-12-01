using System.Globalization;
using System.Text.RegularExpressions;
using CozmoAPRS.Models;

namespace CozmoAPRS.Protocol;

/// <summary>
/// Decode uncompressed, compressed (base-91), and Mic-E position reports per APRS 1.0.1.
/// </summary>
public static partial class AprsPositionDecoder
{
    /// <summary>Decode from an information field + optional AX.25 destination (required for Mic-E).</summary>
    public static bool TryDecode(string? informationField, string? destinationCallsign, out AprsPositionReport? report)
    {
        report = null;
        if (string.IsNullOrEmpty(informationField))
            return false;

        var info = informationField.TrimEnd('\r', '\n');
        if (info.Length == 0)
            return false;

        if (info[0] is '`' or '\'')
            return TryDecodeMicE(info, destinationCallsign, out report);

        var body = info;
        if (body[0] is '!' or '=' or '/' or '@')
        {
            // Timestamped /@ : skip DHM/HMS (7 chars) when present.
            if (body[0] is '/' or '@' && body.Length >= 8 && LooksLikeTimestamp(body.AsSpan(1, 7)))
                body = body[0] + body[8..];
            else
                body = body[1..];
        }

        if (body.Length == 0)
            return false;

        if (LooksLikeCompressed(body))
            return TryDecodeCompressed(body, out report);

        return TryDecodeUncompressed(body, out report);
    }

    /// <summary>Decode from a stored beacon (uses RawPacket info when present).</summary>
    public static bool TryDecodeBeacon(AprsBeacon beacon, out AprsPositionReport? report)
    {
        report = null;
        var dest = beacon.Destination;
        if (TryGetInfoFromTnc2(beacon.RawPacket, out var info, out var tncDest))
        {
            dest ??= tncDest;
            if (TryDecode(info, dest, out report))
                return true;
        }

        var candidate = beacon.Location;
        if (string.IsNullOrWhiteSpace(candidate) && !string.IsNullOrWhiteSpace(beacon.Comment))
            candidate = beacon.Comment;
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        if (TryDecode(candidate, dest, out report))
            return true;
        if (candidate[0] is not ('!' or '=' or '/' or '@' or '`' or '\''))
            return TryDecode("=" + candidate, dest, out report);
        return false;
    }

    public static bool TryGetInfoFromTnc2(string? tnc2, out string info, out string? destination)
    {
        info = string.Empty;
        destination = null;
        if (string.IsNullOrWhiteSpace(tnc2))
            return false;

        var line = tnc2.TrimEnd('\r', '\n');
        var gt = line.IndexOf('>');
        var colon = gt >= 0 ? line.IndexOf(':', gt + 1) : line.IndexOf(':');
        if (colon < 0 || colon + 1 >= line.Length)
            return false;

        info = line[(colon + 1)..];
        if (gt >= 0)
        {
            var destAndPath = line[(gt + 1)..colon];
            var comma = destAndPath.IndexOf(',');
            destination = (comma < 0 ? destAndPath : destAndPath[..comma]).Trim();
            var dash = destination.IndexOf('-');
            if (dash > 0)
                destination = destination[..dash];
        }

        return info.Length > 0;
    }

    private static bool LooksLikeTimestamp(ReadOnlySpan<char> seven) =>
        seven.Length == 7 &&
        char.IsDigit(seven[0]) && char.IsDigit(seven[1]) &&
        char.IsDigit(seven[2]) && char.IsDigit(seven[3]) &&
        char.IsDigit(seven[4]) && char.IsDigit(seven[5]);

    private static bool LooksLikeCompressed(string body) =>
        body.Length >= 13 &&
        IsSymbolTableOrOverlay(body[0]) &&
        IsBase91(body[1]) && IsBase91(body[2]) && IsBase91(body[3]) && IsBase91(body[4]) &&
        IsBase91(body[5]) && IsBase91(body[6]) && IsBase91(body[7]) && IsBase91(body[8]);

    private static bool IsSymbolTableOrOverlay(char c) =>
        c is '/' or '\\' or (>= 'A' and <= 'Z') or (>= 'a' and <= 'j');

    private static bool IsBase91(char c) => c is >= '!' and <= '{';

    private static int Base91Value(ReadOnlySpan<char> chars)
    {
        var v = 0;
        foreach (var ch in chars)
            v = v * 91 + (ch - 33);
        return v;
    }

    public static bool TryDecodeCompressed(string body, out AprsPositionReport? report)
    {
        report = null;
        if (!LooksLikeCompressed(body) || body.Length < 13)
            return false;

        try
        {
            var lat = 90.0 - Base91Value(body.AsSpan(1, 4)) / 380926.0;
            var lon = -180.0 + Base91Value(body.AsSpan(5, 4)) / 190463.0;

            // Symbol table: / \ or overlay (A-Z / a-j→0-9).
            var tableChar = body[0];
            if (tableChar is >= 'a' and <= 'j')
                tableChar = (char)('0' + (tableChar - 'a'));
            var symbol = body[9];

            double? course = null;
            double? speed = null;
            double? altFt = null;

            var c = body[10] - 33;
            var s = body[11] - 33;
            var t = body[12] - 33;
            if (body[10] != ' ')
            {
                if ((t & 0x18) == 0x10)
                    altFt = Math.Pow(1.002, c * 91 + s);
                else if (c is >= 0 and <= 89)
                {
                    course = c == 0 ? 360 : c * 4;
                    speed = Math.Pow(1.08, s) - 1;
                }
            }

            var comment = body.Length > 13 ? body[13..] : null;
            report = new AprsPositionReport
            {
                Format = AprsPositionFormat.Compressed,
                Latitude = lat,
                Longitude = lon,
                SymbolTable = tableChar,
                SymbolCode = symbol,
                CourseDegrees = course,
                SpeedKnots = speed,
                AltitudeFeet = altFt,
                Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim()
            };
            return true;
        }
        catch
        {
            report = null;
            return false;
        }
    }

    public static bool TryDecodeUncompressed(string body, out AprsPositionReport? report)
    {
        report = null;
        var m = UncompressedLatLon().Match(body);
        if (!m.Success)
            return false;

        if (!TryParseAprsLat(m.Groups[1].Value, out var lat) ||
            !TryParseAprsLon(m.Groups[3].Value, out var lon))
            return false;

        var table = m.Groups[2].Value[0];
        var symbol = m.Groups[4].Success && m.Groups[4].Value.Length > 0
            ? m.Groups[4].Value[0]
            : AprsCodec.DefaultSymbolCode;

        double? course = null;
        double? speed = null;
        var rest = body[m.Length..];
        var cse = CourseSpeed().Match(rest);
        if (cse.Success)
        {
            if (int.TryParse(cse.Groups[1].Value, out var cseDeg) && cseDeg != 0)
                course = cseDeg;
            if (int.TryParse(cse.Groups[2].Value, out var spd))
                speed = spd;
            rest = rest[cse.Length..];
        }

        report = new AprsPositionReport
        {
            Format = AprsPositionFormat.Uncompressed,
            Latitude = lat,
            Longitude = lon,
            SymbolTable = table,
            SymbolCode = symbol,
            CourseDegrees = course,
            SpeedKnots = speed,
            Comment = string.IsNullOrWhiteSpace(rest) ? null : rest.Trim()
        };
        return true;
    }

    public static bool TryDecodeMicE(string informationField, string? destinationCallsign, out AprsPositionReport? report)
    {
        report = null;
        if (string.IsNullOrEmpty(informationField) || informationField[0] is not ('`' or '\''))
            return false;

        var dest = (destinationCallsign ?? string.Empty).Trim().ToUpperInvariant();
        var dash = dest.IndexOf('-');
        if (dash > 0)
            dest = dest[..dash];
        if (dest.Length != 6)
            return false;

        var body = informationField[1..];
        if (body.Length < 8)
            return false;

        var digits = new char[6];
        var msgBits = new char[3];
        for (var i = 0; i < 6; i++)
        {
            var ch = dest[i];
            int digit;
            if (ch is >= '0' and <= '9')
                digit = ch - '0';
            else if (ch is >= 'A' and <= 'J')
                digit = ch - 'A';
            else if (ch is >= 'P' and <= 'Y')
                digit = ch - 'P';
            else if (ch is 'K' or 'L' or 'Z')
                digit = -1;
            else
                return false;

            digits[i] = digit < 0 ? ' ' : (char)('0' + digit);
        }

        for (var i = 0; i < 3; i++)
        {
            var ch = dest[i];
            if (ch is >= '0' and <= '9' or 'L')
                msgBits[i] = '0';
            else if (ch is >= 'P' and <= 'Z')
                msgBits[i] = '1';
            else if (ch is >= 'A' and <= 'K')
                msgBits[i] = '2';
            else
                msgBits[i] = '0';
        }

        var north = dest[3] >= 'P';
        var lonOffset = dest[4] >= 'P';
        var west = dest[5] >= 'P';

        var latStr = new string(digits).Replace(' ', '0');
        if (!int.TryParse(latStr.AsSpan(0, 2), out var latDeg) ||
            !double.TryParse(
                latStr.AsSpan(2, 2).ToString() + "." + latStr[4..6],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var latMin))
            return false;

        var lat = latDeg + latMin / 60.0;
        if (!north)
            lat = -lat;

        var d = body[0] - 28;
        var minutes = body[1] - 28;
        var hundredths = body[2] - 28;
        if (lonOffset)
            d += 100;
        if (d is >= 190 and <= 199)
            d -= 190;
        else if (d is >= 180 and <= 189)
            d -= 80;
        if (minutes >= 60)
            minutes -= 60;

        var lon = d + (minutes + hundredths / 100.0) / 60.0;
        if (west)
            lon = -lon;

        var sp = body[3] - 28;
        var dc = body[4] - 28;
        var se = body[5] - 28;
        var speed = sp * 10 + dc / 10;
        var course = (dc % 10) * 100 + se;
        if (speed >= 800)
            speed -= 800;
        if (course >= 400)
            course -= 400;

        var symbol = body[6];
        var table = body[7];

        string? comment = body.Length > 8 ? body[8..] : null;
        double? altFt = null;
        if (!string.IsNullOrEmpty(comment))
        {
            var altMatch = MicEAltitude().Match(comment);
            if (altMatch.Success)
            {
                var altM = Base91Value(altMatch.Groups[1].Value.AsSpan()) - 10000;
                altFt = altM / 0.3048;
                comment = comment.Remove(altMatch.Index, altMatch.Length);
            }
        }

        var mtypeKey = new string(msgBits).Replace('2', '1');
        MicEMessageTypes.TryGetValue(mtypeKey, out var mtype);

        report = new AprsPositionReport
        {
            Format = AprsPositionFormat.MicE,
            Latitude = lat,
            Longitude = lon,
            SymbolTable = table,
            SymbolCode = symbol,
            CourseDegrees = course == 0 ? null : course,
            SpeedKnots = speed,
            AltitudeFeet = altFt,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            MicEMessageType = mtype
        };
        return true;
    }

    private static bool TryParseAprsLat(string token, out double degrees)
    {
        degrees = 0;
        if (token.Length < 8)
            return false;
        if (!int.TryParse(token.AsSpan(0, 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var deg))
            return false;
        if (!double.TryParse(token.AsSpan(2, 5), NumberStyles.Float, CultureInfo.InvariantCulture, out var min))
            return false;
        var hemi = char.ToUpperInvariant(token[^1]);
        degrees = deg + min / 60.0;
        if (hemi == 'S')
            degrees = -degrees;
        else if (hemi != 'N')
            return false;
        return true;
    }

    private static bool TryParseAprsLon(string token, out double degrees)
    {
        degrees = 0;
        if (token.Length < 9)
            return false;
        if (!int.TryParse(token.AsSpan(0, 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var deg))
            return false;
        if (!double.TryParse(token.AsSpan(3, 5), NumberStyles.Float, CultureInfo.InvariantCulture, out var min))
            return false;
        var hemi = char.ToUpperInvariant(token[^1]);
        degrees = deg + min / 60.0;
        if (hemi == 'W')
            degrees = -degrees;
        else if (hemi != 'E')
            return false;
        return true;
    }

    private static readonly Dictionary<string, string> MicEMessageTypes = new(StringComparer.Ordinal)
    {
        ["111"] = "M0: Off Duty",
        ["110"] = "M1: En Route",
        ["101"] = "M2: In Service",
        ["100"] = "M3: Returning",
        ["011"] = "M4: Committed",
        ["010"] = "M5: Special",
        ["001"] = "M6: Priority",
        ["000"] = "Emergency"
    };

    [GeneratedRegex(@"^(\d{4}\.\d{2}[NnSs])([/\\])(\d{5}\.\d{2}[EeWw])(.?)", RegexOptions.CultureInvariant)]
    private static partial Regex UncompressedLatLon();

    [GeneratedRegex(@"^(\d{3})/(\d{3})", RegexOptions.CultureInvariant)]
    private static partial Regex CourseSpeed();

    [GeneratedRegex(@"([!-{]{3})\}", RegexOptions.CultureInvariant)]
    private static partial Regex MicEAltitude();
}
