namespace CozmoAPRS.Services;

/// <summary>Shared application data directory for settings and message persistence.</summary>
public static class AppDataPaths
{
    public static string DirectoryPath { get; } = CreateDirectory();

    public static string SettingsFile => Path.Combine(DirectoryPath, "settings.json");
    public static string MessagesFile => Path.Combine(DirectoryPath, "messages.json");

    private static string CreateDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "CozmoAPRS");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
