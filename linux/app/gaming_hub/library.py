from __future__ import annotations

import csv
import json
import os
import re
import shlex
import shutil
import subprocess
import tempfile
import uuid
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Any, Iterable
from urllib.parse import quote


@dataclass
class Game:
    name: str
    category: str = "Spiele"
    target: str = ""
    launch_kind: str = "command"  # command, uri, or file
    arguments: str = ""
    working_directory: str = ""
    external_id: str = ""
    artwork: str = ""
    process_name: str = ""
    game_options_file: str = ""
    installed: bool = True
    favorite: bool = False
    play_seconds: int = 0
    id: str = ""

    def __post_init__(self) -> None:
        self.name = clean_name(self.name)
        if not self.id:
            self.id = uuid.uuid4().hex
        if self.play_seconds < 0:
            self.play_seconds = 0

    @property
    def playtime_label(self) -> str:
        if self.play_seconds < 60:
            return "Noch nicht gespielt"
        hours, remainder = divmod(self.play_seconds, 3600)
        return f"{hours}:{remainder // 60:02d} Std. gespielt"

    @classmethod
    def from_dict(cls, data: dict[str, Any]) -> "Game":
        # Accept both the Linux snake_case schema and the Windows WPF JSON schema.
        aliases = {
            "id": "id", "name": "name", "category": "category", "target": "target",
            "launchkind": "launch_kind", "arguments": "arguments", "workingdirectory": "working_directory", "externalid": "external_id",
            "artworkpath": "artwork", "artwork": "artwork", "processname": "process_name",
            "gameoptionsfile": "game_options_file", "isinstalled": "installed",
            "installed": "installed", "isfavorite": "favorite", "favorite": "favorite",
            "playseconds": "play_seconds", "play_seconds": "play_seconds",
        }
        normalized = {aliases[key.casefold()]: value for key, value in data.items() if key.casefold() in aliases}
        text_fields = ("id", "name", "category", "target", "launch_kind", "arguments", "working_directory", "external_id",
                       "artwork", "process_name", "game_options_file")
        for key in text_fields:
            if not isinstance(normalized.get(key), str):
                normalized.pop(key, None)
        for key in ("installed", "favorite"):
            if not isinstance(normalized.get(key), bool):
                normalized.pop(key, None)
        seconds = normalized.get("play_seconds")
        if isinstance(seconds, bool) or not isinstance(seconds, int):
            normalized.pop("play_seconds", None)
        else:
            normalized["play_seconds"] = max(0, seconds)
        kind = normalized.get("launch_kind")
        if isinstance(kind, str):
            normalized["launch_kind"] = {"uri": "uri", "executable": "command", "shortcut": "file"}.get(kind.casefold(), kind.casefold())
        return cls(**normalized)


