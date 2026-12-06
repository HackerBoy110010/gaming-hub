using System.Diagnostics;
using GamingHub.Models;

namespace GamingHub.Services;

public sealed class MinecraftOptionsService
{
    public string? ApplyGuiScale(LibraryItem item, int scale)
    {
        if (!string.Equals(item.Category, "Minecraft", StringComparison.OrdinalIgnoreCase) || scale is < 1 or > 4)
            return null;
        if (string.IsNullOrWhiteSpace(item.GameOptionsFile))
            return "Für Minecraft-GUI-Skalierung bitte beim Eintrag die options.txt der Modrinth-Instanz auswählen.";

        var path = Environment.ExpandEnvironmentVariables(item.GameOptionsFile.Trim());
        if (!File.Exists(path)) return $"Minecraft options.txt nicht gefunden: {path}";
        if (!Path.GetFileName(path).Equals("options.txt", StringComparison.OrdinalIgnoreCase))
            return "Die ausgewählte Minecraft-Konfigurationsdatei muss options.txt heißen.";

        var processName = string.IsNullOrWhiteSpace(item.ProcessName) ? "javaw" : item.ProcessName.Trim().Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
        var runningProcesses = Process.GetProcessesByName(processName);
        var gameIsRunning = runningProcesses.Length > 0;
        foreach (var process in runningProcesses) process.Dispose();
        if (gameIsRunning) return "Minecraft läuft noch. Die GUI-Größe wurde nicht geändert; schließe Minecraft vollständig und starte es dann aus dem Hub.";

        try
        {
            var backupPath = path + ".gaminghub.bak";
            if (!File.Exists(backupPath)) File.Copy(path, backupPath);

            var lines = File.ReadAllLines(path).ToList();
            var index = lines.FindIndex(line => line.StartsWith("guiScale:", StringComparison.OrdinalIgnoreCase));
            var newValue = $"guiScale:{scale}";
            if (index >= 0) lines[index] = newValue;
            else lines.Add(newValue);

            var temporary = path + ".gaminghub.tmp";
            File.WriteAllLines(temporary, lines);
            File.Move(temporary, path, overwrite: true);
            return $"Minecraft-Oberfläche: Skalierungsstufe {scale} gesetzt; Originalkopie liegt neben options.txt als .gaminghub.bak.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Minecraft-GUI-Skalierung konnte nicht geändert werden: {ex.Message}";
        }
    }
}
