using System.Reflection;
using Avalonia.Platform;
using CozmoAPRS.Protocol;

namespace CozmoAPRS.Services;

/// <summary>
/// Loads / refreshes aprs-deviceid <c>tocalls.yaml</c>: seed asset → local cache → weekly HTTP refresh
/// with a random offset (one-shot timer while the app runs; not constant network polling).
/// </summary>
public sealed class AprsDeviceIdService : IAsyncDisposable
{
    /// <summary>Published source YAML from https://github.com/aprsorg/aprs-deviceid</summary>
    public const string DefaultDownloadUrl =
        "https://raw.githubusercontent.com/aprsorg/aprs-deviceid/main/tocalls.yaml";

    public static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(7);

    /// <summary>Random delay window added on top of the 7-day interval (and for overdue startup).</summary>
    public static readonly TimeSpan RandomOffsetWindow = TimeSpan.FromHours(24);

    private readonly SettingsService _settings;
    private readonly string _cachePath;
    private readonly string _downloadUrl;
    private readonly Func<CancellationToken, Task<string>>? _downloadOverride;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Timer? _timer;
    private bool _started;

    public AprsDeviceIdService(SettingsService settings)
        : this(settings, Path.Combine(AppDataPaths.DirectoryPath, "aprs-deviceid", "tocalls.yaml"), DefaultDownloadUrl, null)
    {
    }

    /// <summary>Test constructor with injectable cache path / download.</summary>
    public AprsDeviceIdService(
        SettingsService settings,
        string cachePath,
        string downloadUrl,
        Func<CancellationToken, Task<string>>? downloadOverride)
    {
        _settings = settings;
        _cachePath = cachePath;
        _downloadUrl = downloadUrl;
        _downloadOverride = downloadOverride;
    }

    public string CachePath => _cachePath;

    /// <summary>
    /// Load seed/cache into <see cref="AprsTocallLookup"/> and arm the refresh timer.
    /// Safe to call once from UI startup.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started)
                return;
            _started = true;
            _cts = new CancellationTokenSource();
        }

        LoadLocalCatalog();
        ScheduleNextRefresh();
    }

    /// <summary>Force a refresh attempt (tests / manual). Updates last-fetch on success.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var yaml = _downloadOverride is not null
                ? await _downloadOverride(cancellationToken).ConfigureAwait(false)
                : await DownloadAsync(cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(yaml) || !yaml.Contains("tocalls:", StringComparison.Ordinal))
                return;

            var catalog = AprsDeviceIdCatalog.ParseYaml(yaml);
            if (catalog.ExactCount + catalog.WildcardCount == 0)
                return;

            WriteCache(yaml);
            AprsTocallLookup.ReplaceCatalog(catalog);

            _settings.Current.AprsDeviceIdLastFetchUtc = DateTimeOffset.UtcNow;
            _settings.Save();
        }
        catch
        {
            // Keep existing catalog/cache on network or parse failures.
        }
        finally
        {
            ScheduleNextRefresh();
        }
    }

    private void LoadLocalCatalog()
    {
        try
        {
            if (File.Exists(_cachePath))
            {
                var cached = File.ReadAllText(_cachePath);
                var fromCache = AprsDeviceIdCatalog.ParseYaml(cached);
                if (fromCache.ExactCount + fromCache.WildcardCount > 0)
                {
                    AprsTocallLookup.ReplaceCatalog(fromCache);
                    return;
                }
            }
        }
        catch
        {
            // fall through to seed
        }

        var seed = TryReadSeedAsset();
        if (seed is null)
            return;

        var fromSeed = AprsDeviceIdCatalog.ParseYaml(seed);
        if (fromSeed.ExactCount + fromSeed.WildcardCount > 0)
            AprsTocallLookup.ReplaceCatalog(fromSeed);

        try { WriteCache(seed); } catch { /* ignore */ }
    }

    private void ScheduleNextRefresh()
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_cts is null || _cts.IsCancellationRequested)
                return;
            token = _cts.Token;

            _timer?.Dispose();
            _timer = null;

            var delay = ComputeDelayUntilNextRefresh(_settings.Current.AprsDeviceIdLastFetchUtc, DateTimeOffset.UtcNow);
            // Timer dueTime is int ms — clamp to ~24 days max chunks; re-schedule if still early.
            var dueMs = (long)Math.Ceiling(delay.TotalMilliseconds);
            if (dueMs > int.MaxValue)
                dueMs = int.MaxValue;

            _timer = new Timer(OnTimer, null, dueMs, Timeout.Infinite);
        }
    }

    private void OnTimer(object? state)
    {
        CancellationToken token;
        lock (_gate)
        {
            if (_cts is null || _cts.IsCancellationRequested)
                return;
            token = _cts.Token;
        }

        var last = _settings.Current.AprsDeviceIdLastFetchUtc;
        var now = DateTimeOffset.UtcNow;
        // int.MaxValue clamp can wake early for very long delays — only fetch once the 7-day floor is due.
        if (last is not null && now < last.Value + RefreshInterval)
        {
            ScheduleNextRefresh();
            return;
        }

        _ = RefreshAsync(token);
    }

    /// <summary>
    /// Delay until the next fetch: if last fetch is missing/overdue, a short random delay;
    /// otherwise remaining time to (last + 7d) plus a random 0–24h offset.
    /// </summary>
    public static TimeSpan ComputeDelayUntilNextRefresh(DateTimeOffset? lastFetchUtc, DateTimeOffset nowUtc, Random? random = null)
    {
        random ??= Random.Shared;
        var offset = TimeSpan.FromMilliseconds(random.NextDouble() * RandomOffsetWindow.TotalMilliseconds);

        if (lastFetchUtc is null)
        {
            // First run: don't block startup; fetch after a short jittered delay.
            return TimeSpan.FromMinutes(1) +
                   TimeSpan.FromMilliseconds(random.NextDouble() * TimeSpan.FromHours(2).TotalMilliseconds);
        }

        var due = lastFetchUtc.Value + RefreshInterval + offset;
        var delay = due - nowUtc;
        if (delay <= TimeSpan.Zero)
        {
            // Overdue: refresh soon, still jittered so many instances don't stampede.
            return TimeSpan.FromSeconds(30) +
                   TimeSpan.FromMilliseconds(random.NextDouble() * TimeSpan.FromMinutes(30).TotalMilliseconds);
        }

        return delay;
    }

    private async Task<string> DownloadAsync(CancellationToken cancellationToken)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CozmoAPRS/0.1 (+https://github.com/cozmogeek/CozmoAPRS)");
        return await client.GetStringAsync(_downloadUrl, cancellationToken).ConfigureAwait(false);
    }

    private void WriteCache(string yaml)
    {
        var dir = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(_cachePath, yaml);
    }

    private static string? TryReadSeedAsset()
    {
        try
        {
            var uri = new Uri("avares://CozmoAPRS/Assets/aprs-deviceid/tocalls.yaml");
            using var stream = AssetLoader.Open(uri);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            // Headless tests may lack Avalonia assets.
        }

        try
        {
            var asm = Assembly.GetExecutingAssembly().Location;
            var dir = Path.GetDirectoryName(asm);
            if (dir is null)
                return null;
            var path = Path.Combine(dir, "Assets", "aprs-deviceid", "tocalls.yaml");
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        catch
        {
            // ignore
        }

        return null;
    }

    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            _timer?.Dispose();
            _timer = null;
            _started = false;
        }

        return ValueTask.CompletedTask;
    }
}
