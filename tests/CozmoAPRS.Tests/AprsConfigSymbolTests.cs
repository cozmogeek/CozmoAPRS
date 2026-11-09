using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsConfigSymbolTests
{
    [Fact]
    public void TryApply_PersistsSymbolTableAndCode_AndRewritesLocation()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        settings.Current.Aprs.Location = "4903.50N/07201.75W>";
        settings.Current.Aprs.SymbolTable = "/";
        settings.Current.Aprs.SymbolCode = "d";

        var vm = new AprsConfigViewModel(settings)
        {
            Callsign = "N0CALL",
            SymbolTable = "\\  Alternate",
            SymbolCode = "-",
            Location = "4903.50N/07201.75W>"
        };

        Assert.True(vm.TryApply(out var error), error);
        Assert.Equal("\\", settings.Current.Aprs.SymbolTable);
        Assert.Equal("-", settings.Current.Aprs.SymbolCode);
        Assert.Equal("4903.50N\\07201.75W-", settings.Current.Aprs.Location);
        Assert.Equal('\\', settings.Current.Aprs.ResolveSymbolTable());
        Assert.Equal('-', settings.Current.Aprs.ResolveSymbolCode());
    }
}
