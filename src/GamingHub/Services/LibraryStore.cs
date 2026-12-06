using System.Text.Json;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamingHub");
    private string LibraryPath => Path.Combine(_folder, "library.json");
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public string DataFolder => _folder;

    public List<LibraryItem> LoadLibrary()
    {
        Directory.CreateDirectory(_folder);
        if (!File.Exists(LibraryPath)) return [];
        try
        {
            var items = JsonSerializer.Deserialize<List<LibraryItem>>(File.ReadAllText(LibraryPath), JsonOptions) ?? [];
            return items.Where(item => !string.IsNullOrWhiteSpace(item.Id)).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            var backup = Path.Combine(_folder, $"library.invalid-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Copy(LibraryPath, backup, overwrite: false); } catch { /* preserve the original if copying fails */ }
            return [];
        }
    }

    public void SaveLibrary(IEnumerable<LibraryItem> items) => AtomicWrite(LibraryPath, JsonSerializer.Serialize(items, JsonOptions));

    public HubSettings LoadSettings()
    {
        Directory.CreateDirectory(_folder);
        if (!File.Exists(SettingsPath)) return new HubSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new HubSettings();
            // Older versions saved zero as the default; migrate that value to the Home/Guide shortcut.
            if (settings.OverlayButtonMask == 0) settings.OverlayButtonMask = 0x0400;
            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new HubSettings(); }
    }

    public void SaveSettings(HubSettings settings) => AtomicWrite(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));

    private void AtomicWrite(string path, string content)
    {
        Directory.CreateDirectory(_folder);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }
}
