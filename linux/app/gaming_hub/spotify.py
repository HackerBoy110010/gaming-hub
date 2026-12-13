from __future__ import annotations

import base64
import hashlib
import json
import secrets
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import webbrowser
from dataclasses import dataclass
from http.server import BaseHTTPRequestHandler, HTTPServer
from typing import Any


REDIRECT_URI = "http://127.0.0.1:53682/callback/"
SCOPES = "user-read-currently-playing user-library-read user-library-modify"
TOKEN_ATTRIBUTES = {"application": "Gaming Hub", "service": "spotify-oauth"}


@dataclass(frozen=True)
class SpotifyTrack:
    id: str
    name: str
    artist: str
    album: str
    uri: str
    is_saved: bool


class SpotifyService:
    """Spotify PKCE client; refresh tokens are stored only in Secret Service."""

    def __init__(self, client_id: str, token_store: Any = None, request: Any = None) -> None:
        self.client_id = client_id.strip()
        self.token_store = token_store or SecretServiceTokenStore()
        self._request = request or _http_json
        self._token: dict[str, Any] | None = None
        self._token_loaded = False
        self._lock = threading.RLock()
        self._load_token()

    def _load_token(self) -> None:
        if self._token_loaded:
            return
        self._token_loaded = True
        if not self.client_id:
            self._token = None
            return
        try:
            saved = self.token_store.load()
            if (isinstance(saved, dict) and saved.get("client_id") == self.client_id
                    and isinstance(saved.get("refresh_token"), str)):
                self._token = saved
        except Exception:
            self._token = None

    def set_client_id(self, client_id: str) -> None:
        if client_id.strip() != self.client_id:
            self.client_id = client_id.strip()
            self._token = None
            self._token_loaded = False
            self._load_token()

    def is_authorized(self) -> bool:
        self._load_token()
        return bool(self.client_id and self._token and self._token.get("refresh_token"))

    def authorize(self, timeout: float = 180.0) -> None:
        if not self.client_id:
            raise RuntimeError("Trage zuerst die Spotify-Client-ID in den Gaming-Hub-Einstellungen ein.")
        verifier = secrets.token_urlsafe(64)
        challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode("ascii")).digest()).rstrip(b"=").decode("ascii")
        state = secrets.token_urlsafe(24)
        query = urllib.parse.urlencode({
            "client_id": self.client_id,
            "response_type": "code",
            "redirect_uri": REDIRECT_URI,
            "scope": SCOPES,
            "state": state,
            "code_challenge_method": "S256",
            "code_challenge": challenge,
        })
        callback = _OAuthCallbackServer(("127.0.0.1", 53682), _OAuthCallbackHandler)
        callback.state = state
        thread = threading.Thread(target=callback.serve_forever, daemon=True)
        thread.start()
        try:
            webbrowser.open(f"https://accounts.spotify.com/authorize?{query}")
            if not callback.result_ready.wait(timeout):
                raise TimeoutError("Spotify-Anmeldung abgelaufen. Bitte erneut versuchen.")
            result = callback.result
            if not result or result.get("error"):
                raise RuntimeError(f"Spotify-Anmeldung abgelehnt: {(result or {}).get('error', 'keine Antwort')}")
            if result.get("state") != state or not result.get("code"):
                raise RuntimeError("Spotify-Callback konnte nicht sicher bestätigt werden.")
            token = self._request("https://accounts.spotify.com/api/token", {
                "grant_type": "authorization_code",
                "client_id": self.client_id,
                "code": result["code"],
                "redirect_uri": REDIRECT_URI,
                "code_verifier": verifier,
            })
            self._accept_token(token)
        finally:
            callback.shutdown()
            callback.server_close()
            thread.join(timeout=2)

    def _accept_token(self, token: dict[str, Any]) -> None:
        access = token.get("access_token")
        refresh = token.get("refresh_token") or (self._token or {}).get("refresh_token")
        if not isinstance(access, str) or not isinstance(refresh, str):
            raise RuntimeError("Spotify hat kein gültiges OAuth-Token zurückgegeben.")
        saved = {
            "client_id": self.client_id,
            "access_token": access,
            "refresh_token": refresh,
            "expires_at": int(time.time()) + int(token.get("expires_in", 3600)),
        }
        self.token_store.save(saved)
        self._token = saved

    def disconnect(self) -> None:
        with self._lock:
            self.token_store.clear()
            self._token = None

    def current_track(self) -> SpotifyTrack | None:
        with self._lock:
            if not self._ensure_access_token():
                return None
            response = self._api("GET", "https://api.spotify.com/v1/me/player/currently-playing")
            item = response.get("item") if isinstance(response, dict) else None
            if not isinstance(item, dict) or item.get("type") != "track" or not item.get("id"):
                return None
            artists = item.get("artists") or []
            artist = ", ".join(str(row.get("name", "")) for row in artists if isinstance(row, dict))
            album = item.get("album") if isinstance(item.get("album"), dict) else {}
            track_id = str(item["id"])
            saved = self._api("GET", f"https://api.spotify.com/v1/me/tracks/contains?ids={urllib.parse.quote(track_id)}")
            is_saved = bool(saved[0]) if isinstance(saved, list) and saved else False
            return SpotifyTrack(track_id, str(item.get("name", "")), artist, str(album.get("name", "")),
                                str(item.get("uri", "")), is_saved)

    def save_track(self, track_id: str) -> None:
        if not track_id or not track_id.isalnum():
            raise ValueError("Ungültige Spotify-Track-ID.")
        with self._lock:
            if not self._ensure_access_token():
                raise RuntimeError("Bitte zuerst Spotify verbinden.")
            url = f"https://api.spotify.com/v1/me/tracks?ids={urllib.parse.quote(track_id)}"
            self._api("PUT", url)

    def _ensure_access_token(self) -> bool:
        if not self._token:
            self._load_token()
        if not self._token or not self._token.get("refresh_token"):
            return False
        if int(self._token.get("expires_at", 0)) <= int(time.time()) + 60:
            token = self._request("https://accounts.spotify.com/api/token", {
                "grant_type": "refresh_token",
                "client_id": self.client_id,
                "refresh_token": self._token["refresh_token"],
            })
            self._accept_token(token)
        return bool(self._token and self._token.get("access_token"))

    def _api(self, method: str, url: str) -> Any:
        assert self._token
        try:
            return self._request(url, None, method=method, access_token=self._token["access_token"])
        except SpotifyUnauthorized:
            self._token["expires_at"] = 0
            if not self._ensure_access_token():
                raise RuntimeError("Spotify-Sitzung abgelaufen; bitte erneut verbinden.")
            return self._request(url, None, method=method, access_token=self._token["access_token"])


