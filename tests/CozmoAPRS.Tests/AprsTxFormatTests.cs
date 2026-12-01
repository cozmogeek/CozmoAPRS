using System.Text;
using CozmoAPRS.Protocol;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsTxFormatTests
{
    [Fact]
    public void Message_Is_Colon_Addressee9_Text_BraceId()
    {
        var bytes = AprsCodec.BuildMessageInfo("n0call-7", "Hello{world|test~x", "01ab");
        var text = Encoding.ASCII.GetString(bytes);

        // :N0CALL-7 :HelloWorldtestx{01AB  — illegal | ~ { stripped from body; id uppercased/limited
        Assert.StartsWith(":", text);
        Assert.Equal(9, text[1..10].Length);
        Assert.Equal("N0CALL-7 ", text[1..10]);
        Assert.Equal(':', text[10]);
        Assert.DoesNotContain("|", text[11..]);
        Assert.DoesNotContain("~", text[11..]);
        Assert.Contains("{01AB", text);
        Assert.Equal(":N0CALL-7 :Helloworldtestx{01AB", text);
    }

    [Fact]
    public void Message_TruncatesBodyTo67()
    {
        var body = new string('A', 80);
        var text = Encoding.ASCII.GetString(AprsCodec.BuildMessageInfo("W1AW", body, "1"));
        var payload = text[11..]; // after ":W1AW     :"
        var brace = payload.IndexOf('{');
        Assert.Equal(67, brace);
        Assert.Equal(67, AprsCodec.SanitizeMessageText(body).Length);
    }

    [Fact]
    public void Comment_TruncatesTo43()
    {
        var comment = new string('C', 60);
        var sanitized = AprsCodec.SanitizeComment(comment);
        Assert.Equal(43, sanitized.Length);
        Assert.Equal(AprsCodec.CommentMaxLength, sanitized.Length);

        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W-", comment));
        Assert.EndsWith(new string('C', 43), text);
        Assert.Equal(20 + 43, text.Length); // =lat/lon/sym (20) + comment
    }

    [Fact]
    public void UncompressedBeacon_UsesEquals_Symbol_AndComment()
    {
        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W", "CozmoAPRS"));

        Assert.Equal("=4903.50N/07201.75WdCozmoAPRS", text);
        Assert.Equal('d', AprsCodec.DefaultSymbolCode);
    }

    [Fact]
    public void UncompressedBeacon_KeepsProvidedSymbol()
    {
        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W>", "Mobile"));
        Assert.Equal("=4903.50N/07201.75W>Mobile", text);

        // Explicit '-' (house) is preserved — only the omitted-symbol default is 'd'.
        var house = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W-", "QTH"));
        Assert.Equal("=4903.50N/07201.75W-QTH", house);
    }

    [Fact]
    public void UncompressedBeacon_ConfigSymbolOverridesEmbedded()
    {
        // Layout: lat + table + lon + code. Config table/code replace embedded ones on TX.
        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("4903.50N/07201.75W>", "Mobile", '\\', '-'));
        Assert.Equal("=4903.50N\\07201.75W-Mobile", text);
    }

    [Fact]
    public void TryNormalizeUncompressed_TableBetweenLatLon_CodeAfterLon()
    {
        Assert.True(AprsCodec.TryNormalizeUncompressed("4903.50N/07201.75W", out var primary));
        Assert.Equal("4903.50N/07201.75Wd", primary);
        Assert.Equal('/', primary[8]);
        Assert.Equal('d', primary[18]);

        Assert.True(AprsCodec.TryNormalizeUncompressed(
            "4903.50N/07201.75W>", out var forced, '\\', 's', forceSymbol: true));
        Assert.Equal("4903.50N\\07201.75Ws", forced);
        Assert.Equal('\\', forced[8]);
        Assert.Equal('s', forced[18]);
    }

    [Fact]
    public void CompressedBeacon_WrappedWithEquals_PlusComment()
    {
        // Minimal compressed body: symbol table + 8 base-91 + symbol code (csT omitted).
        const string compressed = "/5L!!*X.#$";
        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo(compressed, "hi"));
        Assert.Equal("=" + compressed + "hi", text);
        Assert.True(AprsCodec.LooksLikeCompressedBody(compressed));
    }

    [Fact]
    public void FullReportPassThrough_AppendsComment()
    {
        var text = Encoding.ASCII.GetString(
            AprsCodec.BuildPositionInfo("!4903.50N/07201.75W-", "QTH"));
        Assert.Equal("!4903.50N/07201.75W-QTH", text);
    }

    [Fact]
    public void Ax25Ui_Message_UsesConfigPathAsDigis()
    {
        var info = AprsCodec.BuildMessageInfo("W1AW", "ping", "02");
        var ax25 = Ax25Codec.EncodeUiFrame(
            Ax25Address.Parse("APRS"),
            Ax25Address.Parse("N0CALL"),
            Ax25Codec.ParsePath("ARISS,DP0SNX"),
            info);
        Assert.True(Ax25Codec.TryDecode(ax25, out var frame));
        Assert.Equal(Ax25Frame.UiControl, frame!.Control);
        Assert.Equal(Ax25Frame.PidNoLayer3, frame.Pid);
        Assert.Equal(2, frame.Digipeaters.Count);
        Assert.StartsWith("N0CALL>APRS,ARISS,DP0SNX:", frame.ToTnc2());
        Assert.Contains(":W1AW     :ping{02", frame.ToTnc2());
    }
}
