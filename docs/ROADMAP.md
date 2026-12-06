# Gaming Hub – MVP-Plan

## Jetzt: Couch-MVP / erster Prototyp

- Vollbild-WPF-Hub, lokale Bibliothek, Favoriten und mehrere Farb-Presets.
- Programme, Windows-Verknüpfungen (für Modrinth-Instanzen) und bekannte App-URIs starten.
- XInput-/DirectInput-Navigation, sichtbare Eingabe-Diagnose, Lernfunktion für eine Overlay-Tastenkombination, Spotify/Discord-Schnellstart.
- Controller-Kurzbefehl B + Steuerkreuz hoch/runter für 100–180 % Hub-Größe.
- Optionale Minecraft-Java-GUI-Skalierung über die explizit gewählte Modrinth-Instanz-options.txt; andere Spiele sind nicht universell skalierbar.
- Mediensteuerung über Windows-Medientasten.
- Optionale Spielzeit anhand eines konfigurierten Prozessnamens (Minecraft Java meist `javaw`).

**Abnahme auf dem echten Windows-11-PC:** FUNLAB Firefly wird im PC-Modus erkannt; Modrinth-Verknüpfung startet korrekt; Overlay bleibt über dem konkret verwendeten Minecraft-Modpack sichtbar; gespeicherte Bibliothek bleibt nach Neustart erhalten.

## Als Nächstes: Windows- und Controller-Probe

1. XInput- und DirectInput-Erkennung mit dem FUNLAB Firefly in PC- und Switch-Modus am realen Gerät prüfen.
2. Den Overlay-Ein/Aus-Schalter mit den Firefly-Rücktasten testen; deren Belegung kann normale Gamepad-Eingaben nachbilden und Minecraft-Eingaben auslösen.
3. Die optionale Fensterrahmen-Entfernung mit deinem echten Modpack und Monitor testen. Ursprünglicher Stil und Fenstergröße werden beim erkannten Prozessende oder Hub-Schließen zurückgeschrieben. Keine DLL-Injektion und keine Änderung an Spiel-Dateien.
4. Prüfen, ob das Spielfenster im Vordergrund die Taskleiste vollständig abdeckt und ob das Overlay darüber sichtbar bleibt; bei Problemen Option ausgeschaltet lassen.

## Danach: Vorschläge für Leistung

- Zuerst CPU/RAM/GPU-Prozessübersicht und Hinweise zeigen; noch nichts selbst schließen.
- Opt-in-Regeln pro Anwendung, höfliches Beenden, Vorschau, Protokoll und Wiederherstellen/Neustarten; niemals pauschal Prozesse killen.
- Windows-Schalter nur bei Bedarf anbieten, vorherigen Wert speichern und nach einer Sitzung zurücksetzen.
- Vorher/Nachher-Messung und Benchmark-Notiz pro Spiel, statt pauschale FPS-Versprechen.

## Später / nach Nutzerentscheidung

Steam-/Epic-Import, CurseForge, Emulatoren, tieferes Discord/Spotify, optionale Hardwarestatistiken, Themes importieren/exportieren und Installer. Jede Plattformintegration wird separat bewertet; keine privaten Datenbankformate ohne Notwendigkeit auslesen.
