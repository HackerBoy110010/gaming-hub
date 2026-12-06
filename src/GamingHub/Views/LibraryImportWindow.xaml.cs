using System.Text.RegularExpressions;
using GamingHub.Models;
using GamingHub.Services;
using Microsoft.Win32;

namespace GamingHub.Views;

public partial class LibraryImportWindow : Window
{
    private readonly OwnedLibraryImportService _ownedImporter = new();
    private readonly CancellationTokenSource _importCancellation = new();
    private readonly IReadOnlyCollection<LibraryItem> _existingItems;
    private readonly IReadOnlyCollection<LibraryItem> _locallyInstalled;
    private bool _requestRunning;

    public IReadOnlyList<LibraryItem> ImportedGames { get; private set; } = [];
    public SteamOwnedImportResult? SteamResult { get; private set; }
    public bool LocalScanRequested { get; private set; }

    public LibraryImportWindow(IReadOnlyCollection<LibraryItem> existingItems, IReadOnlyCollection<LibraryItem> locallyInstalled)
    {
        InitializeComponent();
        _existingItems = existingItems;
        _locallyInstalled = locallyInstalled;
        SteamIdBox.Focus();
    }

    private async void ImportSteam_Click(object sender, RoutedEventArgs e)
    {
        if (_requestRunning) return;
        var steamId = SteamIdBox.Text.Trim();
        var apiKey = ApiKeyBox.Password;
        if (!Regex.IsMatch(steamId, "^7656119[0-9]{10}$"))
        {
            ImportStatusText.Text = "Bitte eine gültige SteamID64 mit 17 Ziffern eingeben.";
            SteamIdBox.Focus();
            return;
        }
        if (!Regex.IsMatch(apiKey, "^[A-Fa-f0-9]{32}$"))
        {
            ImportStatusText.Text = "Der Steam-Web-API-Schlüssel sollte aus 32 Hexadezimalzeichen bestehen.";
            ApiKeyBox.Clear();
            ApiKeyBox.Focus();
            return;
        }

        _requestRunning = true;
        ImportSteamButton.IsEnabled = false;
        ImportStatusText.Text = "Steam-Besitzliste wird direkt bei Valve abgerufen …";
        try
        {
            SteamResult = await _ownedImporter.ImportSteamOwnedGamesAsync(steamId, apiKey, _existingItems, _locallyInstalled, _importCancellation.Token);
            if (!IsVisible) return;
            if (SteamResult.TotalOwned == 0)
            {
                ImportStatusText.Text = "Steam hat keine Titel mit sichtbaren Spieldetails geliefert. Prüfe die Profil-Sichtbarkeit und versuche es erneut.";
                SteamResult = null;
                return;
            }

            var installed = SteamResult.NewGames.Count(x => x.IsInstalled);
            var notInstalled = SteamResult.NewGames.Count - installed;
            var confirmation = MessageBox.Show(this,
                $"Steam meldet {SteamResult.TotalOwned} Titel in der Bibliothek.\n{SteamResult.NewGames.Count} neue Hub-Einträge werden hinzugefügt ({installed} installiert, {notInstalled} nicht installiert).\n\nBereits vorhandene Einträge bleiben erhalten.",
                "Steam-Bibliothek übernehmen", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirmation != MessageBoxResult.Yes)
            {
                SteamResult = null;
                return;
            }
            ImportedGames = SteamResult.NewGames;
            DialogResult = true;
        }
        catch (InvalidOperationException ex)
        {
            if (IsVisible) ImportStatusText.Text = ex.Message;
        }
        catch (OperationCanceledException) when (!IsVisible) { }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            if (IsVisible) ImportStatusText.Text = "Die Steam-Antwort konnte nicht gelesen werden. Bitte später erneut versuchen.";
        }
        finally
        {
            ApiKeyBox.Clear();
            _requestRunning = false;
            ImportSteamButton.IsEnabled = true;
        }
    }

    private void ImportNameList_Click(object sender, RoutedEventArgs e)
    {
        var category = (ListCategoryBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Epic Games";
        var dialog = new OpenFileDialog
        {
            Title = "Besitzliste auswählen",
            Filter = "Titel-Listen (*.csv;*.txt;*.json)|*.csv;*.txt;*.json|Alle Dateien (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var result = OwnedLibraryImportService.ReadOwnedNameList(dialog.FileName, category, _existingItems, _locallyInstalled);
            if (result.Count == 0)
            {
                ImportStatusText.Text = "Die Liste enthält keine neuen Titel. Leere Zeilen und bereits vorhandene Namen werden übersprungen.";
                return;
            }
            var installed = result.Count(x => x.IsInstalled);
            var notInstalled = result.Count - installed;
            var confirmation = MessageBox.Show(this,
                $"{result.Count} neue Titel gefunden ({installed} lokal installiert, {notInstalled} nicht installiert).\n\nSie werden dem Bereich „{category}“ zugeordnet. Fortfahren?",
                "Besitzliste übernehmen", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirmation != MessageBoxResult.Yes) return;
            ImportedGames = result;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            ImportStatusText.Text = $"Die Liste konnte nicht gelesen werden: {ex.Message}";
        }
    }

    private void ScanInstalled_Click(object sender, RoutedEventArgs e)
    {
        LocalScanRequested = true;
        DialogResult = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    protected override void OnClosed(EventArgs e)
    {
        _importCancellation.Cancel();
        ApiKeyBox.Clear();
        _importCancellation.Dispose();
        base.OnClosed(e);
    }
}
