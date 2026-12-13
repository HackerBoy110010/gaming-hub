from __future__ import annotations

import os
import shutil
import stat
import tempfile
from pathlib import Path
from typing import Callable

from .library import Game
from .sessions import process_running


def apply_gui_scale(
    game: Game,
    scale: int,
    *,
    is_running: Callable[[str], bool] | None = None,
) -> str | None:
    """Safely change only an explicitly selected Minecraft options.txt file."""
    if game.category.casefold() != "minecraft" or scale not in range(1, 5):
        return None
    if not game.game_options_file.strip():
        return "Keine Minecraft-options.txt ausgewählt; GUI-Stufe wurde nicht geändert."
    path = Path(game.game_options_file).expanduser()
    if path.name.casefold() != "options.txt":
        return "Die ausgewählte Minecraft-Konfigurationsdatei muss options.txt heißen."
    if not path.is_file():
        return f"Minecraft-options.txt nicht gefunden: {path}"
    process = game.process_name.strip() or "java"
    if process.casefold() == "javaw":
        process = "java"
    running = is_running or (lambda name: process_running(name))
    if running(process):
        return "Minecraft läuft noch. GUI-Stufe wurde nicht geändert; schließe das Spiel vollständig und starte es danach aus dem Hub."

    backup = path.with_name(path.name + ".gaminghub.bak")
    temporary = ""
    try:
        if not backup.exists():
            shutil.copy2(path, backup)
        original_mode = stat.S_IMODE(path.stat().st_mode)
        text = path.read_bytes().decode("utf-8")
        lines = text.splitlines()
        index = next((i for i, line in enumerate(lines) if line.startswith("guiScale:")), None)
        new_line = f"guiScale:{scale}"
        if index is None:
            lines.append(new_line)
        else:
            lines[index] = new_line
        newline = "\r\n" if "\r\n" in text else "\n"
        content = newline.join(lines) + (newline if text.endswith(("\n", "\r")) else "")
        fd, temporary = tempfile.mkstemp(prefix=".gaminghub-options-", dir=path.parent)
        with os.fdopen(fd, "w", encoding="utf-8", newline="") as output:
            output.write(content)
            output.flush()
            os.fsync(output.fileno())
        os.chmod(temporary, original_mode)
        os.replace(temporary, path)
        temporary = ""
        return f"Minecraft-GUI-Stufe {scale} gesetzt; Sicherung: {backup.name}."
    except (OSError, UnicodeError) as error:
        return f"Minecraft-GUI-Skalierung konnte nicht geändert werden: {error}"
    finally:
        if temporary:
            try:
                os.unlink(temporary)
            except OSError:
                pass
