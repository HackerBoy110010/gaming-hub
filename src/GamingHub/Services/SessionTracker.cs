using System.Diagnostics;
using System.Windows.Threading;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed class SessionTracker : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Action _save;
    private readonly Action<string> _status;
    private LibraryItem? _item;
    private string _processName = "";
    private DateTime _launchTime;
    private bool _gameWasDetected;
    private int _secondsSinceSave;

    public string ActiveGameName => _item?.Name ?? "";
    public string TrackedProcessName => _processName;

    public SessionTracker(Action save, Action<string> status)
    {
        _save = save;
        _status = status;
        _timer.Tick += Tick;
    }

    public void Start(LibraryItem item, Process? launchedProcess)
    {
        Stop();
        _item = item;
        _launchTime = DateTime.UtcNow;
        _processName = NormalizeProcessName(item.ProcessName);
        if (_processName.Length == 0 && item.Category.Equals("Minecraft", StringComparison.OrdinalIgnoreCase))
            _processName = "javaw";
        if (_processName.Length == 0 && item.LaunchKind.Equals("Executable", StringComparison.OrdinalIgnoreCase) && launchedProcess is not null)
        {
            try { _processName = NormalizeProcessName(launchedProcess.ProcessName); } catch { }
        }
        launchedProcess?.Dispose();
        if (_processName.Length == 0)
        {
            _item = null;
            _status("Spiel gestartet. Spielzeitmessung aus: Für diesen Eintrag ist kein Spiel-Prozess konfiguriert.");
            return;
        }
        _gameWasDetected = false;
        _secondsSinceSave = 0;
        _timer.Start();
        _status($"{item.Name} gestartet. Warte auf den Spiel-Prozess „{_processName}.exe“…");
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_item is null) { _timer.Stop(); return; }
        var running = IsTargetRunning();
        if (running)
        {
            _gameWasDetected = true;
            _item.PlaySeconds++;
            _secondsSinceSave++;
            if (_secondsSinceSave >= 15)
            {
                _secondsSinceSave = 0;
                _save();
            }
            var elapsed = TimeSpan.FromSeconds(_item.PlaySeconds);
            _status($"Spielt gerade: {_item.Name} · {(int)elapsed.TotalHours}:{elapsed.Minutes:D2} Std.");
            return;
        }
        if (_gameWasDetected)
        {
            var name = _item.Name;
            Stop();
            _status($"Sitzung beendet: {name}. Spielzeit wurde gespeichert.");
        }
        else if (DateTime.UtcNow - _launchTime > TimeSpan.FromMinutes(15))
        {
            var name = _item.Name;
            Stop();
            _status($"Kein Spielprozess erkannt. Für zuverlässige Spielzeitmessung bei {name} trage den tatsächlichen Prozessnamen ein (Minecraft Java meist javaw). Der Eintrag wurde trotzdem gestartet.");
        }
    }

    private static string NormalizeProcessName(string processName)
    {
        var trimmed = processName.Trim();
        return Path.GetFileNameWithoutExtension(trimmed);
    }

    private bool IsTargetRunning()
    {
        if (_processName.Length == 0) return false;
        try
        {
            foreach (var process in Process.GetProcessesByName(_processName))
            {
                try
                {
                    if (process.StartTime.ToUniversalTime() >= _launchTime.AddSeconds(-15)) return true;
                }
                catch { /* process may exit between enumeration and metadata read */ }
                finally { process.Dispose(); }
            }
        }
        catch { }
        return false;
    }

    /// <summary>Returns only matching game processes created near this tracked launch.</summary>
    public IReadOnlyList<Process> GetTrackedProcesses()
    {
        if (_item is null || _processName.Length == 0) return [];
        var matches = new List<Process>();
        try
        {
            foreach (var process in Process.GetProcessesByName(_processName))
            {
                try
                {
                    if (process.StartTime.ToUniversalTime() >= _launchTime.AddSeconds(-15)) matches.Add(process);
                    else process.Dispose();
                }
                catch
                {
                    process.Dispose(); // inaccessible or already exited; never guess and terminate it
                }
            }
        }
        catch
        {
            foreach (var process in matches) process.Dispose();
            return [];
        }
        return matches;
    }

    public void Stop()
    {
        if (_timer.IsEnabled) _timer.Stop();
        if (_item is not null) _save();
        _item = null;
        _processName = "";
    }

    public void Dispose() => Stop();
}
