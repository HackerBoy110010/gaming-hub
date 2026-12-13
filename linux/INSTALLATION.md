# Gaming Hub unter Arch Linux und CachyOS installieren

Diese Anleitung gilt für **Arch Linux und CachyOS**. CachyOS ist Arch-basiert und verwendet denselben `pacman`-/`makepkg`-Ablauf. Die Linux-Ausgabe ist eine eigenständige GTK-4-App; sie ist nicht die Windows-WPF-App unter Wine.

> **Status:** Für Arch Linux und CachyOS gibt es ein installierbares Release-Paket. Ein offizielles AUR-Paket oder signiertes Gaming-Hub-Pacman-Repository ist nicht eingerichtet.

## 1. Voraussetzungen

- Arch Linux oder CachyOS mit einer grafischen Desktop-Sitzung (KDE Plasma, GNOME oder ein anderer GTK-fähiger Desktop).
- Internetzugang zum Installieren der Pakete und der Spiele-Launcher.
- Ein normaler Benutzeraccount. **`makepkg` niemals mit `sudo` starten.** `sudo` wird nur von `makepkg -si` bei Bedarf für die abschließende Paketinstallation verwendet.

System und Paketdatenbank zuerst aktualisieren:

```bash
sudo pacman -Syu
```

## Schnellinstallation aus dem Release (empfohlen)

