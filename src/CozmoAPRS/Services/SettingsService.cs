using System.Text.Json;
using CozmoAPRS.Models.Settings;

namespace CozmoAPRS.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _settingsPath;

    public AppSettings Current { get; private set; } = new();

    public SettingsService()
        : this(AppDataPaths.SettingsFile)
    {
    }

    /// <summary>Create a settings service that reads/writes a specific JSON file (tests use a temp path).</summary>
    public SettingsService(string settingsPath)
    {
        _settingsPath = string.IsNullOrWhiteSpace(settingsPath)
            ? AppDataPaths.SettingsFile
            : settingsPath;
        Load();
    }

    public void Load()
    {
        if (!File.Exists(_settingsPath))
        {
            Current = new AppSettings();
            EnsureDefaults(Current);
            return;
        }

        try
        {
            var json = File.ReadAllText(_settingsPath);
            Current = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            EnsureDefaults(Current);
        }
        catch
        {
            Current = new AppSettings();
            EnsureDefaults(Current);
        }
    }

    public void Save()
    {
        EnsureDefaults(Current);
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(_settingsPath, json);
    }

    public void RememberCallsign(string callsign)
    {
        if (string.IsNullOrWhiteSpace(callsign))
            return;

        var normalized = callsign.Trim().ToUpperInvariant();
        Current.RecentCallsigns.RemoveAll(c =>
            string.Equals(c, normalized, StringComparison.OrdinalIgnoreCase));
        Current.RecentCallsigns.Insert(0, normalized);
        if (Current.RecentCallsigns.Count > 50)
            Current.RecentCallsigns.RemoveRange(50, Current.RecentCallsigns.Count - 50);
        Save();
    }

    private static void EnsureDefaults(AppSettings settings)
    {
        if (settings.Aprs.SavedPaths.Count == 0)
        {
            foreach (var path in AprsSettings.DefaultPaths)
                settings.Aprs.SavedPaths.Add(path);
        }

        if (settings.AprsIs.Servers.Count == 0)
        {
            foreach (var server in AprsIsSettings.DefaultServers)
                settings.AprsIs.Servers.Add(server);
        }

        if (string.IsNullOrWhiteSpace(settings.Aprs.SelectedPath))
            settings.Aprs.SelectedPath = "ARISS,DP0SNX";

        if (string.IsNullOrWhiteSpace(settings.AprsIs.SelectedServer))
            settings.AprsIs.SelectedServer = "noam.aprs2.net";

        // First-time / blank IS login → RF base callsign + -10 (does not overwrite customs).
        if (string.IsNullOrWhiteSpace(settings.AprsIs.LoginCallsign))
            settings.AprsIs.SyncLoginCallsignWithRfCallsign(null, settings.Aprs.Callsign);
    }
}
