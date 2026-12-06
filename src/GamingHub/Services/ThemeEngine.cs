using GamingHub.Models;

namespace GamingHub.Services;

public sealed record ThemePalette(
    string Id, string Name, string Canvas, string Surface, string Raised, string Accent,
    string AccentContainer, string OnAccent, string Text, string Muted, string Outline,
    string Success, string Danger);

public sealed record UiStyleDefinition(
    string Id, string Name, double CardRadius, double ButtonRadius, double WindowRadius,
    double CardWidth, double CardHeight, double BackdropBlur, string BodyFont, bool GlassMaterial);

public sealed record AtmosphereDefinition(string Id, string Name, string Start, string Middle, string End, bool UsesCoverArtwork);
public sealed record ThemePreset(string Id, string Name, string UiStyleId, string PaletteId, string AtmosphereId, string Density);

public sealed record ThemeResolution(
    ThemePalette Palette, UiStyleDefinition Style, AtmosphereDefinition Atmosphere, string Density,
    bool ReduceMotion, string? Warning)
{
    public string AtmosphereId => Atmosphere.Id;
}

/// <summary>Pure, deterministic resolver for independent visual axes and personal accessibility overrides.</summary>
public static class ThemeEngine
{
    public const string DefaultPresetId = "liquid-night";

    public static IReadOnlyList<ThemePalette> Palettes { get; } =
    [
        new("material-dark", "Material Nacht", "#101116", "#191A22", "#23242E", "#D5C4FF", "#4B3C6C", "#241A35", "#F0EDF6", "#B9B5C4", "#454650", "#A9D4B2", "#FFB4AB"),
        new("oled-black", "OLED Schwarz", "#000000", "#09090D", "#17171D", "#D0BCFF", "#493A66", "#231A32", "#FFFFFF", "#D0CCD8", "#77727F", "#A9D4B2", "#FFB4AB"),
        new("midnight-blue", "Mitternachtsblau", "#0B1019", "#141C29", "#1C2A3B", "#A9C7FF", "#344B72", "#17243A", "#EDF3FF", "#B4C1D6", "#53647A", "#A9D4B2", "#FFB4AB"),
        new("paper-light", "Porzellan Hell", "#F6F1F8", "#F0EAF3", "#E7DFF0", "#604B7A", "#E3D5F7", "#FFFFFF", "#211B26", "#625B68", "#AAA0B0", "#17633B", "#A51F19"),
        new("dragonfire", "Drachenfeuer", "#17131F", "#291F31", "#382A42", "#C83A24", "#6F302B", "#FFFFFF", "#FFF7E6", "#D1C4D2", "#66536D", "#55B978", "#E45C67"),
        new("contrast-dark", "Hoher Kontrast Dunkel", "#000000", "#080808", "#171717", "#FFF36D", "#3D3700", "#000000", "#FFFFFF", "#F0F0F0", "#FFFFFF", "#77FF99", "#FF8C8C"),
        new("contrast-light", "Hoher Kontrast Hell", "#FFFFFF", "#F1F1F1", "#E4E4E4", "#8B0000", "#F5DADA", "#FFFFFF", "#111111", "#303030", "#111111", "#006B35", "#A00000")
    ];

    public static IReadOnlyList<UiStyleDefinition> Styles { get; } =
    [
        new("liquid-glass", "Liquid Glass", 24, 16, 30, 186, 330, 30, "Segoe UI Variable Display, Segoe UI", true),
        new("soft-studio", "Soft Studio", 16, 12, 22, 194, 330, 16, "Segoe UI Variable, Segoe UI", false),
        new("arcade-pixel", "Arcade Pixel", 7, 7, 10, 178, 320, 0, "Consolas, Segoe UI", false)
    ];

    public static IReadOnlyList<AtmosphereDefinition> Atmospheres { get; } =
    [
        new("none", "Keine Atmosphäre", "#00000000", "#00000000", "#00000000", false),
        new("cover-ambient", "Spielcover · weiches Licht", "#00000000", "#00000000", "#00000000", true),
        new("aurora", "Aurora · kühle Lichtschleier", "#363B7CFF", "#2544E1BC", "#00000000", false),
        new("ember", "Glut · warme Lichtschleier", "#38FF6A36", "#24F0A34B", "#00000000", false)
    ];

    public static IReadOnlyList<ThemePreset> Presets { get; } =
    [
        new("liquid-night", "Liquid Night", "liquid-glass", "material-dark", "cover-ambient", "comfortable"),
        new("northern-lights", "Northern Lights", "liquid-glass", "midnight-blue", "aurora", "comfortable"),
        new("porcelain-studio", "Porzellan Studio", "soft-studio", "paper-light", "none", "comfortable"),
        new("arcade-fire", "Arcade Fire", "arcade-pixel", "dragonfire", "ember", "compact"),
        new("accessible-dark", "Klar & kontrastreich · Dunkel", "soft-studio", "contrast-dark", "none", "comfortable"),
        new("accessible-light", "Klar & kontrastreich · Hell", "soft-studio", "contrast-light", "none", "comfortable")
    ];

