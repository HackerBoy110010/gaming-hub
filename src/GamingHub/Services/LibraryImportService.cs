using System.Security;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed record LibraryImportMatch(LibraryItem Existing, LibraryItem Installed);

public sealed record LibraryImportResult(int SteamFound, int EpicFound, IReadOnlyList<LibraryItem> NewGames)
{
    public int ExistingCount { get; init; }
    public IReadOnlyList<LibraryImportMatch> ExistingMatches { get; init; } = [];
}

/// <summary>Imports locally installed titles from Steam and Epic Games Launcher manifests. No account or network data is used.</summary>
public sealed class LibraryImportService
{
    private static readonly Regex VdfPathRegex = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AppIdRegex = new("\"appid\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AppNameRegex = new("\"name\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StateFlagsRegex = new("\"StateFlags\"\\s+\"(\\d+)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public LibraryImportResult ScanInstalledGames(IReadOnlyCollection<LibraryItem> existingItems)
    {
        var candidates = new List<LibraryItem>();
        var steamFound = ScanSteam(candidates);
        var epicFound = ScanEpic(candidates);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var newGames = new List<LibraryItem>();
        var matches = new List<LibraryImportMatch>();
        var existingCount = 0;

        foreach (var candidate in candidates)
        {
            if (!seenIds.Add(candidate.ExternalId)) continue;
            var existing = existingItems.FirstOrDefault(item =>
                string.Equals(item.ExternalId, candidate.ExternalId, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(item.LaunchKind, "Uri", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(item.Target?.Trim(), candidate.Target, StringComparison.OrdinalIgnoreCase)) ||
                (item.ExternalId.StartsWith("owned-list:", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(item.Category, candidate.Category, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(item.Name.Trim(), candidate.Name.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (existing is not null)
            {
                existingCount++;
                if (existing.ExternalId.StartsWith("owned-list:", StringComparison.OrdinalIgnoreCase))
                    matches.Add(new LibraryImportMatch(existing, candidate));
                continue;
            }
            newGames.Add(candidate);
        }

        return new LibraryImportResult(steamFound, epicFound, newGames)
        {
            ExistingCount = existingCount,
            ExistingMatches = matches
        };
    }

    private static int ScanSteam(List<LibraryItem> games)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        TryAddSteamRoot(roots, ReadRegistryString(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Valve\Steam", "SteamPath"));
        TryAddSteamRoot(roots, ReadRegistryString(RegistryHive.CurrentUser, RegistryView.Registry32, @"Software\Valve\Steam", "SteamPath"));
        TryAddSteamRoot(roots, ReadRegistryString(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"));
        TryAddSteamRoot(roots, ReadRegistryString(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"));
        TryAddSteamRoot(roots, ReadRegistryString(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"));
        TryAddSteamRoot(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        TryAddSteamRoot(roots, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"));

        foreach (var root in roots.ToArray())
        {
            var libraryFile = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(libraryFile)) continue;
            try
            {
                var text = File.ReadAllText(libraryFile);
                foreach (Match match in VdfPathRegex.Matches(text))
                    TryAddSteamRoot(roots, match.Groups[1].Value.Replace("\\\\", "\\", StringComparison.Ordinal));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        var found = 0;
        foreach (var root in roots)
        {
            var steamApps = Path.Combine(root, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            foreach (var manifestPath in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var text = File.ReadAllText(manifestPath);
                    var appId = AppIdRegex.Match(text);
                    var name = AppNameRegex.Match(text);
                    if (!appId.Success || !name.Success) continue;
                    var state = StateFlagsRegex.Match(text);
                    if (state.Success && int.TryParse(state.Groups[1].Value, out var stateFlags) && (stateFlags & 4) == 0) continue;

                    var gameName = name.Groups[1].Value;
                    if (gameName.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)) continue;
                    found++;
                    games.Add(new LibraryItem
                    {
                        Name = gameName,
                        Category = "Steam",
                        LaunchKind = "Uri",
                        Target = $"steam://rungameid/{appId.Groups[1].Value}",
                        ExternalId = $"steam:{appId.Groups[1].Value}"
                    });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return found;
    }

    private static int ScanEpic(List<LibraryItem> games)
    {
        var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifests)) return 0;

        var found = 0;
        foreach (var manifestPath in Directory.EnumerateFiles(manifests, "*.item", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = document.RootElement;
                if (!TryReadString(root, "AppName", out var appName) ||
                    !TryReadString(root, "DisplayName", out var displayName) ||
                    !TryReadString(root, "InstallLocation", out var installLocation)) continue;
                if (!Directory.Exists(Environment.ExpandEnvironmentVariables(installLocation))) continue;
                if (root.TryGetProperty("bIsApplication", out var isApplication) && isApplication.ValueKind == JsonValueKind.False) continue;

                found++;
                var encodedAppName = Uri.EscapeDataString(appName);
                games.Add(new LibraryItem
                {
                    Name = displayName,
                    Category = "Epic Games",
                    LaunchKind = "Uri",
                    Target = $"com.epicgames.launcher://apps/{encodedAppName}?action=launch&silent=true",
                    ExternalId = $"epic:{appName}"
                });
            }
            catch (JsonException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return found;
    }

    private static bool TryReadString(JsonElement element, string name, out string value)
    {
        value = "";
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String &&
               !string.IsNullOrWhiteSpace(value = property.GetString() ?? "");
    }

    private static string? ReadRegistryString(RegistryHive hive, RegistryView view, string subKeyPath, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var subKey = baseKey.OpenSubKey(subKeyPath);
            return subKey?.GetValue(valueName) as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static void TryAddSteamRoot(HashSet<string> roots, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var root = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            if (Directory.Exists(Path.Combine(root, "steamapps"))) roots.Add(root);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { }
    }
}
