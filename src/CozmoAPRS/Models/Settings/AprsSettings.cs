using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Models.Settings;

public sealed class AprsSettings
{
    public string Callsign { get; set; } = string.Empty;

    /// <summary>
    /// Optional 4-character Maidenhead field square (e.g. <c>CN87</c>): two letters A–R, two digits 0–9.
    /// </summary>
    public string Gridsquare { get; set; } = string.Empty;

    /// <summary>
    /// CQ message body (without the trailing <c> @ GRID</c>). Max length leaves room for
    /// <c> @ </c> + 4-char gridsquare within <see cref="Protocol.AprsCodec.MessageTextMaxLength"/>.
    /// </summary>
    public string CqMessage { get; set; } = string.Empty;

    /// <summary>
    /// Characters reserved after the CQ text: space + @ + space + 4-char grid (<c> @ XX99</c> = 7).
    /// </summary>
    public const int CqGridSuffixLength = 7;

    /// <summary>Max CQ message text length so <c>{CqMessage} @ {Grid}</c> fits an APRS message.</summary>
    public const int CqMessageMaxLength = AprsCodec.MessageTextMaxLength - CqGridSuffixLength;

    /// <summary>
    /// APRS uncompressed GPS / position text used on beacon TX (e.g. <c>4903.50N/07201.75W</c>).
    /// Symbol table sits between lat/lon (<c>/</c> primary, <c>\</c> alternate); symbol code follows lon.
    /// </summary>
    public string Location { get; set; } = string.Empty;

    /// <summary>Comment appended after the position on beacon TX.</summary>
    public string BeaconComment { get; set; } = "CozmoAPRS";

    /// <summary>
    /// Uncompressed symbol table between lat and lon: <c>/</c> primary or <c>\</c> alternate.
    /// Applied when encoding TX beacons.
    /// </summary>
    public string SymbolTable { get; set; } = "/";

    /// <summary>
    /// Uncompressed symbol code after longitude (printable APRS symbol). Applied when encoding TX beacons.
    /// </summary>
    public string SymbolCode { get; set; } = "d";

    public string SelectedPath { get; set; } = "ARISS,DP0SNX";
    public bool SendMessageAcknowledgements { get; set; } = true;

    /// <summary>
    /// When false (default), <c>ack</c>/<c>rej</c> rows stay in the store for checkmarks
    /// but are hidden from Inbox/Outbox traffic grids.
    /// </summary>
    public bool ShowAckMessagesInTraffic { get; set; }

    public int RetryCount { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 15;

    public ObservableCollection<string> SavedPaths { get; set; } = new(DefaultPaths);

    public static IReadOnlyList<string> DefaultPaths { get; } =
    [
        "ARISS,DP0SNX",
        "WIDE1-1,WIDE2-2",
        "WIDE1-1",
        "APRSAT",
        "ARISS",
        "TCPIP"
    ];

    [JsonIgnore]
    public bool CanTransmit => !string.IsNullOrWhiteSpace(Callsign);

    /// <summary>
    /// True when <see cref="Callsign"/> is a real station identity (not blank or the
    /// <c>N0CALL</c> placeholder, with or without SSID).
    /// </summary>
    [JsonIgnore]
    public bool HasUsableCallsign => IsUsableStationCallsign(Callsign);

    /// <summary>
    /// Station callsign suitable for APRS-IS login / RF identity — rejects blank and
    /// the <c>N0CALL</c> placeholder (any SSID).
    /// </summary>
    public static bool IsUsableStationCallsign(string? callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign))
            return false;

        var trimmed = callsign.Trim().ToUpperInvariant();
        var dash = trimmed.IndexOf('-');
        var baseCall = dash > 0 ? trimmed[..dash] : trimmed;
        return !string.Equals(baseCall, "N0CALL", StringComparison.Ordinal);
    }

    public char ResolveSymbolTable()
    {
        var t = (SymbolTable ?? string.Empty).Trim();
        if (t.Length > 0 && t[0] is '/' or '\\')
            return t[0];
        return AprsCodec.DefaultSymbolTable;
    }

    public char ResolveSymbolCode()
    {
        var c = (SymbolCode ?? string.Empty).Trim();
        if (c.Length > 0 &&
            c[0] is >= '!' and <= '~' &&
            c[0] is not ('|' or '~' or '{' or '}'))
            return c[0];
        return AprsCodec.DefaultSymbolCode;
    }

    private static readonly Regex MaidenheadFieldSquare =
        new(@"^[A-R]{2}[0-9]{2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// True when empty/whitespace, or a valid 4-character Maidenhead field square (e.g. <c>CN87</c>).
    /// </summary>
    public static bool IsValidGridsquare(string? gridsquare)
    {
        if (string.IsNullOrWhiteSpace(gridsquare))
            return true;
        return MaidenheadFieldSquare.IsMatch(gridsquare.Trim());
    }

    /// <summary>Normalize to uppercase 4-char square, or empty when blank.</summary>
    public static string NormalizeGridsquare(string? gridsquare)
    {
        if (string.IsNullOrWhiteSpace(gridsquare))
            return string.Empty;
        return gridsquare.Trim().ToUpperInvariant();
    }

    /// <summary>Sanitize/truncate CQ message text to <see cref="CqMessageMaxLength"/>.</summary>
    public static string NormalizeCqMessage(string? cqMessage)
    {
        var text = AprsCodec.SanitizeMessageText(cqMessage);
        if (text.Length > CqMessageMaxLength)
            text = text[..CqMessageMaxLength];
        return text.TrimEnd();
    }

    /// <summary>Build CQ TX body: <c>{cqMessage} @ {gridsquare}</c> (spaces around @).</summary>
    public static string BuildCqBody(string? cqMessage, string? gridsquare)
    {
        var msg = NormalizeCqMessage(cqMessage);
        var grid = NormalizeGridsquare(gridsquare);
        return $"{msg} @ {grid}";
    }

    /// <summary>
    /// Tooltip explaining CQ TX format; includes a live example when message + grid are set.
    /// </summary>
    public static string BuildCqFormatToolTip(string? cqMessage, string? gridsquare)
    {
        const string format =
            "Sends an APRS message To=CQ as: {message} @ {gridsquare}";
        var msg = NormalizeCqMessage(cqMessage);
        var grid = NormalizeGridsquare(gridsquare);
        if (string.IsNullOrWhiteSpace(msg) || string.IsNullOrWhiteSpace(grid) || !IsValidGridsquare(grid))
            return format + "\nExample: Listening for ISS @ CN87";

        return format + "\nExample: " + BuildCqBody(msg, grid);
    }

    /// <summary>True when callsign, non-empty CQ text, and valid non-empty gridsquare are set.</summary>
    public bool CanSendCq =>
        CanTransmit &&
        !string.IsNullOrWhiteSpace(CqMessage) &&
        !string.IsNullOrWhiteSpace(Gridsquare) &&
        IsValidGridsquare(Gridsquare);
}
