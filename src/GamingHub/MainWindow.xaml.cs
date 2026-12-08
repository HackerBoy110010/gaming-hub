using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using GamingHub.Models;
using GamingHub.Services;
using GamingHub.Views;

namespace GamingHub;

public partial class MainWindow : Window
{
    private readonly LibraryStore _store = new();
    private readonly LaunchService _launcher = new();
    private readonly MinecraftOptionsService _minecraftOptions = new();
    private readonly LibraryImportService _libraryImporter = new();
    private readonly ArtworkService _artworkService = new();
    private readonly CancellationTokenSource _artworkCancellation = new();
    private readonly GamepadService _controller = new();
    private readonly List<LibraryItem> _items;
    private readonly List<Button> _cards = [];
    private static readonly double[] UiScaleSteps = [1.0, 1.2, 1.4, 1.6, 1.8];
    private readonly DispatcherTimer _inputTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private readonly SessionTracker _sessions;
    private readonly SpotifyService _spotify;
    private SpotifyTrack? _currentSpotifyTrack;
    private readonly BorderlessWindowManager _windowMode;
    private HubSettings _settings;
    private OverlayWindow? _overlay;
    private HotKeyService? _hotKey;
    private PadButtons _previousButtons;
    private short _previousLeftX;
    private short _previousLeftY;
    private bool _overlayChordDown;
    private bool _scaleUpChordDown;
    private bool _scaleDownChordDown;
    private bool _dialogOpen;
    private int _selectedIndex;
    private string _category = "Alle";
    private bool _lastPadConnected;
    private string _lastControllerApi = "";
    private DateTime _clockRefreshAt;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    public MainWindow()
    {
        InitializeComponent();
        _items = _store.LoadLibrary();
        _settings = _store.LoadSettings();
        _spotify = new SpotifyService(_store.DataFolder);
        ApplyTheme(_settings);
        _overlay = new OverlayWindow();
        _overlay.SetUiScale(_settings.UiScale);
        _overlay.SetQuickLinks(_settings.SpotifyQuickLink, _settings.DiscordVoiceChannelLink);
        _overlay.OpenHubRequested = ShowHubFromOverlay;
        _overlay.StopGameRequested = StopTrackedGameFromOverlay;
        _overlay.RefreshSpotifyRequested = RefreshSpotifyFromOverlayAsync;
        _overlay.ConnectSpotifyRequested = ConnectSpotifyFromOverlayAsync;
        _overlay.SaveSpotifyTrackRequested = SaveSpotifyTrackAsync;
        _sessions = new SessionTracker(() => _store.SaveLibrary(_items), SetStatus);
        _windowMode = new BorderlessWindowManager(SetStatus);
        _inputTimer.Tick += InputTimer_Tick;
        _inputTimer.Start();
        RenderLibrary();
        UpdateSummary();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateClock();
        ApplyUiScaleLayout();
        _controller.Initialize(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        _hotKey = new HotKeyService(this, ToggleOverlay);
        if (_cards.Count > 0) _cards[_selectedIndex].Focus();
        else AllCategoryButton.Focus();
        if (_items.Count == 0)
            SetStatus("Willkommen. Füge eine von Modrinth erstellte Minecraft-Verknüpfung hinzu, um zu starten.");
        else if (_settings.AutoDownloadArtwork)
            _ = RefreshAutomaticArtworkAsync(_items.ToList());
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _inputTimer.Stop();
        _artworkCancellation.Cancel();
        _artworkCancellation.Dispose();
        _controller.Dispose();
        _hotKey?.Dispose();
        _sessions.Dispose();
        _windowMode.Dispose();
        _overlay?.Close();
        _spotify.Dispose();
        _store.SaveLibrary(_items);
        _store.SaveSettings(_settings);
    }

    private void Category_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string category }) return;
        _category = category;
        _selectedIndex = 0;
        RenderLibrary();
    }

    private void RenderLibrary()
    {
        LibraryGrid.Children.Clear();
        _cards.Clear();
        var filtered = _items.Where(x => !x.IsHidden).Where(x => _category switch
        {
            "Favoriten" => x.IsFavorite,
            "Minecraft" => x.Category.Equals("Minecraft", StringComparison.OrdinalIgnoreCase),
            "Steam" => x.Category.Equals("Steam", StringComparison.OrdinalIgnoreCase),
            "Epic Games" => x.Category.Equals("Epic Games", StringComparison.OrdinalIgnoreCase),
            "Apps" => x.Category.Equals("Apps", StringComparison.OrdinalIgnoreCase),
            _ => true
        }).OrderByDescending(x => x.IsFavorite).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        _selectedIndex = Math.Clamp(_selectedIndex, 0, Math.Max(0, filtered.Count - 1));
        foreach (var tab in CategoryPanel.Children.OfType<Button>())
        {
            var active = string.Equals(tab.Tag?.ToString(), _category, StringComparison.OrdinalIgnoreCase);
            tab.Background = active ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("GlassSurfaceBrush");
            tab.Foreground = active ? (Brush)FindResource("OnPrimaryBrush") : (Brush)FindResource("TextBrush");
            tab.BorderBrush = active ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("GlassStrokeBrush");
        }
        PageSubtitle.Text = $"{_category.ToUpperInvariant()}  ·  {filtered.Count} SPIEL{(filtered.Count == 1 ? "" : "E")}  ·  LOKAL AUF DIESEM PC";
        if (filtered.Count == 0)
        {
            PageTitle.Text = "Dein nächstes Abenteuer wartet";
            SelectedMetaText.Text = "Füge ein Spiel hinzu und wähle ein eigenes Coverbild.";
            LaunchSelectedButton.IsEnabled = false;
            BackdropImage.Source = null;
            var empty = new Border
            {
                Width = 430, Height = 250, Margin = new Thickness(22), Padding = new Thickness(28),
                CornerRadius = (CornerRadius)FindResource("WindowCornerRadius"), Background = (Brush)FindResource("GlassSurfaceBrush"),
                BorderBrush = (Brush)FindResource("GlassStrokeBrush"), BorderThickness = new Thickness(1)
            };
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = "Hier beginnt dein nächster Spielabend", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush") });
            panel.Children.Add(new TextBlock { Text = "Füge ein Spiel hinzu. Cover bleiben lokal und lassen sich jederzeit ändern.",
                Margin = new Thickness(0, 8, 0, 18), TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush") });
            var add = new Button { Content = "+  Spiel hinzufügen", HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += AddGame_Click;
            panel.Children.Add(add);
            empty.Child = panel;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            LibraryGrid.Children.Add(empty);
            return;
        }

        LaunchSelectedButton.IsEnabled = filtered[_selectedIndex].IsInstalled;
        foreach (var item in filtered)
        {
            var card = CreateCard(item);
            _cards.Add(card);
            LibraryGrid.Children.Add(card);
        }
        UpdateCarouselCentering();
        SetCardFocus();
    }

    private Button CreateCard(LibraryItem item)
    {
        var button = new Button
        {
            Width = ThemeEngine.Resolve(_settings).Style.CardWidth * (_settings.Density == "compact" ? 0.92 : 1.0),
            Height = ThemeEngine.Resolve(_settings).Style.CardHeight * (_settings.Density == "compact" ? 0.92 : 1.0),
            Margin = new Thickness(8, 7, 8, 7), Padding = new Thickness(0),
            Background = (Brush)FindResource("GlassRaisedBrush"), BorderBrush = (Brush)FindResource("GlassStrokeBrush"),
            BorderThickness = new Thickness(1), Tag = item, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Focusable = true, ToolTip = $"{item.Name} · {item.PlaytimeLabel} · A zum Starten"
        };
        var frame = new Border { CornerRadius = (CornerRadius)FindResource("CardCornerRadius"), Background = (Brush)FindResource("GlassRaisedBrush"), BorderBrush = (Brush)FindResource("GlassStrokeBrush"), BorderThickness = new Thickness(1), ClipToBounds = true };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var art = new Grid { ClipToBounds = true };
        if (!string.IsNullOrWhiteSpace(item.ArtworkPath) && File.Exists(item.ArtworkPath))
        {
            try
            {
                var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit(); bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(item.ArtworkPath, UriKind.Absolute); bitmap.DecodePixelWidth = 600; bitmap.EndInit(); bitmap.Freeze();
                art.Children.Add(new Image { Source = bitmap, Stretch = Stretch.UniformToFill });
            }
            catch { AddArtworkFallback(art, item); }
        }
        else AddArtworkFallback(art, item);
        var style = ThemeEngine.Resolve(_settings).Style;
        var category = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12), CornerRadius = new CornerRadius(Math.Min(style.ButtonRadius, 10)), Padding = new Thickness(9, 5, 9, 5),
            Background = (Brush)FindResource("GlassBadgeBrush"),
            Child = new TextBlock { Text = item.Category.ToUpperInvariant(), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = (Brush)FindResource("BadgeTextBrush") } };
        art.Children.Add(category);
        var favorite = new TextBlock { Text = item.IsFavorite ? "★" : "☆", FontSize = 20, Foreground = (Brush)FindResource("BadgeTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 12, 0) };
        art.Children.Add(favorite);
        layout.Children.Add(art);
        var detail = new Grid { Margin = new Thickness(15, 12, 15, 13) };
        detail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        detail.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var info = new StackPanel();
        info.Children.Add(new TextBlock { Text = item.Name, FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        info.Children.Add(new TextBlock { Text = item.IsInstalled ? (item.PlaySeconds > 0 ? item.PlaytimeLabel : "Noch nicht gestartet") : "Nicht installiert",
            FontSize = 11, Foreground = item.IsInstalled ? (Brush)FindResource("MutedBrush") : (Brush)FindResource("PrimaryBrush"), Margin = new Thickness(0, 3, 0, 0) });
        detail.Children.Add(info);
        var launch = new TextBlock { Text = item.IsInstalled ? "▶" : "＋", FontSize = 15, Foreground = (Brush)FindResource("PrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(launch, 1); detail.Children.Add(launch);
        Grid.SetRow(detail, 1); layout.Children.Add(detail);
        frame.Child = layout; button.Content = frame;
        var menu = new ContextMenu();
        var artworkCommand = new MenuItem { Header = string.IsNullOrWhiteSpace(item.ArtworkPath) ? "Eigenes Cover hinzufügen …" : "Coverbild ändern …", Tag = item };
        artworkCommand.Click += ChangeArtwork_Click;
        menu.Items.Add(artworkCommand);
        var installStateCommand = new MenuItem
        {
            Header = item.IsInstalled ? "Als nicht installiert markieren" : "Als installiert markieren",
            Tag = item,
            IsEnabled = item.IsInstalled || !string.IsNullOrWhiteSpace(item.Target)
        };
        installStateCommand.Click += InstallState_Click;
        menu.Items.Add(installStateCommand);
        menu.Items.Add(new Separator());
        var removeCommand = new MenuItem { Header = "Aus Bibliothek entfernen …", Tag = item };
        removeCommand.Click += RemoveGame_Click;
        menu.Items.Add(removeCommand);
        button.ContextMenu = menu;
        button.Click += (_, _) => { _selectedIndex = _cards.IndexOf(button); SetCardFocus(); if (item.IsInstalled) LaunchItem(item); else SetStatus($"{item.Name} ist Teil deiner Bibliothek, aber nicht installiert."); };
        button.PreviewMouseLeftButtonDown += (_, _) => { _selectedIndex = _cards.IndexOf(button); SetCardFocus(); };
        button.GotKeyboardFocus += (_, _) => { var index = _cards.IndexOf(button); if (index >= 0) { _selectedIndex = index; SetCardFocus(); } };
        return button;
    }

    private void AddArtworkFallback(Grid art, LibraryItem item)
    {
        art.Background = (Brush)FindResource("ArtworkFallbackBrush");
        art.Children.Add(new TextBlock { Text = item.Initials, FontSize = 64, FontWeight = FontWeights.Black,
            Foreground = (Brush)FindResource("ArtworkFallbackTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        art.Children.Add(new TextBlock { Text = "COVER HINZUFÜGEN", FontSize = 9, FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("ArtworkFallbackTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 12) });
    }

    private void ChangeArtwork_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: LibraryItem item }) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Coverbild für {item.Name} auswählen",
            Filter = "Bilder (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|Alle Dateien (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var extension = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png" or ".bmp"))
                throw new InvalidDataException("Bitte ein JPG-, PNG- oder BMP-Bild auswählen.");
            var folder = Path.Combine(_store.DataFolder, "Artwork");
            Directory.CreateDirectory(folder);
            var destination = Path.Combine(folder, $"{Guid.NewGuid():N}{extension}");
            File.Copy(dialog.FileName, destination);
            item.ArtworkPath = destination;
            _store.SaveLibrary(_items);
            RenderLibrary();
            SetStatus($"Coverbild für {item.Name} lokal gespeichert.");
        }
        catch (Exception ex) { SetStatus($"Coverbild konnte nicht gespeichert werden: {ex.Message}"); }
    }

    private void SetCardFocus()
    {
        for (var i = 0; i < _cards.Count; i++)
        {
            var selected = i == _selectedIndex;
            _cards[i].BorderBrush = selected ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("OutlineBrush");
            _cards[i].BorderThickness = selected ? new Thickness(_settings.StrongFocus ? 3 : 2) : new Thickness(1);
            _cards[i].Opacity = 1;
            _cards[i].RenderTransformOrigin = new Point(0.5, 0.5);
            var distance = i - _selectedIndex;
            var targetScale = selected ? 1.07 : Math.Max(0.90, 0.98 - Math.Abs(distance) * 0.025);
            var transforms = new TransformGroup();
            var scaleTransform = new ScaleTransform(targetScale, targetScale);
            transforms.Children.Add(scaleTransform);
            transforms.Children.Add(new RotateTransform(selected ? 0 : Math.Sign(distance) * 4.5));
            _cards[i].RenderTransform = transforms;
            _cards[i].Opacity = selected ? 1.0 : Math.Max(0.76, 0.96 - Math.Abs(distance) * 0.04);
            if (!_settings.ReduceMotion)
            {
                scaleTransform.ScaleX = 1.0;
                scaleTransform.ScaleY = 1.0;
                scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, CreateScaleAnimation(targetScale));
                scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, CreateScaleAnimation(targetScale));
            }
            _cards[i].Effect = selected ? new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = ((SolidColorBrush)FindResource("PrimaryBrush")).Color, BlurRadius = 28, ShadowDepth = 0, Opacity = 0.58
            } : null;
            Panel.SetZIndex(_cards[i], selected ? 2 : 1);
        }
        if (_cards.Count > 0 && _cards[_selectedIndex].Tag is LibraryItem item)
        {
            PageTitle.Text = item.Name;
            SelectedMetaText.Text = $"{item.Category}   ·   {(item.IsInstalled ? (item.PlaySeconds > 0 ? item.PlaytimeLabel : "Noch nicht gestartet") : "Nicht installiert · in deiner Bibliothek")}";
            LaunchSelectedButton.IsEnabled = item.IsInstalled;
            LaunchSelectedButton.Content = item.IsInstalled ? "▶   JETZT SPIELEN" : "＋   NICHT INSTALLIERT";
            UpdateBackdrop(item);
            UpdateCarouselCentering();
        }
    }

    private void CarouselScroller_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCarouselCentering();

    private void UpdateCarouselCentering()
    {
        if (_cards.Count == 0) return;
        var selected = _selectedIndex;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_selectedIndex != selected || _cards.Count <= selected ||
                _cards[selected].ActualWidth <= 0 || CarouselScroller.ViewportWidth <= 0) return;
            try
            {
                var cardCenter = _cards[selected].TransformToAncestor(CarouselScroller)
                    .Transform(new Point(_cards[selected].ActualWidth / 2, 0)).X;
                var targetOffset = CarouselScroller.HorizontalOffset + cardCenter - CarouselScroller.ViewportWidth / 2;
                CarouselScroller.ScrollToHorizontalOffset(Math.Clamp(targetOffset, 0, CarouselScroller.ScrollableWidth));
            }
            catch (InvalidOperationException) { _cards[selected].BringIntoView(); }
        }));
    }

    private static System.Windows.Media.Animation.DoubleAnimation CreateScaleAnimation(double scale) =>
        new(scale, TimeSpan.FromMilliseconds(190))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
        };

    private void UpdateBackdrop(LibraryItem item)
    {
        BackdropImage.BeginAnimation(UIElement.OpacityProperty, null);
        try
        {
            var theme = ThemeEngine.Resolve(_settings);
            BackdropImage.Effect = theme.Style.BackdropBlur > 0 && !_settings.HighContrast
                ? new System.Windows.Media.Effects.BlurEffect { Radius = theme.Style.BackdropBlur } : null;
            if (theme.AtmosphereId != "cover-ambient" || !_settings.DynamicBackdrop || _settings.HighContrast ||
                string.IsNullOrWhiteSpace(item.ArtworkPath) || !File.Exists(item.ArtworkPath))
            {
                BackdropImage.Source = null;
                BackdropImage.Opacity = 0.48;
                return;
            }
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 1800;
            bitmap.UriSource = new Uri(item.ArtworkPath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            BackdropImage.Source = bitmap;
            BackdropImage.Opacity = 0;
            if (_settings.ReduceMotion) BackdropImage.Opacity = 0.48;
            else BackdropImage.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.40, TimeSpan.FromMilliseconds(360)));
        }
        catch { BackdropImage.Source = null; BackdropImage.Opacity = 0.48; }
    }

    private void LaunchSelected_Click(object sender, RoutedEventArgs e)
    {
        if (_cards.Count > 0 && _cards[_selectedIndex].Tag is LibraryItem item) LaunchItem(item);
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: LibraryItem item }) RemoveGame(item);
    }

    private void InstallState_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: LibraryItem item }) return;
        item.IsInstalled = !item.IsInstalled;
        _store.SaveLibrary(_items);
        RenderLibrary();
        SetStatus(item.IsInstalled ? $"{item.Name} als installiert markiert." : $"{item.Name} bleibt in deiner Sammlung und ist als nicht installiert markiert.");
    }

    private void RemoveGameSelected()
    {
        if (_cards.Count > 0 && _cards[_selectedIndex].Tag is LibraryItem item) RemoveGame(item);
    }

    private void RemoveGame(LibraryItem item)
    {
        var answer = MessageBox.Show(this,
            $"„{item.Name}“ aus der Gaming-Hub-Bibliothek entfernen? Die Spieldateien bleiben unverändert und ein laufendes Spiel wird nicht beendet.",
            "Spiel entfernen", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        var removedIndex = _cards.FindIndex(card => ReferenceEquals(card.Tag, item));
        _items.Remove(item);
        _store.SaveLibrary(_items);
        if (removedIndex >= 0 && removedIndex <= _selectedIndex)
            _selectedIndex = Math.Max(0, _selectedIndex - 1);
        RenderLibrary();
        UpdateSummary();
        SetStatus($"{item.Name} aus der Hub-Bibliothek entfernt. Die App und ihre Dateien wurden nicht beendet oder gelöscht.");
    }

    private void LaunchCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryItem item }) LaunchItem(item);
    }

    private void LaunchItem(LibraryItem item)
    {
        if (!item.IsInstalled)
        {
            SetStatus($"{item.Name} gehört zu deiner Bibliothek, ist aber nicht installiert.");
            return;
        }
        try
        {
            var gameScaleStatus = _minecraftOptions.ApplyGuiScale(item, _settings.MinecraftGuiScale);
            var process = _launcher.Launch(item);
            if (!item.Category.Equals("Apps", StringComparison.OrdinalIgnoreCase))
            {
                _sessions.Start(item, process);
                WindowState = WindowState.Minimized;
                if (item.Category.Equals("Minecraft", StringComparison.OrdinalIgnoreCase))
                {
                    if (_settings.BorderlessMinecraft)
                        _windowMode.Start(string.IsNullOrWhiteSpace(item.ProcessName) ? "javaw" : item.ProcessName);
                    if (item.LaunchKind.Equals("Shortcut", StringComparison.OrdinalIgnoreCase))
                        SetStatus("Minecraft startet über Modrinth. Der Launcher bleibt offen; du kannst sein Fenster bei Bedarf selbst schließen. Den Java-/Minecraft-Prozess nicht beenden.");
                }
            }
            else
                SetStatus($"{item.Name} gestartet.");
            if (!string.IsNullOrWhiteSpace(gameScaleStatus)) SetStatus(gameScaleStatus);
        }
        catch (Exception ex)
        {
            SetStatus(ex switch
            {
                FileNotFoundException => $"Nicht gefunden: {ex.Message}",
                DirectoryNotFoundException => $"Ordner nicht gefunden: {ex.Message}",
                _ => $"Start fehlgeschlagen: {ex.Message}"
            });
        }
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        _dialogOpen = true;
        try
        {
            var dialog = new AddGameWindow(_store.DataFolder) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.Result is { } item)
            {
                _items.Add(item);
                _store.SaveLibrary(_items);
                _category = "Alle";
                RenderLibrary();
                UpdateSummary();
                SetStatus($"{item.Name} zur lokalen Bibliothek hinzugefügt.");
                if (_settings.AutoDownloadArtwork) _ = RefreshAutomaticArtworkAsync([item]);
            }
        }
        finally { _dialogOpen = false; }
    }

    private void ImportLibraries_Click(object sender, RoutedEventArgs e)
    {
        _dialogOpen = true;
        try
        {
            var installed = _libraryImporter.ScanInstalledGames([]).NewGames;
            var dialog = new LibraryImportWindow(_items, installed) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (dialog.LocalScanRequested)
            {
                ImportInstalledLibraries();
                return;
            }

            if (dialog.SteamResult is { } steam)
            {
                foreach (var link in steam.ExistingLinks)
                {
                    link.Existing.ExternalId = $"steam:{link.AppId}";
                    link.Existing.Target = $"steam://rungameid/{link.AppId}";
                    link.Existing.LaunchKind = "Uri";
                    link.Existing.Category = "Steam";
                    link.Existing.IsInstalled = link.IsInstalled;
                }
                foreach (var item in _items.Where(x => x.ExternalId.StartsWith("steam:", StringComparison.OrdinalIgnoreCase) &&
                             steam.OwnedExternalIds.Contains(x.ExternalId)))
                    item.IsInstalled = steam.InstalledExternalIds.Contains(item.ExternalId);
            }

            var added = dialog.ImportedGames;
            if (added.Count == 0)
            {
                _store.SaveLibrary(_items);
                RenderLibrary();
                UpdateSummary();
                SetStatus("Deine Bibliothek wurde mit der Besitzliste abgeglichen. Es gab keine neuen Titel.");
                return;
            }

            _items.AddRange(added);
            _store.SaveLibrary(_items);
            _category = "Alle";
            _selectedIndex = 0;
            RenderLibrary();
            UpdateSummary();
            var notInstalled = added.Count(x => !x.IsInstalled);
            SetStatus($"{added.Count} Titel importiert, davon {notInstalled} nicht installiert. Cover werden im Hintergrund gesucht.");
            if (_settings.AutoDownloadArtwork) _ = RefreshAutomaticArtworkAsync(added);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Die Bibliothek konnte nicht importiert werden: {ex.Message}",
                "Bibliothek importieren", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _dialogOpen = false; }
    }

    private void ImportInstalledLibraries()
    {
        try
        {
            var result = _libraryImporter.ScanInstalledGames(_items);
            if (result.NewGames.Count == 0 && result.ExistingMatches.Count == 0)
            {
                var message = result.SteamFound + result.EpicFound == 0
                    ? "Keine lokal installierten Steam- oder Epic-Spiele gefunden. Der lokale Scan liest Launcher-Dateien; es wird kein Konto verbunden."
                    : $"{result.SteamFound} Steam- und {result.EpicFound} Epic-Spiele gefunden, aber sie sind bereits verknüpft. Es gibt nichts zu aktualisieren.";
                MessageBox.Show(this, message, "Installierte Titel finden", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var answer = MessageBox.Show(this,
                $"Lokal gefunden: {result.SteamFound} Steam- und {result.EpicFound} Epic-Titel.\n" +
                $"{result.NewGames.Count} neue Einträge und {result.ExistingMatches.Count} vorhandene Besitzlisteneinträge können verknüpft werden.\n\nFortfahren?",
                "Installierte Titel finden", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            foreach (var match in result.ExistingMatches)
            {
                match.Existing.LaunchKind = match.Installed.LaunchKind;
                match.Existing.Target = match.Installed.Target;
                match.Existing.ExternalId = match.Installed.ExternalId;
                match.Existing.IsInstalled = true;
            }
            _items.AddRange(result.NewGames);
            _store.SaveLibrary(_items);
            _category = "Alle";
            _selectedIndex = 0;
            RenderLibrary();
            UpdateSummary();
            var totalAdded = result.NewGames.Count + result.ExistingMatches.Count;
            SetStatus($"{totalAdded} installierte Launcher-Titel hinzugefügt oder verknüpft.");
            if (_settings.AutoDownloadArtwork) _ = RefreshAutomaticArtworkAsync(result.NewGames);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Die lokalen Launcher-Bibliotheken konnten nicht gelesen werden: {ex.Message}",
                "Installierte Titel finden", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        _dialogOpen = true;
        var savedSettings = _settings;
        try
        {
            var dialog = new SettingsWindow(_settings, _store.DataFolder, _controller, preview =>
            {
                _settings = preview;
                ApplyTheme(preview);
                RenderLibrary();
            }) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var wasArtworkEnabled = _settings.AutoDownloadArtwork;
                _settings = dialog.Settings;
                _store.SaveSettings(_settings);
                ApplyTheme(_settings);
                RenderLibrary();
                ApplyUiScaleLayout();
                _overlay?.SetUiScale(_settings.UiScale);
                _overlay?.SetQuickLinks(_settings.SpotifyQuickLink, _settings.DiscordVoiceChannelLink);
                SetStatus("Einstellungen gespeichert.");
                if (!string.IsNullOrWhiteSpace(dialog.PreparedUpdateDirectory))
                {
                    StartUpdateInstaller(dialog.PreparedUpdateDirectory);
                    return;
                }
                if (!wasArtworkEnabled && _settings.AutoDownloadArtwork)
                    _ = RefreshAutomaticArtworkAsync(_items.ToList());
            }
            else
            {
                _settings = savedSettings;
                ApplyTheme(_settings);
                RenderLibrary();
                ApplyUiScaleLayout();
            }
        }
        finally { _dialogOpen = false; }
    }

    private void StartUpdateInstaller(string packageDirectory)
    {
        try
        {
            var scriptPath = Path.Combine(packageDirectory, "Install-GamingHub.ps1");
            if (!File.Exists(scriptPath)) throw new FileNotFoundException("Der Installer wurde im Update-Paket nicht gefunden.", scriptPath);
            var installPath = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -InstallPath \"{installPath}\" -NoPrompt -WaitForAppExit -RestartApp";
            var startInfo = new ProcessStartInfo("powershell.exe", arguments)
            {
                UseShellExecute = true,
                WorkingDirectory = packageDirectory
            };
            if (Process.Start(startInfo) is null) throw new InvalidOperationException("Der Update-Installer konnte nicht gestartet werden.");
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Das Update konnte nicht gestartet werden: {ex.Message}", "Gaming Hub Update", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ScaleViewbox_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyUiScaleLayout();

    private void ApplyUiScaleLayout()
    {
        if (ScaleViewbox.ActualWidth <= 0 || ScaleViewbox.ActualHeight <= 0) return;
        var scale = Math.Clamp(_settings.UiScale, UiScaleSteps[0], UiScaleSteps[^1]);
        RootLayout.Width = ScaleViewbox.ActualWidth / scale;
        RootLayout.Height = ScaleViewbox.ActualHeight / scale;
        _overlay?.SetUiScale(scale);
    }

    private void ScaleUp_Click(object sender, RoutedEventArgs e) => ChangeUiScale(1);
    private void ScaleDown_Click(object sender, RoutedEventArgs e) => ChangeUiScale(-1);

    private void ChangeUiScale(int direction)
    {
        var current = Array.IndexOf(UiScaleSteps, _settings.UiScale);
        if (current < 0) current = Array.IndexOf(UiScaleSteps, UiScaleSteps.OrderBy(x => Math.Abs(x - _settings.UiScale)).First());
        var next = Math.Clamp(current + direction, 0, UiScaleSteps.Length - 1);
        if (next == current) return;
        _settings.UiScale = UiScaleSteps[next];
        _store.SaveSettings(_settings);
        ApplyUiScaleLayout();
        _overlay?.SetUiScale(_settings.UiScale);
        SetStatus($"Hub-Größe: {(int)(_settings.UiScale * 100)} %. Controller: B + Steuerkreuz hoch/runter.");
    }

    private void Spotify_Click(object sender, RoutedEventArgs e) => OpenUri(string.IsNullOrWhiteSpace(_settings.SpotifyQuickLink) ? "spotify:" : _settings.SpotifyQuickLink, "Spotify");
    private void Discord_Click(object sender, RoutedEventArgs e) => OpenUri(string.IsNullOrWhiteSpace(_settings.DiscordVoiceChannelLink) ? "discord://-/channels/@me" : _settings.DiscordVoiceChannelLink, "Discord");

    private void OpenUri(string uri, string name)
    {
        try { LaunchService.LaunchUri(uri); SetStatus($"{name} wurde geöffnet."); }
        catch (Exception ex) { SetStatus($"{name} konnte nicht geöffnet werden: {ex.Message}"); }
    }

    private void Overlay_Click(object sender, RoutedEventArgs e) => ToggleOverlay();

    private void ToggleOverlay()
    {
        if (_overlay is null) return;
        if (_overlay.IsVisible)
        {
            _overlay.HideOverlay();
            SetStatus("Schnellzugriff geschlossen.");
        }
        else
        {
            _overlay.ShowOverlay();
            SetStatus("Schnellzugriff geöffnet. Controller: Steuerkreuz bewegen, A auswählen, B schließen.");
        }
    }

    private async Task ConnectSpotifyFromOverlayAsync()
    {
        if (!_spotify.IsAuthorizedFor(_settings.SpotifyClientId))
        {
            _currentSpotifyTrack = null;
            if (_spotify.IsAuthorized) _spotify.Disconnect();
            if (string.IsNullOrWhiteSpace(_settings.SpotifyClientId))
            {
                _overlay?.SetSpotifyStatus("Bitte Spotify-Client-ID unter Einstellungen → Overlay-Schnellzugriffe eintragen.");
                return;
            }
            _overlay?.SetSpotifyStatus("Spotify-Anmeldung im Browser läuft …");
            await _spotify.AuthorizeAsync(_settings.SpotifyClientId);
        }
        await RefreshSpotifyFromOverlayAsync();
    }

    private async Task RefreshSpotifyFromOverlayAsync()
    {
        if (!_spotify.IsAuthorizedFor(_settings.SpotifyClientId))
        {
            _currentSpotifyTrack = null;
            _overlay?.SetSpotifyStatus("Spotify nicht verknüpft. Wähle „Verbinden / aktualisieren“, um dich anzumelden.");
            return;
        }
        var track = await _spotify.GetCurrentTrackAsync(_settings.SpotifyClientId);
        _currentSpotifyTrack = track;
        if (track is null)
        {
            _overlay?.SetSpotifyStatus("Spotify ist verbunden, aber es wird gerade kein Titel abgespielt. Starte Spotify und aktualisiere.");
            return;
        }
        var album = string.IsNullOrWhiteSpace(track.Album) ? "" : $"\n{track.Album}";
        _overlay?.SetSpotifyStatus($"♫  {track.Name} — {track.Artist}{album}", canSave: true, alreadySaved: track.IsSaved);
    }

    private async Task SaveSpotifyTrackAsync()
    {
        var track = _currentSpotifyTrack ?? throw new InvalidOperationException("Lade zuerst den aktuellen Spotify-Titel.");
        if (track.IsSaved)
        {
            _overlay?.SetSpotifyStatus($"♫  {track.Name} — {track.Artist}\nBereits in „Gefällt mir“-Songs.", canSave: true, alreadySaved: true);
            return;
        }
        await _spotify.SaveCurrentTrackAsync(_settings.SpotifyClientId, track.Id);
        _currentSpotifyTrack = track with { IsSaved = true };
        var album = string.IsNullOrWhiteSpace(track.Album) ? "" : $"\n{track.Album}";
        _overlay?.SetSpotifyStatus($"♫  {track.Name} — {track.Artist}{album}\nZu „Gefällt mir“-Songs hinzugefügt.", canSave: true, alreadySaved: true);
    }

    private void ShowHubFromOverlay()
    {
        _overlay?.HideOverlay();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        SetStatus("Gaming Hub geöffnet. Die Gamepad-Steuerung ist aktiv, solange dieses Fenster im Vordergrund ist.");
    }

    private void StopTrackedGameFromOverlay()
    {
        if (_sessions.ActiveGameName.Length == 0)
        {
            MessageBox.Show(_overlay, "Gaming Hub verfolgt gerade kein gestartetes Spiel. Starte das Spiel über Gaming Hub und trage bei Bedarf den tatsächlichen Spiel-Prozessnamen im Eintrag ein.",
                "Kein überwachtes Spiel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var processes = _sessions.GetTrackedProcesses();
        if (processes.Count == 0)
        {
            MessageBox.Show(_overlay,
                $"Für „{_sessions.ActiveGameName}“ wurde kein passender, von Gaming Hub gestarteter Prozess gefunden. Es wurde nichts beendet. Prüfe den Prozessnamen im Spieleintrag.",
                "Spielprozess nicht gefunden", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var gameName = _sessions.ActiveGameName;
        var processNames = string.Join(Environment.NewLine, processes.Select(process => $"• {process.ProcessName} (PID {process.Id})"));
        var answer = MessageBox.Show(_overlay,
            $"Diese Prozesse werden sofort beendet; nicht gespeicherter Spielfortschritt kann verloren gehen. Es werden nur Prozesse mit dem eingestellten Spiel-Prozessnamen beendet. Trage dort keinen Launcher wie steam.exe oder EpicGamesLauncher.exe ein.\n\nSpiel: {gameName}\n{processNames}\n\nWirklich beenden?",
            "Spiel wirklich beenden?", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes)
        {
            foreach (var process in processes) process.Dispose();
            return;
        }

        var stopped = 0;
        var failures = new List<string>();
        foreach (var process in processes)
        {
            try
            {
                process.Kill();
                stopped++;
            }
            catch (Exception ex)
            {
                failures.Add($"PID {process.Id}: {ex.Message}");
            }
            finally { process.Dispose(); }
        }

        SetStatus(failures.Count == 0
            ? $"Beenden angefordert: {stopped} Prozess(e) für {gameName}. Der Launcher bleibt geöffnet."
            : $"{stopped} Prozess(e) beendet; einige konnten nicht beendet werden: {string.Join("; ", failures)}");
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(this, "Gaming Hub beenden? Ein laufendes Spiel wird nicht geschlossen.", "Gaming Hub", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result == MessageBoxResult.Yes) Close();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (_overlay?.IsVisible == true)
        {
            if (e.Key is Key.Escape or Key.Back) { _overlay.HideOverlay(); e.Handled = true; return; }
            if (e.Key is Key.Left or Key.Up) { _overlay.MoveSelection(-1); e.Handled = true; return; }
            if (e.Key is Key.Right or Key.Down) { _overlay.MoveSelection(1); e.Handled = true; return; }
            if (e.Key is Key.Enter or Key.Space) { _overlay.ActivateSelection(); e.Handled = true; return; }
        }
        if (e.Key == Key.F9) { ToggleOverlay(); e.Handled = true; return; }

        if (Keyboard.FocusedElement is Button categoryButton && CategoryPanel.Children.Contains(categoryButton))
        {
            var categoryButtons = CategoryPanel.Children.OfType<Button>().ToList();
            var categoryIndex = categoryButtons.IndexOf(categoryButton);
            if ((e.Key is Key.Left or Key.Right) && categoryIndex >= 0)
            {
                var delta = e.Key == Key.Left ? -1 : 1;
                categoryButtons[Math.Clamp(categoryIndex + delta, 0, categoryButtons.Count - 1)].Focus();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Down && _cards.Count > 0)
            {
                _cards[_selectedIndex].Focus();
                e.Handled = true;
                return;
            }
        }
        if (Keyboard.FocusedElement == LaunchSelectedButton && e.Key == Key.Down && _cards.Count > 0)
        {
            _cards[_selectedIndex].Focus();
            e.Handled = true;
            return;
        }

        var focusedCard = Keyboard.FocusedElement is Button { Tag: LibraryItem };
        if (!focusedCard)
        {
            if (e.Key == Key.Escape && _category != "Alle")
            {
                _category = "Alle";
                _selectedIndex = 0;
                RenderLibrary();
                if (_cards.Count > 0) _cards[0].Focus();
                e.Handled = true;
            }
            return; // Let WPF handle Tab, Enter and directional focus between the other controls.
        }

        switch (e.Key)
        {
            case Key.Left: MoveCard(-1); e.Handled = true; break;
            case Key.Right: MoveCard(1); e.Handled = true; break;
            case Key.Up: LaunchSelectedButton.Focus(); e.Handled = true; break;
            case Key.Down: CategoryPanel.Children.OfType<Button>().FirstOrDefault()?.Focus(); e.Handled = true; break;
            case Key.Enter: _cards[_selectedIndex].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; break;
            case Key.Y: ToggleFavoriteSelected(); e.Handled = true; break;
            case Key.Delete: RemoveGameSelected(); e.Handled = true; break;
            case Key.Home: MoveCard(-_selectedIndex); e.Handled = true; break;
            case Key.End: MoveCard(_cards.Count - _selectedIndex - 1); e.Handled = true; break;
        }
    }

    private void CycleCategory(int delta)
    {
        var categories = new[] { "Alle", "Favoriten", "Minecraft", "Steam", "Epic Games", "Apps" };
        var current = Array.IndexOf(categories, _category);
        _category = categories[(current + delta + categories.Length) % categories.Length];
        _selectedIndex = 0;
        RenderLibrary();
    }

    private int GetGridColumns() => 1;

    private void MoveCard(int amount)
    {
        if (_cards.Count == 0) return;
        _selectedIndex = Math.Clamp(_selectedIndex + amount, 0, _cards.Count - 1);
        SetCardFocus();
        _cards[_selectedIndex].Focus();
    }

    private void ToggleFavoriteSelected()
    {
        if (_cards.Count == 0 || _cards[_selectedIndex].Tag is not LibraryItem item) return;
        item.IsFavorite = !item.IsFavorite;
        _store.SaveLibrary(_items);
        RenderLibrary();
        UpdateSummary();
    }

    private bool HasHubInputFocus()
    {
        var foreground = GetForegroundWindow();
        if (_overlay?.IsVisible == true)
            return foreground == new WindowInteropHelper(_overlay).Handle;
        return foreground == new WindowInteropHelper(this).Handle;
    }

    private void InputTimer_Tick(object? sender, EventArgs e)
    {
        if (DateTime.Now >= _clockRefreshAt) UpdateClock();
        var state = _controller.ReadAny();
        if (!_dialogOpen && (state.IsConnected != _lastPadConnected || _controller.ActiveApi != _lastControllerApi))
        {
            _lastPadConnected = state.IsConnected;
            _lastControllerApi = _controller.ActiveApi;
            ControllerStatus.Text = state.IsConnected ? $"Gamepad · {_controller.ActiveApi}" : "Controller wird gesucht · XInput + DirectInput";
        }
        if (!_dialogOpen && state.IsConnected && state.Buttons != _previousButtons)
            ControllerStatus.Text = state.Buttons == PadButtons.None
                ? $"Gamepad · {_controller.ActiveApi}"
                : $"{_controller.ActiveApi} · {GamepadService.FormatButtons(state.Buttons)}";

        if (_dialogOpen || !state.IsConnected)
        {
            _scaleUpChordDown = false;
            _scaleDownChordDown = false;
            _overlayChordDown = false;
            _previousButtons = state.Buttons;
            _previousLeftX = state.LeftX;
            _previousLeftY = state.LeftY;
            return;
        }

        if (!HasHubInputFocus())
        {
            // Poll only the configured overlay chord while a game owns the foreground.
            // Do not dispatch navigation/activation buttons to the hidden library window.
            var backgroundChordMask = (PadButtons)_settings.OverlayButtonMask;
            var backgroundChordDown = backgroundChordMask != PadButtons.None &&
                (state.Buttons & backgroundChordMask) == backgroundChordMask;
            if (_overlay?.IsVisible != true && backgroundChordDown && !_overlayChordDown)
                ToggleOverlay();
            _overlayChordDown = backgroundChordDown;
            _scaleUpChordDown = false;
            _scaleDownChordDown = false;
            _previousButtons = state.Buttons;
            _previousLeftX = state.LeftX;
            _previousLeftY = state.LeftY;
            return;
        }

        if (_overlay?.IsVisible == true)
        {
            HandleOverlayInput(state);
            _previousButtons = state.Buttons;
            _previousLeftX = state.LeftX;
            _previousLeftY = state.LeftY;
            return;
        }

        if (HandleScaleChord(state))
        {
            _previousButtons = state.Buttons;
            _previousLeftX = state.LeftX;
            _previousLeftY = state.LeftY;
            return;
        }

        var chordMask = (PadButtons)_settings.OverlayButtonMask;
        var chordDown = chordMask != PadButtons.None && (state.Buttons & chordMask) == chordMask;
        if (chordDown && !_overlayChordDown)
        {
            _overlayChordDown = true;
            ToggleOverlay();
            _previousButtons = state.Buttons;
            _previousLeftX = state.LeftX;
            _previousLeftY = state.LeftY;
            return;
        }
        _overlayChordDown = chordDown;

        var pressed = state.Buttons & ~_previousButtons;
        if (pressed.HasFlag(PadButtons.LeftShoulder)) CycleCategory(-1);
        if (pressed.HasFlag(PadButtons.RightShoulder)) CycleCategory(1);
        var moveX = DirectionPressed(state.LeftX, _previousLeftX, 16000) || (state.Buttons.HasFlag(PadButtons.DpadRight) && !_previousButtons.HasFlag(PadButtons.DpadRight)) ? 1 :
                    DirectionPressed(state.LeftX, _previousLeftX, -16000) || (state.Buttons.HasFlag(PadButtons.DpadLeft) && !_previousButtons.HasFlag(PadButtons.DpadLeft)) ? -1 : 0;
        var moveY = DirectionPressed(state.LeftY, _previousLeftY, 16000) || (state.Buttons.HasFlag(PadButtons.DpadUp) && !_previousButtons.HasFlag(PadButtons.DpadUp)) ? -1 :
                    DirectionPressed(state.LeftY, _previousLeftY, -16000) || (state.Buttons.HasFlag(PadButtons.DpadDown) && !_previousButtons.HasFlag(PadButtons.DpadDown)) ? 1 : 0;
        if (moveX != 0)
        {
            if (Keyboard.FocusedElement is Button { Tag: LibraryItem }) MoveCard(moveX);
            else MoveControllerFocus(moveX < 0 ? FocusNavigationDirection.Left : FocusNavigationDirection.Right, moveX);
        }
        if (moveY != 0) MoveControllerFocus(moveY < 0 ? FocusNavigationDirection.Up : FocusNavigationDirection.Down, moveY * GetGridColumns());
        if (pressed.HasFlag(PadButtons.A)) ActivateControllerFocus();
        if (pressed.HasFlag(PadButtons.Y)) ToggleFavoriteSelected();
        if (pressed.HasFlag(PadButtons.X) && Keyboard.FocusedElement is Button { Tag: LibraryItem }) RemoveGameSelected();
        if (pressed.HasFlag(PadButtons.B) && _category != "Alle") { _category = "Alle"; RenderLibrary(); }

        _previousButtons = state.Buttons;
        _previousLeftX = state.LeftX;
        _previousLeftY = state.LeftY;
    }

    private void MoveControllerFocus(FocusNavigationDirection direction, int cardFallback)
    {
        if (Keyboard.FocusedElement is UIElement focused)
        {
            if (focused.MoveFocus(new TraversalRequest(direction))) return;
            if (focused is Button { Tag: LibraryItem } && _cards.Count > 0)
            {
                MoveCard(cardFallback);
                return;
            }
        }
        else
        {
            UIElement target = _cards.Count > 0 ? _cards[_selectedIndex] : AllCategoryButton;
            target.Focus();
        }
    }

    private void ActivateControllerFocus()
    {
        if (Keyboard.FocusedElement is Button button && button.IsEnabled)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
        if (_cards.Count > 0 && _cards[_selectedIndex].Tag is LibraryItem selected && selected.IsInstalled) LaunchItem(selected);
    }

    private bool HandleScaleChord(PadState state)
    {
        var up = state.Buttons.HasFlag(PadButtons.B) && state.Buttons.HasFlag(PadButtons.DpadUp);
        var down = state.Buttons.HasFlag(PadButtons.B) && state.Buttons.HasFlag(PadButtons.DpadDown);
        if (up && !_scaleUpChordDown) ChangeUiScale(1);
        if (down && !_scaleDownChordDown) ChangeUiScale(-1);
        _scaleUpChordDown = up;
        _scaleDownChordDown = down;
        return up || down;
    }

    private void HandleOverlayInput(PadState state)
    {
        var pressed = state.Buttons & ~_previousButtons;
        if (pressed.HasFlag(PadButtons.B)) { _overlay?.HideOverlay(); return; }
        if (pressed.HasFlag(PadButtons.DpadLeft) || state.LeftX < -16000 && _previousLeftX >= -16000) _overlay?.MoveSelection(-1);
        if (pressed.HasFlag(PadButtons.DpadUp) || state.LeftY > 16000 && _previousLeftY <= 16000) _overlay?.MoveSelection(-1);
        if (pressed.HasFlag(PadButtons.DpadRight) || state.LeftX > 16000 && _previousLeftX <= 16000) _overlay?.MoveSelection(1);
        if (pressed.HasFlag(PadButtons.DpadDown) || state.LeftY < -16000 && _previousLeftY >= -16000) _overlay?.MoveSelection(1);
        if (pressed.HasFlag(PadButtons.A)) _overlay?.ActivateSelection();
    }

    private static bool DirectionPressed(short current, short previous, int threshold) =>
        threshold >= 0 ? current >= threshold && previous < threshold : current <= threshold && previous > threshold;

    private async Task RefreshAutomaticArtworkAsync(IReadOnlyCollection<LibraryItem> candidates)
    {
        if (!_settings.AutoDownloadArtwork || candidates.Count == 0 || _artworkCancellation.IsCancellationRequested) return;
        candidates = candidates.Where(item => !item.IsHidden && !item.Category.Equals("Apps", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(item.ArtworkPath) || !File.Exists(item.ArtworkPath))).ToList();
        if (candidates.Count == 0) return;
        try
        {
            var progress = new Progress<string>(message =>
            {
                if (IsVisible && !_dialogOpen) SetStatus(message);
            });
            var found = await _artworkService.DownloadMissingAsync(candidates, _store.DataFolder, progress, _artworkCancellation.Token);
            if (_artworkCancellation.IsCancellationRequested) return;
            var applied = 0;
            foreach (var item in _items)
            {
                if (found.TryGetValue(item.Id, out var artwork) &&
                    (string.IsNullOrWhiteSpace(item.ArtworkPath) || !File.Exists(item.ArtworkPath)))
                {
                    item.ArtworkPath = artwork;
                    applied++;
                }
            }
            if (applied > 0)
            {
                var focusedItemId = Keyboard.FocusedElement is Button { Tag: LibraryItem focusedItem } ? focusedItem.Id : null;
                _store.SaveLibrary(_items);
                RenderLibrary();
                if (focusedItemId is not null)
                {
                    var focusIndex = _cards.FindIndex(card => card.Tag is LibraryItem candidate && candidate.Id == focusedItemId);
                    if (focusIndex >= 0)
                    {
                        _selectedIndex = focusIndex;
                        SetCardFocus();
                        _cards[focusIndex].Focus();
                    }
                }
                UpdateSummary();
                SetStatus($"{applied} Cover automatisch geladen und lokal gespeichert.");
            }
            else if (IsVisible && !_dialogOpen)
                SetStatus("Cover-Suche abgeschlossen. Für einige Titel gab es keinen passenden Treffer oder Steam war nicht erreichbar; eigene Bilder kannst du über die Kacheloptionen hinzufügen.");
        }
        catch (OperationCanceledException) when (_artworkCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (IsVisible) SetStatus($"Automatische Coversuche nicht verfügbar: {ex.Message}. Spiele bleiben offline startbar.");
        }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm");
        DateText.Text = now.ToString("dddd, d. MMMM", CultureInfo.GetCultureInfo("de-DE"));
        _clockRefreshAt = now.AddSeconds(1);
    }

    private void UpdateSummary()
    {
        var visible = _items.Count(x => !x.IsHidden);
        LibraryCountText.Text = $"{visible} Eintrag{(visible == 1 ? "" : "e")}";
        var total = TimeSpan.FromSeconds(_items.Sum(x => x.PlaySeconds));
        PlaytimeText.Text = total.TotalMinutes < 1 ? "Noch keine Spielzeit" : $"{(int)total.TotalHours} Std. {total.Minutes:D2} Min.";
    }

    private void SetStatus(string message)
    {
        StatusText.Text = message;
        UpdateSummary();
    }

    private void ApplyTheme(HubSettings settings)
    {
        var resolved = ThemeEngine.Resolve(settings);
        var palette = resolved.Palette;
        static Color ColorOf(string value) => (Color)ColorConverter.ConvertFromString(value);
        static SolidColorBrush BrushOf(string value, byte alpha = 255)
        {
            var color = ColorOf(value);
            color.A = alpha;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        Application.Current.Resources["CanvasBrush"] = BrushOf(palette.Canvas);
        Application.Current.Resources["SurfaceBrush"] = BrushOf(palette.Surface);
        Application.Current.Resources["SurfaceRaisedBrush"] = BrushOf(palette.Raised);
        Application.Current.Resources["PrimaryBrush"] = BrushOf(palette.Accent);
        Application.Current.Resources["PrimaryContainerBrush"] = BrushOf(palette.AccentContainer);
        Application.Current.Resources["OnPrimaryBrush"] = BrushOf(palette.OnAccent);
        Application.Current.Resources["TextBrush"] = BrushOf(palette.Text);
        Application.Current.Resources["MutedBrush"] = BrushOf(palette.Muted);
        Application.Current.Resources["OutlineBrush"] = BrushOf(palette.Outline);
        Application.Current.Resources["SuccessBrush"] = BrushOf(palette.Success);
        Application.Current.Resources["DangerBrush"] = BrushOf(palette.Danger);

        var highContrast = settings.HighContrast || palette.Id.StartsWith("contrast-", StringComparison.Ordinal);
        var glass = resolved.Style.GlassMaterial && !highContrast;
        Application.Current.Resources["GlassSurfaceBrush"] = BrushOf(palette.Surface, glass ? (byte)0xC4 : (byte)255);
        Application.Current.Resources["GlassRaisedBrush"] = BrushOf(palette.Raised, glass ? (byte)0xE8 : (byte)255);
        Application.Current.Resources["GlassStrokeBrush"] = BrushOf(glass ? "#FFFFFF" : palette.Outline, glass ? (byte)0x9A : (byte)255);
        Application.Current.Resources["GlassSheenBrush"] = glass
            ? new LinearGradientBrush(Color.FromArgb(0x38, 255, 255, 255), Color.FromArgb(0x00, 255, 255, 255), 35)
            : new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
        Application.Current.Resources["ButtonCornerRadius"] = new CornerRadius(resolved.Style.ButtonRadius);
        Application.Current.Resources["CardCornerRadius"] = new CornerRadius(resolved.Style.CardRadius);
        Application.Current.Resources["WindowCornerRadius"] = new CornerRadius(resolved.Style.WindowRadius);
        Application.Current.Resources["GlassBadgeBrush"] = BrushOf(palette.Canvas, glass ? (byte)0xE8 : (byte)255);
        Application.Current.Resources["BadgeTextBrush"] = BrushOf(palette.Text);
        Application.Current.Resources["ArtworkFallbackTextBrush"] = BrushOf(palette.Text, 0xF0);
        Application.Current.Resources["ArtworkFallbackBrush"] = new LinearGradientBrush(ColorOf(palette.AccentContainer), ColorOf(palette.Raised), 35);
        Application.Current.Resources["BackdropScrimBrush"] = CreateScrim(palette.Canvas, highContrast);
        Application.Current.Resources["AtmosphereBrush"] = CreateAtmosphereBrush(resolved.Atmosphere, highContrast);
        var themeFont = new FontFamily(resolved.Style.BodyFont);
        Application.Current.Resources["ThemeFontFamily"] = themeFont;
    }

    private static Brush CreateScrim(string canvasHex, bool highContrast)
    {
        var canvas = (Color)ColorConverter.ConvertFromString(canvasHex);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0.8, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(highContrast ? (byte)0xE8 : (byte)0x54, canvas.R, canvas.G, canvas.B), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(highContrast ? (byte)0xF8 : (byte)0xB8, canvas.R, canvas.G, canvas.B), 1));
        brush.Freeze();
        return brush;
    }

    private static Brush CreateAtmosphereBrush(AtmosphereDefinition atmosphere, bool highContrast)
    {
        if (highContrast || atmosphere.Id == "none" || atmosphere.UsesCoverArtwork)
            return new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(atmosphere.Start), 0));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(atmosphere.Middle), 0.52));
        brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(atmosphere.End), 1));
        brush.Freeze();
        return brush;
    }
}
