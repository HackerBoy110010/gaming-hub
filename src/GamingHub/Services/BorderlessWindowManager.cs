using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GamingHub.Services;

/// <summary>
/// Temporarily removes the standard frame from a selected game window and sizes it to the
/// monitor. Original style and bounds are restored when the game exits or the hub closes.
/// This is opt-in because Minecraft versions/renderers differ in their window behavior.
/// </summary>
public sealed class BorderlessWindowManager : IDisposable
{
    private const int GwlStyle = -16;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsMinimizeBox = 0x00020000L;
    private const long WsMaximizeBox = 0x00010000L;
    private const long WsSysMenu = 0x00080000L;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
    private delegate bool EnumWindowsCallback(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)] private static extern int GetWindowTextLengthW(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", ExactSpelling = true, SetLastError = true)] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", ExactSpelling = true, SetLastError = true)] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly Action<string> _status;
    private string _processName = "";
    private DateTime _startedAt;
    private DateTime _deadline;
    private IntPtr _window;
    private uint _trackedProcessId;
    private long _originalStyle;
    private RECT _originalRect;
    private bool _hasOriginal;

    public BorderlessWindowManager(Action<string> status)
    {
        _status = status;
        _timer.Tick += Tick;
    }

    public void Start(string processName)
    {
        Restore();
        _processName = processName.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
        if (_processName.Length == 0) return;
        _startedAt = DateTime.Now;
        _deadline = _startedAt.AddMinutes(3);
        _timer.Start();
        _status("Randloses Minecraft-Fenster: warte auf das Spiel …");
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_hasOriginal)
        {
            if (!IsTrackedProcessRunning())
            {
                Restore();
                _status("Minecraft beendet; ursprüngliche Fenstergröße und -rahmen wurden wiederhergestellt.");
                return;
            }
            if (!IsWindow(_window)) Restore();
            else return;
        }
        if (DateTime.Now > _deadline)
        {
            _timer.Stop();
            _status("Kein Minecraft-Fenster zum Randlosmachen erkannt. Das Spiel wurde nicht verändert.");
            return;
        }

        var candidates = GetCandidateProcessIds();
        if (candidates.Count == 0) return;
        IntPtr chosen = IntPtr.Zero;
        long largestArea = -1;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (candidates.Contains(pid) && IsWindowVisible(hwnd) && GetWindowTextLengthW(hwnd) > 0 && GetWindowRect(hwnd, out var rect))
            {
                var area = (long)Math.Max(0, rect.Right - rect.Left) * Math.Max(0, rect.Bottom - rect.Top);
                if (area > largestArea) { chosen = hwnd; largestArea = area; }
            }
            return true;
        }, IntPtr.Zero);
        if (chosen == IntPtr.Zero) return;
        ApplyBorderless(chosen);
    }

    private HashSet<uint> GetCandidateProcessIds()
    {
        var result = new HashSet<uint>();
        try
        {
            foreach (var process in Process.GetProcessesByName(_processName))
            {
                try
                {
                    if (process.StartTime >= _startedAt.AddSeconds(-8)) result.Add((uint)process.Id);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
        catch { }
        return result;
    }

    private bool IsTrackedProcessRunning()
    {
        if (_trackedProcessId == 0) return GetCandidateProcessIds().Count > 0;
        try
        {
            using var process = Process.GetProcessById((int)_trackedProcessId);
            return !process.HasExited && process.StartTime >= _startedAt.AddSeconds(-8);
        }
        catch { return false; }
    }

    private void ApplyBorderless(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out _originalRect)) return;
        _originalStyle = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        GetWindowThreadProcessId(hwnd, out _trackedProcessId);
        _window = hwnd;
        _hasOriginal = true;
        var style = _originalStyle & ~WsCaption & ~WsThickFrame & ~WsMinimizeBox & ~WsMaximizeBox & ~WsSysMenu;
        SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
        {
            var bounds = info.rcMonitor;
            SetWindowPos(hwnd, IntPtr.Zero, bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top,
                SwpFrameChanged | SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder);
            _status("Minecraft ist randlos auf die aktuelle Anzeige vergrößert. Ctrl+Alt+Leertaste öffnet das Overlay.");
        }
        else
        {
            Restore();
            _status("Monitor konnte nicht ermittelt werden; Minecraft-Fenster wurde wiederhergestellt.");
        }
    }

    public void Restore()
    {
        _timer.Stop();
        if (_hasOriginal && _window != IntPtr.Zero && IsWindow(_window))
        {
            GetWindowThreadProcessId(_window, out var currentPid);
            if (currentPid == _trackedProcessId)
            {
                SetWindowLongPtr(_window, GwlStyle, new IntPtr(_originalStyle));
                SetWindowPos(_window, IntPtr.Zero, _originalRect.Left, _originalRect.Top,
                    _originalRect.Right - _originalRect.Left, _originalRect.Bottom - _originalRect.Top,
                    SwpFrameChanged | SwpNoActivate | SwpNoZOrder | SwpNoOwnerZOrder);
            }
        }
        _window = IntPtr.Zero;
        _trackedProcessId = 0;
        _hasOriginal = false;
        _processName = "";
    }

    public void Dispose() => Restore();
}