class LibraryStore:
    def __init__(self, data_dir: Path | None = None, config_dir: Path | None = None) -> None:
        root = data_dir or Path(os.environ.get("XDG_DATA_HOME", Path.home() / ".local/share")) / "gaming-hub"
        self.data_dir = Path(root).expanduser()
        self.library_path = self.data_dir / "library.json"
        self.artwork_dir = self.data_dir / "artwork"
        self.config_dir = Path(config_dir).expanduser() if config_dir else Path(os.environ.get("XDG_CONFIG_HOME", Path.home() / ".config")) / "gaming-hub"
        self.settings_path = self.config_dir / "settings.json"

    def load(self) -> list[Game]:
        if not self.library_path.exists():
            return []
        try:
            payload = json.loads(self.library_path.read_text(encoding="utf-8"))
            if not isinstance(payload, list):
                raise ValueError("Die Bibliothek muss eine JSON-Liste sein.")
            return [Game.from_dict(entry) for entry in payload
                    if isinstance(entry, dict) and clean_name(next((value for key, value in entry.items() if key.casefold() == "name"), ""))]
        except (OSError, ValueError, TypeError, json.JSONDecodeError):
            backup = self.library_path.with_name(f"library.invalid-{uuid.uuid4().hex[:8]}.json")
            try:
                shutil.copy2(self.library_path, backup)
            except OSError:
                pass
            return []

    def save(self, games: Iterable[Game]) -> None:
        self.data_dir.mkdir(parents=True, exist_ok=True)
        content = json.dumps([asdict(game) for game in games], ensure_ascii=False, indent=2)
        fd, temporary = tempfile.mkstemp(prefix="library-", suffix=".tmp", dir=self.data_dir)
        try:
            with os.fdopen(fd, "w", encoding="utf-8") as stream:
                stream.write(content)
                stream.flush()
                os.fsync(stream.fileno())
            os.replace(temporary, self.library_path)
        finally:
            if os.path.exists(temporary):
                os.unlink(temporary)

    def load_settings(self) -> dict[str, Any]:
        defaults: dict[str, Any] = {
            "ui_style": "liquid-glass",
            "palette": "material-dark",
            "atmosphere": "cover-ambient",
            "density": "comfortable",
            "high_contrast": False,
            "reduce_motion": False,
            "minecraft_gui_scale": 0,
            "borderless_minecraft": False,
            "spotify_client_id": "",
            "auto_download_artwork": False,
        }
        try:
            saved = json.loads(self.settings_path.read_text(encoding="utf-8"))
            if isinstance(saved, dict):
                defaults.update(saved)
        except (OSError, ValueError, TypeError):
            pass
        safe_values = {
            "ui_style": "liquid-glass",
            "palette": "material-dark",
            "atmosphere": "cover-ambient",
            "density": "comfortable",
        }
        allowed = {
            "ui_style": {"liquid-glass", "soft-studio", "arcade-pixel"},
            "palette": {"material-dark", "paper-light", "midnight-blue", "contrast-dark", "contrast-light"},
            "atmosphere": {"none", "cover-ambient", "aurora", "ember"},
            "density": {"comfortable", "compact"},
        }
        for key, options in allowed.items():
            if defaults.get(key) not in options:
                defaults[key] = safe_values[key]
        for key in ("high_contrast", "reduce_motion", "auto_download_artwork", "borderless_minecraft"):
            defaults[key] = defaults.get(key) is True
        scale = defaults.get("minecraft_gui_scale")
        defaults["minecraft_gui_scale"] = scale if isinstance(scale, int) and not isinstance(scale, bool) and 0 <= scale <= 4 else 0
        client_id = defaults.get("spotify_client_id")
        defaults["spotify_client_id"] = client_id.strip()[:128] if isinstance(client_id, str) else ""
        return defaults

    def save_settings(self, settings: dict[str, Any]) -> None:
        self.config_dir.mkdir(parents=True, exist_ok=True)
        content = json.dumps(settings, ensure_ascii=False, indent=2)
        fd, temporary = tempfile.mkstemp(prefix="settings-", suffix=".tmp", dir=self.config_dir)
        try:
            with os.fdopen(fd, "w", encoding="utf-8") as stream:
                stream.write(content)
                stream.flush()
                os.fsync(stream.fileno())
            os.replace(temporary, self.settings_path)
        finally:
            if os.path.exists(temporary):
                os.unlink(temporary)


def clean_name(value: Any) -> str:
    if not isinstance(value, str):
        return ""
    return " ".join("".join(char for char in value if char.isprintable()).strip().split())[:180]


def normalized_name(value: str) -> str:
    return " ".join(value.casefold().split())


