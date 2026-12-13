from __future__ import annotations

import tempfile
import unittest
from pathlib import Path

from gaming_hub.library import Game
from gaming_hub.sessions import SessionTracker, process_running


class SessionTests(unittest.TestCase):
    def test_linux_proc_scan_matches_process_name_and_start_time(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            process = root / "4242"
            process.mkdir()
            # /proc/<pid>/stat field 22 is starttime (index 19 after state field 3).
            fields = ["S"] + ["0"] * 18 + ["250"]
            (process / "stat").write_text(f"4242 (java with spaces) {' '.join(fields)}\n", encoding="ascii")
            (process / "comm").write_text("java\n", encoding="utf-8")
            (root / "stat").write_text("btime 1000\n", encoding="ascii")
            self.assertTrue(process_running("java", not_before=1002, proc_root=root, boot_time=1000, ticks_per_second=100))
            self.assertFalse(process_running("java", not_before=1003, proc_root=root, boot_time=1000, ticks_per_second=100))
            self.assertFalse(process_running("javaw", not_before=0, proc_root=root, boot_time=1000, ticks_per_second=100))

    def test_session_tracker_counts_fractional_ticks_and_saves_whole_library(self) -> None:
        saved = []
        statuses = []
        now_running = [False]
        all_games = [Game("Tracked", process_name="game"), Game("Other")]
        tracker = SessionTracker(lambda: saved.append([game.name for game in all_games]), statuses.append,
                                 process_check=lambda _name, _threshold: now_running[0])
        tracker.start(all_games[0])
        base = tracker.last_tick
        wall = tracker.launch_wall_time
        tracker.tick(now=base + 1.0, wall_time=wall)
        now_running[0] = True
        tracker.tick(now=base + 1.1, wall_time=wall + 0.1)
        tracker.tick(now=base + 2.7, wall_time=wall + 1.7)
        self.assertEqual(all_games[0].play_seconds, 1)
        now_running[0] = False
        tracker.tick(now=base + 3.1, wall_time=wall + 2.1)
        self.assertIsNone(tracker.game)
        self.assertEqual(saved[-1], ["Tracked", "Other"])
        self.assertIn("Sitzung beendet", statuses[-1])

    def test_minecraft_javaw_process_name_is_translated_for_linux(self) -> None:
        statuses = []
        tracker = SessionTracker(lambda: None, statuses.append, process_check=lambda name, _threshold: name == "java")
        tracker.start(Game("Minecraft", category="Minecraft", process_name="javaw"))
        self.assertEqual(tracker.process_name, "java")


if __name__ == "__main__":
    unittest.main()
