from __future__ import annotations

import os

import gi

gi.require_version("Gtk", "4.0")
from gi.repository import GLib  # noqa: E402

from gaming_hub.app import GamingHubApplication


app = GamingHubApplication()


def quit_after_start(_application: GamingHubApplication) -> None:
    def quit_app() -> bool:
        app.quit()
        return GLib.SOURCE_REMOVE
    GLib.timeout_add(400, quit_app)


app.connect("activate", quit_after_start)
raise SystemExit(app.run([os.path.basename(__file__)]))