def import_title_list(path: Path, category: str, existing: Iterable[Game] = ()) -> list[Game]:
    path = Path(path)
    if path.suffix.casefold() == ".json":
        payload = json.loads(path.read_text(encoding="utf-8-sig"))
        if isinstance(payload, dict):
            payload = payload.get("games")
        if not isinstance(payload, list):
            raise ValueError("JSON erwartet ein Titel-Array oder ein Objekt mit einem games-Array.")
        raw_names = [item if isinstance(item, str) else item.get("name", "")
                     for item in payload if isinstance(item, (str, dict))]
    else:
        with path.open("r", encoding="utf-8-sig", newline="") as stream:
            looks_like_csv = path.suffix.casefold() == ".csv"
            if looks_like_csv:
                reader = csv.DictReader(stream)
                if reader.fieldnames:
                    field = next((name for name in reader.fieldnames if name.strip().casefold() in {"name", "title", "game", "spiel"}), reader.fieldnames[0])
                    raw_names = [row.get(field, "") for row in reader]
                else:
                    raw_names = []
            else:
                raw_names = [line.strip() for line in stream if line.strip() and line.strip().casefold() not in {"name", "title", "game", "spiel"}]

    known = {(game.category.casefold(), normalized_name(game.name)) for game in existing}
    results: list[Game] = []
    seen: set[str] = set()
    for value in raw_names:
        name = clean_name(value)
        key = normalized_name(name)
        if not key or key in seen or (category.casefold(), key) in known:
            continue
        seen.add(key)
        results.append(Game(name=name, category=category, installed=False,
                            external_id=f"owned-list:{category.casefold()}:{key}"))
        if len(results) >= 5000:
            break
    return results


def _read_vdf_value(text: str, key: str) -> str:
    match = re.search(rf'"{re.escape(key)}"\s+"((?:\\.|[^"])*)"', text, re.IGNORECASE)
    return match.group(1).replace('\\\\', '\\').replace('\\"', '"') if match else ""


def _steam_roots(home: Path) -> set[Path]:
    candidates = {
        home / ".local/share/Steam", home / ".steam/steam", home / ".steam/root",
        home / ".var/app/com.valvesoftware.Steam/.local/share/Steam",
    }
    roots = {path.resolve() for path in candidates if (path / "steamapps").is_dir()}
    for root in tuple(roots):
        library_file = root / "steamapps/libraryfolders.vdf"
        try:
            text = library_file.read_text(encoding="utf-8", errors="replace")
        except OSError:
            continue
        for raw_path in re.findall(r'"path"\s+"([^"]+)"', text, re.IGNORECASE):
            path = Path(raw_path.replace("\\\\", "\\")).expanduser()
            if (path / "steamapps").is_dir():
                roots.add(path.resolve())
        # Older Steam libraryfolders.vdf format: "1" "/path/to/library".
        for raw_path in re.findall(r'"\d+"\s+"((?:[A-Za-z]:\\\\|/)[^"]+)"', text):
            path = Path(raw_path.replace("\\\\", "\\")).expanduser()
            if (path / "steamapps").is_dir():
                roots.add(path.resolve())
    return roots


def scan_steam(home: Path | None = None) -> list[Game]:
    home = Path(home or Path.home()).expanduser()
    games: list[Game] = []
    seen: set[str] = set()
    for root in _steam_roots(home):
        for manifest in (root / "steamapps").glob("appmanifest_*.acf"):
            try:
                text = manifest.read_text(encoding="utf-8", errors="replace")
            except OSError:
                continue
            app_id = _read_vdf_value(text, "appid")
            name = clean_name(_read_vdf_value(text, "name"))
            if not app_id.isdigit() or not name or app_id in seen:
                continue
            if "steamworks common redistributables" in name.casefold():
                continue
            seen.add(app_id)
            games.append(Game(name=name, category="Steam", launch_kind="uri",
                              target=f"steam://rungameid/{app_id}", external_id=f"steam:{app_id}", installed=True))
    return games


