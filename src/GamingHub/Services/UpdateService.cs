using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace GamingHub.Services;

public sealed record AvailableBuild(
    string Tag,
    string Name,
    string Commit,
    DateTimeOffset PublishedAt,
    string PackageUrl,
    string ChecksumUrl,
    bool IsCurrent)
{
    public string DisplayName => $"{Name} · {PublishedAt.ToLocalTime():yyyy-MM-dd HH:mm}" + (IsCurrent ? " · installiert" : "");
}

public sealed class UpdateService
{
    private const string ReleasesApi = "https://api.github.com/repos/HackerBoy110010/gaming-hub/releases?per_page=10";
    private static readonly HttpClient Client = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GamingHub-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public async Task<IReadOnlyList<AvailableBuild>> CheckForBuildsAsync(CancellationToken cancellationToken = default)
    {
        var currentCommit = ReadInstalledCommit();
        using var response = await Client.GetAsync(ReleasesApi, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        var builds = new List<AvailableBuild>();

        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            if (!release.TryGetProperty("assets", out var assets)) continue;

            string? packageUrl = null;
            string? checksumUrl = null;
            foreach (var asset in assets.EnumerateArray())
            {
                var assetName = asset.GetProperty("name").GetString();
                var assetUrl = asset.GetProperty("browser_download_url").GetString();
                if (assetName == "GamingHub-win-x64.zip") packageUrl = assetUrl;
                else if (assetName == "GamingHub-win-x64.zip.sha256") checksumUrl = assetUrl;
            }
            if (string.IsNullOrWhiteSpace(packageUrl) || string.IsNullOrWhiteSpace(checksumUrl)) continue;

            var body = release.TryGetProperty("body", out var bodyProperty) ? bodyProperty.GetString() ?? "" : "";
            var commit = ReadBodyValue(body, "Commit");
            var publishedText = release.TryGetProperty("published_at", out var published) ? published.GetString() : null;
            var publishedAt = DateTimeOffset.TryParse(publishedText, out var parsedDate) ? parsedDate : DateTimeOffset.MinValue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            var name = release.TryGetProperty("name", out var releaseName) ? releaseName.GetString() : null;

            builds.Add(new AvailableBuild(tag, string.IsNullOrWhiteSpace(name) ? tag : name, commit, publishedAt,
                packageUrl, checksumUrl, !string.IsNullOrWhiteSpace(currentCommit) && string.Equals(currentCommit, commit, StringComparison.OrdinalIgnoreCase)));
        }

        return builds.OrderByDescending(build => build.PublishedAt).ToList();
    }

    public async Task<string> DownloadAndExtractAsync(AvailableBuild build, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var updateRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamingHub-Updates");
        Directory.CreateDirectory(updateRoot);
        var safeTag = string.Concat(build.Tag.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_'));
        var packageDirectory = Path.Combine(updateRoot, safeTag);
        var archivePath = Path.Combine(updateRoot, safeTag + ".zip");
        var partialArchivePath = archivePath + ".download";
        var checksumPath = archivePath + ".sha256";
        var extractionPath = Path.Combine(packageDirectory, "package");

        progress?.Report("Paket wird heruntergeladen …");
        try
        {
            using (var response = await Client.GetAsync(build.PackageUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var destination = new FileStream(partialArchivePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await source.CopyToAsync(destination, cancellationToken);
            }
            File.Move(partialArchivePath, archivePath, overwrite: true);

            progress?.Report("Prüfsumme wird kontrolliert …");
            var checksumText = await Client.GetStringAsync(build.ChecksumUrl, cancellationToken);
            var expectedHash = checksumText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (expectedHash is null || expectedHash.Length != 64 || !expectedHash.All(Uri.IsHexDigit))
                throw new InvalidDataException("Die heruntergeladene Prüfsumme ist ungültig.");

            await using (var packageStream = File.OpenRead(archivePath))
            {
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(packageStream, cancellationToken));
                if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Die Prüfsumme des Update-Pakets stimmt nicht überein. Das Paket wurde nicht installiert.");
            }

            progress?.Report("Paket wird entpackt …");
            if (Directory.Exists(extractionPath)) Directory.Delete(extractionPath, recursive: true);
            Directory.CreateDirectory(extractionPath);
            ZipFile.ExtractToDirectory(archivePath, extractionPath);

            foreach (var requiredFile in new[] { "GamingHub.exe", "Install-GamingHub.ps1", "build-info.json" })
                if (!File.Exists(Path.Combine(extractionPath, requiredFile)))
                    throw new InvalidDataException($"Das Update-Paket ist unvollständig: {requiredFile} fehlt.");

            progress?.Report("Update bereit zur Installation.");
            return extractionPath;
        }
        catch
        {
            if (File.Exists(partialArchivePath)) File.Delete(partialArchivePath);
            throw;
        }
    }

    private static string ReadInstalledCommit()
    {
        try
        {
            var infoPath = Path.Combine(AppContext.BaseDirectory, "build-info.json");
            if (!File.Exists(infoPath)) return "";
            using var document = JsonDocument.Parse(File.ReadAllText(infoPath));
            return document.RootElement.TryGetProperty("commit", out var commit) ? commit.GetString() ?? "" : "";
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return ""; }
    }

    private static string ReadBodyValue(string body, string key)
    {
        var prefix = key + ":";
        var line = body.Split('\n').FirstOrDefault(value => value.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return line is null ? "" : line.Trim()[(prefix.Length)..].Trim();
    }
}
