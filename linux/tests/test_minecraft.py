from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

from gaming_hub.library import Game
from gaming_hub.minecraft import apply_gui_scale


class MinecraftOptionsTests(unittest.TestCase):
    def test_changes_only_explicit_options_file_and_keeps_first_backup(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            options = Path(temporary) / "options.txt"
            options.write_bytes(b"fullscreen:false\r\nguiScale:0\r\nlang:en_us\r\n")
            game = Game("Minecraft", category="Minecraft", game_options_file=str(options))
            result = apply_gui_scale(game, 3, is_running=lambda _name: False)
            self.assertIn("GUI-Stufe 3 gesetzt", result or "")
            self.assertEqual(options.read_bytes(), b"fullscreen:false\r\nguiScale:3\r\nlang:en_us\r\n")
            backup = options.with_name("options.txt.gaminghub.bak")
            self.assertEqual(backup.read_bytes(), b"fullscreen:false\r\nguiScale:0\r\nlang:en_us\r\n")
            options.write_text("guiScale:4\n", encoding="utf-8")
            apply_gui_scale(game, 2, is_running=lambda _name: False)
            self.assertEqual(backup.read_bytes(), b"fullscreen:false\r\nguiScale:0\r\nlang:en_us\r\n")

    def test_refuses_to_change_when_game_is_running(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            options = Path(temporary) / "options.txt"
            options.write_text("guiScale:1\n", encoding="utf-8")
            game = Game("Minecraft", category="Minecraft", game_options_file=str(options))
            result = apply_gui_scale(game, 4, is_running=lambda process: process == "java")
            self.assertIn("läuft noch", result or "")
            self.assertEqual(options.read_text(encoding="utf-8"), "guiScale:1\n")
            self.assertFalse(options.with_name("options.txt.gaminghub.bak").exists())

    def test_rejects_unselected_or_non_options_file(self) -> None:
        game = Game("Minecraft", category="Minecraft", game_options_file="/tmp/not-options.cfg")
        result = apply_gui_scale(game, 4, is_running=lambda _name: False)
        self.assertIn("muss options.txt heißen", result or "")
        self.assertIsNone(apply_gui_scale(game, 0, is_running=lambda _name: False))


if __name__ == "__main__":
    unittest.main()
