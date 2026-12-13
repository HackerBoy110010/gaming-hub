from __future__ import annotations

import unittest

from gaming_hub.controller import (
    ABS_HAT0X,
    ABS_X,
    BTN_MODE,
    BTN_NORTH,
    BTN_SOUTH,
    EV_ABS,
    EV_KEY,
    ControllerEventMapper,
)


class ControllerEventMapperTests(unittest.TestCase):
    def test_standard_buttons_map_to_ui_actions_on_press_only(self) -> None:
        mapper = ControllerEventMapper()
        self.assertEqual(mapper.feed(1, EV_KEY, BTN_SOUTH, 1, now=1.0), ["activate"])
        self.assertEqual(mapper.feed(1, EV_KEY, BTN_SOUTH, 0, now=1.1), [])
        self.assertEqual(mapper.feed(1, EV_KEY, BTN_NORTH, 1, now=1.2), ["favorite"])
        self.assertEqual(mapper.feed(1, EV_KEY, BTN_MODE, 1, now=1.3), ["overlay"])

    def test_analog_axis_uses_deadzone_and_emits_only_on_direction_edge(self) -> None:
        mapper = ControllerEventMapper(deadzone=100)
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, 80, now=1.0), [])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, 150, now=1.1), ["right"])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, 220, now=1.2), [])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, 0, now=1.3), [])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, -200, now=1.4), ["left"])

    def test_hat_and_axis_duplicate_direction_is_debounced(self) -> None:
        mapper = ControllerEventMapper(deadzone=100)
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_HAT0X, -1, now=1.0), ["left"])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, -200, now=1.05), [])
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, -200, now=1.2), [])

    def test_axis_range_is_normalized_for_different_controller_values(self) -> None:
        mapper = ControllerEventMapper()
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, 240, now=1.0, axis_minmax=(0, 255)), ["right"])

    def test_different_devices_track_axis_edges_independently(self) -> None:
        mapper = ControllerEventMapper(deadzone=100)
        self.assertEqual(mapper.feed(1, EV_ABS, ABS_X, -200, now=1.0), ["left"])
        self.assertEqual(mapper.feed(2, EV_ABS, ABS_X, -200, now=1.2), ["left"])


if __name__ == "__main__":
    unittest.main()
