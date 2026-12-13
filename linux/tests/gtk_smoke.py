from __future__ import annotations

import os

import gi

gi.require_version("Gtk", "4.0")
from gi.repository import Gio, GLib, Gtk  # noqa: E402

from gaming_hub.app import GamingHubApplication


app = GamingHubApplication()
assert app.get_flags() & Gio.ApplicationFlags.NON_UNIQUE, "GTK app must not require session-bus single-instance registration"
smoke_errors: list[str] = []


def descendants(widget: Gtk.Widget):
    yield widget
    child = widget.get_first_child()
    while child is not None:
        yield from descendants(child)
        child = child.get_next_sibling()


def verify_add_game_flow() -> bool:
    try:
        assert app.window is not None and app.window.get_visible(), "main window was not presented"
        assert app.window.get_mapped(), "main window was not mapped by the display/compositor"
        assert app.add_game_button is not None, "visible add-game action was not created"
        app.add_game_button.emit("clicked")
        dialog = app.active_add_dialog
        assert dialog is not None and dialog.get_visible(), "add-game dialog did not open from its button"
        fields = [widget for widget in descendants(dialog) if isinstance(widget, Gtk.Entry)]
        name = next(field for field in fields if field.get_placeholder_text() == "Titelname")
        target = next(field for field in fields if field.get_placeholder_text() == "Steam-App-ID, Befehl, Pfad oder Launcher-Link")
        name.set_text("Gaming Hub GTK smoke test")
        target.set_text("/bin/true")
        dialog.response(Gtk.ResponseType.ACCEPT)
        assert any(game.name == "Gaming Hub GTK smoke test" for game in app.games), "dialog Save did not add the game"
        assert app.store.library_path.is_file(), "saved game was not persisted"
    except Exception as error:
        smoke_errors.append(f"{type(error).__name__}: {error}")
    app.quit()
    return GLib.SOURCE_REMOVE


def on_activate(_application: GamingHubApplication) -> None:
    GLib.timeout_add(300, verify_add_game_flow)


app.connect("activate", on_activate)
exit_code = app.run([os.path.basename(__file__)])
if smoke_errors:
    raise AssertionError("GTK add-game smoke test failed: " + "; ".join(smoke_errors))
raise SystemExit(exit_code)
