using GamingHub.Services;

namespace GamingHub.Views;

public partial class OverlayWindow : Window
{
    private readonly Button[] _actions;
    private int _selectedIndex;

    public OverlayWindow()
    {
        InitializeComponent();
        _actions = [PreviousButton, PlayPauseButton, NextButton, VolumeDownButton, VolumeUpButton, DiscordButton, SpotifyButton];
        SetSelected();
    }

    private string _spotifyLink = "spotify:";
    private string _discordLink = "discord://-/channels/@me";

    public void SetQuickLinks(string? spotify, string? discord)
    {
        _spotifyLink = string.IsNullOrWhiteSpace(spotify) ? "spotify:" : spotify.Trim();
        _discordLink = string.IsNullOrWhiteSpace(discord) ? "discord://-/channels/@me" : discord.Trim();
    }

    public void SetUiScale(double scale)
    {
        scale = Math.Clamp(scale, 1.0, 1.8);
        Width = 420 * scale;
        Height = 510 * scale;
        OverlayContent.LayoutTransform = new ScaleTransform(scale, scale);
    }

    public void ShowOverlay()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 22;
        Top = workArea.Top + Math.Max(20, (workArea.Height - Height) / 2);
        if (!IsVisible) Show();
        Topmost = true;
        SetSelected();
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
    public void HideOverlay() => Hide();
    private void Previous_Click(object sender, RoutedEventArgs e) => MediaKeys.Previous();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => MediaKeys.PlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => MediaKeys.Next();
    private void VolumeDown_Click(object sender, RoutedEventArgs e) => MediaKeys.VolumeDown();
    private void VolumeUp_Click(object sender, RoutedEventArgs e) => MediaKeys.VolumeUp();
    private void Spotify_Click(object sender, RoutedEventArgs e) => Open(_spotifyLink);
    private void Discord_Click(object sender, RoutedEventArgs e) => Open(_discordLink);

    private static void Open(string uri)
    {
        try { LaunchService.LaunchUri(uri); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Gaming Hub", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
