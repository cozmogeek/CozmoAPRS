using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsSymbolPickerTests
{
    [Fact]
    public void AllSymbolCodes_CoversHessuSheetRange()
    {
        var codes = AprsSymbolCatalog.AllSymbolCodes().ToList();
        Assert.Equal(AprsSymbolCatalog.LastSymbolCode - AprsSymbolCatalog.FirstSymbolCode + 1, codes.Count);
        Assert.Equal('!', codes[0]);
        Assert.Equal('~', codes[^1]);
    }

    [Fact]
    public void ApplyPickedSymbol_UpdatesTableAndCodeFields()
    {
        var settings = TestSettings.Create();
        settings.Current.Aprs.Callsign = "N0CALL";
        var vm = new AprsConfigViewModel(settings);

        vm.ApplyPickedSymbol('\\', 's');

        Assert.StartsWith("\\", vm.SymbolTable, StringComparison.Ordinal);
        Assert.Equal("s", vm.SymbolCode);
        Assert.Equal('\\', vm.CurrentSymbolTable);
        Assert.Equal('s', vm.CurrentSymbolCode);
    }

    [Fact]
    public void PickerViewModel_BuildsPrimaryAndAlternateGrids()
    {
        var vm = new AprsSymbolPickerViewModel('\\', '>');
        Assert.Equal(1, vm.SelectedTabIndex);
        Assert.Equal(AprsSymbolCatalog.AllSymbolCodes().Count(), vm.PrimarySymbols.Count);
        Assert.Equal(vm.PrimarySymbols.Count, vm.AlternateSymbols.Count);
        Assert.All(vm.PrimarySymbols, i => Assert.Equal('/', i.Table));
        Assert.All(vm.AlternateSymbols, i => Assert.Equal('\\', i.Table));
    }
}
