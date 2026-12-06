using System.Runtime.InteropServices;

namespace GamingHub.Services;

public static class MediaKeys
{
    private const uint KeyUp = 0x0002;
    private const byte VkMediaNextTrack = 0xB0;
    private const byte VkMediaPreviousTrack = 0xB1;
    private const byte VkMediaPlayPause = 0xB3;
    private const byte VkVolumeDown = 0xAE;
    private const byte VkVolumeUp = 0xAF;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, UIntPtr extraInfo);

    public static void PlayPause() => Press(VkMediaPlayPause);
    public static void Next() => Press(VkMediaNextTrack);
    public static void Previous() => Press(VkMediaPreviousTrack);
    public static void VolumeUp() => Press(VkVolumeUp);
    public static void VolumeDown() => Press(VkVolumeDown);

    private static void Press(byte key)
    {
        keybd_event(key, 0, 0, UIntPtr.Zero);
        keybd_event(key, 0, KeyUp, UIntPtr.Zero);
    }
}
