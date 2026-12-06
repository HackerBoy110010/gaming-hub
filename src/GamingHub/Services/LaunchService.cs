using System.Diagnostics;
using System.Runtime.InteropServices;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed class LaunchService
{
    private static readonly HashSet<string> AllowedUriSchemes = new(StringComparer.OrdinalIgnoreCase)
    { "spotify", "discord", "steam", "com.epicgames.launcher", "https", "http", "modrinth" };

    public Process? Launch(LibraryItem item)
    {
        var target = Environment.ExpandEnvironmentVariables(item.Target.Trim());
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("Für diesen Eintrag ist kein Startziel eingetragen.");

        if (item.LaunchKind.Equals("Uri", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || !AllowedUriSchemes.Contains(uri.Scheme))
                throw new InvalidOperationException("Der URI-Typ ist nicht freigegeben. Unterstützt: Spotify, Discord, Steam, Epic Games, Modrinth oder https.");
            return Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }

        if (!File.Exists(target)) throw new FileNotFoundException("Startdatei nicht gefunden", target);

        if (item.LaunchKind.Equals("Shortcut", StringComparison.OrdinalIgnoreCase) || target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            if (!target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Als Verknüpfung bitte eine Windows-Verknüpfung (.lnk) auswählen.");
            return Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }

        if (!item.LaunchKind.Equals("Executable", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unbekannter Starttyp.");

        var workingDirectory = Environment.ExpandEnvironmentVariables(item.WorkingDirectory.Trim());
        if (workingDirectory.Length == 0) workingDirectory = Path.GetDirectoryName(target) ?? "";
        if (workingDirectory.Length > 0 && !Directory.Exists(workingDirectory))
            throw new DirectoryNotFoundException($"Arbeitsordner nicht gefunden: {workingDirectory}");

        var start = new ProcessStartInfo(target)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
            Arguments = item.Arguments
        };
        return Process.Start(start);
    }

    public static void LaunchUri(string uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed) || !AllowedUriSchemes.Contains(parsed.Scheme))
            throw new InvalidOperationException("Nicht unterstützter App-Link.");
        Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }
}
