# Gaming Hub

Ein lokaler Gaming-Hub für Windows und Linux. Die Windows-Ausgabe ist ein controller-tauglicher Couch-Hub mit WPF sowie XInput/DirectInput. Für Arch Linux und CachyOS gibt es zusätzlich eine native GTK-4-Ausgabe unter [`linux/`](linux/README.md). Bibliotheken bleiben lokal; Gaming Hub hat keinen eigenen Cloud-Account und keine Telemetrie. Die Windows-Spotify-Funktion ist optional und benötigt eine separate Spotify-Autorisierung.

> **Status:** Windows und Linux erhalten plattformgerechte Oberflächen mit gemeinsamer Funktionsbasis. Die native GTK-4-Ausgabe wird schrittweise an Windows angeglichen; ein Stand der Funktionen und Plattformgrenzen steht in [`linux/README.md`](linux/README.md).

## Linux: Arch Linux & CachyOS

Für CachyOS gelten dieselben Schritte wie für Arch Linux. Im [Releases-Bereich](https://github.com/HackerBoy110010/gaming-hub/releases) das Asset `gaming-hub-linux-…-any.pkg.tar.zst` laden und mit `sudo pacman -U ~/Downloads/DATEINAME.pkg.tar.zst` installieren. Die vollständige [Download-/Installationsanleitung](linux/INSTALLATION.md) und den aktuellen [Funktionsstand](linux/README.md) findest du hier.

## Windows starten

Voraussetzung: Windows 11 und [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

1. Repo herunterladen oder klonen.
2. `run.bat` doppelklicken – oder im Repo-Ordner ausführen:
   ```powershell
   dotnet run --project .\src\GamingHub\GamingHub.csproj
   ```
3. Im Hub **Spiel hinzufügen** wählen.

Ein eigenständiges Windows-x64-Paket lässt sich auf Windows mit dem .NET 10 SDK erzeugen:

```powershell
dotnet publish .\src\GamingHub\GamingHub.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

### Installieren und später aktualisieren

Das CI-Paket enthält `Install-GamingHub.cmd`. Entpacke das Paket in einen temporären Ordner und starte diese Datei. Beim ersten Lauf kannst du den Installationsordner wählen; standardmäßig ist es `%LOCALAPPDATA%\Programs\GamingHub`. Der Installer legt eine Gaming-Hub-Verknüpfung im Startmenü an.

Danach kannst du Updates direkt im Hub unter **Einstellungen → Updates** suchen, einen Build auswählen und **Herunterladen & installieren** wählen. Der Hub lädt das Paket über GitHub Releases, prüft die SHA-256-Prüfsumme, sichert die lokalen Daten und startet sich für die Installation neu. Während des Updates werden keine anderen Apps beendet. Die Bibliothek und Einstellungen liegen getrennt von der App unter `%LOCALAPPDATA%\GamingHub\`; sie werden nicht überschrieben. Die Update-Abfrage erfolgt erst, wenn du **Builds suchen** drückst und sendet keine Bibliotheks- oder Einstellungsdaten.

Die In-App-Aktualisierung ist in älteren Installationen noch nicht enthalten. Dafür einmalig ein aktuelles Paket mit `Install-GamingHub.cmd` installieren; danach stehen Updates im Hub bereit.

## Minecraft aus Modrinth eintragen

1. In der Modrinth-App bei deiner Minecraft-Instanz **Verknüpfung erstellen** auswählen.
2. Im Hub **Spiel hinzufügen** → Startart **Windows-Verknüpfung (.lnk)** → die erzeugte Verknüpfung auswählen.
3. Bereich **Minecraft** verwenden. **Spiel-Prozess** wird dafür automatisch mit `javaw` vorausgefüllt; ändere den Wert nur, falls dein Launcher einen anderen Java-Prozess verwendet. So misst der Hub den Minecraft-Prozess statt den Modrinth-Launcher.
4. Speichern und mit **A** oder Mausklick starten.

Der Hub startet die Verknüpfung; er liest keine privaten Launcher-Datenbanken aus. Modrinth bleibt zunächst geöffnet. Der Hub beendet keine Prozesse automatisch.

## Steam- und Epic-Spiele hinzufügen

Über **Steam & Epic importieren** scannt der Hub die lokalen Steam-Bibliotheksdateien und Epic-Installationsmanifeste, zeigt die Anzahl neuer Spiele zur Bestätigung und fügt sie gesammelt hinzu. Der Import selbst arbeitet lokal; es gibt keine Kontoanmeldung und keine Synchronisierung der Kaufhistorie. Wenn die Cover-Automatik aktiviert ist, fragt Gaming Hub anschließend separat öffentliche Steam-Store-Metadaten ab. Nicht installierte Spiele musst du weiterhin manuell hinzufügen oder später installieren und erneut scannen.

## Cover und Spielbilder

In der Windows-Ausgabe werden fehlende Cover standardmäßig automatisch gesucht: Bei Steam-Importen nutzt Gaming Hub die lokale Steam-App-ID; für andere Spiele wird der Titel an die öffentliche Steam-Suche gesendet. Ein Cover wird nur übernommen, wenn der gefundene Titel exakt übereinstimmt. Die Bilddatei wird lokal unter `%LOCALAPPDATA%\\GamingHub\\Artwork` zwischengespeichert. Nicht gefundene oder nicht auf Steam gelistete Spiele behalten ihr Fallback. In der Linux-Ausgabe ist diese optionale Suche standardmäßig ausgeschaltet.

Du kannst ein eigenes JPG-, PNG- oder BMP-Bild beim Hinzufügen wählen oder über das Optionsmenü einer Spielekachel ändern. **Einstellungen → Coverbilder** schaltet die automatische Suche aus. Bei Steam-Importen wird keine Bibliothek oder Konto-ID übertragen; bei der Titelsuche wird nur der Spielname an Steam gesendet.

- **Steam-Launcher:** Im Hub unter **Spiel hinzufügen** als Startart **App-Link** und `steam://open/main` eintragen.
- **Steam-Spiel:** Die Steam-App-ID verwenden, z. B. `steam://rungameid/APP-ID`. Alternativ in Steam beim Spiel **Verwalten → Desktop-Verknüpfung hinzufügen** und diese `.lnk` im Hub als Windows-Verknüpfung auswählen.
- **Epic-Spiel:** In der Epic-Bibliothek beim Spiel das Menü öffnen und **Verknüpfung erstellen** wählen. Danach im Hub die erzeugte `.lnk` als Windows-Verknüpfung hinzufügen. Für den Epic-Launcher selbst kannst du seine `EpicGamesLauncher.exe` auswählen oder einen bei dir registrierten Epic-App-Link verwenden.

Der Hub unterstützt App-Links für Steam (`steam:`) und Epic (`com.epicgames.launcher:`). Er importiert keine Bibliotheken oder Anmeldedaten und verändert keine installierten Spiele.

Für Programme kannst du EXE-Pfad, optionale Argumente und Arbeitsordner erfassen. Umgebungsvariablen wie `%LOCALAPPDATA%` werden erweitert. Für Apps sind `spotify:`, `discord:`, `steam:` und Epic-Links (`com.epicgames.launcher:`) als App-Links zugelassen. Das Starten funktioniert nur, wenn Windows dafür einen passenden Handler beziehungsweise eine installierte App hat.

## Controller und Overlay

- Der Hub liest **XInput und DirectInput**. Beim FUNLAB Firefly sind `B + HOME` der PC/XInput-Modus und `Y + HOME` der Switch-Modus; Windows muss den Controller per Bluetooth gekoppelt haben. Für Switch-/HID-Geräte werden jetzt auch zusätzliche DirectInput-Tasten zum Lernen angeboten. Die konkrete Firefly-Tastenbelegung muss am Gerät geprüft werden.
- D-Pad/linker Stick navigiert durch fokussierbare Hub-Schaltflächen und Spielekarten, **A** aktiviert die Auswahl, **Y** setzt Favoriten, **L/R** wechselt Kategorien und **B** führt zur Gesamtbibliothek zurück. Während Tasten gedrückt sind, zeigt die Statuszeile auch die vom Hub erkannten Controller-Tasten samt XInput-/DirectInput-Pfad.
- **B + Steuerkreuz hoch/runter** ändert die Hub-Oberfläche in fünf Stufen (100–180 %); die Einstellung wird gespeichert. Die Schaltflächen **A−/A+** bieten dieselbe Funktion per Maus.
- Für Modrinth-Minecraft kannst du beim Eintrag die passende Instanz-`options.txt` wählen. Unter **Einstellungen → Minecraft-Oberfläche** lässt sich die GUI-Stufe (unverändert oder 1–4) setzen; sie wird beim Start auf diese Datei angewendet und vorher wird eine einmalige `.gaminghub.bak`-Sicherung angelegt. Minecraft muss dafür beendet sein; wenn der konfigurierte Java-Prozess noch läuft, überspringt der Hub die Dateiänderung. Das verändert keine beliebigen anderen Spiele und keine Betriebssystem-Anzeige-Skalierung.
- Die Controller-Home/Guide-Taste öffnet das Overlay, wenn Gaming Hub im Vordergrund ist; unter **Einstellungen → Belegung lernen** kannst du eine andere Taste oder Tastenkombination festlegen. Während ein Spiel den Vordergrund hat, öffnet die festgelegte Overlay-Controller-Kombination das Overlay; andere Controller-Eingaben lösen im Hintergrund keine Hub-Aktion aus. Alternativ öffnet `Ctrl + Alt + Leertaste` das Overlay. Wenn Windows stattdessen die Xbox Game Bar öffnet, deaktiviere die Guide-Tastenbelegung für die Game Bar in den Windows-Gaming-Einstellungen. Die Firefly-Rücktasten können programmierte andere Gamepad-Tasten wiederholen; sie erscheinen nicht zwingend als eigenständige Windows-Tasten.
- Gaming Hub verarbeitet Controller-Navigation nur, wenn Gaming Hub selbst oder sein Overlay im Vordergrund ist. Im Hintergrund wird ausschließlich die konfigurierte Overlay-Kombination ausgewertet; sonstige Eingaben lösen keine Hub-Aktion aus. Nach dem Start eines Spiels minimiert sich das Hauptfenster; mit `Ctrl + Alt + Leertaste` lässt sich das Overlay über dem Spiel aufrufen.
- `Ctrl + Alt + Leertaste` öffnet das Schnellzugriffs-Overlay und aktiviert es. Von dort kannst du Gaming Hub wieder öffnen oder nach Bestätigung den vom Hub verfolgten Spielprozess beenden. Für Steam-/Launcher-Einträge muss dafür unter **Spiel bearbeiten** der tatsächliche Spiel-Prozessname (nicht `steam.exe`) eingetragen sein. Das Overlay ist ein normales Windows-Fenster: Gamepad-Signale werden vom Spiel weiterhin empfangen; es blockiert oder verschluckt keine Eingaben im Spiel. Beenden betrifft nur den erkannten Spielprozess, nicht Steam oder andere Launcher.
- Im Overlay funktionieren Medien- und Lautstärketasten sowie Discord-/Spotify-Start. Mit optionaler Spotify-Verknüpfung zeigt das Overlay den aktuell wiedergegebenen Titel und erkennt, ob er bereits in „Gefällt mir“-Songs liegt. Über **In Spotify speichern** wird er nur nach deinem Klick hinzugefügt. Dazu in **Einstellungen → Overlay-Schnellzugriffe** die Spotify-Client-ID setzen und im Spotify Developer Dashboard die Redirect URI `http://127.0.0.1:53682/callback/` registrieren. Die Anmeldung läuft über OAuth mit PKCE; das Token wird per Windows DPAPI für dein Benutzerkonto verschlüsselt. Der Hub braucht Spotify-Berechtigungen zum Lesen des aktuellen Titels und Lesen/Ändern deiner „Gefällt mir“-Songs.
- Das Overlay ist ein Prototyp. In **Einstellungen → Minecraft-Fenster** gibt es zusätzlich eine experimentelle, standardmäßig ausgeschaltete Option, die beim Start des konfigurierten Java-Prozesses dessen Rahmen entfernt und das Fenster auf den aktuellen Monitor vergrößert. Der Originalrahmen und die ursprüngliche Fenstergröße werden beim Spielende oder Beenden des Hubs wiederhergestellt. Das deckt die Taskleiste normalerweise mit dem Spielfenster ab, ersetzt aber keinen Test mit deinem konkreten Modpack und Monitor. Wenn es nicht sauber funktioniert, Option ausgeschaltet lassen.

## Daten und Sicherheit

Bibliothek, Einstellungen, Coverdateien und Suchcache liegen lokal unter `%LOCALAPPDATA%\GamingHub\`. Die automatische Cover-Suche kann Spielnamen an die öffentliche Steam-Suche senden; du kannst sie unter **Einstellungen → Coverbilder** jederzeit deaktivieren. Steam-Importe nutzen bevorzugt die lokal ausgelesene App-ID statt des Spielnamens. Gaming Hub hat keinen eigenen Account und keine Telemetrie. Nur für die optionale Spotify-Funktion wird dein Spotify-Konto nach ausdrücklicher Anmeldung verwendet; das verschlüsselte OAuth-Token liegt lokal in diesem Ordner. Bibliothek und Einstellungen lassen sich sichern, indem du den Ordner kopierst; das Token kann wegen DPAPI nur vom gleichen Windows-Benutzerkonto entschlüsselt werden. Fehlerhafte Startpfade werden im Hub angezeigt. Ein Spielprozess wird ausschließlich durch die ausdrückliche Overlay-Aktion mit Bestätigung beendet; beendet werden nur Prozesse mit dem eingestellten Spiel-Prozessnamen. Trage dort keinen Launcher wie `steam.exe` oder `EpicGamesLauncher.exe` ein. Es gibt keine Registry-Änderungen und keine Admin-Anforderung.

## Bereits enthalten

- Vollbild-Game-Karussell mit zentriertem, animiert fokussiertem Breitbild-Cover, dynamischem verschwommenem Spielbild-Hintergrund und Uhr/Datum
- Transparente Liquid-Glass-inspirierte Oberfläche und seitliches Medien-/Discord-/Spotify-Overlay
- Automatische lokale Cover-Suche über Steam-Metadaten; eigene Covers können pro Spiel ergänzt werden
- Spiele lassen sich per Kachelmenü, Entf oder Controller-X aus der Bibliothek entfernen (Dateien bleiben erhalten)
- Tastatursteuerung: Pfeile zum Navigieren, Enter startet, Y favorisiert, Entf entfernt, Tab wechselt Bedienelemente
- Opt-in-Fensterrahmen-Entfernung und Monitorfüllung für Minecraft Java; mit Wiederherstellung beim Prozessende oder Hub-Schließen
- Lokale Bibliothek mit Einträgen, Favoriten, Kategorien, Starten per Maus, Tastatur und XInput-/DirectInput-Controller
- EXE-, `.lnk`- und eingeschränkte URI-Starts
- Discord-/Spotify-Schnellstart und ein schlichtes Medien-Overlay
- optionale Spielzeitmessung anhand eines explizit angegebenen Prozessnamens

## Noch nicht enthalten

Robust getestete Minecraft-Vollbild-/Taskleisten-Steuerung, Prozess-Optimierung, Steam-/Epic-/CurseForge-Erkennung, Mod- oder Profilverwaltung, Online-APIs, Game-Bar-Widget, detaillierte Hardware/FPS-Statistiken und Installer. Geplante Schritte und offene Risiken stehen in [`docs/ROADMAP.md`](docs/ROADMAP.md).
