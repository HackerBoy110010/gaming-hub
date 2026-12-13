from __future__ import annotations

import unittest

from gaming_hub.window_mode import parse_primary_monitor, parse_wmctrl_windows


class WindowModeTests(unittest.TestCase):
    def test_wmctrl_listing_parses_pid_and_geometry(self) -> None:
        result = parse_wmctrl_windows(
            "0x04600007  0  1234  100  120  800  600  hostname Minecraft\n"
            "malformed window row\n"
        )
        self.assertEqual(len(result), 1)
        self.assertEqual((result[0].window_id, result[0].process_id), ("0x04600007", 1234))
        self.assertEqual((result[0].x, result[0].y, result[0].width, result[0].height), (100, 120, 800, 600))

    def test_monitor_parser_prefers_primary_and_handles_negative_offsets(self) -> None:
        output = """
        HDMI-0 connected 2560x1440+0+0 (normal)
        DP-1 connected primary 1920x1080-1920+0 (normal)
        eDP-1 disconnected
        """
        self.assertEqual(parse_primary_monitor(output), (1920, 1080, -1920, 0))

    def test_monitor_parser_handles_missing_monitor(self) -> None:
        self.assertIsNone(parse_primary_monitor("HDMI-1 disconnected\n"))


if __name__ == "__main__":
    unittest.main()
