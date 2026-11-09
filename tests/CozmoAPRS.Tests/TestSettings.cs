using CozmoAPRS.Services;

namespace CozmoAPRS.Tests;

/// <summary>Isolates SettingsService from the user's %APPDATA% settings.json.</summary>
internal static class TestSettings
{
    public static SettingsService Create()
    {
        var path = Path.Combine(Path.GetTempPath(), "cozmoaprs-test-" + Guid.NewGuid().ToString("N") + ".json");
        return new SettingsService(path);
    }
}
