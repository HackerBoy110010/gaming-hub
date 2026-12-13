from __future__ import annotations

import os
import shutil
import subprocess
import threading
from typing import Any, Callable

from gi.repository import Gdk, Gio, GLib, Gtk


class QuickOverlay(Gtk.Window):
    """Small GTK quick panel; keep-above is best-effort on Wayland and reliable on X11."""

    def __init__(self, application: Gtk.Application, return_to_hub: Callable[[], None], spotify: Any) -> None:
        super().__init__(application=application, title="Gaming Hub – Schnellzugriff")
        self.set_default_size(390, 620)
        self.set_resizable(False)
        self.set_decorated(False)
        self.add_css_class("quick-overlay")
        if hasattr(self, "set_keep_above"):
            self.set_keep_above(True)
        self._selected = 0
        self.spotify = spotify
        self._spotify_track: Any = None
        self._spotify_busy = False
        self._spotify_timer_id = 0
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
        root.set_margin_top(20)
        root.set_margin_bottom(20)
        root.set_margin_start(20)
        root.set_margin_end(20)
        self.set_child(root)

        header = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        title = Gtk.Label(label="GAMING HUB", xalign=0)
        title.set_hexpand(True)
        title.add_css_class("eyebrow")
        header.append(title)
        close = Gtk.Button(label="✕")
        close.connect("clicked", lambda *_: self.hide_overlay())
        header.append(close)
        root.append(header)

        self.track_label = Gtk.Label(label="Mediensteuerung · MPRIS", wrap=True, xalign=0)
        self.track_label.add_css_class("overlay-title")
        root.append(self.track_label)
        self.status_label = Gtk.Label(label="Controller: Steuerkreuz navigiert · A wählt · B schließt", wrap=True, xalign=0)
        self.status_label.add_css_class("muted")
        root.append(self.status_label)

        self.buttons: list[Gtk.Button] = []
        controls = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        for text, command in (("⏮", "previous"), ("⏯", "play-pause"), ("⏭", "next")):
            button = Gtk.Button(label=text)
            button.set_tooltip_text({"previous": "Vorheriger Titel", "play-pause": "Wiedergabe/Pause", "next": "Nächster Titel"}[command])
            button.connect("clicked", self._media, command)
            controls.append(button)
            self.buttons.append(button)
        root.append(controls)

        spotify_connect = Gtk.Button(label="Spotify verbinden")
        spotify_connect.connect("clicked", lambda *_: self._run_spotify(self._connect_spotify, "Spotify wird verbunden …"))
        root.append(spotify_connect)
        self.buttons.append(spotify_connect)
        spotify_refresh = Gtk.Button(label="Aktuellen Titel aktualisieren")
        spotify_refresh.connect("clicked", lambda *_: self._run_spotify(self.spotify.current_track, "Spotify-Titel wird geladen …"))
        root.append(spotify_refresh)
        self.buttons.append(spotify_refresh)
        self.save_track_button = Gtk.Button(label="In Spotify – „Gefällt mir“-Songs speichern")
        self.save_track_button.set_sensitive(False)
        self.save_track_button.connect("clicked", lambda *_: self._save_spotify_track())
        root.append(self.save_track_button)
        self.buttons.append(self.save_track_button)

        for text, callback in (
            ("Lautstärke −", lambda: self._media_action("volume-down")),
            ("Lautstärke +", lambda: self._media_action("volume-up")),
            ("Spotify öffnen", lambda: self._open_uri("spotify:")),
            ("Discord öffnen", lambda: self._open_uri("discord://-/channels/@me")),
            ("Gaming Hub anzeigen", return_to_hub),
        ):
            button = Gtk.Button(label=text)
            button.connect("clicked", lambda _button, action=callback: action())
            root.append(button)
            self.buttons.append(button)

        key_controller = Gtk.EventControllerKey()
        key_controller.connect("key-pressed", self._on_key_pressed)
        self.add_controller(key_controller)
        self._style()

    def _on_key_pressed(self, _controller: Gtk.EventControllerKey, keyval: int, _keycode: int, _state: Gdk.ModifierType) -> bool:
        if keyval == Gdk.KEY_Escape:
            self.hide_overlay()
            return True
        if keyval in (Gdk.KEY_Left, Gdk.KEY_Up):
            self.move_selection(-1)
            return True
        if keyval in (Gdk.KEY_Right, Gdk.KEY_Down):
            self.move_selection(1)
            return True
        if keyval in (Gdk.KEY_Return, Gdk.KEY_KP_Enter):
            self.activate_selection()
            return True
        return False

    def _style(self) -> None:
        provider = Gtk.CssProvider()
        provider.load_from_data(b"""
            window.quick-overlay { background: #101116; color: #f0edf6; }
            window.quick-overlay button { background: #252631; color: #f0edf6; border: 1px solid #555661; border-radius: 14px; padding: 12px; min-height: 42px; }
            window.quick-overlay button:focus, window.quick-overlay button.selected { border: 2px solid #d5c4ff; }
            window.quick-overlay .eyebrow { color: #d5c4ff; font-weight: 700; letter-spacing: 1px; }
            window.quick-overlay .overlay-title { font-size: 23px; font-weight: 700; }
            window.quick-overlay .muted { color: #c2becc; }
        """)
        display = self.get_display()
        Gtk.StyleContext.add_provider_for_display(display, provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self._provider = provider

    def _open_uri(self, uri: str) -> None:
        try:
            Gio.AppInfo.launch_default_for_uri(uri, None)
        except Exception as error:
            self.status_label.set_text(f"Link konnte nicht geöffnet werden: {error}")

    def _connect_spotify(self) -> Any:
        self.spotify.authorize()
        return self.spotify.current_track()

    def _save_spotify_track(self) -> None:
        track = self._spotify_track
        if track is None or track.is_saved:
            return
        def save_and_refresh() -> Any:
            self.spotify.save_track(track.id)
            return self.spotify.current_track()
        self._run_spotify(save_and_refresh, "Titel wird zu „Gefällt mir“-Songs hinzugefügt …")

    def _run_spotify(self, operation: Callable[[], Any], progress: str) -> None:
        if self._spotify_busy:
            return
        self._spotify_busy = True
        self.status_label.set_text(progress)
        self.save_track_button.set_sensitive(False)

        def worker() -> None:
            try:
                result, error = operation(), ""
            except Exception as exception:
                result, error = None, str(exception)
            GLib.idle_add(self._finish_spotify, result, error)

        threading.Thread(target=worker, daemon=True).start()

    def _finish_spotify(self, track: Any, error: str) -> bool:
        self._spotify_busy = False
        if error:
            self.status_label.set_text(f"Spotify: {error}")
            return GLib.SOURCE_REMOVE
        self._spotify_track = track
        if track is None:
            self.track_label.set_text("Kein Spotify-Titel wird gerade wiedergegeben.")
            self.status_label.set_text("Spotify verbunden · „Gefällt mir“-Zugriff nur nach deiner Autorisierung.")
            self.save_track_button.set_sensitive(False)
        else:
            self.track_label.set_text(f"{track.name}\n{track.artist} · {track.album}")
            self.status_label.set_text("Bereits in „Gefällt mir“-Songs." if track.is_saved else "Titel kann nach deinem Klick gespeichert werden.")
            self.save_track_button.set_sensitive(not track.is_saved)
        return GLib.SOURCE_REMOVE

    def _media(self, _button: Gtk.Button, action: str) -> None:
        self._media_action(action)

    def _media_action(self, action: str) -> None:
        executable = shutil.which("playerctl")
        if not executable:
            self.status_label.set_text("Media-Player-Steuerung benötigt playerctl (MPRIS).")
            return
        action_args = {"volume-up": ["volume", "0.05+"], "volume-down": ["volume", "0.05-"], "play-pause": ["play-pause"],
                       "previous": ["previous"], "next": ["next"]}.get(action)
        if not action_args:
            return
        try:
            subprocess.run([executable, *action_args], check=True, timeout=3, capture_output=True)
            self.status_label.set_text("MPRIS-Befehl gesendet.")
        except (OSError, subprocess.SubprocessError):
            self.status_label.set_text("Kein steuerbarer MPRIS-Player gefunden.")

    def _raise_on_x11(self) -> bool:
        session = os.environ.get("XDG_SESSION_TYPE", "").casefold()
        backend = os.environ.get("GDK_BACKEND", "").casefold()
        if session != "x11" and "x11" not in backend:
            self.status_label.set_text("Wayland: Vordergrund und Overlay über Vollbild steuert der Compositor.")
            return GLib.SOURCE_REMOVE
        wmctrl = shutil.which("wmctrl")
        if not wmctrl:
            self.status_label.set_text("X11-Overlay sichtbar; wmctrl kann für „immer im Vordergrund“ installiert werden.")
            return GLib.SOURCE_REMOVE
        title = self.get_title() or "Gaming Hub – Schnellzugriff"
        try:
            subprocess.run([wmctrl, "-r", title, "-b", "add,above"], check=True, timeout=2, capture_output=True)
            subprocess.run([wmctrl, "-a", title], check=True, timeout=2, capture_output=True)
        except (OSError, subprocess.SubprocessError):
            self.status_label.set_text("Fenster-Manager konnte das Overlay nicht nach vorn setzen.")
        return GLib.SOURCE_REMOVE

    def toggle(self) -> None:
        if self.get_visible():
            self.hide_overlay()
        else:
            self.present()
            GLib.timeout_add(150, self._raise_on_x11)
            self.buttons[0].grab_focus()
            self._selected = 0
            if self._spotify_timer_id == 0:
                self._spotify_timer_id = GLib.timeout_add_seconds(15, self._refresh_spotify_tick)
            if self.spotify.is_authorized():
                self._run_spotify(self.spotify.current_track, "Spotify-Titel wird geladen …")

    def _refresh_spotify_tick(self) -> bool:
        if not self.get_visible():
            self._spotify_timer_id = 0
            return GLib.SOURCE_REMOVE
        if self.spotify.is_authorized():
            self._run_spotify(self.spotify.current_track, "Spotify-Titel wird aktualisiert …")
        return GLib.SOURCE_CONTINUE

    def hide_overlay(self) -> None:
        if self._spotify_timer_id:
            GLib.source_remove(self._spotify_timer_id)
            self._spotify_timer_id = 0
        self.hide()

    def move_selection(self, delta: int) -> None:
        if not self.buttons:
            return
        self._selected = (self._selected + delta) % len(self.buttons)
        self.buttons[self._selected].grab_focus()

    def activate_selection(self) -> None:
        if self.buttons:
            self.buttons[self._selected].emit("clicked")
