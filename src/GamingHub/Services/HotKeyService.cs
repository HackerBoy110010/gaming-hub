using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GamingHub.Services;

public sealed class HotKeyService : IDisposable
{
    private const int HotKeyId = 0x4A71;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkSpace = 0x20;
    private HwndSource? _source;
    private readonly Action _action;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public HotKeyService(Window window, Action action)
    {
        _action = action;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);
        RegisterHotKey(handle, HotKeyId, ModControl | ModAlt | ModNoRepeat, VkSpace);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == HotKeyId)
        {
            handled = true;
            _action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is null) return;
        _source.RemoveHook(WndProc);
        UnregisterHotKey(_source.Handle, HotKeyId);
        _source = null;
    }
}
