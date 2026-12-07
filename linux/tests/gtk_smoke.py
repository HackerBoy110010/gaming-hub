from __future__ import annotations

import os

import gi

gi.require_version("Gtk", "4.0")
from gi.repository import Gio, GLib  # noqa: E402

from gaming_hub.app import GamingHubApplication


app = GamingHubApplication()
assert app.get_flags() & Gio.ApplicationFlags.NON_UNIQUE, "GTK app must not require session-bus single-instance registration"


def quit_after_start(_application: GamingHubApplication) -> None:
    def quit_app() -> bool:
        app.quit()
        return GLib.SOURCE_REMOVE
    GLib.timeout_add(400, quit_app)


app.connect("activate", quit_after_start)
raise SystemExit(app.run([os.path.basename(__file__)]))
