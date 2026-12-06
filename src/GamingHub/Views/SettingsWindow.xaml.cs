using System.Windows.Threading;
using GamingHub.Models;
using GamingHub.Services;

namespace GamingHub.Views;

public partial class SettingsWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly GamepadService _controller;
    private readonly UpdateService _updateService = new();
    private IReadOnlyList<AvailableBuild> _availableBuilds = [];
    private PadButtons _previous;
    private bool _learning;
    private uint _pendingMask;
    private DateTime _firstPressedAt;
    private DateTime _lastNewButtonAt;
    public HubSettings Settings { get; }
    public string? PreparedUpdateDirectory { get; private set; }

    public SettingsWindow(HubSettings settings, string dataPath, GamepadService controller)
    {
        InitializeComponent();
        _controller = controller;
        Settings = new HubSettings { Theme = settings.Theme, OverlayButtonMask = settings.OverlayButtonMask,
            BorderlessMinecraft = settings.BorderlessMinecraft, UiScale = settings.UiScale, MinecraftGuiScale = settings.MinecraftGuiScale,
            SpotifyQuickLink = settings.SpotifyQuickLink, DiscordVoiceChannelLink = settings.DiscordVoiceChannelLink,
            AutoDownloadArtwork = settings.AutoDownloadArtwork };
        SpotifyLinkBox.Text = string.IsNullOrWhiteSpace(Settings.SpotifyQuickLink) ? "spotify:" : Settings.SpotifyQuickLink;
        DiscordLinkBox.Text = string.IsNullOrWhiteSpace(Settings.DiscordVoiceChannelLink) ? "discord://-/channels/@me" : Settings.DiscordVoiceChannelLink;
        BorderlessCheck.IsChecked = Settings.BorderlessMinecraft;
        AutoArtworkCheck.IsChecked = Settings.AutoDownloadArtwork;
        MinecraftScaleBox.SelectedIndex = Math.Clamp(Settings.MinecraftGuiScale, 0, 4);
        ThemeBox.SelectedIndex = Settings.Theme switch { "OLED" => 1, "Nachtblau" => 2, "Hell" => 3, _ => 0 };
        UpdateChordLabel();
        DataPathText.Text = $"Lokaler Speicher: {dataPath}\\library.json und settings.json. Kein Konto und keine Telemetrie.";
        _timer.Tick += Timer_Tick;
        _timer.Start();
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
        Settings.Theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Material You";
        Settings.BorderlessMinecraft = BorderlessCheck.IsChecked == true;
        Settings.MinecraftGuiScale = int.TryParse((MinecraftScaleBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var scale) ? scale : 0;
        Settings.SpotifyQuickLink = string.IsNullOrWhiteSpace(SpotifyLinkBox.Text) ? "spotify:" : SpotifyLinkBox.Text.Trim();
        Settings.DiscordVoiceChannelLink = string.IsNullOrWhiteSpace(DiscordLinkBox.Text) ? "discord://-/channels/@me" : DiscordLinkBox.Text.Trim();
        Settings.AutoDownloadArtwork = AutoArtworkCheck.IsChecked == true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        CaptureSettingsFromControls();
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