    public static ThemeResolution Resolve(HubSettings settings)
    {
        var styleId = NormalizeStyleId(settings.UiStyle);
        var paletteId = settings.HighContrast ? "contrast-dark" : NormalizePaletteId(settings.ColorPaletteId);
        var atmosphereId = NormalizeAtmosphereId(settings.AtmosphereId);
        var density = settings.Density is "compact" ? "compact" : "comfortable";
        var style = Styles.First(x => x.Id == styleId);
        var atmosphere = Atmospheres.First(x => x.Id == atmosphereId);
        var palette = Palettes.First(x => x.Id == paletteId);
        var warning = Validate(palette);
        if (warning is not null)
        {
            palette = Palettes.First(x => x.Id == "contrast-dark");
            warning = "Die Farbkombination unterschritt den sicheren Kontrast. Es wurde die geprüfte Palette „Hoher Kontrast Dunkel“ eingesetzt.";
        }
        else if (!string.IsNullOrWhiteSpace(settings.AccentOverride))
        {
            var accent = NormalizeAccentOverride(settings.AccentOverride);
            if (accent is null)
                warning = "Die eigene Akzentfarbe ist ungültig. Die geprüfte Preset-Farbe bleibt aktiv.";
            else if (!settings.HighContrast)
            {
                var whiteContrast = ContrastRatio("#FFFFFF", accent);
                var blackContrast = ContrastRatio("#000000", accent);
                var candidate = palette with { Accent = accent, OnAccent = whiteContrast >= blackContrast ? "#FFFFFF" : "#000000" };
                var accentWarning = Validate(candidate);
                if (accentWarning is null) palette = candidate;
                else warning = $"{accentWarning} Die geprüfte Preset-Farbe bleibt aktiv.";
            }
        }
        return new ThemeResolution(palette, style, atmosphere, density, settings.ReduceMotion, warning);
    }

    public static void ApplyPreset(HubSettings settings, string? presetId)
    {
        var preset = Presets.FirstOrDefault(x => x.Id == presetId) ?? Presets[0];
        settings.PresetId = preset.Id;
        settings.UiStyle = preset.UiStyleId;
        settings.ColorPaletteId = preset.PaletteId;
        settings.AccentOverride = "";
        settings.AtmosphereId = preset.AtmosphereId;
        settings.Density = preset.Density;
        settings.DynamicBackdrop = preset.AtmosphereId == "cover-ambient";
    }

    public static string NormalizeStyleId(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "liquid glass" or "liquid-glass" => "liquid-glass",
        "soft-studio" => "soft-studio",
        "arcade-pixel" => "arcade-pixel",
        _ => "liquid-glass"
    };

    public static string NormalizePaletteId(string? id) => Palettes.Any(x => x.Id == id) ? id! : "material-dark";
    public static string NormalizeAtmosphereId(string? id) => Atmospheres.Any(x => x.Id == id) ? id! : "cover-ambient";
    public static string? NormalizeAccentOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(text, "^#[0-9A-Fa-f]{6}$")) return null;
        var normalized = text.ToUpperInvariant();
        var bestForeground = Math.Max(ContrastRatio("#FFFFFF", normalized), ContrastRatio("#000000", normalized));
        return bestForeground >= 4.5 ? normalized : null;
    }

    public static string? Validate(ThemePalette palette)
    {
        if (ContrastRatio(palette.Text, palette.Canvas) < 4.5 ||
            ContrastRatio(palette.Text, palette.Surface) < 4.5 ||
            ContrastRatio(palette.Text, palette.Raised) < 4.5 ||
            ContrastRatio(palette.Text, palette.AccentContainer) < 4.5 ||
            ContrastRatio(palette.Muted, palette.Surface) < 4.5 ||
            ContrastRatio(palette.Muted, palette.Raised) < 4.5 ||
            ContrastRatio(palette.OnAccent, palette.Accent) < 4.5 ||
            ContrastRatio(palette.Accent, palette.Surface) < 3.0)
            return $"Die Palette „{palette.Name}“ erfüllt den Mindestkontrast nicht.";
        return null;
    }

    public static double ContrastRatio(string foreground, string background)
    {
        var a = Luminance(foreground);
        var b = Luminance(background);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string hex)
    {
        var value = hex.TrimStart('#');
        var r = Convert.ToInt32(value[..2], 16) / 255d;
        var g = Convert.ToInt32(value.Substring(2, 2), 16) / 255d;
        var b = Convert.ToInt32(value.Substring(4, 2), 16) / 255d;
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }
}
