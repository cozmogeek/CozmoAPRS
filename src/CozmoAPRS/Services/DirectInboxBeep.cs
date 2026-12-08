using System.Media;
using System.Runtime.Versioning;
using Avalonia.Platform;

namespace CozmoAPRS.Services;

/// <summary>
/// Plays <c>Assets/beep.wav</c> for new Inbox and inbound To=CQ messages (Windows).
/// </summary>
public static class DirectInboxBeep
{
    private static readonly object Gate = new();
    private static byte[]? _wavBytes;
    private static bool _loadAttempted;

    public static void Play()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var bytes = EnsureWavBytes();
        if (bytes is null || bytes.Length == 0)
            return;

        // PlaySync on a worker so we can dispose streams; UI stays responsive.
        _ = Task.Run(() =>
        {
            if (OperatingSystem.IsWindows())
                PlayWindows(bytes);
        });
    }

    [SupportedOSPlatform("windows")]
    private static void PlayWindows(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var player = new SoundPlayer(ms);
            player.PlaySync();
        }
        catch
        {
            // Audio is best-effort — never break message ingest.
        }
    }

    private static byte[]? EnsureWavBytes()
    {
        lock (Gate)
        {
            if (_loadAttempted)
                return _wavBytes;

            _loadAttempted = true;
            try
            {
                var uri = new Uri("avares://CozmoAPRS/Assets/beep.wav");
                if (!AssetLoader.Exists(uri))
                    return null;

                using var stream = AssetLoader.Open(uri);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                _wavBytes = ms.ToArray();
            }
            catch
            {
                _wavBytes = null;
            }

            return _wavBytes;
        }
    }
}
