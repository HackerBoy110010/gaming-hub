from __future__ import annotations

import shutil
import sys
import threading
from dataclasses import replace
from datetime import datetime
from pathlib import Path
from typing import Any
from urllib.parse import quote

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
gi.require_version("Pango", "1.0")
from gi.repository import Gdk, Gio, GLib, Gtk, Pango  # noqa: E402

from . import __version__
from .artwork import ArtworkService
from .controller import LinuxGamepad
from .library import Game, LibraryStore, import_title_list, launch_game, merge_installed, scan_installed
from .minecraft import apply_gui_scale
from .overlay import QuickOverlay
from .sessions import SessionTracker
from .spotify import REDIRECT_URI, SpotifyService
from .window_mode import BorderlessWindowManager


PALETTES: dict[str, dict[str, str]] = {
    "material-dark": {"canvas": "#101116", "surface": "#191a22", "raised": "#252631", "accent": "#d5c4ff", "text": "#f0edf6", "muted": "#c2becc", "outline": "#555661"},
    "paper-light": {"canvas": "#f6f1f8", "surface": "#ffffff", "raised": "#eee8f1", "accent": "#604b7a", "text": "#211b26", "muted": "#514a57", "outline": "#817888"},
    "midnight-blue": {"canvas": "#0b1019", "surface": "#141c29", "raised": "#1c2a3b", "accent": "#a9c7ff", "text": "#edf3ff", "muted": "#c0cce0", "outline": "#53647a"},
    "contrast-dark": {"canvas": "#000000", "surface": "#080808", "raised": "#171717", "accent": "#fff36d", "text": "#ffffff", "muted": "#f0f0f0", "outline": "#ffffff"},
    "contrast-light": {"canvas": "#ffffff", "surface": "#f5f5f5", "raised": "#e4e4e4", "accent": "#8b0000", "text": "#111111", "muted": "#303030", "outline": "#111111"},
}
STYLES: dict[str, tuple[str, str]] = {
    "liquid-glass": ("'Cantarell', sans-serif", "20px"),
    "soft-studio": ("'Noto Sans', sans-serif", "12px"),
    "arcade-pixel": ("'monospace'", "5px"),
}


