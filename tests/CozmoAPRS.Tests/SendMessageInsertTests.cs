using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class SendMessageInsertTests
{
    [Theory]
    [InlineData("Hello", 5, "599", "Hello 599", 9)]
    [InlineData("Hello ", 6, "599", "Hello 599", 9)]
    [InlineData("Hello", 0, "599", "599 Hello", 4)]
    [InlineData("Hello there", 5, "599", "Hello 599 there", 9)]
    [InlineData("", 0, "QSL", "QSL", 3)]
    [InlineData("CN87", 4, "73", "CN87 73", 7)]
    public void InsertSnippetAtCaret_AddsSpacesAsNeeded(
        string text,
        int caret,
        string snippet,
        string expected,
        int expectedCaret)
    {
        var next = SendMessageViewModel.InsertSnippetAtCaret(text, caret, snippet, out var newCaret);
        Assert.Equal(expected, next);
        Assert.Equal(expectedCaret, newCaret);
    }

    [Fact]
    public void InsertSnippetAtCaret_RespectsMessageMaxLength()
    {
        var almostFull = new string('A', AprsCodec.MessageTextMaxLength - 2);
        var next = SendMessageViewModel.InsertSnippetAtCaret(almostFull, almostFull.Length, "599", out _);
        Assert.Equal(AprsCodec.MessageTextMaxLength, next.Length);
        Assert.StartsWith(almostFull, next, StringComparison.Ordinal);
    }

    [Fact]
    public void GridSquareButton_UsesConfiguredGrid()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        settings.Current.Aprs.Gridsquare = "cn87";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-send-insert-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var vm = new SendMessageViewModel(settings, messages);
        Assert.True(vm.CanInsertGridSquare);
        Assert.Equal("CN87", vm.GridSquareButtonLabel);

        vm.InsertAtCaret(0, vm.GridSquareButtonLabel);
        Assert.Equal("CN87", vm.Body);
    }

    [Fact]
    public void GridSquareButton_DisabledWhenUnset()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Gridsquare = "";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-send-insert2-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var vm = new SendMessageViewModel(settings, messages);
        Assert.False(vm.CanInsertGridSquare);
        Assert.Equal("Grid", vm.GridSquareButtonLabel);
    }

    [Fact]
    public void ToCallsign_ClampsToNineCharAddresseeIncludingSsid()
    {
        Assert.Equal(9, AprsCodec.MessageAddresseeWidth);
        Assert.Equal("KM7DOS-10", AprsCodec.ClampAddresseeInput("km7dos-10"));
        Assert.Equal("ABCDEFGHI", AprsCodec.ClampAddresseeInput("abcdefghij"));
        Assert.Equal("N0CALL-15", AprsCodec.ClampAddresseeInput("n0call-15-extra"));

        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-send-to-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, new KissTncService(settings), new AprsIsService(settings), store);
        var vm = new SendMessageViewModel(settings, messages, prefillTo: "TOOLONGCALL");
        Assert.Equal("TOOLONGCA", vm.ToCallsign);

        vm.ToCallsign = "w1aw-7xxxxx";
        Assert.Equal("W1AW-7XXX", vm.ToCallsign); // 9-char addressee field
    }
}
