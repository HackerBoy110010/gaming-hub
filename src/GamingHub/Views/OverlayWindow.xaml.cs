using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using GamingHub.Services;

namespace GamingHub.Views;

public partial class OverlayWindow : Window
{
    private readonly Button[] _actions;
    private readonly System.Windows.Threading.DispatcherTimer _spotifyTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _foregroundRetryTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private int _selectedIndex;
    private int _foregroundRetryCount;
    private bool _spotifyRequestRunning;

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private const int SwRestore = 9;

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachState);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetActiveWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool ShowWindow(IntPtr hwnd, int command);

    public OverlayWindow()
    {
        InitializeComponent();
        _actions = [RefreshSpotifyButton, SaveTrackButton, PreviousButton, PlayPauseButton, NextButton, VolumeDownButton,
            VolumeUpButton, DiscordButton, SpotifyButton, HubButton, StopGameButton];
        _spotifyTimer.Tick += SpotifyTimer_Tick;
        _foregroundRetryTimer.Tick += ForegroundRetry_Tick;
        SetSelected();
    }

    private string _spotifyLink = "spotify:";
    private string _discordLink = "discord://-/channels/@me";

    public Action? OpenHubRequested { get; set; }
    public Action? StopGameRequested { get; set; }
    public Func<Task>? RefreshSpotifyRequested { get; set; }
    public Func<Task>? ConnectSpotifyRequested { get; set; }
    public Func<Task>? SaveSpotifyTrackRequested { get; set; }

    public void SetQuickLinks(string? spotify, string? discord)
    {
        _spotifyLink = string.IsNullOrWhiteSpace(spotify) ? "spotify:" : spotify.Trim();
        _discordLink = string.IsNullOrWhiteSpace(discord) ? "discord://-/channels/@me" : discord.Trim();
    }

    public void SetUiScale(double scale)
    {
        var workArea = SystemParameters.WorkArea;
        var fitScale = Math.Min(workArea.Width / 460.0, workArea.Height / 700.0);
        scale = Math.Clamp(Math.Min(scale, fitScale), 0.7, 1.8);
        Width = 460 * scale;
        Height = 700 * scale;
        OverlayContent.LayoutTransform = new ScaleTransform(scale, scale);
    }

    public void ShowOverlay()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 22;
        Top = workArea.Top + Math.Max(20, (workArea.Height - Height) / 2);
        if (!IsVisible) Show();
        Topmost = true;
        ForceForeground();
        SetSelected();
        _actions[_selectedIndex].Focus();
        _foregroundRetryCount = 0;
        _foregroundRetryTimer.Stop();
        _foregroundRetryTimer.Start();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            ForceForeground();
            _actions[_selectedIndex].Focus();
        }));
        _spotifyTimer.Start();
        _ = RequestSpotifyRefreshAsync();
    }

    private void ForceForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        ShowWindow(handle, SwRestore);
        SetWindowPos(handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var currentThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != currentThread &&
                       AttachThreadInput(currentThread, foregroundThread, true);
        try
        {
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
            SetActiveWindow(handle);
            Activate();
            SetFocus(handle);
        }
        finally
        {
            if (attached) AttachThreadInput(currentThread, foregroundThread, false);
        }
    }

    private void ForegroundRetry_Tick(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!IsVisible || GetForegroundWindow() == handle || ++_foregroundRetryCount >= 10)
        {
            _foregroundRetryTimer.Stop();
            return;
        }
        ForceForeground();
        _actions[_selectedIndex].Focus();
    }

    public void MoveSelection(int delta)
    {
        _selectedIndex = (_selectedIndex + delta + _actions.Length) % _actions.Length;
        SetSelected();
    }

    public void ActivateSelection() => _actions[_selectedIndex].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private void SetSelected()
    {
        if (_actions is null) return;
        for (var i = 0; i < _actions.Length; i++)
        {
            _actions[i].BorderBrush = i == _selectedIndex ? (Brush)FindResource("PrimaryBrush") : (Brush)FindResource("OutlineBrush");
            _actions[i].BorderThickness = i == _selectedIndex ? new Thickness(2) : new Thickness(1);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => HideOverlay();
    public void HideOverlay()
    {
        _spotifyTimer.Stop();
        _foregroundRetryTimer.Stop();
        Hide();
    }

    public void SetSpotifyStatus(string message, bool canSave = false, bool alreadySaved = false)
    {
        SpotifyTrackText.Text = message;
        SaveTrackButton.IsEnabled = canSave && !alreadySaved;
        SaveTrackButton.Content = alreadySaved ? "✓  Bereits gespeichert" : "♡  In Spotify speichern";
    }

    private async void SpotifyTimer_Tick(object? sender, EventArgs e) => await RequestSpotifyRefreshAsync();

    private async Task RequestSpotifyRefreshAsync()
    {
        if (_spotifyRequestRunning || !IsVisible || RefreshSpotifyRequested is null) return;
        _spotifyRequestRunning = true;
        RefreshSpotifyButton.IsEnabled = false;
        try { await RefreshSpotifyRequested(); }
        catch (Exception ex) { SetSpotifyStatus($"Spotify: {ex.Message}"); }
        finally
        {
            _spotifyRequestRunning = false;
            RefreshSpotifyButton.IsEnabled = true;
        }
    }

    private async void RefreshSpotify_Click(object sender, RoutedEventArgs e)
    {
        if (_spotifyRequestRunning || ConnectSpotifyRequested is null) return;
        _spotifyRequestRunning = true;
        RefreshSpotifyButton.IsEnabled = false;
        try { await ConnectSpotifyRequested(); }
        catch (Exception ex) { SetSpotifyStatus($"Spotify: {ex.Message}"); }
        finally
        {
            _spotifyRequestRunning = false;
            RefreshSpotifyButton.IsEnabled = true;
        }
    }

    private async void SaveTrack_Click(object sender, RoutedEventArgs e)
    {
        if (SaveSpotifyTrackRequested is null) return;
        SaveTrackButton.IsEnabled = false;
        try { await SaveSpotifyTrackRequested(); }
        catch (Exception ex) { SetSpotifyStatus($"Spotify: {ex.Message}", canSave: true); }
    }
    private void Previous_Click(object sender, RoutedEventArgs e) => MediaKeys.Previous();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => MediaKeys.PlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => MediaKeys.Next();
    private void VolumeDown_Click(object sender, RoutedEventArgs e) => MediaKeys.VolumeDown();
    private void VolumeUp_Click(object sender, RoutedEventArgs e) => MediaKeys.VolumeUp();
    private void Spotify_Click(object sender, RoutedEventArgs e) => Open(_spotifyLink);
    private void Discord_Click(object sender, RoutedEventArgs e) => Open(_discordLink);
    private void Hub_Click(object sender, RoutedEventArgs e) => OpenHubRequested?.Invoke();
    private void StopGame_Click(object sender, RoutedEventArgs e) => StopGameRequested?.Invoke();

    private static void Open(string uri)
    {
        try { LaunchService.LaunchUri(uri); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Gaming Hub", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
