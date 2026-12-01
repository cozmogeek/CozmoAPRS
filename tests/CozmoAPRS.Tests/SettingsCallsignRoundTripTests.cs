using System.Text.Json;
using CozmoAPRS.Models.Settings;
using CozmoAPRS.Services;
using CozmoAPRS.ViewModels;
using Xunit;

namespace CozmoAPRS.Tests;

public class SettingsCallsignRoundTripTests
{
    private static JsonSerializerOptions Opts { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    [Fact]
    public void JsonRoundTrip_PreservesCallsign_WithBackslashSymbolTable()
    {
        var original = new AppSettings();
        original.Aprs.Callsign = "KO6MBI-9";
        original.Aprs.Location = "4903.50N\\07201.75W-";
        original.Aprs.SymbolTable = "\\";
        original.Aprs.SymbolCode = "-";

        var json = JsonSerializer.Serialize(original, Opts);
        Assert.Contains("\"callsign\": \"KO6MBI-9\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("canTransmit", json, StringComparison.Ordinal);
        Assert.DoesNotContain("canSendToAprsIs", json, StringComparison.Ordinal);

        var loaded = JsonSerializer.Deserialize<AppSettings>(json, Opts)!;
        Assert.Equal("KO6MBI-9", loaded.Aprs.Callsign);
        Assert.Equal("\\", loaded.Aprs.SymbolTable);
        Assert.Equal("-", loaded.Aprs.SymbolCode);
        Assert.Equal("4903.50N\\07201.75W-", loaded.Aprs.Location);
        Assert.True(loaded.Aprs.CanTransmit);
    }

    [Fact]
    public void TryApply_PersistsCallsign_AndLoadFromRestoresIt()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-callsign-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new SettingsService(path);
            var vm = new AprsConfigViewModel(settings)
            {
                Callsign = "w1aw-1",
                Location = "4903.50N/07201.75W",
                SymbolTable = "/  Primary",
                SymbolCode = ">"
            };
            Assert.True(vm.TryApply(out var error), error);

            var reloaded = new SettingsService(path);
            Assert.Equal("W1AW-1", reloaded.Current.Aprs.Callsign);
            Assert.Equal("/", reloaded.Current.Aprs.SymbolTable);
            Assert.Equal(">", reloaded.Current.Aprs.SymbolCode);

            var vm2 = new AprsConfigViewModel(reloaded);
            Assert.Equal("W1AW-1", vm2.Callsign);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void Load_IgnoresLegacyComputedJsonProperties()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-legacy-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """
                {
                  "aprs": {
                    "callsign": "KO6MBI-9",
                    "location": "4903.50N\\07201.75W-",
                    "symbolTable": "\\",
                    "symbolCode": "-",
                    "canTransmit": true
                  },
                  "aprsIs": {
                    "passcode": "16568",
                    "canSendToAprsIs": true
                  }
                }
                """);

            var settings = new SettingsService(path);
            Assert.Equal("KO6MBI-9", settings.Current.Aprs.Callsign);
            Assert.True(settings.Current.Aprs.CanTransmit);
            Assert.Equal("16568", settings.Current.AprsIs.Passcode);
            Assert.True(settings.Current.AprsIs.CanSendToAprsIs);

            settings.Save();
            var saved = File.ReadAllText(path);
            Assert.Contains("\"callsign\": \"KO6MBI-9\"", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("canTransmit", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("canSendToAprsIs", saved, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
