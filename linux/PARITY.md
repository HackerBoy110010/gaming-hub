# Windows/Linux-Funktionsstand

Ziel: gleiche **Nutzeraufgaben** auf beiden Plattformen, mit nativen Linux-Alternativen statt identischer Windows-APIs. Windows-spezifische Implementierungen (WPF, XInput/DirectInput, DPAPI, Win32-Fensterstil, In-App-Windows-Updater) werden nicht unverändert portiert. Wayland kann globale Hotkeys und das Überlagern fremder Fenster stärker einschränken als X11.

| Bereich | Linux-Stand | Nächster Schritt / Abnahme |
|---|---|---|
| Bibliothek, Favoriten, Kategorien, manuelle Einträge | Vorhanden; Windows-JSON kann importiert werden | Einträge nach Neustart erhalten; beschädigte Daten sicher behandeln |
| Installierte Spiele und Start | Steam, Heroic, Lutris; native Befehls-/URI-/Desktop-Starter, Flatpak-Steam, optional Wine | Epic-/Launcher-Fälle weiter mit Fixtures testen; keine Shell-Ausführung |
| Controller im Hub | Linux-`evdev`-Navigation; nur bei aktivem Hub-Fenster, keine Geräte werden exklusiv gegriffen | CachyOS mit XInput- und Switch-/HID-Controllern testen; Hotplug, LB/RB, A/B/Y prüfen |
| Covers und Designs | Eigenes Cover, Farbpalette/Stil/Atmosphäre/Dichte; optionale Steam-Cover-Suche mit lokalem Cache | Mit Windows-Cache-/Opt-out-Verhalten vergleichen |
| Spielzeit und Minecraft | Prozessname pro Eintrag, Linux-`/proc`-Erkennung; optionale GUI-Stufe für explizit gewählte `options.txt` mit `.gaminghub.bak`-Sicherung | CachyOS mit Java-/Minecraft-Instanz testen; Prozessname und Datei im Eintragsdialog setzen |
| Overlay, Discord, Medien, Spotify | Schnellzugriffs-Overlay; BTN_MODE/Guide, Hub-Kurzbefehl, MPRIS via `playerctl`, Spotify PKCE + Speichern in „Gefällt mir“-Songs über Secret Service | Reale CachyOS-Tests; X11-Topmost und Wayland-Fokus/Vollbild separat prüfen |
| Fensterloses Minecraft | Unter X11 opt-in mit reversibler Rahmentfernung/Monitorgröße; nicht für Wayland | Mit echter Minecraft-Instanz unter X11 testen; bei Wayland nicht vortäuschen |
| Updates | Arch/CachyOS-Paket wird über Pacman aktualisiert; kein In-App-Updater | Paket im CI bauen und Installation/Upgrade/Deinstallation verifizieren |

## Aktueller Umsetzungsschritt

Der Linux-Hub liest Gamepad-Eingaben über `python-evdev`, normalisiert analoge Achsen und unterstützt D-Pad/linken Stick, **A** (Start), **B** (zur Gesamtbibliothek), **Y** (Favorit) und **LB/RB** (Bereich wechseln). Die Eingaben werden nur verarbeitet, wenn das Hub-Fenster aktiv ist. Es wird kein `EVIOCGRAB` verwendet; das Spiel kann dieselben Controller-Eingaben ebenfalls erhalten. Das Modul bleibt beim direkten Quellstart lauffähig, wenn `python-evdev` fehlt, zeigt dann aber an, dass Controller-Unterstützung nicht verfügbar ist.
