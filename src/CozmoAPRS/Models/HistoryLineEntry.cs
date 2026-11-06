using System.Text.Json;
using System.Text.Json.Serialization;

namespace CozmoAPRS.Models;

public enum HistoryLineKind
{
    /// <summary>Default heard / other traffic.</summary>
    Normal = 0,

    /// <summary>Locally transmitted (own sent) message or beacon.</summary>
    OwnSent = 1,

    /// <summary>RF-heard packet that was successfully RF→iGated to APRS-IS.</summary>
    Igated = 2,

    /// <summary>APRS-IS login / server / iGate write failure (shown in history).</summary>
    AprsIsError = 3,

    /// <summary>APRS-IS debug (connect/disconnect / # logresp / iGate submit) when logging is enabled.</summary>
    AprsIsDebug = 4
}

/// <summary>One row in the message-history pane (UTC+Z text + display kind).</summary>
[JsonConverter(typeof(HistoryLineEntryJsonConverter))]
public sealed class HistoryLineEntry : System.ComponentModel.INotifyPropertyChanged
{
    private HistoryLineKind _kind;

    public string Text { get; set; } = string.Empty;

    public HistoryLineKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value)
                return;
            _kind = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Kind)));
        }
    }

    public DateTimeOffset TimestampUtc { get; set; } = UtcTimestamp.Now;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Accepts legacy plain-string history rows and object rows.</summary>
public sealed class HistoryLineEntryJsonConverter : JsonConverter<HistoryLineEntry>
{
    public override HistoryLineEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return new HistoryLineEntry
            {
                Text = reader.GetString() ?? string.Empty,
                Kind = HistoryLineKind.Normal
            };
        }

        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected string or object for history line.");

        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty
            : root.TryGetProperty("Text", out var t2) ? t2.GetString() ?? string.Empty
            : string.Empty;

        var kind = HistoryLineKind.Normal;
        if (root.TryGetProperty("kind", out var k) || root.TryGetProperty("Kind", out k))
        {
            if (k.ValueKind == JsonValueKind.Number && k.TryGetInt32(out var n))
                kind = (HistoryLineKind)n;
            else if (k.ValueKind == JsonValueKind.String &&
                     Enum.TryParse<HistoryLineKind>(k.GetString(), ignoreCase: true, out var parsed))
                kind = parsed;
        }

        DateTimeOffset ts = UtcTimestamp.Now;
        if ((root.TryGetProperty("timestampUtc", out var tsEl) || root.TryGetProperty("TimestampUtc", out tsEl)) &&
            tsEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(tsEl.GetString(), out var parsedTs))
        {
            ts = parsedTs;
        }

        return new HistoryLineEntry { Text = text, Kind = kind, TimestampUtc = ts };
    }

    public override void Write(Utf8JsonWriter writer, HistoryLineEntry value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("text", value.Text);
        writer.WriteString("kind", value.Kind.ToString());
        writer.WriteString("timestampUtc", value.TimestampUtc.ToUniversalTime().ToString("o"));
        writer.WriteEndObject();
    }
}
