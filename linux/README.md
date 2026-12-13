# Gaming Hub für Arch Linux & CachyOS

**Schritt-für-Schritt-Installation:** [INSTALLATION.md](INSTALLATION.md). Der Abgleich mit Windows wird in [PARITY.md](PARITY.md) nachgehalten.

Dies ist eine **native GTK-4-Ausgabe**. Die bisherige Windows-App verwendet WPF und kann nicht nativ unter Linux laufen; diese Ausgabe ist daher ein eigenes Linux-Frontend statt eines Wine-Ports. CachyOS basiert auf Arch Linux und verwendet dieselben Paket- und Installationsschritte.

## Aus dem Repository starten

```bash
sudo pacman -S --needed gtk4 python python-gobject python-evdev python-secretstorage
cd linux
./run.sh
```

## Arch-Paket installieren

```bash
sudo pacman -S --needed base-devel gtk4 python python-gobject python-evdev python-secretstorage
cd linux
makepkg -si
```

`makepkg -si` erzeugt und installiert ein lokales Paket. Ein offizielles AUR-Paket oder ein signiertes Pacman-Repository ist damit noch nicht eingerichtet. Nach der Installation erscheint **Gaming Hub** im Anwendungsmenü.

## Enthaltene Funktionen

- Horizontales Spiel-Rondell mit Cover, Titel und Installationsstatus; Tastatursteuerung mit Links/Rechts und Enter sowie Gamepad-Navigation über Linux `evdev`.
- Lokale Bibliothek für installierte und nicht installierte Spiele; Spiele lassen sich manuell anlegen, favorisieren und entfernen. Konfigurierbare Prozessnamen ermöglichen optionale Spielzeitmessung.
- Lokaler Scan für Steam-Bibliotheksmanifeste sowie Heroic- und Lutris-Installationen.
- Besitzlisten-Import aus JSON, CSV oder TXT mit auswählbarem Bibliotheksbereich. Listen werden nur als Titel verarbeitet; Dateien werden nicht als Befehle ausgeführt.
- Spielstart ohne Shell-Ausführung: Steam nutzt `steam -applaunch` (native Installation oder Flatpak), Lutris dessen Launcher/URI, Heroic den registrierten `heroic://`-Handler. Linux-Programme, `.desktop`-Starter und Arbeitsordner werden unterstützt; Windows-EXE-Dateien können optional mit installiertem Wine gestartet werden.
- Eigenes Coverbild je Spiel und unabhängige Designachsen für Stil, Farbpalette, Atmosphäre und Dichte. Hoher Kontrast bleibt ein separater Override. Minecraft kann optional eine explizit ausgewählte `options.txt`-Datei mit Sicherung für GUI-Skalierung 1–4 anpassen.
- Unter X11 lässt sich in **Design → Lesbarkeit** optional die Minecraft-Fensterdekoration entfernen und das Fenster auf den Monitor ziehen. Vorheriger Rahmen und Größe werden beim Spielende oder Hub-Schließen wiederhergestellt. Die Funktion ist standardmäßig aus; Wayland wird bewusst nicht umgangen.
- Gamepad: Steuerkreuz/linker Stick wählt Titel und Bereiche, **A** startet, **Y** favorisiert, **B** kehrt zur Gesamtbibliothek zurück, **LB/RB** wechseln Bereiche. Die Guide/Home-Taste (**BTN_MODE**) öffnet das Schnellzugriffs-Overlay auch aus dem Spiel. Gaming Hub greift Controller-Geräte nicht exklusiv; Spiele erhalten Eingaben ebenfalls. Normale Navigation gilt nur bei aktivem Hub-/Overlay-Fenster. `python-evdev` benötigt die übliche Sitzungsberechtigung für `/dev/input`; der Hub fordert weder Root-Rechte an noch ändert er Geräteberechtigungen.
- Schnellzugriffs-Overlay mit Controller-Mediensteuerung (MPRIS über optionales `playerctl`), Lautstärke, Spotify-/Discord-Links und Rückkehr zum Hub. `F9` oder `Ctrl+Alt+Leertaste` öffnet es, wenn das Hub-Fenster aktiv ist. Unter X11 kann optional `wmctrl` das Overlay über normale Fenster setzen. Unter Wayland entscheidet der Compositor über Fokus und Vollbild-Überlagerung; ein exklusives In-Game-Overlay ist dort nicht garantiert.
- Spotify: Mit Client-ID und expliziter OAuth-PKCE-Anmeldung zeigt das Overlay den aktuellen Titel und speichert ihn nach Klick in „Gefällt mir“-Songs. OAuth-Token werden ausschließlich im Desktop Secret Service (z. B. KWallet oder GNOME Keyring) abgelegt. Die Redirect URI muss im Spotify Developer Dashboard eingetragen sein.
- Automatische Steam-Cover-Suche ist standardmäßig aus und unter **Design → Lesbarkeit** einschaltbar. Bei aktivierter Suche werden Spieltitel an die öffentliche Steam-Suche gesendet; gefundene Cover und Suchcache bleiben lokal.
- Daten bleiben lokal: Bibliothek/Cover unter `~/.local/share/gaming-hub/`, Einstellungen unter `~/.config/gaming-hub/`.
- Das JSON-Lesen akzeptiert auch die Feldnamen der Windows-WPF-Bibliothek. Zum Übertragen `library.json` manuell in den Linux-Datenordner kopieren. Windows-Coverpfade müssen separat kopiert und in Gaming Hub neu zugeordnet werden.

## Unterschiede zur Windows-Ausgabe

Die Linux-Ausgabe deckt Bibliothek, Gamepad-Navigation, Spielzeit, Minecraft-GUI-Stufe und unter X11 optionale Fensterrahmensteuerung, Overlay, Mediensteuerung, Spotify-„Gefällt mir“-Speichern und opt-in Steam-Cover ab. Wayland-Compositoren können globalen Fokus oder Überlagerung über exklusives Vollbild verhindern; dafür gibt es keine systemweite Umgehung. Der lokale Launcher-Scan kontaktiert keine Konten oder Web-APIs. Spotify benötigt deine OAuth-Anmeldung; Cover-Suche ist standardmäßig deaktiviert.

## Tests

Import, JSON-Speicher, Launcher-Scan, Gamepad-Ereigniszuordnung, Prozessmessung und sichere Minecraft-options.txt-Änderung haben Logiktests. Für den eigentlichen GTK-Start benötigt die Anwendung GTK 4 und PyGObject. Ein CI-Job baut zusätzlich das Arch-Paket und startet die GTK-Oberfläche in einem virtuellen Display:

```bash
PYTHONPATH=app python -m unittest discover -s tests -v
```
