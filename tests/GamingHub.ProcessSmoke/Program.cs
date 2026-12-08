using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GamingHub.Models;
using GamingHub.Services;

var temporary = Path.Combine(Path.GetTempPath(), $"gaming-hub-process-smoke-{Guid.NewGuid():N}");
Directory.CreateDirectory(temporary);
var fakeJavaw = Path.Combine(temporary, "javaw.exe");
var commandProcessor = Environment.GetEnvironmentVariable("ComSpec");
if (string.IsNullOrWhiteSpace(commandProcessor) || !File.Exists(commandProcessor))
    throw new InvalidOperationException("Windows command processor was not found.");

File.Copy(commandProcessor, fakeJavaw);
using var javaw = Process.Start(new ProcessStartInfo
{
    FileName = fakeJavaw,
    Arguments = "/c ping -n 30 127.0.0.1 > nul",
    UseShellExecute = false,
    CreateNoWindow = true,
    WorkingDirectory = temporary
}) ?? throw new InvalidOperationException("Could not start the javaw-named test process.");

try
{
    foreach (var configuredName in new[] { "javaw", "javaw.exe", fakeJavaw, "" })
    {
        using var tracker = new SessionTracker(() => { }, _ => { });
        tracker.Start(new LibraryItem
        {
            Name = "Process detection smoke test",
            Category = "Minecraft",
            LaunchKind = "Shortcut",
            ProcessName = configuredName
        }, null);

        if (!string.Equals(tracker.TrackedProcessName, "javaw", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Process-name normalization failed for '{configuredName}': got '{tracker.TrackedProcessName}'.");

        var processes = tracker.GetTrackedProcesses();
        try
        {
            if (!processes.Any(process => process.Id == javaw.Id))
                throw new InvalidOperationException($"SessionTracker did not detect PID {javaw.Id} by javaw process name from '{configuredName}'.");
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    Console.WriteLine("PASS: SessionTracker detects the launched javaw process for javaw, javaw.exe, full paths, and Minecraft's default.");
}
finally
{
    try { javaw.Kill(entireProcessTree: true); } catch { }
    try { javaw.WaitForExit(5000); } catch { }
    try { Directory.Delete(temporary, recursive: true); } catch { }
}
