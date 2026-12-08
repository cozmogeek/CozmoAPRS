using CozmoAPRS.Models.Settings;
using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class CqSendTests
{
    [Fact]
    public void CqMessageMaxLength_ReservesSevenCharsForGridSuffix()
    {
        Assert.Equal(7, AprsSettings.CqGridSuffixLength);
        Assert.Equal(AprsCodec.MessageTextMaxLength - 7, AprsSettings.CqMessageMaxLength);
        Assert.Equal(60, AprsSettings.CqMessageMaxLength);
    }

    [Fact]
    public void BuildCqBody_UsesSpacesAroundAtAndUpperGrid()
    {
        Assert.Equal("Listening for ISS @ CN87", AprsSettings.BuildCqBody("Listening for ISS", "cn87"));
        Assert.True(AprsSettings.BuildCqBody(new string('A', 80), "CN87").Length
                    <= AprsCodec.MessageTextMaxLength);
    }

    [Fact]
    public void BuildCqFormatToolTip_IncludesLiveExampleWhenSet()
    {
        var empty = AprsSettings.BuildCqFormatToolTip("", "");
        Assert.Contains("To=CQ", empty, StringComparison.Ordinal);
        Assert.Contains("{message} @ {gridsquare}", empty, StringComparison.Ordinal);
        Assert.Contains("Listening for ISS @ CN87", empty, StringComparison.Ordinal);

        var live = AprsSettings.BuildCqFormatToolTip("Hello ISS", "cn87");
        Assert.Contains("Hello ISS @ CN87", live, StringComparison.Ordinal);
    }

    [Fact]
    public void CanSendCq_RequiresCallsignMessageAndGrid()
    {
        var aprs = new AprsSettings();
        Assert.False(aprs.CanSendCq);

        aprs.Callsign = "N0CALL";
        aprs.CqMessage = "Hello";
        Assert.False(aprs.CanSendCq);

        aprs.Gridsquare = "CN87";
        Assert.True(aprs.CanSendCq);

        aprs.CqMessage = "";
        Assert.False(aprs.CanSendCq);
    }

    [Fact]
    public void TryApply_PersistsCqMessageTruncatedToMax()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var longText = new string('B', AprsSettings.CqMessageMaxLength + 10);
        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "N0CALL",
            Gridsquare = "CN87",
            CqMessage = longText
        };

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal(AprsSettings.CqMessageMaxLength, settings.Current.Aprs.CqMessage.Length);
    }

    [Fact]
    public async Task SendCqAsync_ThrowsWhenCqOrGridMissing()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        settings.Current.Aprs.CqMessage = "";
        settings.Current.Aprs.Gridsquare = "CN87";
        var tnc = new KissTncService(settings);
        var aprsIs = new AprsIsService(settings);
        var store = new MessageStoreService(
            Path.Combine(Path.GetTempPath(), "cozmoaprs-cq-" + Guid.NewGuid() + ".json"));
        var messages = new MessageService(settings, tnc, aprsIs, store);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => messages.SendCqAsync());
        Assert.Contains("CQ message", ex.Message, StringComparison.OrdinalIgnoreCase);

        settings.Current.Aprs.CqMessage = "Hello";
        settings.Current.Aprs.Gridsquare = "";
        ex = await Assert.ThrowsAsync<InvalidOperationException>(() => messages.SendCqAsync());
        Assert.Contains("gridsquare", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
