using CozmoAPRS.Protocol;
using CozmoAPRS.Services;
using Xunit;

namespace CozmoAPRS.Tests;

public class AprsDeviceIdCatalogTests
{
    private static string SeedYamlPath
    {
        get
        {
            var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            return Path.Combine(repo, "src", "CozmoAPRS", "Assets", "aprs-deviceid", "tocalls.yaml");
        }
    }

    private static AprsDeviceIdCatalog LoadSeed()
    {
        Assert.True(File.Exists(SeedYamlPath), $"Missing seed YAML at {SeedYamlPath}");
        return AprsDeviceIdCatalog.ParseYaml(File.ReadAllText(SeedYamlPath));
    }

    [Fact]
    public void ParseYaml_ResolvesExactAndWildcards()
    {
        var catalog = LoadSeed();
        Assert.True(catalog.ExactCount > 50);
        Assert.True(catalog.WildcardCount > 50);

        Assert.True(catalog.TryResolve("APK003", out var kenwood));
        Assert.Equal("Kenwood TH-D72", kenwood);

        Assert.True(catalog.TryResolve("APDR16", out var droid));
        Assert.Equal("APRSdroid", droid);

        Assert.True(catalog.TryResolve("APDW16", out var dire));
        Assert.Equal("WB2OSZ DireWolf", dire);

        Assert.True(catalog.TryResolve("APWW19", out var aprsisce));
        Assert.Equal("KJ4ERJ APRSIS32", aprsisce);
    }

    [Theory]
    [InlineData("APDR??", "APDR16", true)]
    [InlineData("APDR??", "APDR1", false)]
    [InlineData("APDnnn", "APD123", true)]
    [InlineData("APDnnn", "APD12A", false)]
    [InlineData("APK0??", "APK003", true)]
    public void MatchesWildcard_Rules(string pattern, string code, bool expected) =>
        Assert.Equal(expected, AprsDeviceIdCatalog.MatchesWildcard(code, pattern));

    [Fact]
    public void ExactWinsOverShorterWildcard()
    {
        var catalog = LoadSeed();
        Assert.True(catalog.TryResolve("APK003", out var name));
        Assert.Equal("Kenwood TH-D72", name); // not APK0?? → TH-D7
    }
}

public class AprsDeviceIdServiceTests
{
    [Fact]
    public void ComputeDelay_NullLastFetch_IsShortJittered()
    {
        var delay = AprsDeviceIdService.ComputeDelayUntilNextRefresh(null, DateTimeOffset.UtcNow, new Random(1));
        Assert.True(delay >= TimeSpan.FromMinutes(1));
        Assert.True(delay <= TimeSpan.FromHours(3));
    }

    [Fact]
    public void ComputeDelay_RecentFetch_WaitsNearSevenDays()
    {
        var now = DateTimeOffset.Parse("2026-11-12T12:00:00Z");
        var last = now - TimeSpan.FromDays(1);
        var delay = AprsDeviceIdService.ComputeDelayUntilNextRefresh(last, now, new Random(2));
        Assert.True(delay >= TimeSpan.FromDays(5));
        Assert.True(delay <= TimeSpan.FromDays(7) + AprsDeviceIdService.RandomOffsetWindow);
    }

    [Fact]
    public void ComputeDelay_Overdue_IsShortJittered()
    {
        var now = DateTimeOffset.Parse("2026-11-12T12:00:00Z");
        var last = now - TimeSpan.FromDays(10);
        var delay = AprsDeviceIdService.ComputeDelayUntilNextRefresh(last, now, new Random(3));
        Assert.True(delay >= TimeSpan.FromSeconds(30));
        Assert.True(delay <= TimeSpan.FromMinutes(31));
    }

    [Fact]
    public async Task RefreshAsync_WritesCache_UpdatesSettings_AndCatalog()
    {
        var settingsPath = Path.Combine(Path.GetTempPath(), "cozmoaprs-deviceid-settings-" + Guid.NewGuid() + ".json");
        var cachePath = Path.Combine(Path.GetTempPath(), "cozmoaprs-deviceid-cache-" + Guid.NewGuid() + ".yaml");
        try
        {
            var settings = new SettingsService(settingsPath);
            var yaml = """
                tocalls:
                 - tocall: APK003
                   vendor: Kenwood
                   model: TH-D72
                 - tocall: APDR??
                   vendor: Open Source
                   model: APRSdroid
                """;

            var svc = new AprsDeviceIdService(
                settings,
                cachePath,
                downloadUrl: "https://example.invalid/tocalls.yaml",
                downloadOverride: _ => Task.FromResult(yaml));

            await svc.RefreshAsync();

            Assert.True(File.Exists(cachePath));
            Assert.NotNull(settings.Current.AprsDeviceIdLastFetchUtc);
            Assert.Equal("APK003 (Kenwood TH-D72)", AprsTocallLookup.Format("APK003"));
            Assert.Equal("APDR16 (APRSdroid)", AprsTocallLookup.Format("APDR16"));
        }
        finally
        {
            if (File.Exists(settingsPath)) File.Delete(settingsPath);
            if (File.Exists(cachePath)) File.Delete(cachePath);
        }
    }
}
