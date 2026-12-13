from __future__ import annotations

import os
import re
import shutil
import subprocess
import time
from dataclasses import dataclass
from typing import Callable

from .sessions import process_ids


@dataclass(frozen=True)
class XWindow:
    window_id: str
    process_id: int
    x: int
    y: int
    width: int
    height: int


def parse_wmctrl_windows(text: str) -> list[XWindow]:
    windows: list[XWindow] = []
    for line in text.splitlines():
        parts = line.split(maxsplit=8)
        if len(parts) < 7:
            continue
        try:
            windows.append(XWindow(parts[0], int(parts[2]), int(parts[3]), int(parts[4]), int(parts[5]), int(parts[6])))
        except ValueError:
            continue
    return windows


def parse_primary_monitor(text: str) -> tuple[int, int, int, int] | None:
    lines = [line for line in text.splitlines() if " connected" in line]
    lines.sort(key=lambda line: " primary " not in f" {line} ")
    for line in lines:
        match = re.search(r"(\d+)x(\d+)([+-]\d+)([+-]\d+)", line)
        if match:
            width, height, x, y = map(int, match.groups())
            return width, height, x, y
    return None


class BorderlessWindowManager:
    """Opt-in, reversible undecorated monitor fill for a Minecraft X11 window."""

    def __init__(self, status: Callable[[str], None]) -> None:
        self.status = status
        self.process_name = ""
        self._deadline = 0.0
        self._started_at = 0.0
        self._window: XWindow | None = None
        self._original_motif: str | None = None
        self._timer_id = 0

    def start(self, process_name: str) -> None:
        from gi.repository import GLib
        self.restore()
        session = os.environ.get("XDG_SESSION_TYPE", "").casefold()
        backend = os.environ.get("GDK_BACKEND", "").casefold()
        if session != "x11" and "x11" not in backend:
            self.status("Randloses Minecraft-Fenster ist unter Wayland nicht verfügbar; Spiel wurde normal gestartet.")
            return
        missing = [name for name in ("wmctrl", "xprop", "xrandr") if not shutil.which(name)]
        if missing:
            self.status("Für randloses Minecraft unter X11 werden wmctrl, xprop und xrandr benötigt.")
            return
        self.process_name = process_name.strip().removesuffix(".exe") or "java"
        if self.process_name.casefold() == "javaw":
            self.process_name = "java"
        self._started_at = time.time()
        self._deadline = time.monotonic() + 180
        self._timer_id = GLib.timeout_add(650, self._tick)
        self.status("Randloses Minecraft-Fenster: warte auf das X11-Spiel-Fenster …")

    def _tick(self) -> bool:
        pids = process_ids(self.process_name, not_before=self._started_at - 15)
        if not pids:
            if self._window:
                self.restore()
                self.status("Minecraft beendet; ursprünglicher Fensterrahmen und Fenstergröße wiederhergestellt.")
                return False
            if time.monotonic() >= self._deadline:
                self._timer_id = 0
                self.status("Kein Minecraft-X11-Fenster erkannt; es wurde nichts verändert.")
                return False
            return True
        try:
            windows = self._list_windows()
        except (OSError, subprocess.SubprocessError):
            return self._expire_if_needed()
        if self._window and any(window.window_id == self._window.window_id for window in windows):
            return True
        if self._window:
            self.restore_window()
        candidates = [window for window in windows if window.process_id in pids]
        if not candidates:
            return self._expire_if_needed()
        chosen = max(candidates, key=lambda window: window.width * window.height)
        try:
            self._apply(chosen)
        except (OSError, subprocess.SubprocessError, ValueError, RuntimeError) as error:
            self.restore_window()
            self.status(f"Minecraft-Fenster konnte nicht randlos gesetzt werden: {error}")
            self._timer_id = 0
            return False
        self.status("Minecraft-Fenster ist unter X11 randlos auf die Anzeige vergrößert.")
        return True

    def _expire_if_needed(self) -> bool:
        if time.monotonic() >= self._deadline:
            self._timer_id = 0
            self.status("Kein passendes Minecraft-X11-Fenster erkannt; es wurde nichts verändert.")
            return False
        return True

    @staticmethod
    def _run(*args: str) -> str:
        result = subprocess.run(args, check=True, capture_output=True, text=True, timeout=3)
        return result.stdout

    def _list_windows(self) -> list[XWindow]:
        return parse_wmctrl_windows(self._run(shutil.which("wmctrl") or "wmctrl", "-lpG"))

    def _apply(self, window: XWindow) -> None:
        monitor = parse_primary_monitor(self._run(shutil.which("xrandr") or "xrandr", "--query"))
        if monitor is None:
            raise RuntimeError("X11-Anzeigegröße konnte nicht ermittelt werden.")
        width, height, x, y = monitor
        xprop = shutil.which("xprop") or "xprop"
        window_id = window.window_id
        state = self._run(xprop, "-id", window_id, "_NET_WM_STATE")
        if "_NET_WM_STATE_FULLSCREEN" in state:
            raise RuntimeError("Minecraft läuft bereits im Vollbild; Fenster wurde nicht verändert.")
        motif = self._run(xprop, "-id", window_id, "_MOTIF_WM_HINTS")
        motif_lower = motif.casefold()
        self._original_motif = None if "not found" in motif_lower or "no such atom" in motif_lower else motif.split("=", 1)[-1].strip()
        self._window = window
        self._run(xprop, "-id", window_id, "-f", "_MOTIF_WM_HINTS", "32c", "-set", "_MOTIF_WM_HINTS", "2, 0, 0, 0, 0")
        self._run(shutil.which("wmctrl") or "wmctrl", "-ir", window_id, "-e", f"0,{x},{y},{width},{height}")

    def restore_window(self) -> None:
        window = self._window
        if window is None:
            return
        wmctrl = shutil.which("wmctrl") or "wmctrl"
        xprop = shutil.which("xprop") or "xprop"
        try:
            self._run(xprop, "-id", window.window_id, "-f", "_MOTIF_WM_HINTS", "32c", "-remove", "_MOTIF_WM_HINTS")
            if self._original_motif:
                self._run(xprop, "-id", window.window_id, "-f", "_MOTIF_WM_HINTS", "32c", "-set", "_MOTIF_WM_HINTS", self._original_motif)
            self._run(wmctrl, "-ir", window.window_id, "-e", f"0,{window.x},{window.y},{window.width},{window.height}")
        except (OSError, subprocess.SubprocessError):
            pass
        self._window = None
        self._original_motif = None

    def restore(self) -> None:
        if self._timer_id:
            from gi.repository import GLib
            GLib.source_remove(self._timer_id)
            self._timer_id = 0
        self.restore_window()
        self.process_name = ""

    def close(self) -> None:
        self.restore()
