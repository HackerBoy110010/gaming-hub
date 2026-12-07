# Gaming Hub für Arch Linux & CachyOS

**Schritt-für-Schritt-Installation:** [INSTALLATION.md](INSTALLATION.md).

Dies ist eine **native GTK-4-Ausgabe**. Die bisherige Windows-App verwendet WPF und kann nicht nativ unter Linux laufen; diese Ausgabe ist daher ein eigenes Linux-Frontend statt eines Wine-Ports. CachyOS basiert auf Arch Linux und verwendet dieselben Paket- und Installationsschritte.

## Aus dem Repository starten

```bash
sudo pacman -S --needed gtk4 python python-gobject
cd linux
./run.sh
```

## Arch-Paket installieren

```bash
sudo pacman -S --needed base-devel gtk4 python python-gobject
cd linux
makepkg -si
```

`makepkg -si` erzeugt und installiert ein lokales Paket. Ein offizielles AUR-Paket oder ein signiertes Pacman-Repository ist damit noch nicht eingerichtet. Nach der Installation erscheint **Gaming Hub** im Anwendungsmenü.

## Enthaltene Funktionen

- Horizontales Spiel-Rondell mit Cover, Titel und Installationsstatus; Tastatursteuerung mit Links/Rechts und Enter.
- Lokale Bibliothek für installierte und nicht installierte Spiele; Spiele lassen sich manuell anlegen, favorisieren und entfernen.
- Lokaler Scan für Steam-Bibliotheksmanifeste sowie Heroic- und Lutris-Installationen.
- Besitzlisten-Import aus JSON, CSV oder TXT mit auswählbarem Bibliotheksbereich. Listen werden nur als Titel verarbeitet; Dateien werden nicht als Befehle ausgeführt.
- Spielstart ohne Shell-Ausführung: Steam nutzt `steam -applaunch` (native Installation oder Flatpak), Lutris dessen Launcher/URI, Heroic den registrierten `heroic://`-Handler. Linux-Programme, `.desktop`-Starter und Arbeitsordner werden unterstützt; Windows-EXE-Dateien können optional mit installiertem Wine gestartet werden.
- Eigenes Coverbild je Spiel und unabhängige Designachsen für Stil, Farbpalette, Atmosphäre und Dichte. Hoher Kontrast bleibt ein separater Override.
- Daten bleiben lokal: Bibliothek/Cover unter `~/.local/share/gaming-hub/`, Einstellungen unter `~/.config/gaming-hub/`.
- Das JSON-Lesen akzeptiert auch die Feldnamen der Windows-WPF-Bibliothek. Zum Übertragen `library.json` manuell in den Linux-Datenordner kopieren. Windows-Coverpfade müssen separat kopiert und in Gaming Hub neu zugeordnet werden.

## Unterschiede zur Windows-Ausgabe

Dies ist die erste Linux-Ausgabe, keine vollständige Funktionsparität: Windows-spezifisches XInput/DirectInput, Minecraft-Fenstersteuerung, Medien-Overlay, In-App-Updater und automatische Steam-Cover-Suche sind nicht enthalten. Ein Installationsscan liest lokale Launcher-Dateien und kontaktiert keine Konten oder Web-APIs. Für nicht installierte Titel nutze **Besitzliste** oder **Spiel hinzufügen**.

## Tests

Die Import-, JSON-Speicher-, Launcher-Scan- und Startplan-Logik hat ausschließlich Standard-Python-Abhängigkeiten und kann separat getestet werden. Ein CI-Job baut zusätzlich das Arch-Paket und startet die GTK-Oberfläche in einem virtuellen Display:

```bash
PYTHONPATH=app python -m unittest discover -s tests -v
```

Die GTK-Oberfläche benötigt zusätzlich GTK 4 und PyGObject.
