from __future__ import annotations

import unittest

from gaming_hub.spotify import SpotifyService


class MemoryTokenStore:
    def __init__(self) -> None:
        self.value = None

    def load(self):
        return self.value

    def save(self, value):
        self.value = dict(value)

    def clear(self):
        self.value = None


class SpotifyTests(unittest.TestCase):
    def test_current_track_checks_saved_state_and_save_uses_user_library_endpoint(self) -> None:
        store = MemoryTokenStore()
        calls = []

        def request(url, form=None, **kwargs):
            calls.append((url, form, kwargs))
            if url.endswith("/currently-playing"):
                return {"item": {"type": "track", "id": "Abc123xyz", "name": "Example", "uri": "spotify:track:Abc123xyz",
                                 "artists": [{"name": "Artist"}], "album": {"name": "Album"}}}
            if "/tracks/contains?" in url:
                return [False]
            return {}

        service = SpotifyService("client-id", token_store=store, request=request)
        service._accept_token({"access_token": "access", "refresh_token": "refresh", "expires_in": 3600})
        track = service.current_track()
        self.assertEqual(track.name, "Example")
        self.assertEqual(track.artist, "Artist")
        self.assertFalse(track.is_saved)
        service.save_track(track.id)
        self.assertTrue(any(call[2].get("method") == "PUT" and "/me/tracks?ids=Abc123xyz" in call[0] for call in calls))
        self.assertEqual(store.value["refresh_token"], "refresh")

    def test_unauthorized_request_refreshes_access_token(self) -> None:
        store = MemoryTokenStore()
        calls = []
        def request(url, form=None, **kwargs):
            calls.append((url, form, kwargs))
            if form and form.get("grant_type") == "refresh_token":
                return {"access_token": "fresh", "expires_in": 3600}
            if kwargs.get("access_token") == "old":
                from gaming_hub.spotify import SpotifyUnauthorized
                raise SpotifyUnauthorized
            if url.endswith("/currently-playing"):
                return None
            return []

        service = SpotifyService("client-id", token_store=store, request=request)
        service._accept_token({"access_token": "old", "refresh_token": "refresh", "expires_in": 3600})
        service._token["expires_at"] = 0
        self.assertIsNone(service.current_track())
        self.assertEqual(service._token["access_token"], "fresh")


if __name__ == "__main__":
    unittest.main()
