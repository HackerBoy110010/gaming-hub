from __future__ import annotations

import os
import time
from pathlib import Path
from typing import Callable

from .library import Game


class SessionTracker:
    """Track a configured process for one launched game using Linux /proc metadata."""

    def __init__(
        self,
        save: Callable[[], None],
        status: Callable[[str], None],
        process_check: Callable[[str, float], bool] | None = None,
    ) -> None:
        self.save = save
        self.status = status
        self.process_check = process_check or (lambda name, threshold: process_running(name, not_before=threshold))
        self.game: Game | None = None
        self.process_name = ""
        self.launch_wall_time = 0.0
        self.last_tick = 0.0
        self.detected = False
        self._save_elapsed = 0.0
        self._fractional_elapsed = 0.0

    def start(self, game: Game) -> None:
        self.stop(save=True)
        process_name = game.process_name.strip()
        if not process_name and game.category.casefold() == "minecraft":
            process_name = "java"
        self.process_name = Path(process_name).name.casefold()
        if self.process_name.endswith(".exe"):
            self.process_name = self.process_name[:-4]
        if self.process_name == "javaw":
            self.process_name = "java"
        if not self.process_name or game.category.casefold() == "apps":
            self.status(f"{game.name} gestartet · Spielzeitmessung ist für diesen Eintrag nicht konfiguriert.")
            return
        self.game = game
        self.launch_wall_time = time.time()
        self.last_tick = time.monotonic()
        self.detected = False
        self._save_elapsed = 0.0
        self._fractional_elapsed = 0.0
        self.status(f"{game.name} gestartet · warte auf Prozess „{self.process_name}“…")

    def tick(self, now: float | None = None, wall_time: float | None = None) -> None:
        if self.game is None:
            return
        now = time.monotonic() if now is None else now
        wall_time = time.time() if wall_time is None else wall_time
        is_running = self.process_check(self.process_name, self.launch_wall_time - 15)
        if is_running:
            if not self.detected:
                self.detected = True
                self.last_tick = now
            else:
                elapsed = max(0.0, now - self.last_tick)
                self._fractional_elapsed += elapsed
                whole_seconds = int(self._fractional_elapsed)
                if whole_seconds:
                    self.game.play_seconds += whole_seconds
                    self._fractional_elapsed -= whole_seconds
                self._save_elapsed += elapsed
                self.last_tick = now
                if self._save_elapsed >= 15:
                    self.save()
                    self._save_elapsed = 0
            self.status(f"Spielt gerade: {self.game.name} · {self.game.playtime_label}")
            return
        if self.detected:
            name = self.game.name
            self.stop(save=True)
            self.status(f"Sitzung beendet: {name}. Spielzeit gespeichert.")
        elif wall_time - self.launch_wall_time > 900:
            name = self.game.name
            process = self.process_name
            self.stop(save=False)
            self.status(f"Kein Prozess „{process}“ erkannt. Spielzeit für {name} wurde nicht erfasst.")

    def stop(self, save: bool = True) -> None:
        if self.game is not None and save:
            self.save()
        self.game = None
        self.process_name = ""
        self.detected = False
        self._save_elapsed = 0.0
        self._fractional_elapsed = 0.0


def process_ids(
    process_name: str,
    *,
    not_before: float = 0.0,
    proc_root: Path = Path("/proc"),
    boot_time: float | None = None,
    ticks_per_second: int | None = None,
) -> list[int]:
    """Find matching process IDs and start times without shelling out or psutil."""
    wanted = Path(process_name).name.casefold()
    if wanted.endswith(".exe"):
        wanted = wanted[:-4]
    if not wanted:
        return []
    matches: list[int] = []
    try:
        ticks_per_second = ticks_per_second or os.sysconf("SC_CLK_TCK")
        boot_time = _boot_time(proc_root) if boot_time is None else boot_time
        for entry in proc_root.iterdir():
            if not entry.name.isdigit():
                continue
            try:
                stat = (entry / "stat").read_text(encoding="ascii")
                close = stat.rfind(")")
                fields = stat[close + 2:].split()
                start_ticks = int(fields[19])
                started_at = boot_time + start_ticks / ticks_per_second
                if started_at < not_before:
                    continue
                comm = (entry / "comm").read_text(encoding="utf-8", errors="replace").strip().casefold()
                try:
                    executable = Path(os.readlink(entry / "exe")).name.casefold()
                except OSError:
                    executable = ""
                if comm == wanted or executable == wanted or executable.removesuffix(".exe") == wanted:
                    matches.append(int(entry.name))
            except (OSError, ValueError, IndexError, PermissionError):
                continue
    except OSError:
        return []
    return matches


def process_running(process_name: str, **kwargs: object) -> bool:
    return bool(process_ids(process_name, **kwargs))


def _boot_time(proc_root: Path = Path("/proc")) -> float:
    try:
        for line in (proc_root / "stat").read_text(encoding="ascii").splitlines():
            if line.startswith("btime "):
                return float(line.split()[1])
    except (OSError, ValueError, IndexError):
        pass
    return time.time() - time.monotonic()
