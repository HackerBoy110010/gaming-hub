using System.Text.Json.Serialization;

namespace GamingHub.Models;

public sealed class LibraryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Neues Spiel";
    public string Category { get; set; } = "Spiele";
    // Supported values: Shortcut, Executable, Uri
    public string LaunchKind { get; set; } = "Shortcut";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    // Optional process name used to track actual play time (e.g. javaw for Minecraft).
    public string ProcessName { get; set; } = "";
    // Optional path to a Minecraft Java instance's options.txt.
    public string GameOptionsFile { get; set; } = "";
    // Stable local provider id used to avoid duplicate Steam/Epic imports.
    public string ExternalId { get; set; } = "";
    public string ArtworkPath { get; set; } = "";
    public bool IsInstalled { get; set; } = true;
    public bool IsFavorite { get; set; }
    public bool IsHidden { get; set; }
    public long PlaySeconds { get; set; }

    [JsonIgnore]
    public string Initials
    {
        get
        {
            var words = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return words.Length switch
            {
                0 => "?",
                1 => words[0].Length > 1 ? words[0][..2].ToUpperInvariant() : words[0].ToUpperInvariant(),
                _ => string.Concat(words[0][0], words[^1][0]).ToUpperInvariant()
            };
        }
    }

    [JsonIgnore]
    public string PlaytimeLabel
    {
        get
        {
            var duration = TimeSpan.FromSeconds(PlaySeconds);
            return PlaySeconds < 60 ? "Noch nicht gespielt" : $"{(int)duration.TotalHours}:{duration.Minutes:D2} Std. gespielt";
        }
    }
}

public sealed class HubSettings
{
    // Palette is independent from UI material and atmosphere.
    // Theme axes persist independently so users can mix a material, palette and ambience.
    public string Theme { get; set; } = "Material You"; // legacy palette name, retained for settings migration
    public string PresetId { get; set; } = "liquid-night";
    public string UiStyle { get; set; } = "liquid-glass";
    public string ColorPaletteId { get; set; } = "material-dark";
    public string AccentOverride { get; set; } = "";
    public string AtmosphereId { get; set; } = "cover-ambient";
    public string Density { get; set; } = "comfortable";
    public bool DynamicBackdrop { get; set; } = true;
    public bool HighContrast { get; set; }
    public bool ReduceMotion { get; set; }
    public bool StrongFocus { get; set; } = true;
    // XInput Guide/Home button mask by default; users can replace it with a learned controller chord.
    public uint OverlayButtonMask { get; set; } = 0x0400;
    public bool BorderlessMinecraft { get; set; }
    public double UiScale { get; set; } = 1.4;
    // Minecraft Java guiScale option: 0 keeps the game's current value; 1..4 are per-instance options.
    public int MinecraftGuiScale { get; set; }
    public string SpotifyQuickLink { get; set; } = "";
    public string SpotifyClientId { get; set; } = "";
    public string DiscordVoiceChannelLink { get; set; } = "";
    public bool AutoDownloadArtwork { get; set; } = true;
    public string LibraryFileVersion { get; set; } = "1";
}
