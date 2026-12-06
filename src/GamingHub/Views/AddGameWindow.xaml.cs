using GamingHub.Models;
using Microsoft.Win32;

namespace GamingHub.Views;

public partial class AddGameWindow : Window
{
    public LibraryItem? Result { get; private set; }

    private readonly string _dataFolder;

    public AddGameWindow(string? dataFolder = null)
    {
        _dataFolder = dataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamingHub");
        InitializeComponent();
        if ((CategoryBox.SelectedItem as ComboBoxItem)?.Content?.ToString() == "Minecraft") ProcessNameBox.Text = "javaw";
        CategoryBox_SelectionChanged(CategoryBox, null!);
        NameBox.Focus();
    }

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProcessNameBox is null || CategoryBox.SelectedItem is not ComboBoxItem item) return;
        var isMinecraft = item.Content?.ToString() == "Minecraft";
        if (isMinecraft && string.IsNullOrWhiteSpace(ProcessNameBox.Text)) ProcessNameBox.Text = "javaw";
        if (OptionsFileBox is not null) OptionsFileBox.IsEnabled = isMinecraft;
        if (OptionsBrowseButton is not null) OptionsBrowseButton.IsEnabled = isMinecraft;
    }

    private void KindBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TargetBox is null || KindBox.SelectedItem is not ComboBoxItem item) return;
        var kind = item.Tag?.ToString() ?? "Shortcut";
        BrowseButton.IsEnabled = kind != "Uri";
        TargetHint.Text = kind switch
        {
            "Shortcut" => "Wähle die von Modrinth erzeugte Verknüpfung (.lnk) für dein Minecraft-Profil.",
            "Executable" => "Direkte EXE-Datei. Umgebungsvariablen wie %LOCALAPPDATA% werden unterstützt.",
            _ => "Steam: steam://open/main oder steam://rungameid/APP-ID. Epic: com.epicgames.launcher://apps/… (für Spiele meist den Desktop-Shortcut als .lnk wählen). Der App-Link muss auf diesem PC registriert sein."
        };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var kind = (KindBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var dialog = new OpenFileDialog
        {
            Title = "Startdatei auswählen",
            Filter = kind == "Shortcut" ? "Windows-Verknüpfungen (*.lnk)|*.lnk|Alle Dateien (*.*)|*.*" : "Programme (*.exe)|*.exe|Windows-Verknüpfungen (*.lnk)|*.lnk|Alle Dateien (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        TargetBox.Text = dialog.FileName;
        if (dialog.FileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            KindBox.SelectedIndex = 0;
            if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        }
        else
        {
            KindBox.SelectedIndex = 1;
            if (string.IsNullOrWhiteSpace(NameBox.Text)) NameBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        }
    }

    private void ArtworkBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Coverbild auswählen",
            Filter = "Bilder (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|Alle Dateien (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) ArtworkBox.Text = dialog.FileName;
    }

    private string StoreArtwork(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return "";
        var extension = Path.GetExtension(source).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
            throw new InvalidDataException("Bitte ein JPG-, PNG- oder BMP-Bild auswählen.");
        var folder = Path.Combine(_dataFolder, "Artwork");
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, $"{Guid.NewGuid():N}{extension}");
        File.Copy(source, destination);
        return destination;
    }

    private void OptionsBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Minecraft options.txt der Modrinth-Instanz auswählen",
            Filter = "Minecraft-Optionen (options.txt)|options.txt|Textdateien (*.txt)|*.txt|Alle Dateien (*.*)|*.*",
            FileName = "options.txt",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) OptionsFileBox.Text = dialog.FileName;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var target = TargetBox.Text.Trim();
        var kind = (KindBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Shortcut";
        if (name.Length == 0 || (target.Length == 0 && InstalledCheck.IsChecked == true))
        {
            MessageBox.Show(this, "Bitte einen Namen angeben. Für installierte Titel ist zusätzlich ein Startziel erforderlich.", "Eintrag unvollständig", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var category = (CategoryBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Spiele";
        try
        {
            Result = new LibraryItem
            {
                Name = name,
                Category = category,
                IsInstalled = InstalledCheck.IsChecked == true,
                LaunchKind = kind,
                Target = target,
                Arguments = ArgumentsBox.Text.Trim(),
                WorkingDirectory = WorkingDirectoryBox.Text.Trim(),
                ProcessName = ProcessNameBox.Text.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase),
                GameOptionsFile = OptionsFileBox.Text.Trim(),
                ArtworkPath = StoreArtwork(ArtworkBox.Text.Trim())
            };
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Das Coverbild konnte nicht gespeichert werden: {ex.Message}", "Coverbild", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
