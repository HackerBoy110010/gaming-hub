using System.Net.Http;
using System.Text.Json;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed record SteamOwnedLink(LibraryItem Existing, int AppId, bool IsInstalled);

public sealed record SteamOwnedImportResult(
    IReadOnlyList<LibraryItem> NewGames,
    IReadOnlyList<SteamOwnedLink> ExistingLinks,
    IReadOnlySet<string> OwnedExternalIds,
    IReadOnlySet<string> InstalledExternalIds,
    int TotalOwned);

/// <summary>Opt-in ownership imports. Steam credentials are held only for the request and never persisted.</summary>
public sealed class OwnedLibraryImportService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public async Task<SteamOwnedImportResult> ImportSteamOwnedGamesAsync(
        string steamId64,
        string apiKey,
        IReadOnlyCollection<LibraryItem> existingItems,
        IReadOnlyCollection<LibraryItem> locallyInstalled,
        CancellationToken cancellationToken = default)
    {
        var installedIds = locallyInstalled
            .Select(x => x.ExternalId)
            .Where(x => x.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingIds = existingItems
            .Select(x => x.ExternalId)
            .Where(x => x.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var uri = "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/" +
                  $"?key={Uri.EscapeDataString(apiKey)}&steamid={Uri.EscapeDataString(steamId64)}&include_appinfo=1&include_played_free_games=1";
        HttpResponseMessage response;
        try
        {
            response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("Steam hat nicht rechtzeitig geantwortet. Du kannst es später erneut versuchen.");
        }
        catch (HttpRequestException)
        {
            throw new InvalidOperationException("Steam ist nicht erreichbar. Prüfe die Verbindung und versuche es später erneut.");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException("Steam hat den Besitzimport abgelehnt. Prüfe den API-Schlüssel und die Sichtbarkeit der Spieldetails.");

            JsonDocument document;
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            }
            catch (JsonException)
            {
                throw new InvalidOperationException("Steam hat keine lesbare Besitzliste zurückgegeben.");
            }

            using (document)
            {
                if (!document.RootElement.TryGetProperty("response", out var root) ||
                    !root.TryGetProperty("games", out var games) || games.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException("Steam hat keine Spieleliste geliefert. Stelle sicher, dass die Spieldetails deines Profils öffentlich sichtbar sind.");

                var ownedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var newGames = new List<LibraryItem>();
                var existingLinks = new List<SteamOwnedLink>();
                foreach (var game in games.EnumerateArray())
                {
                    if (!game.TryGetProperty("appid", out var appIdElement) || !appIdElement.TryGetInt32(out var appId) || appId <= 0)
                        continue;
                    var externalId = $"steam:{appId}";
                    if (!ownedIds.Add(externalId)) continue;
                    var installed = installedIds.Contains(externalId);
                    var existing = existingItems.FirstOrDefault(item =>
                        string.Equals(item.ExternalId, externalId, StringComparison.OrdinalIgnoreCase) ||
                        (item.ExternalId.StartsWith("owned-list:", StringComparison.OrdinalIgnoreCase) &&
                         item.Category.Equals("Steam", StringComparison.OrdinalIgnoreCase) &&
                         game.TryGetProperty("name", out var steamName) && steamName.ValueKind == JsonValueKind.String &&
                         string.Equals(NormalizeNameKey(item.Name), NormalizeNameKey(steamName.GetString() ?? ""), StringComparison.OrdinalIgnoreCase)));
                    if (existing is not null)
                    {
                        existingLinks.Add(new SteamOwnedLink(existing, appId, installed));
                        continue;
                    }
                    if (existingIds.Contains(externalId)) continue;

                    var name = game.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                        ? CleanName(nameElement.GetString())
                        : "";
                    if (string.IsNullOrWhiteSpace(name)) name = $"Steam-Spiel {appId}";
                    newGames.Add(new LibraryItem
                    {
                        Name = name,
                        Category = "Steam",
                        LaunchKind = "Uri",
                        Target = $"steam://rungameid/{appId}",
                        ExternalId = externalId,
                        IsInstalled = installed
                    });
                }

                if (games.GetArrayLength() > 0 && ownedIds.Count == 0)
                    throw new InvalidOperationException("Steam hat keine verwertbaren Spiele-IDs geliefert.");
                return new SteamOwnedImportResult(newGames, existingLinks, ownedIds, installedIds, ownedIds.Count);
            }
        }
    }

    public static IReadOnlyList<LibraryItem> ReadOwnedNameList(
        string filePath, string category, IReadOnlyCollection<LibraryItem> existingItems,
        IReadOnlyCollection<LibraryItem>? locallyInstalled = null)
    {
        var names = Path.GetExtension(filePath).Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? ReadJsonNames(filePath)
            : ReadLineNames(filePath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existing = existingItems
            .Where(x => x.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .Select(x => NormalizeNameKey(x.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installedByName = (locallyInstalled ?? [])
            .Where(x => x.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => NormalizeNameKey(x.Name), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<LibraryItem>();

        foreach (var rawName in names)
        {
            var name = CleanName(rawName);
            var key = NormalizeNameKey(name);
            if (key.Length == 0 || !seen.Add(key) || existing.Contains(key)) continue;
            installedByName.TryGetValue(key, out var installed);
            result.Add(new LibraryItem
            {
                Name = name,
                Category = category,
                LaunchKind = installed?.LaunchKind ?? "Uri",
                Target = installed?.Target ?? "",
                ExternalId = installed?.ExternalId ?? $"owned-list:{category.ToLowerInvariant()}:{key}",
                IsInstalled = installed is not null
            });
            if (result.Count >= 5000) break;
        }
        return result;
    }

    private static IEnumerable<string> ReadJsonNames(string filePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(filePath));
        var root = document.RootElement;
        var games = root.ValueKind == JsonValueKind.Array
            ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("games", out var array) ? array : default;
        if (games.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("JSON muss ein Titel-Array oder ein Objekt mit einem games-Array enthalten.");
        foreach (var entry in games.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String) yield return entry.GetString() ?? "";
            else if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                yield return name.GetString() ?? "";
        }
    }

    private static IEnumerable<string> ReadLineNames(string filePath)
    {
        var lineNumber = 0;
        foreach (var line in File.ReadLines(filePath))
        {
            lineNumber++;
            if (lineNumber == 1 && line.Trim().Equals("name", StringComparison.OrdinalIgnoreCase)) continue;
            var value = FirstCsvField(line).Trim();
            if (value.Length > 0) yield return value;
            if (lineNumber >= 20_000) yield break;
        }
    }

    private static string FirstCsvField(string line)
    {
        var text = line.Trim();
        if (!text.StartsWith('"')) return text.Split(',', 2)[0];
        var result = new System.Text.StringBuilder();
        for (var i = 1; i < text.Length; i++)
        {
            if (text[i] != '"') { result.Append(text[i]); continue; }
            if (i + 1 < text.Length && text[i + 1] == '"') { result.Append('"'); i++; continue; }
            break;
        }
        return result.ToString();
    }

    private static string CleanName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var chars = value.Trim().Where(c => !char.IsControl(c)).Take(180).ToArray();
        return new string(chars).Trim();
    }

    private static string NormalizeNameKey(string value) => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
