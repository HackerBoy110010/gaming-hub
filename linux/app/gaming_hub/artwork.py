from __future__ import annotations

import json
import os
import re
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from typing import Any, Callable, Iterable

from .library import Game, normalized_name


class ArtworkService:
    """Optional exact-title Steam artwork lookup with a local cache and bounded downloads."""

    def __init__(self, json_get: Callable[[str], Any] | None = None, binary_get: Callable[[str], bytes] | None = None) -> None:
        self.json_get = json_get or _get_json
        self.binary_get = binary_get or _get_binary

    def download_missing(self, games: Iterable[Game], data_dir: Path, progress: Callable[[str], None] | None = None) -> int:
        data_dir = Path(data_dir).expanduser()
        artwork_dir = data_dir / "artwork"
        artwork_dir.mkdir(parents=True, exist_ok=True)
        cache_path = data_dir / "artwork-lookup-cache.json"
        cache = _load_cache(cache_path)
        applied = 0
        for game in games:
            if game.artwork and Path(game.artwork).is_file():
                continue
            app_id = _steam_id(game)
            if app_id is None:
                key = normalized_name(game.name)
                entry = cache.get(key, {})
                try:
                    cache_is_fresh = isinstance(entry, dict) and time.time() - float(entry.get("checked_at", 0)) < 30 * 86400
                except (TypeError, ValueError):
                    cache_is_fresh = False
                if cache_is_fresh:
                    cached = entry.get("app_id")
                    app_id = str(cached) if isinstance(cached, int) and cached > 0 else None
                else:
                    app_id = self._lookup_id(game.name)
                    cache[key] = {"app_id": int(app_id) if app_id else None, "checked_at": int(time.time())}
                    _atomic_json(cache_path, cache)
            if not app_id:
                continue
            destination = artwork_dir / f"steam-{app_id}.jpg"
            try:
                if not destination.is_file():
                    if progress:
                        progress(f"Cover wird gesucht · {game.name}")
                    image = self.binary_get(f"https://cdn.akamai.steamstatic.com/steam/apps/{app_id}/header.jpg")
                    if len(image) < 4 or len(image) > 15_000_000 or not image.startswith(b"\xff\xd8\xff"):
                        continue
                    _atomic_bytes(destination, image)
                game.artwork = str(destination)
                applied += 1
            except (OSError, ValueError, urllib.error.URLError):
                continue
        _atomic_json(cache_path, cache)
        return applied

    def _lookup_id(self, title: str) -> str | None:
        try:
            result = self.json_get("https://store.steampowered.com/api/storesearch/?" + urllib.parse.urlencode({
                "term": title, "l": "english", "cc": "us",
            }))
            items = result.get("items", []) if isinstance(result, dict) else []
            for item in items:
                if not isinstance(item, dict) or normalized_name(str(item.get("name", ""))) != normalized_name(title):
                    continue
                app_id = item.get("id") or item.get("appid")
                if isinstance(app_id, int) and app_id > 0:
                    return str(app_id)
                if isinstance(app_id, str) and app_id.isdigit():
                    return app_id
        except (OSError, ValueError, urllib.error.URLError):
            return None
        return None


def _steam_id(game: Game) -> str | None:
    if game.external_id.casefold().startswith("steam:"):
        value = game.external_id.split(":", 1)[1]
        return value if value.isdigit() else None
    match = re.fullmatch(r"steam://rungameid/(\d+)", game.target, re.IGNORECASE)
    return match.group(1) if match else None


def _load_cache(path: Path) -> dict[str, Any]:
    try:
        value = json.loads(path.read_text(encoding="utf-8"))
        return value if isinstance(value, dict) else {}
    except (OSError, ValueError, TypeError):
        return {}


def _atomic_json(path: Path, data: dict[str, Any]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, temporary = tempfile.mkstemp(prefix="artwork-cache-", suffix=".tmp", dir=path.parent)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as stream:
            json.dump(data, stream, ensure_ascii=False, indent=2)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def _atomic_bytes(path: Path, data: bytes) -> None:
    fd, temporary = tempfile.mkstemp(prefix="cover-", suffix=".tmp", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if os.path.exists(temporary):
            os.unlink(temporary)


def _get_json(url: str) -> Any:
    request = urllib.request.Request(url, headers={"User-Agent": "GamingHub-Linux", "Accept": "application/json"})
    with urllib.request.urlopen(request, timeout=10) as response:
        return json.loads(response.read(1_000_000))


def _get_binary(url: str) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "GamingHub-Linux"})
    with urllib.request.urlopen(request, timeout=12) as response:
        return response.read(15_000_001)
