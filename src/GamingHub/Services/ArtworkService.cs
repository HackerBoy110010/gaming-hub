using System.Collections.Concurrent;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using GamingHub.Models;

namespace GamingHub.Services;

/// <summary>Downloads locally cached Steam header artwork for installed Steam games and exact title matches.</summary>
public sealed class ArtworkService
{
    private const int MaxImageBytes = 12 * 1024 * 1024;
    private static readonly Regex SteamUriId = new(@"steam://rungameid/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> ImageLocks = new(StringComparer.Ordinal);
    private static readonly object CacheFileLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public async Task<IReadOnlyDictionary<string, string>> DownloadMissingAsync(
        IReadOnlyCollection<LibraryItem> items,
        string dataFolder,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var artworkFolder = Path.Combine(dataFolder, "Artwork");
        Directory.CreateDirectory(artworkFolder);
        var cachePath = Path.Combine(dataFolder, "artwork-lookup-cache.json");
        var lookups = LoadCache(cachePath);
        var downloaded = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var pending = items
            .Where(item => !item.IsHidden && !item.Category.Equals("Apps", StringComparison.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrWhiteSpace(item.ArtworkPath) || !File.Exists(item.ArtworkPath))
            .ToList();
        using var concurrency = new SemaphoreSlim(3, 3);
        var completed = 0;

        var tasks = pending.Select(async item =>
        {
            await concurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var number = Interlocked.Increment(ref completed);
                progress?.Report($"Cover-Suche {number}/{pending.Count} · {item.Name}");
                var appId = GetInstalledSteamId(item) ?? await FindSteamAppIdAsync(item.Name, lookups, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(appId) || !uint.TryParse(appId, out _)) return;

                var destination = await DownloadAppArtworkAsync(appId, artworkFolder, cancellationToken).ConfigureAwait(false);
                if (destination is not null) downloaded[item.Id] = destination;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException or TaskCanceledException or InvalidOperationException)
            {
                // Artwork is optional: network or source failures leave the game launchable with its local fallback.
            }
            finally { concurrency.Release(); }
        }).ToList();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        SaveCache(cachePath, lookups);
        return downloaded;
    }

    private static async Task<string?> DownloadAppArtworkAsync(string appId, string folder, CancellationToken cancellationToken)
    {
        var gate = ImageLocks.GetOrAdd(appId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var destination = Path.Combine(folder, $"steam-{appId}.jpg");
            if (File.Exists(destination)) return destination;
            var imageUrl = await GetHeaderImageUrlAsync(appId, cancellationToken).ConfigureAwait(false);
            if (imageUrl is null) return null;
            var bytes = await DownloadImageAsync(imageUrl, cancellationToken).ConfigureAwait(false);
            if (bytes is null) return null;
            var temporary = destination + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporary, destination, overwrite: true);
                return destination;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException) { }
            }
        }
        finally { gate.Release(); }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(9) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GamingHub", "1.0"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, image/*;q=0.9, */*;q=0.5");
        return client;
    }

    private static string? GetInstalledSteamId(LibraryItem item)
    {
        if (item.ExternalId.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
        {
            var id = item.ExternalId[6..];
            if (id.All(char.IsDigit) && id.Length > 0) return id;
        }
        var match = SteamUriId.Match(item.Target ?? "");
        return match.Success ? match.Groups["id"].Value : null;
    }

    private static async Task<string?> FindSteamAppIdAsync(
        string title,
        ConcurrentDictionary<string, ArtworkLookup> cache,
        CancellationToken cancellationToken)
    {
        var key = Normalize(title);
        if (key.Length < 4) return null;
        if (cache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.CheckedAtUtc < TimeSpan.FromDays(cached.AppId is null ? 30 : 365))
            return cached.AppId;

        var url = $"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(title)}&l=english&cc=us";
        using var response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        string? matchId = null;
        if (document.RootElement.TryGetProperty("items", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in entries.EnumerateArray())
            {
                if (!entry.TryGetProperty("name", out var name) || !entry.TryGetProperty("id", out var id)) continue;
                if (name.ValueKind != JsonValueKind.String || !int.TryParse(id.ToString(), out var appId)) continue;
                // Avoid silently assigning an unrelated search result's artwork to a game.
                if (!string.Equals(Normalize(name.GetString() ?? ""), key, StringComparison.Ordinal)) continue;
                matchId = appId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            }
        }
        cache[key] = new ArtworkLookup(matchId, DateTime.UtcNow);
        return matchId;
    }

    private static async Task<string?> GetHeaderImageUrlAsync(string appId, CancellationToken cancellationToken)
    {
        var detailsUrl = $"https://store.steampowered.com/api/appdetails?appids={Uri.EscapeDataString(appId)}&filters=basic&l=english";
        try
        {
            using var response = await Http.GetAsync(detailsUrl, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (document.RootElement.TryGetProperty(appId, out var result) &&
                    result.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True &&
                    result.TryGetProperty("data", out var data) && data.TryGetProperty("header_image", out var image) &&
                    image.ValueKind == JsonValueKind.String && IsTrustedArtworkUri(image.GetString(), out var trusted))
                    return trusted;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException) { }

        return $"https://cdn.akamai.steamstatic.com/steam/apps/{Uri.EscapeDataString(appId)}/header.jpg";
    }

    private static bool IsTrustedArtworkUri(string? value, out string trusted)
    {
        trusted = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var host = uri.Host;
        if (!host.EndsWith(".steamstatic.com", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".akamaihd.net", StringComparison.OrdinalIgnoreCase)) return false;
        trusted = uri.AbsoluteUri;
        return true;
    }

    private static async Task<byte[]?> DownloadImageAsync(string url, CancellationToken cancellationToken)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is > MaxImageBytes) return null;
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (mediaType is not null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[32 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > MaxImageBytes) return null;
            output.Write(buffer, 0, read);
        }
        var bytes = output.ToArray();
        var jpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8;
        var png = bytes.Length > 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        return jpeg || png ? bytes : null;
    }

    private static string Normalize(string value) =>
        Regex.Replace(value.Trim().ToLowerInvariant(), @"[^\p{L}\p{N}]", "");

    private static ConcurrentDictionary<string, ArtworkLookup> LoadCache(string path)
    {
        lock (CacheFileLock)
        {
            try
            {
                if (!File.Exists(path)) return new ConcurrentDictionary<string, ArtworkLookup>(StringComparer.Ordinal);
                var loaded = JsonSerializer.Deserialize<Dictionary<string, ArtworkLookup>>(File.ReadAllText(path), JsonOptions) ?? new Dictionary<string, ArtworkLookup>();
                return new ConcurrentDictionary<string, ArtworkLookup>(loaded, StringComparer.Ordinal);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                return new ConcurrentDictionary<string, ArtworkLookup>(StringComparer.Ordinal);
            }
        }
    }

    private static void SaveCache(string path, ConcurrentDictionary<string, ArtworkLookup> cache)
    {
        lock (CacheFileLock)
        {
            var temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(cache, JsonOptions));
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); } catch (IOException) { }
            }
        }
    }

    private sealed record ArtworkLookup(string? AppId, DateTime CheckedAtUtc);
}
