from __future__ import annotations

import errno
import time
from typing import Any


# Linux input-event codes from linux/input-event-codes.h. Using the kernel's
# standard gamepad buttons keeps this module testable without importing evdev.
EV_KEY = 0x01
EV_ABS = 0x03
ABS_X = 0x00
ABS_Y = 0x01
ABS_HAT0X = 0x10
ABS_HAT0Y = 0x11
BTN_SOUTH = 0x130
BTN_EAST = 0x131
BTN_NORTH = 0x133
BTN_TL = 0x136
BTN_TR = 0x137
BTN_MODE = 0x13C
BTN_DPAD_UP = 0x220
BTN_DPAD_DOWN = 0x221
BTN_DPAD_LEFT = 0x222
BTN_DPAD_RIGHT = 0x223

_BUTTON_ACTIONS = {
    BTN_SOUTH: "activate",
    BTN_EAST: "back",
    BTN_NORTH: "favorite",
    BTN_TL: "category_previous",
    BTN_TR: "category_next",
    BTN_MODE: "overlay",
    BTN_DPAD_UP: "up",
    BTN_DPAD_DOWN: "down",
    BTN_DPAD_LEFT: "left",
    BTN_DPAD_RIGHT: "right",
}


class ControllerEventMapper:
    """Translate Linux evdev gamepad events into UI actions with edge detection."""

    def __init__(self, deadzone: int = 16_000) -> None:
        self.deadzone = deadzone
        self._axis_directions: dict[tuple[int, int], str | None] = {}
        self._last_action_at: dict[str, float] = {}

    def feed(
        self,
        device_id: int,
        event_type: int,
        code: int,
        value: int,
        now: float | None = None,
        axis_minmax: tuple[int, int] | None = None,
    ) -> list[str]:
        now = time.monotonic() if now is None else now
        actions: list[str] = []
        if event_type == EV_KEY:
            action = _BUTTON_ACTIONS.get(code)
            if action and value == 1:
                actions.append(action)
        elif event_type == EV_ABS:
            key = (device_id, code)
            previous = self._axis_directions.get(key)
            direction: str | None = None
            threshold = 0 if code in (ABS_HAT0X, ABS_HAT0Y) else self.deadzone
            axis_value = value
            if axis_minmax is not None and code in (ABS_X, ABS_Y):
                minimum, maximum = axis_minmax
                midpoint = (minimum + maximum) / 2
                radius = max(1, (maximum - minimum) / 2)
                axis_value = round((value - midpoint) / radius * 32_767)
            if code in (ABS_X, ABS_HAT0X):
                direction = "left" if axis_value < -threshold else "right" if axis_value > threshold else None
            elif code in (ABS_Y, ABS_HAT0Y):
                direction = "up" if axis_value < -threshold else "down" if axis_value > threshold else None
            if direction != previous:
                self._axis_directions[key] = direction
                if direction:
                    actions.append(direction)

        # Some controllers expose the D-pad both as buttons and as hat axes.
        # Debounce only same-direction repeats; separate simultaneous inputs pass through.
        accepted: list[str] = []
        for action in actions:
            if action in {"left", "right", "up", "down"}:
                last = self._last_action_at.get(action, -1.0)
                if now - last < 0.12:
                    continue
                self._last_action_at[action] = now
            accepted.append(action)
        return accepted


class LinuxGamepad:
    """Non-exclusive gamepad reader. It never grabs devices or swallows game input."""

    def __init__(self) -> None:
        self.mapper = ControllerEventMapper()
        self._evdev: Any = None
        self._devices: dict[str, Any] = {}
        self._next_scan = 0.0
        self.status = "Controller-Support wird gesucht …"
        try:
            import evdev
            self._evdev = evdev
            self.status = "Controller-Suche läuft · Linux evdev"
        except ImportError:
            self.status = "Controller-Steuerung nicht verfügbar · python-evdev fehlt"

    def _discover(self, now: float) -> None:
        if self._evdev is None or now < self._next_scan:
            return
        self._next_scan = now + 2.0
        try:
            paths = self._evdev.list_devices()
        except OSError as error:
            self.status = f"Controller-Suche fehlgeschlagen: {error}"
            return
        for path in list(self._devices):
            if path not in paths:
                self._devices.pop(path).close()
        for path in paths:
            if path in self._devices:
                continue
            try:
                device = self._evdev.InputDevice(path)
                capabilities = device.capabilities(absinfo=False)
                keys = set(capabilities.get(EV_KEY, []))
                is_gamepad = bool(keys.intersection(_BUTTON_ACTIONS)) or bool(
                    keys.intersection({BTN_SOUTH, BTN_EAST, BTN_NORTH})
                )
                if not is_gamepad:
                    device.close()
                    continue
                device.set_nonblocking(True)
                self._devices[path] = device
            except (OSError, PermissionError):
                continue
        if self._devices:
            self.status = f"Controller aktiv · {len(self._devices)} Gerät(e) · Eingaben bleiben auch im Spiel erhalten"
        elif paths:
            self.status = "Kein Controller lesbar oder verbunden · bei Bedarf Sitzungszugriff auf /dev/input prüfen"
        else:
            self.status = "Kein Controller verbunden · Tastatur und Maus funktionieren weiterhin"

    def poll(self) -> list[str]:
        now = time.monotonic()
        self._discover(now)
        if self._evdev is None:
            return []
        actions: list[str] = []
        for path, device in list(self._devices.items()):
            try:
                events = device.read()
                for event in events:
                    axis_minmax = None
                    if event.type == EV_ABS and event.code in (ABS_X, ABS_Y):
                        try:
                            info = device.absinfo(event.code)
                            axis_minmax = (info.min, info.max)
                        except OSError:
                            pass
                    actions.extend(self.mapper.feed(device.fd, event.type, event.code, event.value, now, axis_minmax))
            except BlockingIOError:
                continue
            except OSError as error:
                device.close()
                self._devices.pop(path, None)
                if error.errno not in (errno.ENODEV, errno.EBADF):
                    self.status = f"Controller getrennt: {error}"
        return actions

    def close(self) -> None:
        for device in self._devices.values():
            try:
                device.close()
            except OSError:
                pass
        self._devices.clear()