1. Öffne die [Gaming-Hub-Releases](https://github.com/HackerBoy110010/gaming-hub/releases) und wähle beim neuesten Build das Asset `gaming-hub-linux-0.2.0-1-any.pkg.tar.zst`.
2. Installiere das heruntergeladene Paket (Paketname bleibt auch bei zukünftigen Versionsnummern gleich):
   ```bash
   sudo pacman -U ~/Downloads/gaming-hub-linux-0.2.0-1-any.pkg.tar.zst
   ```
3. Starte **Gaming Hub** aus dem Anwendungsmenü oder mit `gaming-hub-linux`.

Pacman installiert dabei automatisch die benötigten Laufzeitabhängigkeiten. Zum Aktualisieren lädst du das neue `gaming-hub-linux-…-any.pkg.tar.zst` aus einem neueren Release und führst `sudo pacman -U "$HOME/Downloads/DATEINAME.pkg.tar.zst"` mit dem tatsächlich heruntergeladenen Dateinamen aus. Bibliothek und Einstellungen bleiben im Home-Verzeichnis erhalten.

## 2. Projektordner laden

Wenn du lieber aus dem Quellcode starten oder selbst bauen möchtest, klone den Entwicklungsbranch:

```bash
cd ~
git clone --branch arena/93e643cb-gaming-hub https://github.com/HackerBoy110010/gaming-hub.git
```

Der Projektordner liegt danach unter `~/gaming-hub`. Falls du den Ordner bereits hast, diesen Schritt überspringen.

## 3. Gaming Hub aus dem Projektordner starten

Öffne ein Terminal im geklonten Gaming-Hub-Projektordner und installiere die Laufzeitabhängigkeiten:

```bash
sudo pacman -S --needed gtk4 python python-gobject python-evdev python-secretstorage
cd ~/gaming-hub/linux
./run.sh
```

Wenn du das Repository schon an einem anderen Ort abgelegt hast, wechsle stattdessen in dessen `linux`-Unterordner, zum Beispiel:

```bash
cd ~/Projekte/gaming-hub/linux
./run.sh
```

Das startet die App direkt aus dem Quellcode. Dieser Weg installiert keinen Menüeintrag.

## 4. Als Arch-Paket bauen und installieren

Im Gaming-Hub-Repository in den Ordner `linux` wechseln und die Build-Werkzeuge sowie Laufzeitabhängigkeiten installieren:

```bash
sudo pacman -S --needed base-devel gtk4 python python-gobject python-evdev python-secretstorage
cd ~/gaming-hub/linux
makepkg -si
```

`makepkg` baut `gaming-hub-linux` als lokales Pacman-Paket. Mit `-i` wird es anschließend installiert; bestätige die Installationsabfrage. Starte den Paketbau als normaler Benutzer, nicht als root.

Nach erfolgreicher Installation findest du **Gaming Hub** im Anwendungsmenü. Alternativ kannst du es im Terminal starten:

```bash
gaming-hub-linux
```

Wenn `makepkg` meldet, dass es nicht als root ausgeführt werden darf, entferne `sudo` vor `makepkg`.

## 5. Spiele-Launcher einrichten

Gaming Hub installiert keine Spiele und keine Launcher. Installiere die Launcher, die du selbst verwendest, und melde dich dort wie gewohnt an:

- **Steam:** Der lokale Scan liest Steam-Appmanifeste. Steam-Starts verwenden `steam -applaunch APP-ID`; bei einer Steam-Flatpak-Installation wird `flatpak run com.valvesoftware.Steam` verwendet.
- **Heroic:** Heroic wird über den registrierten `heroic://`-Link geöffnet. Bei einer Flatpak-Installation muss Heroics Desktop-/URI-Handler korrekt eingerichtet sein.
- **Lutris:** Der Scan liest lokale Lutris-Spielkonfigurationen; Starts erfolgen über Lutris.
- **Eigene Linux-Spiele:** Über **Spiel hinzufügen** kannst du einen Programmpfad oder Befehl sowie optionale Argumente und einen Arbeitsordner angeben. Für einen Pfad mit Leerzeichen verwende im Dialog **Programm …**, statt ihn von Hand in das Befehlsfeld zu schreiben.
- **Windows-EXE:** Wenn Wine installiert ist, kann Gaming Hub eine ausgewählte `.exe` damit starten. Für Steam-Spiele unter Proton oder Spiele in Heroic/Lutris sollte der Start über den jeweiligen Launcher erfolgen.

Steam, Lutris, Flatpak, Wine, `playerctl` und `wmctrl` sind optionale Programme und werden nicht alle automatisch mit Gaming Hub installiert. Installiere sie über die für dein System passende Quelle. Die Verfügbarkeit einzelner Pakete kann von aktivierten Arch-Repositories abhängen.

Für Spotify trägst du unter **Design → Lesbarkeit** deine Spotify Client-ID ein und registrierst dort angezeigte Redirect URI im Spotify Developer Dashboard. Danach im Overlay **Spotify verbinden** wählen und die Anmeldung genehmigen. „Gefällt mir“-Speichern erfolgt erst nach Klick. Dazu muss ein Secret-Service-Schlüsselbund wie KWallet oder GNOME Keyring aktiv sein; Tokens werden nicht als Klartextdatei gespeichert.

## 6. Bibliothek füllen und Spiele starten

1. Gaming Hub öffnen.
2. **Installierte finden** wählen, um lokale Steam-, Heroic- und Lutris-Einträge zu übernehmen.
3. Nicht installierte Titel über **Besitzliste** aus JSON, CSV oder TXT importieren. Beim Import den passenden Bereich auswählen. Alternativ **Spiel hinzufügen** verwenden.
4. Ein Spiel im Rondell auswählen und **Jetzt spielen** drücken. Mit **←/→** wechselst du die Auswahl, **Enter** startet den gewählten Titel.
5. Für Spielzeitmessung beim manuellen Eintrag optional den tatsächlichen Prozessnamen setzen (Minecraft Java: `java`; Windows-Einträge mit `javaw` werden automatisch zu `java` übersetzt).
6. Minecraft-GUI-Stufe unter **Design** wählen und beim Minecraft-Eintrag nur die zugehörige Instanz-`options.txt` auswählen. Die Änderung erfolgt vor dem Spielstart, nur wenn Java nicht läuft; Gaming Hub legt daneben einmalig `options.txt.gaminghub.bak` an.
7. Wenn ein eigener Eintrag nicht startet, kontrolliere Startziel, Argumente, Arbeitsordner und die Installation des zugehörigen Launchers.

Der Launcher-Scan liest lokale Konfigurationsdateien. Gaming Hub fragt dafür keine Konten oder Online-Bibliotheken ab. Besitzlisten werden als Titelnamen verarbeitet, nicht als ausführbare Befehle.

## 7. Daten und Übertragung von Windows

Gaming Hub speichert seine Daten im Benutzerkonto:

- Bibliothek und Cover: `~/.local/share/gaming-hub/`
- Einstellungen: `~/.config/gaming-hub/`

Für eine Übertragung von Windows kannst du die Windows-`library.json` nach `~/.local/share/gaming-hub/library.json` kopieren. **Sichere vorher eine vorhandene Linux-Bibliothek.** Die Linux-Ausgabe kann die Windows-Feldnamen lesen; Windows-Pfade zu Coverbildern funktionieren unter Linux aber nicht automatisch. Kopiere Coverdateien bei Bedarf separat und ordne sie in Gaming Hub neu zu.

## 8. Aktualisieren und deinstallieren

Zum Aktualisieren aus einem neueren Projekt-Checkout erneut im `linux`-Ordner ausführen:

```bash
makepkg -si
```

Es gibt in der Linux-Ausgabe derzeit keinen In-App-Updater. Das Entfernen des Programmpakets geht mit:

```bash
sudo pacman -Rns gaming-hub-linux
```

Deine Bibliothek, Cover und Einstellungen im Home-Verzeichnis werden dabei nicht automatisch als Paketdateien entfernt. Sichere sie, bevor du sie selbst über den Dateimanager löschst.

## Fehlerbehebung

### `ModuleNotFoundError: No module named 'gi'`

Die GTK-Python-Bindings fehlen. Installiere sie nach:

```bash
sudo pacman -S --needed gtk4 python-gobject python-evdev python-secretstorage
```

### `./run.sh: Permission denied`

Im Repository-Checkout:

```bash
chmod +x run.sh
./run.sh
```

Bei der Paketinstallation wird der Anwendungsstarter mit Ausführungsrechten installiert.

### Steam-Spiel startet nicht

Prüfe zuerst, ob Steam selbst startet und das Spiel in Steam installiert ist. Bei Flatpak muss `flatpak` installiert sein und die Steam-App-ID `com.valvesoftware.Steam` verfügbar sein. Der Steam-Scan kann nur Titel finden, deren lokale Manifeste lesbar sind.

### Heroic- oder Lutris-Spiel startet nicht

Öffne Heroic bzw. Lutris einmal direkt. Kontrolliere danach, ob der jeweilige URI-Handler (Heroic) oder Launcher (Lutris) installiert und registriert ist. Gaming Hub kann keine fehlenden Launcher oder Spiele nachinstallieren.

### Ein Titel wird als nicht installiert angezeigt

Besitzlisten-Einträge werden absichtlich als nicht installiert angelegt. Installiere den Titel über den Launcher und wähle anschließend erneut **Installierte finden**. Ein manueller Eintrag lässt sich auch beim Hinzufügen als installiert markieren.

### Controller wird nicht erkannt oder steuert den Hub nicht

Der Hub nutzt `python-evdev` und verarbeitet Eingaben nur, solange sein Fenster aktiv ist. Prüfe, ob das Paket installiert ist und die Desktop-Sitzung Zugriff auf den Controller unter `/dev/input` hat. Der Hub ändert keine Geräteberechtigungen; verwende keine globalen `chmod 666`-Regeln. Spiele erhalten Controller-Eingaben weiterhin ebenfalls.

### Schwarzes oder fehlendes Cover

Über **Cover ändern** kannst du ein lokales Bild auswählen. Alternativ kannst du unter **Design & Lesbarkeit** die Steam-Cover-Suche ausdrücklich aktivieren; dabei wird der Spieltitel an die öffentliche Steam-Suche gesendet und das gefundene Bild lokal gespeichert. Ist die Suche ausgeschaltet, lädt Gaming Hub keine Cover aus dem Internet.