class SecretServiceTokenStore:
    """Keep Spotify credentials in the desktop's Secret Service/keyring, never a file."""

    def load(self) -> dict[str, Any] | None:
        collection = self._collection()
        items = collection.search_items(TOKEN_ATTRIBUTES)
        if not items:
            return None
        return json.loads(items[0].get_secret().decode("utf-8"))

    def save(self, token: dict[str, Any]) -> None:
        collection = self._collection()
        collection.create_item("Gaming Hub Spotify OAuth", TOKEN_ATTRIBUTES,
                               json.dumps(token, separators=(",", ":")).encode("utf-8"), replace=True)

    def clear(self) -> None:
        for item in self._collection().search_items(TOKEN_ATTRIBUTES):
            item.delete()

    @staticmethod
    def _collection() -> Any:
        try:
            import secretstorage
            connection = secretstorage.dbus_init()
            collection = secretstorage.get_default_collection(connection)
            if collection.is_locked():
                collection.unlock()
            return collection
        except Exception as error:
            raise RuntimeError("Kein Secret-Service-Schlüsselbund verfügbar. Installiere/aktiviere einen Desktop-Schlüsselbund (z. B. KWallet oder GNOME Keyring) und python-secretstorage.") from error


class SpotifyUnauthorized(Exception):
    pass


def _http_json(
    url: str,
    form: dict[str, str] | None = None,
    *,
    method: str | None = None,
    access_token: str | None = None,
) -> Any:
    headers = {"Accept": "application/json", "User-Agent": "GamingHub-Linux"}
    body = None
    if form is not None:
        headers["Content-Type"] = "application/x-www-form-urlencoded"
        body = urllib.parse.urlencode(form).encode("utf-8")
    if access_token:
        headers["Authorization"] = f"Bearer {access_token}"
    request = urllib.request.Request(url, data=body, headers=headers, method=method or ("POST" if body else "GET"))
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            raw = response.read(2_000_000)
            return json.loads(raw) if raw else None
    except urllib.error.HTTPError as error:
        if error.code == 401:
            raise SpotifyUnauthorized from error
        message = error.read(1024).decode("utf-8", errors="replace")
        raise RuntimeError(f"Spotify API antwortet mit HTTP {error.code}: {message}") from error
    except (urllib.error.URLError, TimeoutError) as error:
        raise RuntimeError(f"Spotify ist nicht erreichbar: {error}") from error


class _OAuthCallbackServer(HTTPServer):
    def __init__(self, address: tuple[str, int], handler: type[BaseHTTPRequestHandler]) -> None:
        super().__init__(address, handler)
        self.state = ""
        self.result: dict[str, str] | None = None
        self.result_ready = threading.Event()


class _OAuthCallbackHandler(BaseHTTPRequestHandler):
    server: _OAuthCallbackServer

    def do_GET(self) -> None:
        parsed = urllib.parse.urlparse(self.path)
        query = urllib.parse.parse_qs(parsed.query)
        if parsed.path != "/callback/":
            self.send_error(404)
            return
        self.server.result = {key: values[0] for key, values in query.items() if values}
        self.server.result_ready.set()
        message = b"<html><body><h2>Gaming Hub</h2><p>Spotify-Anmeldung abgeschlossen. Dieses Fenster kann geschlossen werden.</p></body></html>"
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(message)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(message)

    def log_message(self, _format: str, *_args: Any) -> None:
        return