def scan_heroic(home: Path | None = None) -> list[Game]:
    home = Path(home or Path.home()).expanduser()
    roots = [home / ".config/heroic", home / ".var/app/com.heroicgameslauncher.hgl/config/heroic"]
    paths = [root / "legendaryConfig/installed.json" for root in roots]
    paths.extend(root / "nileConfig/installed.json" for root in roots)
    games: list[Game] = []
    seen: set[str] = set()
    for installed_file in paths:
        try:
            payload = json.loads(installed_file.read_text(encoding="utf-8"))
        except (OSError, ValueError, TypeError):
            continue
        if isinstance(payload, dict):
            entries = payload.items()
        elif isinstance(payload, list):
            entries = ((str(index), item) for index, item in enumerate(payload))
        else:
            continue
        for key, item in entries:
            if not isinstance(item, dict):
                continue
            name = clean_name(item.get("title") or item.get("app_title") or item.get("app_name") or item.get("name") or key)
            app_name = clean_name(item.get("app_name") or item.get("appName") or key)
            install_path = Path(str(item.get("install_path") or item.get("installPath") or "")).expanduser()
            if not name or not app_name or app_name.casefold() in seen:
                continue
            if install_path.parts and not install_path.exists():
                continue
            seen.add(app_name.casefold())
            games.append(Game(name=name, category="Heroic", launch_kind="uri",
                              target=f"heroic://launch/{quote(app_name, safe='')}", external_id=f"heroic:{app_name}", installed=True))
    return games


def scan_lutris(home: Path | None = None) -> list[Game]:
    home = Path(home or Path.home()).expanduser()
    directories = [home / ".local/share/lutris/games", home / ".var/app/net.lutris.Lutris/data/lutris/games"]
    games: list[Game] = []
    seen: set[str] = set()
    for directory in directories:
        if not directory.is_dir():
            continue
        for config in directory.glob("*.y*ml"):
            try:
                text = config.read_text(encoding="utf-8", errors="replace")
            except OSError:
                continue
            name = clean_name(_read_vdf_value(text, "name"))
            if not name:
                match = re.search(r"(?m)^name:\s*(.+?)\s*$", text)
                raw_name = match.group(1).strip().strip("'").strip('"') if match else config.stem.replace("-", " ")
                name = clean_name(raw_name)
            slug = config.stem
            if not name or slug.casefold() in seen:
                continue
            seen.add(slug.casefold())
            games.append(Game(name=name, category="Lutris", launch_kind="uri", target=f"lutris:rungame/{quote(slug, safe='')}",
                              external_id=f"lutris:{slug}", installed=True))
    return games


def scan_installed(home: Path | None = None) -> list[Game]:
    games = scan_steam(home) + scan_heroic(home) + scan_lutris(home)
    deduplicated: dict[str, Game] = {}
    for game in games:
        deduplicated.setdefault(game.external_id.casefold(), game)
    return list(deduplicated.values())


def merge_installed(existing: Iterable[Game], discovered: Iterable[Game]) -> tuple[list[Game], int]:
    library = list(existing)
    by_external = {item.external_id.casefold(): item for item in library if item.external_id}
    by_name = {(item.category.casefold(), normalized_name(item.name)): item for item in library}
    added = 0
    for game in discovered:
        item = by_external.get(game.external_id.casefold()) if game.external_id else None
        if item is None:
            item = by_name.get((game.category.casefold(), normalized_name(game.name)))
        if item is not None:
            if item.external_id.startswith("owned-list:"):
                item.external_id = game.external_id
                item.target = game.target
                item.launch_kind = game.launch_kind
            item.installed = True
            continue
        library.append(game)
        if game.external_id:
            by_external[game.external_id.casefold()] = game
        by_name[(game.category.casefold(), normalized_name(game.name))] = game
        added += 1
    return library, added


