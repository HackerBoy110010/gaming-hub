using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed record SpotifyTrack(string Id, string Name, string Artist, string Album, string Uri, bool IsSaved);

/// <summary>Spotify Web API client using OAuth Authorization Code + PKCE for a desktop app.</summary>
public sealed class SpotifyService : IDisposable
{
    public const string RedirectUri = "http://127.0.0.1:53682/callback/";
    private const string AuthorizeEndpoint = "https://accounts.spotify.com/authorize";
    private const string TokenEndpoint = "https://accounts.spotify.com/api/token";
    private const string ApiEndpoint = "https://api.spotify.com/v1";
    private const string RequiredScopes = "user-read-currently-playing user-library-read user-library-modify";
    private const uint CryptProtectUiForbidden = 0x1;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string _tokenPath;
    private SpotifyToken? _token;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob input, string description, IntPtr entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob input, out IntPtr description, IntPtr entropy,
        IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private sealed class SpotifyToken
    {
        public string ClientId { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public string RefreshToken { get; set; } = "";
        public DateTimeOffset ExpiresAt { get; set; }

        public SpotifyToken() { }
        public SpotifyToken(string clientId, string accessToken, string refreshToken, DateTimeOffset expiresAt) =>
            (ClientId, AccessToken, RefreshToken, ExpiresAt) = (clientId, accessToken, refreshToken, expiresAt);
    }

    public SpotifyService(string dataFolder)
    {
        _tokenPath = Path.Combine(dataFolder, "spotify-token.dat");
        _token = LoadToken();
    }

    public bool IsAuthorized => _token is not null;
    public bool IsAuthorizedFor(string? clientId) => _token is not null && !string.IsNullOrWhiteSpace(clientId) &&
        string.Equals(_token.ClientId, clientId.Trim(), StringComparison.Ordinal);

    public async Task AuthorizeAsync(string clientId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("Trage zuerst in Gaming-Hub-Einstellungen deine Spotify-Client-ID ein.");
        clientId = clientId.Trim();
        using var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        authTimeout.CancelAfter(TimeSpan.FromMinutes(3));
        var authToken = authTimeout.Token;
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        using var listener = new TcpListener(IPAddress.Loopback, 53682);
        listener.Start(1);
        try
        {
            var query = new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["response_type"] = "code",
                ["redirect_uri"] = RedirectUri,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = challenge,
                ["state"] = state,
                ["scope"] = RequiredScopes
            };
            var authorizationUrl = AuthorizeEndpoint + "?" + string.Join("&", query.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
            Process.Start(new ProcessStartInfo(authorizationUrl) { UseShellExecute = true });

            using var client = await listener.AcceptTcpClientAsync(authToken).ConfigureAwait(false);
            var (requestTarget, stream) = await ReadCallbackRequestAsync(client, authToken).ConfigureAwait(false);
            var callback = new Uri(new Uri("http://127.0.0.1"), requestTarget);
            var callbackValues = ParseQuery(callback.Query);
            var responseText = "Spotify-Verknuepfung abgeschlossen. Du kannst dieses Browserfenster schliessen.";
            await WriteCallbackResponseAsync(stream, responseText, authToken).ConfigureAwait(false);

            if (!callbackValues.TryGetValue("state", out var returnedState) || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(returnedState), Encoding.UTF8.GetBytes(state)))
                throw new InvalidOperationException("Spotify-Autorisierung abgebrochen oder ungültig (State-Prüfung fehlgeschlagen).");
            if (callbackValues.TryGetValue("error", out var error))
                throw new InvalidOperationException($"Spotify hat die Autorisierung abgelehnt: {error}");
            if (!callbackValues.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("Spotify hat keinen Autorisierungscode zurückgegeben.");

            using var tokenResponse = await _http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = verifier
            }), authToken).ConfigureAwait(false);
            var tokenBody = await tokenResponse.Content.ReadAsStringAsync(authToken).ConfigureAwait(false);
            if (!tokenResponse.IsSuccessStatusCode)
                throw new InvalidOperationException($"Spotify-Token konnte nicht angefordert werden ({(int)tokenResponse.StatusCode}): {tokenBody}");
            _token = ParseToken(tokenBody, null, clientId);
            SaveToken(_token);
        }
        finally
        {
            listener.Stop();
        }
    }

    public async Task<SpotifyTrack?> GetCurrentTrackAsync(string clientId, CancellationToken cancellationToken = default)
    {
        var token = await GetUsableTokenAsync(clientId, cancellationToken).ConfigureAwait(false);
        using var response = await SendApiRequestAsync(HttpMethod.Get, "/me/player/currently-playing", token, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) return null;
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Spotify-Titel konnte nicht gelesen werden ({(int)response.StatusCode}): {json}");

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("id", out var idValue) || idValue.ValueKind != JsonValueKind.String)
            return null;
        var id = idValue.GetString() ?? "";
        if (id.Length == 0) return null;
        if (item.TryGetProperty("type", out var typeValue) && typeValue.GetString() is { } itemType && itemType != "track")
            return null;
        var name = item.TryGetProperty("name", out var nameValue) ? nameValue.GetString() ?? "Unbekannter Titel" : "Unbekannter Titel";
        var album = "";
        if (item.TryGetProperty("album", out var albumValue) && albumValue.ValueKind == JsonValueKind.Object &&
            albumValue.TryGetProperty("name", out var albumName)) album = albumName.GetString() ?? "";
        var artist = item.TryGetProperty("artists", out var artistValues) && artistValues.ValueKind == JsonValueKind.Array
            ? string.Join(", ", artistValues.EnumerateArray().Select(value => value.TryGetProperty("name", out var artistName) ? artistName.GetString() : null).Where(value => !string.IsNullOrWhiteSpace(value)))
            : "";
        var uri = item.TryGetProperty("uri", out var uriValue) ? uriValue.GetString() ?? $"spotify:track:{id}" : $"spotify:track:{id}";
        using var savedResponse = await SendApiRequestAsync(HttpMethod.Get, $"/me/tracks/contains?ids={Uri.EscapeDataString(id)}", token, cancellationToken).ConfigureAwait(false);
        var savedJson = await savedResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!savedResponse.IsSuccessStatusCode)
            throw new InvalidOperationException($"Spotify-Speicherstatus konnte nicht gelesen werden ({(int)savedResponse.StatusCode}): {savedJson}");
        using var savedDocument = JsonDocument.Parse(savedJson);
        var isSaved = savedDocument.RootElement.ValueKind == JsonValueKind.Array && savedDocument.RootElement.GetArrayLength() > 0 &&
            savedDocument.RootElement[0].ValueKind == JsonValueKind.True;
        return new SpotifyTrack(id, name, artist, album, uri, isSaved);
    }

    public async Task SaveCurrentTrackAsync(string clientId, string trackId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(trackId)) throw new ArgumentException("Spotify-Track-ID fehlt.", nameof(trackId));
        var token = await GetUsableTokenAsync(clientId, cancellationToken).ConfigureAwait(false);
        using var response = await SendApiRequestAsync(HttpMethod.Put, $"/me/tracks?ids={Uri.EscapeDataString(trackId)}", token, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException($"Song konnte nicht zu Spotify „Gefällt mir“-Songs hinzugefügt werden ({(int)response.StatusCode}): {body}");
        }
    }

    public void Disconnect()
    {
        _token = null;
        if (File.Exists(_tokenPath)) File.Delete(_tokenPath);
    }

    private async Task<string> GetUsableTokenAsync(string clientId, CancellationToken cancellationToken)
    {
        if (_token is null) throw new InvalidOperationException("Spotify ist noch nicht verknüpft. Öffne das Overlay und wähle Spotify verbinden.");
        if (!string.Equals(_token.ClientId, clientId.Trim(), StringComparison.Ordinal))
            throw new InvalidOperationException("Die Spotify-Client-ID wurde geändert. Bitte die Spotify-Verknüpfung erneut autorisieren.");
        if (_token.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1)) return _token.AccessToken;
        using var response = await _http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId.Trim(),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = _token.RefreshToken
        }), cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            _token = null;
            try { File.Delete(_tokenPath); } catch { }
            throw new InvalidOperationException($"Spotify-Verknüpfung ist abgelaufen. Bitte erneut anmelden ({(int)response.StatusCode}): {body}");
        }
        _token = ParseToken(body, _token.RefreshToken, _token.ClientId);
        SaveToken(_token);
        return _token.AccessToken;
    }

    private async Task<HttpResponseMessage> SendApiRequestAsync(HttpMethod method, string path, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, ApiEndpoint + path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static SpotifyToken ParseToken(string json, string? fallbackRefreshToken, string clientId)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var access = root.GetProperty("access_token").GetString() ?? throw new InvalidDataException("Spotify hat kein Access-Token geliefert.");
        var refresh = root.TryGetProperty("refresh_token", out var refreshValue) ? refreshValue.GetString() ?? fallbackRefreshToken : fallbackRefreshToken;
        if (string.IsNullOrWhiteSpace(refresh)) throw new InvalidDataException("Spotify hat kein Refresh-Token geliefert.");
        var seconds = root.TryGetProperty("expires_in", out var expiresValue) ? expiresValue.GetInt32() : 3600;
        return new SpotifyToken(clientId, access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds));
    }

    private SpotifyToken? LoadToken()
    {
        if (!File.Exists(_tokenPath)) return null;
        try { return JsonSerializer.Deserialize<SpotifyToken>(Unprotect(File.ReadAllBytes(_tokenPath))); }
        catch { try { File.Delete(_tokenPath); } catch { } return null; }
    }

    private void SaveToken(SpotifyToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_tokenPath)!);
        File.WriteAllBytes(_tokenPath, Protect(JsonSerializer.SerializeToUtf8Bytes(token)));
    }

    private static byte[] Protect(byte[] bytes) => TransformDpapi(bytes, protect: true);
    private static byte[] Unprotect(byte[] bytes) => TransformDpapi(bytes, protect: false);

    private static byte[] TransformDpapi(byte[] bytes, bool protect)
    {
        var inputPointer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, inputPointer, bytes.Length);
        var input = new DataBlob { Length = bytes.Length, Data = inputPointer };
        DataBlob output = default;
        IntPtr description = IntPtr.Zero;
        try
        {
            var succeeded = protect
                ? CryptProtectData(ref input, "Gaming Hub Spotify token", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, out description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);
            if (!succeeded) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "Spotify-Token konnte nicht mit Windows DPAPI geschützt werden.");
            var result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPointer);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
            if (description != IntPtr.Zero) LocalFree(description);
        }
    }

    private static async Task<(string RequestTarget, NetworkStream Stream)> ReadCallbackRequestAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        var firstLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(firstLine)) throw new InvalidOperationException("Spotify-Callback war leer.");
        string? line;
        do { line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false); } while (!string.IsNullOrEmpty(line));
        var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.Ordinal))
            throw new InvalidOperationException("Ungültige Spotify-Callback-Anfrage.");
        return (parts[1], stream);
    }

    private static async Task WriteCallbackResponseAsync(NetworkStream stream, string text, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes($"<!doctype html><html><meta charset=\"utf-8\"><title>Gaming Hub</title><body>{WebUtility.HtmlEncode(text)}</body></html>");
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
            result[key] = value;
        }
        return result;
    }

    private static string Base64Url(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose() => _http.Dispose();
}
