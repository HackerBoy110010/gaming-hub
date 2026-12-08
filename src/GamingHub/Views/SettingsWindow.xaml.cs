using System.Windows.Threading;
using System.Text.Json;
using Microsoft.Win32;
using GamingHub.Models;
using GamingHub.Services;

namespace GamingHub.Views;

public partial class SettingsWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly GamepadService _controller;
    private readonly UpdateService _updateService = new();
    private readonly Action<HubSettings>? _previewTheme;
    private bool _loadingTheme;
    private sealed record ThemePackage(string Schema, int Version, string PresetId, string UiStyle, string ColorPaletteId, string AccentOverride, string AtmosphereId, string Density);
    private IReadOnlyList<AvailableBuild> _availableBuilds = [];
    private PadButtons _previous;
    private bool _learning;
    private uint _pendingMask;
    private DateTime _firstPressedAt;
    private DateTime _lastNewButtonAt;
    public HubSettings Settings { get; }
    public string? PreparedUpdateDirectory { get; private set; }

    public SettingsWindow(HubSettings settings, string dataPath, GamepadService controller, Action<HubSettings>? previewTheme = null)
    {
        InitializeComponent();
        var workArea = SystemParameters.WorkArea;
        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        Width = Math.Min(860, workArea.Width * 0.90);
        Height = Math.Min(820, workArea.Height * 0.92);
        MinWidth = Math.Min(680, Width);
        MinHeight = Math.Min(560, Height);
        _loadingTheme = true;
        _controller = controller;
        _previewTheme = previewTheme;
        Settings = CopySettings(settings);
        SpotifyLinkBox.Text = string.IsNullOrWhiteSpace(Settings.SpotifyQuickLink) ? "spotify:" : Settings.SpotifyQuickLink;
        SpotifyClientIdBox.Text = Settings.SpotifyClientId;
        DiscordLinkBox.Text = string.IsNullOrWhiteSpace(Settings.DiscordVoiceChannelLink) ? "discord://-/channels/@me" : Settings.DiscordVoiceChannelLink;
        BorderlessCheck.IsChecked = Settings.BorderlessMinecraft;
        HighContrastCheck.IsChecked = Settings.HighContrast;
        ReduceMotionCheck.IsChecked = Settings.ReduceMotion;
        StrongFocusCheck.IsChecked = Settings.StrongFocus;
        AutoArtworkCheck.IsChecked = Settings.AutoDownloadArtwork;
        MinecraftScaleBox.SelectedIndex = Math.Clamp(Settings.MinecraftGuiScale, 0, 4);
        LoadThemeControls();
        UpdateChordLabel();
        var libraryPath = Path.Combine(dataPath, "library.json");
        var settingsPath = Path.Combine(dataPath, "settings.json");
        DataPathText.Text = $"Lokaler Speicher: {libraryPath} und {settingsPath}. Keine Gaming-Hub-Telemetrie. Spotify ist optional; ein OAuth-Token wird separat mit Windows DPAPI geschützt.";
        _timer.Tick += Timer_Tick;
        _timer.Start();
    }

    private static HubSettings CopySettings(HubSettings value) => new()
    {
        Theme = value.Theme, PresetId = value.PresetId, UiStyle = value.UiStyle,
        ColorPaletteId = value.ColorPaletteId, AccentOverride = value.AccentOverride, AtmosphereId = value.AtmosphereId, Density = value.Density,
        DynamicBackdrop = value.DynamicBackdrop, HighContrast = value.HighContrast, ReduceMotion = value.ReduceMotion,
        StrongFocus = value.StrongFocus, OverlayButtonMask = value.OverlayButtonMask,
        BorderlessMinecraft = value.BorderlessMinecraft, UiScale = value.UiScale,
        MinecraftGuiScale = value.MinecraftGuiScale, SpotifyQuickLink = value.SpotifyQuickLink,
        SpotifyClientId = value.SpotifyClientId, DiscordVoiceChannelLink = value.DiscordVoiceChannelLink, AutoDownloadArtwork = value.AutoDownloadArtwork,
        LibraryFileVersion = value.LibraryFileVersion
    };

    private static string? SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag?.ToString();

    private static void SelectTag(ComboBox box, string? tag)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item =>
            string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadThemeControls()
    {
        _loadingTheme = true;
        Settings.UiStyle = ThemeEngine.NormalizeStyleId(Settings.UiStyle);
        Settings.ColorPaletteId = ThemeEngine.NormalizePaletteId(Settings.ColorPaletteId);
        Settings.AtmosphereId = ThemeEngine.NormalizeAtmosphereId(Settings.AtmosphereId);
        SelectTag(PresetBox, ThemeEngine.Presets.Any(x => x.Id == Settings.PresetId) ? Settings.PresetId : "custom");
        SelectTag(StyleBox, Settings.UiStyle);
        SelectTag(PaletteBox, Settings.ColorPaletteId);
        AccentBox.Text = Settings.AccentOverride;
        SelectTag(AtmosphereBox, Settings.AtmosphereId);
        SelectTag(DensityBox, Settings.Density);
        _loadingTheme = false;
        RefreshThemePreview();
    }

    private void Preset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTheme || SelectedTag(PresetBox) is not { } id || id == "custom") return;
        ThemeEngine.ApplyPreset(Settings, id);
        LoadThemeControls();
        PreviewCurrentTheme();
    }

    private void ThemeAxis_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingTheme) return;
        CaptureThemeAxes();
        var preset = ThemeEngine.Presets.FirstOrDefault(x => x.UiStyleId == Settings.UiStyle &&
            x.PaletteId == Settings.ColorPaletteId && x.AtmosphereId == Settings.AtmosphereId && x.Density == Settings.Density);
        _loadingTheme = true;
        SelectTag(PresetBox, preset?.Id ?? "custom");
        _loadingTheme = false;
        RefreshThemePreview();
        PreviewCurrentTheme();
    }

    private void AccentOverride_Changed(object sender, TextChangedEventArgs e)
    {
        if (_loadingTheme) return;
        CaptureThemeAxes();
        RefreshThemePreview();
        PreviewCurrentTheme();
    }

    private void Accessibility_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingTheme) return;
        CaptureThemeAxes();
        RefreshThemePreview();
        PreviewCurrentTheme();
    }

    private void CaptureThemeAxes()
    {
        Settings.PresetId = SelectedTag(PresetBox) ?? "custom";
        Settings.UiStyle = ThemeEngine.NormalizeStyleId(SelectedTag(StyleBox));
        Settings.ColorPaletteId = ThemeEngine.NormalizePaletteId(SelectedTag(PaletteBox));
        Settings.AccentOverride = AccentBox.Text.Trim();
        Settings.AtmosphereId = ThemeEngine.NormalizeAtmosphereId(SelectedTag(AtmosphereBox));
        Settings.Density = SelectedTag(DensityBox) == "compact" ? "compact" : "comfortable";
        Settings.HighContrast = HighContrastCheck.IsChecked == true;
        Settings.ReduceMotion = ReduceMotionCheck.IsChecked == true;
        Settings.StrongFocus = StrongFocusCheck.IsChecked == true;
        Settings.DynamicBackdrop = Settings.AtmosphereId == "cover-ambient";
    }

    private void RefreshThemePreview()
    {
        CaptureThemeAxes();
        var resolved = ThemeEngine.Resolve(Settings);
        ThemeStatusText.Text = resolved.Warning ??
            $"Vorschau aktiv · {resolved.Style.Name} · {resolved.Palette.Name}. Änderungen werden erst mit „Speichern“ übernommen.";
    }

    private void PreviewCurrentTheme()
    {
        CaptureThemeAxes();
        _previewTheme?.Invoke(Settings);
    }

    private void ResetTheme_Click(object sender, RoutedEventArgs e)
    {
        ThemeEngine.ApplyPreset(Settings, ThemeEngine.DefaultPresetId);
        LoadThemeControls();
        PreviewCurrentTheme();
    }

    private void ImportTheme_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Gaming-Hub-Theme importieren", Filter = "Gaming-Hub-Themes (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var package = JsonSerializer.Deserialize<ThemePackage>(File.ReadAllText(dialog.FileName));
            if (package is null || package.Schema != "gaminghub-theme" || package.Version != 1)
                throw new InvalidDataException("Das Theme-Format oder die Version wird nicht unterstützt.");
            var importedAccent = ThemeEngine.NormalizeAccentOverride(package.AccentOverride);
            var declaredPreset = ThemeEngine.Presets.FirstOrDefault(x => x.Id == package.PresetId);
            var presetIsConsistent = package.PresetId == "custom" || (declaredPreset is not null &&
                declaredPreset.UiStyleId == package.UiStyle && declaredPreset.PaletteId == package.ColorPaletteId &&
                declaredPreset.AtmosphereId == package.AtmosphereId && declaredPreset.Density == package.Density);
            if (!presetIsConsistent || !ThemeEngine.Styles.Any(x => x.Id == package.UiStyle) || !ThemeEngine.Palettes.Any(x => x.Id == package.ColorPaletteId) ||
                !ThemeEngine.Atmospheres.Any(x => x.Id == package.AtmosphereId) || package.Density is not ("comfortable" or "compact") ||
                (!string.IsNullOrWhiteSpace(package.AccentOverride) && importedAccent is null))
                throw new InvalidDataException("Das Theme enthält eine unbekannte oder ungültige Achse.");
            Settings.UiStyle = package.UiStyle;
            Settings.ColorPaletteId = package.ColorPaletteId;
            Settings.AccentOverride = importedAccent ?? "";
            Settings.AtmosphereId = package.AtmosphereId;
            Settings.Density = package.Density;
            var matchingPreset = ThemeEngine.Presets.FirstOrDefault(x => x.UiStyleId == package.UiStyle &&
                x.PaletteId == package.ColorPaletteId && x.AtmosphereId == package.AtmosphereId && x.Density == package.Density);
            Settings.PresetId = matchingPreset?.Id ?? "custom";
            LoadThemeControls();
            PreviewCurrentTheme();
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Das Theme konnte nicht importiert werden: {ex.Message}", "Theme-Import", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportTheme_Click(object sender, RoutedEventArgs e)
    {
        CaptureThemeAxes();
        if (!ValidateThemeForCommit()) return;
        var dialog = new SaveFileDialog { Title = "Gaming-Hub-Theme exportieren", Filter = "Gaming-Hub-Themes (*.json)|*.json", DefaultExt = ".json", AddExtension = true, FileName = "gaming-hub-theme.json" };
        if (dialog.ShowDialog(this) != true) return;
        var package = new ThemePackage("gaminghub-theme", 1, Settings.PresetId, Settings.UiStyle, Settings.ColorPaletteId, Settings.AccentOverride, Settings.AtmosphereId, Settings.Density);
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(package, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Das Theme konnte nicht exportiert werden: {ex.Message}", "Theme-Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Learn_Click(object sender, RoutedEventArgs e)
    {
        _learning = true;
        _pendingMask = 0;
        _firstPressedAt = DateTime.MinValue;
        LearnButton.Content = "Jetzt Taste(n) drücken …";
        ChordText.Text = "Warte auf deine Controller-Eingabe. Esc bricht das Lernen ab.";
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        var state = _controller.ReadAny();
        if (!_learning || !state.IsConnected) { _previous = state.Buttons; return; }
        var newlyPressed = state.Buttons & ~_previous;
        _previous = state.Buttons;
        if (newlyPressed != PadButtons.None)
        {
            if (_firstPressedAt == DateTime.MinValue) _firstPressedAt = DateTime.Now;
            if ((DateTime.Now - _firstPressedAt).TotalMilliseconds <= 450)
            {
                _pendingMask |= (uint)newlyPressed;
                _lastNewButtonAt = DateTime.Now;
            }
        }
        if (_pendingMask != 0 && (state.Buttons == PadButtons.None || (DateTime.Now - _lastNewButtonAt).TotalMilliseconds > 450))
        {
            Settings.OverlayButtonMask = _pendingMask;
            _learning = false;
            LearnButton.Content = "Belegung lernen";
            UpdateChordLabel();
        }
    }

    private void UpdateChordLabel()
    {
        ChordText.Text = Settings.OverlayButtonMask == 0 ? "Noch nicht belegt" : GamepadService.FormatButtons((PadButtons)Settings.OverlayButtonMask);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _learning)
        {
            _learning = false;
            _pendingMask = 0;
            LearnButton.Content = "Belegung lernen";
            UpdateChordLabel();
            e.Handled = true;
        }
    }

    private async void CheckBuilds_Click(object sender, RoutedEventArgs e)
    {
        CheckBuildsButton.IsEnabled = false;
        BuildListBox.IsEnabled = false;
        UpdateStatusText.Text = "Suche nach verfügbaren Builds …";
        try
        {
            _availableBuilds = await _updateService.CheckForBuildsAsync();
            BuildListBox.ItemsSource = _availableBuilds;
            BuildListBox.IsEnabled = _availableBuilds.Count > 0;
            BuildListBox.SelectedIndex = _availableBuilds.Count > 0 ? 0 : -1;
            UpdateStatusText.Text = _availableBuilds.Count == 0
                ? "Keine installierbaren Builds gefunden. Prüfe deine Internetverbindung und versuche es später erneut."
                : $"{_availableBuilds.Count} Build(s) gefunden. Pakete werden vor der Installation per SHA-256 geprüft.";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"Builds konnten nicht geladen werden: {ex.Message}";
        }
        finally
        {
            CheckBuildsButton.IsEnabled = true;
            InstallBuildButton.IsEnabled = BuildListBox.SelectedItem is AvailableBuild selected && !selected.IsCurrent;
        }
    }

    private void BuildList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        InstallBuildButton.IsEnabled = BuildListBox.SelectedItem is AvailableBuild selected && !selected.IsCurrent;
    }

    private async void InstallBuild_Click(object sender, RoutedEventArgs e)
    {
        if (BuildListBox.SelectedItem is not AvailableBuild build || build.IsCurrent) return;
        var answer = MessageBox.Show(this,
            $"Build „{build.Name}“ herunterladen und installieren? Der Hub wird danach geschlossen und mit dem Update neu gestartet. Deine Einstellungen werden vorher gesichert.",
            "Gaming Hub aktualisieren", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        CaptureSettingsFromControls();
        if (!ValidateThemeForCommit()) return;

        CheckBuildsButton.IsEnabled = false;
        BuildListBox.IsEnabled = false;
        InstallBuildButton.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(message => UpdateStatusText.Text = message);
            PreparedUpdateDirectory = await _updateService.DownloadAndExtractAsync(build, progress);
            CaptureSettingsFromControls();
            UpdateStatusText.Text = "Update bereit. Der Hub wird zum Installieren neu gestartet …";
            _timer.Stop();
            DialogResult = true;
        }
        catch (Exception ex)
        {
            PreparedUpdateDirectory = null;
            UpdateStatusText.Text = $"Update fehlgeschlagen: {ex.Message}";
            CheckBuildsButton.IsEnabled = true;
            BuildListBox.IsEnabled = true;
            InstallBuildButton.IsEnabled = BuildListBox.SelectedItem is AvailableBuild selected && !selected.IsCurrent;
        }
    }

    private void CaptureSettingsFromControls()
    {
        CaptureThemeAxes();
        Settings.BorderlessMinecraft = BorderlessCheck.IsChecked == true;
        Settings.MinecraftGuiScale = int.TryParse((MinecraftScaleBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var scale) ? scale : 0;
        Settings.SpotifyQuickLink = string.IsNullOrWhiteSpace(SpotifyLinkBox.Text) ? "spotify:" : SpotifyLinkBox.Text.Trim();
        Settings.SpotifyClientId = SpotifyClientIdBox.Text.Trim();
        Settings.DiscordVoiceChannelLink = string.IsNullOrWhiteSpace(DiscordLinkBox.Text) ? "discord://-/channels/@me" : DiscordLinkBox.Text.Trim();
        Settings.AutoDownloadArtwork = AutoArtworkCheck.IsChecked == true;
    }

    private bool ValidateThemeForCommit()
    {
        var warning = ThemeEngine.Resolve(Settings).Warning;
        if (warning is null) return true;
        ThemeStatusText.Text = warning;
        MessageBox.Show(this, $"Die Theme-Auswahl wurde nicht übernommen. {warning}", "Theme prüfen", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        CaptureSettingsFromControls();
        if (!ValidateThemeForCommit()) return;
        _timer.Stop();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        DialogResult = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
