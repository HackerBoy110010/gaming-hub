from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from gaming_hub.artwork import ArtworkService
from gaming_hub.library import Game


class ArtworkTests(unittest.TestCase):
    def test_known_steam_id_downloads_valid_image_and_caches_locally(self) -> None:
        calls = []
        def binary_get(url):
            calls.append(url)
            return b"\xff\xd8\xff" + b"image"
        with tempfile.TemporaryDirectory() as temporary:
            game = Game("Steam Game", external_id="steam:42")
            service = ArtworkService(json_get=lambda _url: self.fail("known Steam ID must not search"), binary_get=binary_get)
            count = service.download_missing([game], Path(temporary))
            self.assertEqual(count, 1)
            self.assertEqual(Path(game.artwork).read_bytes(), b"\xff\xd8\xffimage")
            self.assertEqual(calls, ["https://cdn.akamai.steamstatic.com/steam/apps/42/header.jpg"])

    def test_name_lookup_requires_exact_match_and_rejects_non_jpeg(self) -> None:
        queries = []
        service = ArtworkService(
            json_get=lambda url: queries.append(url) or {"items": [{"id": 2, "name": "The Example"}, {"id": 1, "name": "Example"}]},
            binary_get=lambda _url: b"not an image",
        )
        with tempfile.TemporaryDirectory() as temporary:
            game = Game("Example")
            self.assertEqual(service.download_missing([game], Path(temporary)), 0)
            self.assertEqual(game.artwork, "")
            cache = json.loads((Path(temporary) / "artwork-lookup-cache.json").read_text(encoding="utf-8"))
            self.assertEqual(cache["example"]["app_id"], 1)
            self.assertEqual(len(queries), 1)

    def test_negative_search_result_is_cached(self) -> None:
        calls = []
        with tempfile.TemporaryDirectory() as temporary:
            service = ArtworkService(json_get=lambda _url: calls.append(1) or {"items": []}, binary_get=lambda _url: b"")
            game = Game("Not on Steam")
            service.download_missing([game], Path(temporary))
            service.download_missing([game], Path(temporary))
            self.assertEqual(len(calls), 1)


if __name__ == "__main__":
    unittest.main()