class GamingHubApplication(Gtk.Application):
    def __init__(self) -> None:
        # A desktop game library does not need single-instance activation. Avoid
        # mandatory session-bus registration so it can start in lightweight
        # Wayland sessions where D-Bus activation is unavailable or stalled.
        super().__init__(application_id="io.github.hackerboy110010.GamingHub", flags=Gio.ApplicationFlags.NON_UNIQUE)
        self.store = LibraryStore()
        self.games = self.store.load()
        self.settings = self.store.load_settings()
        self.spotify = SpotifyService(str(self.settings.get("spotify_client_id", "")))
        self.artwork_service = ArtworkService()
        self._artwork_running = False
        self.filtered: list[Game] = []
        self.cards: list[Gtk.Button] = []
        self.selected_index = 0
        self.active_category = "Alle"
        self.window: Gtk.ApplicationWindow | None = None
        self.card_box: Gtk.Box | None = None
        self.scroller: Gtk.ScrolledWindow | None = None
        self.title_label: Gtk.Label | None = None
        self.meta_label: Gtk.Label | None = None
        self.status_label: Gtk.Label | None = None
        self.controller_label: Gtk.Label | None = None
        self.clock_label: Gtk.Label | None = None
        self._last_controller_status = ""
        self.count_label: Gtk.Label | None = None
        self.launch_button: Gtk.Button | None = None
        self.add_game_button: Gtk.Button | None = None
        self.active_add_dialog: Gtk.Dialog | None = None
        self._css_provider: Gtk.CssProvider | None = None
        self.gamepad = LinuxGamepad()
        self._gamepad_timer_id = 0
        self._session_timer_id = 0
        self._clock_timer_id = 0
        self.overlay: QuickOverlay | None = None
        self.sessions = SessionTracker(lambda: self.store.save(self.games), self._set_status)
        self.window_mode = BorderlessWindowManager(self._set_status)

    def do_activate(self) -> None:
        if self.window:
            self.window.present()
            return
        self.window = Gtk.ApplicationWindow(application=self, title="Gaming Hub")
        self.window.connect("notify::is-active", self._window_active_changed)
        self.window.set_default_size(1360, 760)
        self.window.set_size_request(760, 580)
        self.window.maximize()
        self._build_ui()
        self.apply_theme()
        self.render_library()
        self.overlay = QuickOverlay(self, self._show_hub_from_overlay, self.spotify)
        self.window.present()
        self._gamepad_timer_id = GLib.timeout_add(35, self._poll_gamepad)
        self._session_timer_id = GLib.timeout_add_seconds(1, self._tick_session)
        self._clock_timer_id = GLib.timeout_add_seconds(30, self._tick_clock)
        self._update_clock()
        if self.controller_label:
            self.controller_label.set_text(self.gamepad.status)
        self._last_controller_status = self.gamepad.status
        self._schedule_artwork_search()

    def do_shutdown(self) -> None:
        if self._gamepad_timer_id:
            GLib.source_remove(self._gamepad_timer_id)
            self._gamepad_timer_id = 0
        if self._session_timer_id:
            GLib.source_remove(self._session_timer_id)
            self._session_timer_id = 0
        if self._clock_timer_id:
            GLib.source_remove(self._clock_timer_id)
            self._clock_timer_id = 0
        self.sessions.stop(save=True)
        self.window_mode.close()
        self.gamepad.close()
        if self.overlay:
            self.overlay.close()
            self.overlay = None
        Gtk.Application.do_shutdown(self)

    def _tick_session(self) -> bool:
        self.sessions.tick()
        return GLib.SOURCE_CONTINUE

    def _tick_clock(self) -> bool:
        self._update_clock()
        return GLib.SOURCE_CONTINUE

    def _update_clock(self) -> None:
        if self.clock_label:
            self.clock_label.set_text(datetime.now().strftime("%H:%M  ·  %d.%m.%Y"))

    def _window_active_changed(self, window: Gtk.Window, _property: Any) -> None:
        if window.is_active():
            self.render_library()

    def _toggle_overlay(self, *_args: Any) -> None:
        if self.overlay:
            self.overlay.toggle()

    def _show_hub_from_overlay(self) -> None:
        if self.overlay:
            self.overlay.hide_overlay()
        if self.window:
            self.window.present()

    def _poll_gamepad(self) -> bool:
        actions = self.gamepad.poll()
        if self.gamepad.status != self._last_controller_status:
            self._last_controller_status = self.gamepad.status
            if self.controller_label:
                self.controller_label.set_text(self.gamepad.status)
        for action in actions:
            if action == "overlay" and self.overlay:
                self.overlay.toggle()
                continue
            if self.overlay and self.overlay.get_visible():
                if action in ("left", "up", "category_previous"):
                    self.overlay.move_selection(-1)
                elif action in ("right", "down", "category_next"):
                    self.overlay.move_selection(1)
                elif action == "activate":
                    self.overlay.activate_selection()
                elif action == "back":
                    self.overlay.hide_overlay()
                continue
            if self.window is None or not self.window.is_active():
                continue
            if action == "left":
                self._select_card(self.selected_index - 1)
            elif action == "right":
                self._select_card(self.selected_index + 1)
            elif action == "up":
                self._cycle_category(-1)
            elif action == "down":
                self._cycle_category(1)
            elif action == "activate":
                self._launch_selected()
            elif action == "favorite":
                self._toggle_favorite()
            elif action == "back" and self.active_category != "Alle":
                self.active_category = "Alle"
                self.selected_index = 0
                self.render_library()
            elif action == "category_previous":
                self._cycle_category(-1)
            elif action == "category_next":
                self._cycle_category(1)
        return GLib.SOURCE_CONTINUE

    def _cycle_category(self, direction: int) -> None:
        categories = self._categories()
        if not categories:
            return
        try:
            index = categories.index(self.active_category)
        except ValueError:
            index = 0
        self.active_category = categories[(index + direction) % len(categories)]
        self.selected_index = 0
        self.render_library()

    def _build_ui(self) -> None:
        assert self.window
        root = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=14)
        root.set_margin_top(22)
        root.set_margin_bottom(18)
        root.set_margin_start(24)
        root.set_margin_end(24)
        self.window.set_child(root)

        header = Gtk.HeaderBar()
        brand = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=11)
        brand_mark = Gtk.Label(label="GH")
        brand_mark.add_css_class("brand-mark")
        brand.append(brand_mark)
        brand_text = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        brand_title = Gtk.Label(label="Gaming Hub", xalign=0)
        brand_title.add_css_class("brand-title")
        brand_subtitle = Gtk.Label(label="DEINE SPIELE. DEIN PLATZ.", xalign=0)
        brand_subtitle.add_css_class("muted")
        brand_subtitle.add_css_class("eyebrow")
        brand_text.append(brand_title)
        brand_text.append(brand_subtitle)
        brand.append(brand_text)
        header.set_title_widget(brand)
        self.clock_label = Gtk.Label(label="", xalign=1)
        self.clock_label.add_css_class("clock")
        header.pack_end(self.clock_label)
        self.window.set_titlebar(header)

        toolbar_scroll = Gtk.ScrolledWindow()
        toolbar_scroll.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.NEVER)
        toolbar_scroll.set_min_content_height(54)
        toolbar_scroll.add_css_class("toolbar-surface")
        toolbar = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        toolbar.set_margin_start(10)
        toolbar.set_margin_end(10)
        toolbar.set_margin_top(6)
        toolbar.set_margin_bottom(6)
        toolbar_scroll.set_child(toolbar)
        root.append(toolbar_scroll)
        for text, callback in (
            ("＋ Spiel hinzufügen", self._add_game),
            ("Besitzliste importieren", self._import_list),
            ("Installierte finden", self._scan_installed),
            ("Overlay", self._toggle_overlay),
            ("Design & Lesbarkeit", self._open_theme_settings),
        ):
            button = Gtk.Button(label=text)
            button.connect("clicked", callback)
            if text == "＋ Spiel hinzufügen":
                button.add_css_class("suggested-action")
                self.add_game_button = button
            toolbar.append(button)

        category_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        category_row.add_css_class("category-row")
        root.append(category_row)
        self._category_row = category_row

        hero = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=20)
        hero.set_margin_start(8)
        hero.set_margin_end(8)
        hero.set_margin_top(4)
        hero.set_margin_bottom(2)
        hero.set_valign(Gtk.Align.CENTER)
        hero_text = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=5)
        self.count_label = Gtk.Label(label="0 Spiele", xalign=0)
        self.count_label.add_css_class("eyebrow")
        self.title_label = Gtk.Label(label="Dein nächstes Abenteuer", xalign=0)
        self.title_label.add_css_class("hero-title")
        self.title_label.set_ellipsize(Pango.EllipsizeMode.END)
        self.meta_label = Gtk.Label(label="Wähle ein Spiel aus deiner Bibliothek", xalign=0)
        self.meta_label.add_css_class("muted")
        hero_text.append(self.count_label)
        hero_text.append(self.title_label)
        hero_text.append(self.meta_label)
        hero.append(hero_text)
        spacer = Gtk.Box()
        spacer.set_hexpand(True)
        hero.append(spacer)
        self.launch_button = Gtk.Button(label="▶  JETZT SPIELEN")
        self.launch_button.add_css_class("suggested-action")
        self.launch_button.connect("clicked", self._launch_selected)
        hero.append(self.launch_button)
        root.append(hero)

        carousel_header = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=10)
        carousel_header.set_margin_start(8)
        carousel_header.set_margin_end(8)
        carousel_label = Gtk.Label(label="DEINE BIBLIOTHEK", xalign=0)
        carousel_label.add_css_class("eyebrow")
        carousel_header.append(carousel_label)
        carousel_spacer = Gtk.Box()
        carousel_spacer.set_hexpand(True)
        carousel_header.append(carousel_spacer)
        help_text = Gtk.Label(label="← → / STICK WÄHLEN  ·  A / ENTER STARTET  ·  Y FAVORIT", xalign=1)
        help_text.add_css_class("muted")
        help_text.add_css_class("eyebrow")
        carousel_header.append(help_text)
        root.append(carousel_header)

        self.scroller = Gtk.ScrolledWindow()
        self.scroller.set_policy(Gtk.PolicyType.AUTOMATIC, Gtk.PolicyType.NEVER)
        self.scroller.set_propagate_natural_height(True)
        self.scroller.add_css_class("carousel-frame")
        self.card_box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=16)
        self.card_box.set_halign(Gtk.Align.CENTER)
        self.card_box.set_valign(Gtk.Align.CENTER)
        self.card_box.set_margin_start(14)
        self.card_box.set_margin_end(14)
        self.card_box.set_margin_top(20)
        self.card_box.set_margin_bottom(20)
        self.scroller.set_child(self.card_box)
        self.scroller.set_vexpand(True)
        root.append(self.scroller)

        actions = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=9)
        actions.set_halign(Gtk.Align.CENTER)
        for text, callback in (("Spiel konfigurieren", self._edit_selected), ("★ Favorit", self._toggle_favorite), ("Cover ändern", self._choose_artwork), ("Entfernen", self._remove_selected)):
            button = Gtk.Button(label=text)
            button.connect("clicked", callback)
            actions.append(button)
        root.append(actions)

        self.status_label = Gtk.Label(label="Bereit · Spiele und Besitzlisten bleiben lokal auf diesem PC.", xalign=0)
        self.status_label.add_css_class("status-line")
        root.append(self.status_label)
        self.controller_label = Gtk.Label(label="Controller wird gesucht …", xalign=0)
        self.controller_label.add_css_class("muted")
        self.controller_label.add_css_class("eyebrow")
        root.append(self.controller_label)

        key_controller = Gtk.EventControllerKey()
        key_controller.connect("key-pressed", self._on_key_pressed)
        self.window.add_controller(key_controller)

    def _set_status(self, message: str) -> None:
        if self.status_label:
            self.status_label.set_text(message)

    def _schedule_artwork_search(self) -> None:
        if self._artwork_running or not self.settings.get("auto_download_artwork"):
            return
        candidates = [replace(game) for game in self.games if not game.artwork or not Path(game.artwork).is_file()]
        if not candidates:
            return
        self._artwork_running = True

        def progress(message: str) -> None:
            GLib.idle_add(self._set_status, message)

        def worker() -> None:
            try:
                count = self.artwork_service.download_missing(candidates, self.store.data_dir, progress)
                error = ""
            except Exception as exception:
                count, error = 0, str(exception)
            GLib.idle_add(self._finish_artwork_search, candidates, count, error)

        threading.Thread(target=worker, daemon=True).start()

    def _finish_artwork_search(self, candidates: list[Game], count: int, error: str) -> bool:
        self._artwork_running = False
        if error:
            self._set_status(f"Automatische Coversuche nicht verfügbar: {error}")
            return GLib.SOURCE_REMOVE
        actual = {game.id: game for game in self.games}
        for candidate in candidates:
            game = actual.get(candidate.id)
            if game and candidate.artwork and Path(candidate.artwork).is_file() and (not game.artwork or not Path(game.artwork).is_file()):
                game.artwork = candidate.artwork
        if count:
            self.store.save(self.games)
            self.render_library()
            self._set_status(f"{count} Cover über Steam gefunden und lokal gespeichert.")
        return GLib.SOURCE_REMOVE

    def _categories(self) -> list[str]:
        values = {game.category for game in self.games if game.category}
        preferred = ["Alle", "Favoriten", "Steam", "Epic Games", "Heroic", "Lutris", "Spiele"]
        return preferred + sorted(values.difference(preferred), key=str.casefold)

    @staticmethod
    def _clear_box(box: Gtk.Box) -> None:
        child = box.get_first_child()
        while child is not None:
            following = child.get_next_sibling()
            box.remove(child)
            child = following

    def _render_categories(self) -> None:
        self._clear_box(self._category_row)
        first: Gtk.ToggleButton | None = None
        for category in self._categories():
            button = Gtk.ToggleButton(label="☆ Favoriten" if category == "Favoriten" else "Alle Spiele" if category == "Alle" else category)
            if first is None:
                first = button
            else:
                button.set_group(first)
            button.set_active(category == self.active_category)
            button.connect("toggled", self._category_toggled, category)
            self._category_row.append(button)

    def _category_toggled(self, button: Gtk.ToggleButton, category: str) -> None:
        if not button.get_active():
            return
        self.active_category = category
        self.selected_index = 0
        self.render_library()

    def render_library(self) -> None:
        if not self.card_box:
            return
        self._render_categories()
        self._clear_box(self.card_box)
        self.cards.clear()
        if self.active_category == "Favoriten":
            self.filtered = [game for game in self.games if game.favorite]
        elif self.active_category == "Alle":
            self.filtered = list(self.games)
        else:
            self.filtered = [game for game in self.games if game.category.casefold() == self.active_category.casefold()]
        self.filtered.sort(key=lambda game: (not game.favorite, game.name.casefold()))
        self.selected_index = max(0, min(self.selected_index, len(self.filtered) - 1))
        if self.count_label:
            count = len(self.filtered)
            total_seconds = sum(max(0, game.play_seconds) for game in self.games)
            total_hours, remaining_seconds = divmod(total_seconds, 3600)
            self.count_label.set_text(f"{count} Titel in „{self.active_category}“  ·  {total_hours}:{remaining_seconds // 60:02d} Std. insgesamt")
        if not self.filtered:
            empty = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12)
            empty.set_size_request(440, 280)
            empty.set_halign(Gtk.Align.CENTER)
            empty.set_valign(Gtk.Align.CENTER)
            empty.add_css_class("empty-state")
            empty.append(Gtk.Label(label="Hier beginnt dein nächster Spielabend"))
            message = Gtk.Label(label="Füge einen Titel hinzu oder importiere deine Besitzliste. Nicht installierte Spiele bleiben in deiner Bibliothek sichtbar.", wrap=True, justify=Gtk.Justification.CENTER)
            message.add_css_class("muted")
            empty.append(message)
            self.card_box.append(empty)
            if self.title_label:
                self.title_label.set_text("Dein nächstes Abenteuer wartet")
            if self.meta_label:
                self.meta_label.set_text("Deine gesamte Bibliothek an einem Ort.")
            if self.launch_button:
                self.launch_button.set_sensitive(False)
            return

        for index, game in enumerate(self.filtered):
            card = self._make_card(game, index)
            self.cards.append(card)
            self.card_box.append(card)
        self._select_card(self.selected_index, scroll=False)
        GLib.idle_add(self._center_selected)

    def _make_card(self, game: Game, index: int) -> Gtk.Button:
        compact = self.settings.get("density") == "compact"
        card_width, card_height = (276, 278) if compact else (292, 294)
        cover_width, cover_height = (254, 174) if compact else (270, 190)
        button = Gtk.Button()
        button.add_css_class("game-card")
        button.set_size_request(card_width, card_height)
        button.set_tooltip_text(f"{game.name} · {game.category} · {'installiert' if game.installed else 'nicht installiert'}")
        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0)
        cover = Gtk.Overlay()
        cover.set_size_request(cover_width, cover_height)
        cover.add_css_class("cover-frame")
        if game.artwork and Path(game.artwork).is_file():
            picture = Gtk.Picture.new_for_filename(game.artwork)
            picture.set_size_request(cover_width, cover_height)
            picture.set_can_shrink(True)
            if hasattr(picture, "set_content_fit"):
                picture.set_content_fit(Gtk.ContentFit.COVER)
            cover.set_child(picture)
        else:
            fallback = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8)
            fallback.set_halign(Gtk.Align.FILL)
            fallback.set_valign(Gtk.Align.FILL)
            fallback.add_css_class("cover-fallback")
            initials = Gtk.Label(label=self._initials(game.name))
            initials.add_css_class("cover-initials")
            fallback.append(initials)
            cue = Gtk.Label(label="COVER HINZUFÜGEN")
            cue.add_css_class("muted")
            cue.add_css_class("eyebrow")
            fallback.append(cue)
            cover.set_child(fallback)
        badge = Gtk.Label(label=game.category.upper())
        badge.add_css_class("category-badge")
        badge.set_halign(Gtk.Align.START)
        badge.set_valign(Gtk.Align.START)
        badge.set_margin_top(10)
        badge.set_margin_start(10)
        cover.add_overlay(badge)
        favorite = Gtk.Label(label="★" if game.favorite else "")
        favorite.add_css_class("favorite-mark")
        favorite.set_halign(Gtk.Align.END)
        favorite.set_valign(Gtk.Align.START)
        favorite.set_margin_top(7)
        favorite.set_margin_end(10)
        cover.add_overlay(favorite)
        card.append(cover)

        details = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        details.set_margin_top(12)
        details.set_margin_bottom(10)
        details.set_margin_start(12)
        details.set_margin_end(12)
        info = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=3)
        info.set_hexpand(True)
        title = Gtk.Label(label=game.name, xalign=0)
        title.set_ellipsize(Pango.EllipsizeMode.END)
        title.add_css_class("tile-title")
        state = Gtk.Label(label=game.playtime_label if game.play_seconds else ("Bereit zum Starten" if game.installed else "Nicht installiert"), xalign=0)
        state.add_css_class("muted")
        state.add_css_class("tile-status")
        info.append(title)
        info.append(state)
        details.append(info)
        indicator = Gtk.Label(label="▶" if game.installed else "＋")
        indicator.add_css_class("accent")
        details.append(indicator)
        card.append(details)
        button.set_child(card)
        button.connect("clicked", lambda _button, idx=index: self._select_card(idx))
        return button

    @staticmethod
    def _initials(name: str) -> str:
        words = name.split()
        if len(words) > 1:
            return (words[0][0] + words[-1][0]).upper()
        return name[:2].upper() if name else "?"

    def _select_card(self, index: int, scroll: bool = True) -> None:
        if not self.filtered:
            return
        self.selected_index = max(0, min(index, len(self.filtered) - 1))
        game = self.filtered[self.selected_index]
        for card_index, card in enumerate(self.cards):
            if card_index == self.selected_index:
                card.add_css_class("selected")
            else:
                card.remove_css_class("selected")
        if self.title_label:
            self.title_label.set_text(game.name)
        if self.meta_label:
            status = game.playtime_label if game.play_seconds else ("Bereit zum Starten" if game.installed else "In deiner Bibliothek · nicht installiert")
            self.meta_label.set_text(f"{game.category}  ·  {status}")
        if self.launch_button:
            self.launch_button.set_sensitive(game.installed and bool(game.target))
            self.launch_button.set_label("▶  JETZT SPIELEN" if game.installed else "＋  NICHT INSTALLIERT")
        if scroll:
            GLib.idle_add(self._center_selected)

    def _center_selected(self) -> bool:
        if not self.filtered or not self.scroller or not self.cards:
            return GLib.SOURCE_REMOVE
        adjustment = self.scroller.get_hadjustment()
        index = self.selected_index
        card_width = self.cards[index].get_width() or 292
        target = (index * (card_width + 16) + card_width / 2) - adjustment.get_page_size() / 2
        upper = max(adjustment.get_lower(), adjustment.get_upper() - adjustment.get_page_size())
        adjustment.set_value(max(adjustment.get_lower(), min(target, upper)))
        return GLib.SOURCE_REMOVE

    def _on_key_pressed(self, _controller: Gtk.EventControllerKey, keyval: int, _keycode: int, state: Gdk.ModifierType) -> bool:
        required = Gdk.ModifierType.CONTROL_MASK | Gdk.ModifierType.ALT_MASK
        if keyval == Gdk.KEY_F9 or (keyval == Gdk.KEY_space and state & required == required):
            if self.overlay:
                self.overlay.toggle()
            return True
        if not self.filtered:
            return False
        if keyval == Gdk.KEY_Left:
            self._select_card(self.selected_index - 1)
            return True
        if keyval == Gdk.KEY_Right:
            self._select_card(self.selected_index + 1)
            return True
        if keyval in (Gdk.KEY_Return, Gdk.KEY_KP_Enter):
            self._launch_selected()
            return True
        return False

    def _dialog(self, title: str, message: str, buttons: tuple[str, ...] = ("Schließen",)) -> None:
        assert self.window
        dialog = Gtk.Dialog(title=title, transient_for=self.window, modal=True)
        dialog.set_default_size(480, -1)
        area = dialog.get_content_area()
        label = Gtk.Label(label=message, wrap=True, xalign=0)
        label.set_margin_top(18)
        label.set_margin_bottom(18)
        label.set_margin_start(20)
        label.set_margin_end(20)
        area.append(label)
        for index, text in enumerate(buttons):
            response = Gtk.ResponseType.ACCEPT if index == len(buttons) - 1 else Gtk.ResponseType.CANCEL
            dialog.add_button(text, response)
        dialog.connect("response", lambda win, _response: win.destroy())
        dialog.present()

    def _add_game(self, *_args: Any) -> None:
        assert self.window
        dialog = Gtk.Dialog(title="Spiel zur Bibliothek hinzufügen", transient_for=self.window, modal=True)
        self.active_add_dialog = dialog
        dialog.set_default_size(620, 650)
        dialog.add_button("Abbrechen", Gtk.ResponseType.CANCEL)
        dialog.add_button("Speichern", Gtk.ResponseType.ACCEPT)
        content = dialog.get_content_area()
        form = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        form.set_margin_top(18)
        form.set_margin_bottom(18)
        form.set_margin_start(20)
        form.set_margin_end(20)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.set_child(form)
        content.append(scroller)
        name = Gtk.Entry(placeholder_text="Titelname")
        name.set_activates_default(True)
        category = Gtk.DropDown.new_from_strings(["Spiele", "Steam", "Epic Games", "Heroic", "Lutris", "Minecraft", "Apps"])
        target = Gtk.Entry(placeholder_text="Steam-App-ID, Befehl, Pfad oder Launcher-Link")
        choose_target = Gtk.Button(label="Programm …")
        choose_target.connect("clicked", self._choose_file_for_entry, target, "program")
        arguments = Gtk.Entry(placeholder_text="Argumente (optional)")
        working_directory = Gtk.Entry(placeholder_text="Arbeitsordner (optional)")
        process_name = Gtk.Entry(placeholder_text="Spielprozess, z. B. java (optional)")
        options_file = Gtk.Entry(placeholder_text="Minecraft-Instanz/options.txt (optional)")
        choose_options = Gtk.Button(label="options.txt …")
        choose_options.connect("clicked", self._choose_file_for_entry, options_file, "options")
        installed = Gtk.CheckButton(label="Auf diesem PC installiert")
        installed.set_active(True)
        artwork = Gtk.Entry(placeholder_text="Cover-Datei (optional)")
        choose_workdir = Gtk.Button(label="Ordner …")
        choose_workdir.connect("clicked", self._choose_file_for_entry, working_directory, "folder")
        choose_artwork = Gtk.Button(label="Cover …")
        choose_artwork.connect("clicked", self._choose_file_for_entry, artwork, "image")
        for label, widget in (("Titel", name), ("Bereich", category), ("Startziel", target), ("Argumente", arguments),
                              ("Arbeitsordner", working_directory), ("Spielprozess für Spielzeit (optional)", process_name),
                              ("Minecraft options.txt (optional)", options_file), ("Cover", artwork)):
            heading = Gtk.Label(label=label, xalign=0)
            heading.add_css_class("field-label")
            form.append(heading)
            if widget is artwork or widget is working_directory or widget is target or widget is options_file:
                row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
                row.append(widget)
                chooser_button = (choose_artwork if widget is artwork else choose_workdir if widget is working_directory
                                  else choose_options if widget is options_file else choose_target)
                row.append(chooser_button)
                form.append(row)
                if widget is target:
                    note = Gtk.Label(label="Steam: App-ID · Heroic: App-Slug · Lutris: Spiel-Slug. Ausführbare Linux-Dateien, .desktop-Starter und URI-Links werden unterstützt.", wrap=True, xalign=0)
                    note.add_css_class("muted")
                    form.append(note)
            else:
                form.append(widget)
        form.append(installed)
        dialog.set_default_response(Gtk.ResponseType.ACCEPT)

        def response(_dialog: Gtk.Dialog, result: int) -> None:
            if result == Gtk.ResponseType.ACCEPT:
                title = name.get_text().strip()
                if not title:
                    name.grab_focus()
                    name.add_css_class("error")
                    self._set_status("Bitte gib dem Spiel zuerst einen Titel.")
                    return
                name.remove_css_class("error")
                selected = category.get_selected_item()
                category_text = selected.get_string() if selected else "Spiele"
                target_text = target.get_text().strip()
                external_id = ""
                if category_text.casefold() == "steam" and target_text.isdigit():
                    external_id = f"steam:{target_text}"
                    target_text = f"steam://rungameid/{target_text}"
                elif category_text.casefold() in {"heroic", "epic games"} and target_text and "://" not in target_text and not target_text.startswith(("heroic:", "steam:")):
                    external_id = f"heroic:{target_text}"
                    target_text = f"heroic://launch/{quote(target_text, safe='')}"
                elif category_text.casefold() == "lutris" and target_text and "://" not in target_text and not target_text.startswith("lutris:"):
                    external_id = f"lutris:{target_text}"
                    target_text = f"lutris:rungame/{quote(target_text, safe='')}"
                if not external_id and target_text.startswith("steam://rungameid/"):
                    external_id = f"steam:{target_text.rsplit('/', 1)[-1]}"
                kind = "uri" if "://" in target_text or target_text.startswith(("steam:", "heroic:", "lutris:")) else "file" if target_text.startswith(("/", "~/", "./")) else "command"
                entry = Game(name=title, category=category_text, target=target_text, launch_kind=kind, external_id=external_id,
                             arguments=arguments.get_text().strip(), working_directory=working_directory.get_text().strip(),
                             artwork=artwork.get_text().strip(), process_name=process_name.get_text().strip(),
                             game_options_file=options_file.get_text().strip(), installed=installed.get_active())
                self.games.append(entry)
                self.store.save(self.games)
                self.render_library()
                self._set_status(f"{title} wurde lokal zur Bibliothek hinzugefügt.")
                self._schedule_artwork_search()
            dialog.destroy()
            if self.active_add_dialog is dialog:
                self.active_add_dialog = None
        dialog.connect("response", response)
        dialog.present()
        name.grab_focus()

    def _choose_file_for_entry(self, _button: Gtk.Button, entry: Gtk.Entry, file_type: str) -> None:
        assert self.window
        chooser = Gtk.FileChooserNative.new(
            "Coverbild auswählen" if file_type == "image" else "Minecraft-options.txt auswählen" if file_type == "options" else "Arbeitsordner auswählen" if file_type == "folder" else "Programm oder Spiel auswählen" if file_type == "program" else "Datei auswählen",
            self.window, Gtk.FileChooserAction.SELECT_FOLDER if file_type == "folder" else Gtk.FileChooserAction.OPEN,
            "Auswählen", "Abbrechen")
        if file_type == "image":
            images = Gtk.FileFilter()
            images.set_name("Bilder")
            for pattern in ("*.png", "*.jpg", "*.jpeg", "*.webp"):
                images.add_pattern(pattern)
            chooser.add_filter(images)
        elif file_type == "options":
            options = Gtk.FileFilter()
            options.set_name("Minecraft options.txt")
            options.add_pattern("options.txt")
            chooser.add_filter(options)
        chooser.connect("response", lambda native, result: self._file_entry_response(native, result, entry))
        chooser.show()

    @staticmethod
    def _file_entry_response(chooser: Gtk.FileChooserNative, response: int, entry: Gtk.Entry) -> None:
        if response == Gtk.ResponseType.ACCEPT:
            file = chooser.get_file()
            if file and file.get_path():
                entry.set_text(file.get_path())
        chooser.destroy()

    def _import_list(self, *_args: Any) -> None:
        assert self.window
        dialog = Gtk.Dialog(title="Besitzliste importieren", transient_for=self.window, modal=True)
        dialog.add_button("Abbrechen", Gtk.ResponseType.CANCEL)
        dialog.add_button("Datei auswählen …", Gtk.ResponseType.ACCEPT)
        content = dialog.get_content_area()
        content.set_spacing(10)
        content.set_margin_top(18)
        content.set_margin_bottom(18)
        content.set_margin_start(20)
        content.set_margin_end(20)
        content.append(Gtk.Label(label="Bereich für die importierten Titel", xalign=0))
        categories = ["Spiele", "Steam", "Epic Games", "Heroic", "Lutris", "Minecraft"]
        dropdown = Gtk.DropDown.new_from_strings(categories)
        content.append(dropdown)
        info = Gtk.Label(label="JSON, CSV und TXT werden nur als Namensliste gelesen. Neue Einträge bleiben zunächst als nicht installiert markiert.", wrap=True, xalign=0)
        info.add_css_class("muted")
        content.append(info)

        def response_handler(win: Gtk.Dialog, result: int) -> None:
            if result == Gtk.ResponseType.ACCEPT:
                selected = dropdown.get_selected_item()
                self._pending_import_category = selected.get_string() if selected else "Spiele"
                chooser = Gtk.FileChooserNative.new("Besitzliste auswählen", self.window, Gtk.FileChooserAction.OPEN, "Importieren", "Abbrechen")
                list_filter = Gtk.FileFilter()
                list_filter.set_name("Besitzlisten (JSON, CSV, TXT)")
                for pattern in ("*.json", "*.csv", "*.txt"):
                    list_filter.add_pattern(pattern)
                chooser.add_filter(list_filter)
                chooser.connect("response", self._import_list_response)
                chooser.show()
            win.destroy()
        dialog.connect("response", response_handler)
        dialog.present()

    def _import_list_response(self, chooser: Gtk.FileChooserNative, response: int) -> None:
        file = chooser.get_file() if response == Gtk.ResponseType.ACCEPT else None
        path = Path(file.get_path()) if file and file.get_path() else None
        chooser.destroy()
        if path is None:
            return
        try:
            category = getattr(self, "_pending_import_category", "Spiele")
            imported = import_title_list(path, category, self.games)
            if not imported:
                self._dialog("Keine neuen Titel", "In der Datei wurden keine neuen Namen gefunden. Vorhandene Titel und leere Zeilen werden übersprungen.")
                return
            self.games.extend(imported)
            self.store.save(self.games)
            self.render_library()
            self._set_status(f"{len(imported)} nicht installierte Titel aus der Besitzliste importiert.")
            self._schedule_artwork_search()
        except (OSError, ValueError, UnicodeError) as error:
            self._dialog("Import fehlgeschlagen", f"Die Liste konnte nicht gelesen werden: {error}")

    def _scan_installed(self, *_args: Any) -> None:
        try:
            found = scan_installed()
            if not found:
                self._dialog("Keine installierten Titel gefunden", "Es wurden keine Steam-, Heroic- oder Lutris-Installationen gefunden. Der Scan liest nur lokale Launcher-Dateien.")
                return
            self.games, added = merge_installed(self.games, found)
            self.store.save(self.games)
            self.render_library()
            self._set_status(f"Lokaler Scan: {len(found)} installiert · {added} neue Einträge. Bibliothek bleibt auf diesem PC.")
            self._schedule_artwork_search()
        except OSError as error:
            self._dialog("Scan fehlgeschlagen", f"Lokale Launcher-Dateien konnten nicht gelesen werden: {error}")

    def _edit_selected(self, *_args: Any) -> None:
        game = self._selected_game()
        if game is None:
            return
        assert self.window
        dialog = Gtk.Dialog(title=f"{game.name} konfigurieren", transient_for=self.window, modal=True)
        dialog.set_default_size(620, 620)
        dialog.add_button("Abbrechen", Gtk.ResponseType.CANCEL)
        dialog.add_button("Speichern", Gtk.ResponseType.ACCEPT)
        content = dialog.get_content_area()
        form = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=9)
        form.set_margin_top(18)
        form.set_margin_bottom(18)
        form.set_margin_start(20)
        form.set_margin_end(20)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.set_child(form)
        content.append(scroller)

        def add_field(label_text: str, widget: Gtk.Widget) -> None:
            label = Gtk.Label(label=label_text, xalign=0)
            label.add_css_class("field-label")
            form.append(label)
            form.append(widget)

        name = Gtk.Entry(text=game.name)
        category_names = ["Spiele", "Steam", "Epic Games", "Heroic", "Lutris", "Minecraft", "Apps"]
        if game.category not in category_names:
            category_names.append(game.category)
        category = Gtk.DropDown.new_from_strings(category_names)
        category.set_selected(category_names.index(game.category))
        target = Gtk.Entry(text=game.target, placeholder_text="Programm, App-ID oder URI")
        arguments = Gtk.Entry(text=game.arguments, placeholder_text="Argumente (optional)")
        workdir = Gtk.Entry(text=game.working_directory, placeholder_text="Arbeitsordner (optional)")
        process = Gtk.Entry(text=game.process_name, placeholder_text="Prozessname, z. B. java")
        options = Gtk.Entry(text=game.game_options_file, placeholder_text="options.txt (nur Minecraft)")
        installed = Gtk.CheckButton(label="Auf diesem PC installiert")
        installed.set_active(game.installed)
        add_field("Titel", name)
        add_field("Bereich", category)
        add_field("Startziel", target)
        add_field("Argumente", arguments)
        add_field("Arbeitsordner", workdir)
        add_field("Prozessname für Spielzeit (optional)", process)
        options_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        options_row.append(options)
        choose_options = Gtk.Button(label="options.txt …")
        choose_options.connect("clicked", self._choose_file_for_entry, options, "options")
        options_row.append(choose_options)
        add_field("Minecraft-Instanzdatei (optional)", options_row)
        form.append(installed)

        def response(win: Gtk.Dialog, result: int) -> None:
            if result == Gtk.ResponseType.ACCEPT:
                updated_name = name.get_text().strip()
                if not updated_name:
                    self._dialog("Titel fehlt", "Bitte gib dem Spiel einen Namen.")
                    return
                game.name = updated_name
                game.category = category_names[category.get_selected()]
                game.target = target.get_text().strip()
                game.arguments = arguments.get_text().strip()
                game.working_directory = workdir.get_text().strip()
                game.process_name = process.get_text().strip()
                game.game_options_file = options.get_text().strip()
                game.installed = installed.get_active()
                game.launch_kind = ("uri" if "://" in game.target or game.target.startswith(("steam:", "heroic:", "lutris:"))
                                    else "file" if game.target.startswith(("/", "~/", "./")) else "command")
                if game.category.casefold() == "steam" and game.target.isdigit():
                    game.external_id = f"steam:{game.target}"
                    game.target = f"steam://rungameid/{game.target}"
                    game.launch_kind = "uri"
                self.store.save(self.games)
                self.render_library()
                self._set_status(f"{game.name} wurde aktualisiert.")
            win.destroy()
        dialog.connect("response", response)
        dialog.present()

    def _selected_game(self) -> Game | None:
        return self.filtered[self.selected_index] if self.filtered else None

    def _launch_selected(self, *_args: Any) -> None:
        game = self._selected_game()
        if not game:
            self._set_status("Wähle zuerst einen Titel aus.")
            return
        try:
            scale_status = apply_gui_scale(game, int(self.settings.get("minecraft_gui_scale", 0)))
            launch_game(game)
            if game.category.casefold() != "apps":
                self.sessions.start(game)
                if game.category.casefold() == "minecraft" and self.settings.get("borderless_minecraft"):
                    self.window_mode.start(game.process_name or "java")
                if self.window:
                    self.window.minimize()
            else:
                self._set_status(f"{game.name} wird gestartet.")
            if scale_status:
                self._set_status(scale_status)
        except Exception as error:
            self._dialog("Spiel konnte nicht gestartet werden", str(error))

    def _toggle_favorite(self, *_args: Any) -> None:
        game = self._selected_game()
        if not game:
            return
        game.favorite = not game.favorite
        self.store.save(self.games)
        self.render_library()
        self._set_status(f"{game.name}: {'Favorit' if game.favorite else 'kein Favorit'}.")

    def _remove_selected(self, *_args: Any) -> None:
        game = self._selected_game()
        if not game:
            return
        assert self.window
        dialog = Gtk.Dialog(title="Titel entfernen?", transient_for=self.window, modal=True)
        dialog.add_button("Abbrechen", Gtk.ResponseType.CANCEL)
        dialog.add_button("Entfernen", Gtk.ResponseType.ACCEPT)
        dialog.get_content_area().append(Gtk.Label(label=f"{game.name} wird aus der Hub-Bibliothek entfernt. Installierte Spieldateien bleiben unverändert.", wrap=True))

        def response(win: Gtk.Dialog, result: int) -> None:
            if result == Gtk.ResponseType.ACCEPT:
                self.games = [item for item in self.games if item.id != game.id]
                self.selected_index = max(0, self.selected_index - 1)
                self.store.save(self.games)
                self.render_library()
            win.destroy()
        dialog.connect("response", response)
        dialog.present()

    def _choose_artwork(self, *_args: Any) -> None:
        game = self._selected_game()
        if not game:
            return
        assert self.window
        chooser = Gtk.FileChooserNative.new("Coverbild auswählen", self.window, Gtk.FileChooserAction.OPEN, "Auswählen", "Abbrechen")
        images = Gtk.FileFilter()
        images.set_name("Bilder")
        for pattern in ("*.png", "*.jpg", "*.jpeg", "*.webp"):
            images.add_pattern(pattern)
        chooser.add_filter(images)
        chooser.connect("response", self._artwork_response, game.id)
        chooser.show()

    def _artwork_response(self, chooser: Gtk.FileChooserNative, response: int, game_id: str) -> None:
        file = chooser.get_file() if response == Gtk.ResponseType.ACCEPT else None
        path = Path(file.get_path()) if file and file.get_path() else None
        chooser.destroy()
        game = next((item for item in self.games if item.id == game_id), None)
        if path is None or game is None:
            return
        try:
            self.store.artwork_dir.mkdir(parents=True, exist_ok=True)
            destination = self.store.artwork_dir / f"{game.id}{path.suffix.lower()}"
            shutil.copy2(path, destination)
            game.artwork = str(destination)
            self.store.save(self.games)
            self.render_library()
            self._set_status(f"Cover für {game.name} lokal gespeichert.")
        except OSError as error:
            self._dialog("Cover konnte nicht gespeichert werden", str(error))

    def _open_theme_settings(self, *_args: Any) -> None:
        assert self.window
        dialog = Gtk.Dialog(title="Design & Lesbarkeit", transient_for=self.window, modal=True)
        dialog.set_default_size(620, 650)
        dialog.add_button("Abbrechen", Gtk.ResponseType.CANCEL)
        dialog.add_button("Speichern", Gtk.ResponseType.ACCEPT)
        content = dialog.get_content_area()
        form = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10)
        form.set_margin_top(18)
        form.set_margin_bottom(18)
        form.set_margin_start(20)
        form.set_margin_end(20)
        scroller = Gtk.ScrolledWindow()
        scroller.set_policy(Gtk.PolicyType.NEVER, Gtk.PolicyType.AUTOMATIC)
        scroller.set_child(form)
        content.append(scroller)

        def add_choice(label: str, options: list[tuple[str, str]], current: str) -> tuple[Gtk.DropDown, list[str]]:
            heading = Gtk.Label(label=label, xalign=0)
            heading.add_css_class("field-label")
            form.append(heading)
            dropdown = Gtk.DropDown.new_from_strings([name for name, _value in options])
            values = [value for _name, value in options]
            dropdown.set_selected(max(0, values.index(current) if current in values else 0))
            form.append(dropdown)
            return dropdown, values

        style, style_values = add_choice("Oberflächenstil", [("Liquid Glass", "liquid-glass"), ("Soft Studio", "soft-studio"), ("Arcade Pixel", "arcade-pixel")], self.settings["ui_style"])
        palette, palette_values = add_choice("Farbpalette", [("Material Nacht", "material-dark"), ("Porzellan Hell", "paper-light"), ("Mitternachtsblau", "midnight-blue"), ("Hoher Kontrast · Dunkel", "contrast-dark"), ("Hoher Kontrast · Hell", "contrast-light")], self.settings["palette"])
        atmosphere, atmosphere_values = add_choice("Atmosphäre", [("Keine", "none"), ("Cover-Licht", "cover-ambient"), ("Aurora", "aurora"), ("Glut", "ember")], self.settings["atmosphere"])
        density, density_values = add_choice("Informationsdichte", [("Komfortabel", "comfortable"), ("Kompakt", "compact")], self.settings["density"])
        scale_label = Gtk.Label(label="Minecraft GUI-Skalierung (nur ausgewählte options.txt)", xalign=0)
        scale_label.add_css_class("field-label")
        form.append(scale_label)
        minecraft_scale = Gtk.DropDown.new_from_strings(["Unverändert", "1", "2", "3", "4"])
        minecraft_scale.set_selected(int(self.settings.get("minecraft_gui_scale", 0)))
        form.append(minecraft_scale)
        borderless_minecraft = Gtk.CheckButton(label="Minecraft-Fenster unter X11 randlos über die Anzeige ziehen (experimentell)")
        borderless_minecraft.set_active(self.settings.get("borderless_minecraft", False))
        form.append(borderless_minecraft)
        borderless_note = Gtk.Label(label="Nur für neu gestartete Java-Fenster unter X11. Benötigt wmctrl, xprop und xrandr; unter Wayland nicht verfügbar. Rahmen und Fenstergröße werden beim Spielende bzw. Hub-Schließen wiederhergestellt.", wrap=True, xalign=0)
        borderless_note.add_css_class("muted")
        form.append(borderless_note)
        spotify_label = Gtk.Label(label="Spotify Client-ID (optional)", xalign=0)
        spotify_label.add_css_class("field-label")
        form.append(spotify_label)
        spotify_client_id = Gtk.Entry(text=self.settings.get("spotify_client_id", ""), placeholder_text="Spotify Developer Dashboard → App → Client ID")
        spotify_client_id.set_visibility(True)
        form.append(spotify_client_id)
        spotify_redirect = Gtk.Label(label=f"Redirect URI in Spotify registrieren: {REDIRECT_URI}", wrap=True, xalign=0)
        spotify_redirect.add_css_class("muted")
        form.append(spotify_redirect)
        auto_artwork = Gtk.CheckButton(label="Cover automatisch über Steam suchen (Spieltitel werden an Steam gesendet)")
        auto_artwork.set_active(self.settings.get("auto_download_artwork", False))
        form.append(auto_artwork)
        high_contrast = Gtk.CheckButton(label="Hoher Kontrast erzwingen · hat Vorrang vor Stil und Atmosphäre")
        high_contrast.set_active(self.settings["high_contrast"])
        reduce_motion = Gtk.CheckButton(label="Bewegung reduzieren")
        reduce_motion.set_active(self.settings["reduce_motion"])
        form.append(high_contrast)
        form.append(reduce_motion)
        info = Gtk.Label(label="Stil, Palette, Atmosphäre und Dichte sind getrennte Achsen. Einstellungen und Bibliothek werden lokal gespeichert.", wrap=True, xalign=0)
        info.add_css_class("muted")
        form.append(info)

        def response(win: Gtk.Dialog, result: int) -> None:
            if result == Gtk.ResponseType.ACCEPT:
                self.settings.update({
                    "ui_style": style_values[style.get_selected()],
                    "palette": palette_values[palette.get_selected()],
                    "atmosphere": atmosphere_values[atmosphere.get_selected()],
                    "density": density_values[density.get_selected()],
                    "minecraft_gui_scale": minecraft_scale.get_selected(),
                    "borderless_minecraft": borderless_minecraft.get_active(),
                    "spotify_client_id": spotify_client_id.get_text().strip(),
                    "auto_download_artwork": auto_artwork.get_active(),
                    "high_contrast": high_contrast.get_active(),
                    "reduce_motion": reduce_motion.get_active(),
                })
                self.store.save_settings(self.settings)
                self.spotify.set_client_id(self.settings["spotify_client_id"])
                self.apply_theme()
                self._schedule_artwork_search()
            win.destroy()
        dialog.connect("response", response)
        dialog.present()

    def apply_theme(self) -> None:
        assert self.window
        palette_name = "contrast-dark" if self.settings.get("high_contrast") else self.settings.get("palette", "material-dark")
        palette = PALETTES.get(palette_name, PALETTES["material-dark"])
        font, radius = STYLES.get(self.settings.get("ui_style", "liquid-glass"), STYLES["liquid-glass"])
        atmosphere = self.settings.get("atmosphere", "none")
        background = palette["canvas"]
        if palette_name not in {"contrast-dark", "contrast-light"}:
            if atmosphere == "aurora":
                background = f"linear-gradient(135deg, {palette['canvas']}, #263760 65%, {palette['canvas']})"
            elif atmosphere == "ember":
                background = f"linear-gradient(135deg, {palette['canvas']}, #4a2b24 65%, {palette['canvas']})"
            elif atmosphere == "cover-ambient":
                background = f"linear-gradient(135deg, {palette['accent']}22, {palette['canvas']} 58%, {palette['canvas']})"
        compact = self.settings.get("density") == "compact"
        gap = 10 if compact else 16
        if self.card_box:
            self.card_box.set_spacing(gap)
        card_width, card_height = (276, 278) if compact else (292, 294)
        css = f"""
        window {{ background: {background}; color: {palette['text']}; font-family: {font}; font-size: 14px; }}
        headerbar, .toolbar-surface, .carousel-frame, .surface {{ background-color: {palette['surface']}; color: {palette['text']}; border: 1px solid {palette['outline']}; border-radius: {radius}; }}
        headerbar {{ padding: 8px 14px; min-height: 68px; }}
        .brand-mark {{ min-width: 42px; min-height: 42px; padding: 2px; background-color: #4b3c6c; color: {palette['accent']}; border: 1px solid {palette['outline']}; border-radius: 12px; font-size: 17px; font-weight: 900; }}
        .brand-title {{ font-size: 19px; font-weight: 700; }}
        .clock {{ font-size: 15px; font-weight: 600; color: {palette['text']}; }}
        .toolbar-surface {{ padding: 2px; }}
        button {{ background: {palette['raised']}; color: {palette['text']}; border: 1px solid {palette['outline']}; border-radius: {radius}; padding: 9px 14px; min-height: 38px; }}
        button:hover, button:focus {{ border-color: {palette['accent']}; }}
        button.suggested-action {{ background: {palette['accent']}; color: #241a35; border-color: {palette['accent']}; font-weight: 700; }}
        .accent, .eyebrow {{ color: {palette['accent']}; }}
        button.game-card {{ padding: 8px; min-width: {card_width}px; min-height: {card_height}px; background: {palette['surface']}; border-radius: {radius}; }}
        button.game-card.selected {{ border: 3px solid {palette['accent']}; }}
        button.game-card:hover {{ border-color: {palette['accent']}; }}
        .cover-frame {{ background: {palette['raised']}; border-radius: {max(4, int(radius[:-2]) - 6)}px; }}
        .cover-fallback {{ background-image: linear-gradient(135deg, {palette['accent']}, {palette['raised']}); }}
        .cover-initials {{ color: {palette['text']}; font-size: 48px; font-weight: 800; }}
        .category-badge {{ background: {palette['surface']}; color: {palette['text']}; padding: 5px 8px; border-radius: 8px; font-size: 10px; }}
        .favorite-mark {{ color: {palette['accent']}; font-size: 20px; }}
        .hero-title {{ font-size: 34px; font-weight: 700; }}
        .tile-title {{ font-size: 16px; font-weight: 700; }}
        .tile-status, .muted {{ color: {palette['muted']}; }}
        .eyebrow {{ font-size: 11px; font-weight: 700; }}
        .field-label {{ font-weight: 700; color: {palette['text']}; margin-top: 4px; }}
        .empty-state {{ background: {palette['surface']}; border: 1px solid {palette['outline']}; border-radius: {radius}; padding: 28px; }}
        .status-line {{ background: {palette['surface']}; color: {palette['muted']}; border-radius: 10px; padding: 8px 12px; }}
        checkbutton {{ color: {palette['text']}; }}
        dropdown, entry {{ background: {palette['raised']}; color: {palette['text']}; border-color: {palette['outline']}; }}
        """
        if self._css_provider:
            Gtk.StyleContext.remove_provider_for_display(Gdk.Display.get_default(), self._css_provider)
        self._css_provider = Gtk.CssProvider()
        self._css_provider.load_from_data(css.encode("utf-8"))
        Gtk.StyleContext.add_provider_for_display(Gdk.Display.get_default(), self._css_provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self.window.add_css_class("high-contrast" if self.settings.get("high_contrast") else "standard-contrast")
        self.window.add_css_class("reduce-motion" if self.settings.get("reduce_motion") else "motion-ok")
        self._set_status("Design übernommen · Änderungen wirken sofort und bleiben lokal gespeichert.")


def main() -> int:
    app = GamingHubApplication()
    return app.run(sys.argv)


if __name__ == "__main__":
    raise SystemExit(main())