def launch_game(
    game: Game,
    *,
    which: Any = None,
    popen: Any = None,
    uri_launcher: Any = None,
) -> Any:
    """Launch through the native launcher or the desktop URI handler, never through a shell."""
    if not game.installed:
        raise RuntimeError(f"{game.name} ist in der Bibliothek, aber nicht installiert.")
    find_executable = which or shutil.which
    spawn = popen or subprocess.Popen
    cwd: str | None = None
    if game.working_directory.strip():
        workdir = Path(game.working_directory).expanduser()
        if not workdir.is_dir():
            raise RuntimeError(f"Der Arbeitsordner existiert nicht: {workdir}")
        cwd = str(workdir)

    def start(command: list[str]) -> Any:
        return spawn(command, cwd=cwd, start_new_session=True)

    def open_uri(uri: str) -> Any:
        if uri_launcher is None:
            from gi.repository import Gio
            opened = Gio.AppInfo.launch_default_for_uri(uri, None)
        else:
            opened = uri_launcher(uri)
        if opened is False:
            raise RuntimeError(f"Für diesen Link ist kein Linux-Launcher registriert: {uri}")
        return opened

    steam_id = ""
    if game.external_id.casefold().startswith("steam:"):
        candidate = game.external_id.split(":", 1)[1]
        if candidate.isdigit():
            steam_id = candidate
    if not steam_id:
        match = re.match(r"^steam://rungameid/(\d+)$", game.target, re.IGNORECASE)
        if match:
            steam_id = match.group(1)
    if steam_id:
        native_steam = find_executable("steam")
        if native_steam:
            return start([native_steam, "-applaunch", steam_id])
        flatpak = find_executable("flatpak")
        if flatpak:
            return start([flatpak, "run", "com.valvesoftware.Steam", "-applaunch", steam_id])
        return open_uri(f"steam://rungameid/{steam_id}")

    lutris_slug = ""
    if game.external_id.casefold().startswith("lutris:"):
        lutris_slug = game.external_id.split(":", 1)[1]
    else:
        match = re.match(r"^lutris:rungame/(.+)$", game.target, re.IGNORECASE)
        if match:
            lutris_slug = match.group(1)
    if lutris_slug:
        lutris = find_executable("lutris")
        if lutris:
            return start([lutris, f"lutris:rungame/{lutris_slug}"])
        return open_uri(f"lutris:rungame/{lutris_slug}")

    if game.launch_kind == "uri" or re.match(r"^[A-Za-z][A-Za-z0-9+.-]*:", game.target):
        if not game.target.strip():
            raise RuntimeError("Für diesen Titel ist kein Startziel eingetragen.")
        try:
            return open_uri(game.target)
        except Exception as error:
            if game.external_id.casefold().startswith("heroic:") or game.target.casefold().startswith("heroic:"):
                raise RuntimeError("Heroic konnte nicht über den Desktop-Link gestartet werden. Prüfe, ob Heroic (nativ oder als Flatpak) installiert und der heroic://-Link registriert ist.") from error
            raise

    if not game.target.strip():
        raise RuntimeError("Für diesen Titel ist kein Startziel eingetragen.")
    target = str(Path(game.target).expanduser())
    if target.casefold().endswith(".desktop"):
        from gi.repository import Gio
        desktop_app = Gio.DesktopAppInfo.new_from_filename(target)
        if desktop_app is None:
            raise RuntimeError(f"Der Desktop-Starter konnte nicht gelesen werden: {target}")
        if not desktop_app.launch([], None):
            raise RuntimeError(f"Der Desktop-Starter konnte nicht gestartet werden: {target}")
        return desktop_app

    windows_executable = target.casefold().endswith(".exe") and game.launch_kind != "command"
    if windows_executable:
        if not Path(target).is_file():
            raise RuntimeError(f"Windows-Programm wurde nicht gefunden: {target}")
        wine = find_executable("wine") or find_executable("wine64")
        if not wine:
            raise RuntimeError("Das ist eine Windows-EXE. Installiere Wine oder füge das Spiel in Steam/Heroic hinzu und starte es über Proton.")
        command = [wine, target]
    else:
        command = shlex.split(game.target) if game.launch_kind == "command" else [target]
    if game.arguments.strip():
        command.extend(shlex.split(game.arguments))
    if not command or not command[0]:
        raise RuntimeError("Für diesen Titel ist kein Startziel eingetragen.")
    if os.sep in command[0] and not Path(command[0]).expanduser().exists():
        raise RuntimeError(f"Programm oder Spiel wurde nicht gefunden: {command[0]}")
    if os.sep in command[0] and not os.access(Path(command[0]).expanduser(), os.X_OK):
        raise RuntimeError(f"Datei ist nicht ausführbar: {command[0]} (Berechtigungen prüfen).")
    if not os.sep in command[0] and not find_executable(command[0]):
        raise RuntimeError(f"Befehl wurde nicht gefunden: {command[0]}")
    return start(command)
