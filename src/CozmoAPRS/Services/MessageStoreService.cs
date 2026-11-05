using System.Text.Json;
using CozmoAPRS.Models;

namespace CozmoAPRS.Services;

/// <summary>
/// Persists messages, beacons, and history to messages.json under the CozmoAPRS app-data folder.
/// Does not touch settings.json.
/// </summary>
public sealed class MessageStoreService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;

    public MessageStoreService() : this(AppDataPaths.MessagesFile)
    {
    }

    public MessageStoreService(string filePath)
    {
        _path = filePath;
    }

    public string FilePath => _path;

    public bool FileExists => File.Exists(_path);

    public MessageStoreData Load()
    {
        if (!File.Exists(_path))
            return new MessageStoreData();

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<MessageStoreData>(json, JsonOptions) ?? new MessageStoreData();
        }
        catch
        {
            return new MessageStoreData();
        }
    }

    public void Save(MessageStoreData data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var json = JsonSerializer.Serialize(data, JsonOptions);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, json);
        File.Copy(temp, _path, overwrite: true);
        File.Delete(temp);
    }
}
