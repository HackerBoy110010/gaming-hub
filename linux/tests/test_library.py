from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path

from gaming_hub.library import (
    Game,
    LibraryStore,
    import_title_list,
    merge_installed,
    scan_heroic,
    scan_lutris,
    scan_steam,
    launch_game,
)


class LibraryTests(unittest.TestCase):
    def test_json_title_import_skips_duplicates_and_existing_titles(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "owned.json"
            path.write_text(json.dumps(["Game One", "game one", {"name": "Game Two"}, ""]), encoding="utf-8")
            result = import_title_list(path, "Steam", [Game("Game Two", category="Steam")])
            self.assertEqual([game.name for game in result], ["Game One"])
            self.assertFalse(result[0].installed)

    def test_text_title_import_preserves_commas_in_game_names(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "owned.txt"
            path.write_text("Game, The Second\nAnother Game\n", encoding="utf-8")
            result = import_title_list(path, "Spiele")
            self.assertEqual([game.name for game in result], ["Game, The Second", "Another Game"])

    def test_csv_title_import_uses_name_column(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "owned.csv"
            path.write_text("appid,name\n42,Example Game\n43,Another Game\n", encoding="utf-8")
            result = import_title_list(path, "Spiele")
            self.assertEqual([game.name for game in result], ["Example Game", "Another Game"])

    def test_loads_windows_wpf_library_schema(self) -> None:
        game = Game.from_dict({
            "Id": "windows-id", "Name": "Windows Import", "Category": "Steam",
            "LaunchKind": "Uri", "Target": "steam://rungameid/321", "ExternalId": "steam:321",
            "ArtworkPath": "/copied/artwork.png", "IsInstalled": False, "IsFavorite": True,
            "ProcessName": "javaw", "GameOptionsFile": "/instance/options.txt", "PlaySeconds": 180,
        })
        self.assertEqual(game.id, "windows-id")
        self.assertEqual(game.launch_kind, "uri")
        self.assertFalse(game.installed)
        self.assertTrue(game.favorite)
        self.assertEqual(game.process_name, "javaw")
        self.assertEqual(game.game_options_file, "/instance/options.txt")
        self.assertEqual(game.play_seconds, 180)

    def test_invalid_theme_settings_fall_back_to_safe_defaults(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            store = LibraryStore(Path(temporary) / "data", Path(temporary) / "config")
            store.config_dir.mkdir(parents=True)
            store.settings_path.write_text(json.dumps({"ui_style": "made-up", "palette": "bad", "high_contrast": "false"}), encoding="utf-8")
            settings = store.load_settings()
            self.assertEqual(settings["ui_style"], "liquid-glass")
            self.assertEqual(settings["palette"], "material-dark")
            self.assertFalse(settings["high_contrast"])
            self.assertEqual(settings["minecraft_gui_scale"], 0)

    def test_minecraft_scale_settings_accept_only_zero_through_four(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            store = LibraryStore(Path(temporary) / "data", Path(temporary) / "config")
            store.config_dir.mkdir(parents=True)
            store.settings_path.write_text(json.dumps({"minecraft_gui_scale": 3}), encoding="utf-8")
            self.assertEqual(store.load_settings()["minecraft_gui_scale"], 3)
            store.settings_path.write_text(json.dumps({"minecraft_gui_scale": 8}), encoding="utf-8")
            self.assertEqual(store.load_settings()["minecraft_gui_scale"], 0)

    def test_store_round_trip(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            store = LibraryStore(Path(temporary) / "data", Path(temporary) / "config")
            source = [Game("A Game", category="Steam", target="steam://rungameid/123", launch_kind="uri", installed=True)]
            store.save(source)
            loaded = store.load()
            self.assertEqual(len(loaded), 1)
            self.assertEqual(loaded[0].external_id, "")
            self.assertEqual(loaded[0].target, "steam://rungameid/123")

    def test_store_loads_windows_cased_json_properties(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            store = LibraryStore(Path(temporary) / "data", Path(temporary) / "config")
            store.data_dir.mkdir(parents=True)
            store.library_path.write_text(json.dumps([{"Name": "Windows Game", "Category": "Steam", "IsInstalled": False}]), encoding="utf-8")
            games = store.load()
            self.assertEqual(len(games), 1)
            self.assertEqual(games[0].name, "Windows Game")
            self.assertFalse(games[0].installed)

    def test_steam_scan_follows_additional_library(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            home = Path(temporary)
            steam = home / ".local/share/Steam"
            extra = home / "Games/SteamLibrary"
            (steam / "steamapps").mkdir(parents=True)
            (extra / "steamapps").mkdir(parents=True)
            (steam / "steamapps/libraryfolders.vdf").write_text(
                '"libraryfolders" { "0" { "path" "/fake" } "1" { "path" "' + str(extra) + '" } }',
                encoding="utf-8",
            )
            (extra / "steamapps/appmanifest_123.acf").write_text(
                '"AppState" { "appid" "123" "name" "Example Steam Game" }', encoding="utf-8"
            )
            result = scan_steam(home)
            self.assertEqual(len(result), 1)
            self.assertEqual(result[0].name, "Example Steam Game")
            self.assertEqual(result[0].target, "steam://rungameid/123")

    def test_heroic_and_lutris_scans_are_local(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            home = Path(temporary)
            heroic_dir = home / ".config/heroic/legendaryConfig"
            heroic_dir.mkdir(parents=True)
            (heroic_dir / "installed.json").write_text(json.dumps({
                "heroic-app": {"app_name": "heroic-app", "title": "Heroic Example", "install_path": ""}
            }), encoding="utf-8")
            lutris_dir = home / ".local/share/lutris/games"
            lutris_dir.mkdir(parents=True)
            (lutris_dir / "lutris-example.yml").write_text('name: "Lutris Example"\ngame:\n  exe: /tmp/game\n', encoding="utf-8")
            heroic = scan_heroic(home)
            lutris = scan_lutris(home)
            self.assertEqual(heroic[0].category, "Heroic")
            self.assertIn("heroic://launch/heroic-app", heroic[0].target)
            self.assertEqual(lutris[0].name, "Lutris Example")

    def test_steam_flatpak_library_scan(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            home = Path(temporary)
            steam = home / ".var/app/com.valvesoftware.Steam/.local/share/Steam"
            (steam / "steamapps").mkdir(parents=True)
            (steam / "steamapps/appmanifest_987.acf").write_text(
                '"AppState" { "appid" "987" "name" "Flatpak Steam Game" }', encoding="utf-8"
            )
            result = scan_steam(home)
            self.assertEqual([game.name for game in result], ["Flatpak Steam Game"])

    def test_steam_launch_uses_native_applaunch_without_shell(self) -> None:
        calls = []
        game = Game("Steam Game", category="Steam", launch_kind="uri", target="steam://rungameid/123", external_id="steam:123")
        launch_game(game, which=lambda command: "/usr/bin/steam" if command == "steam" else None,
                    popen=lambda command, **kwargs: calls.append((command, kwargs)))
        self.assertEqual(calls[0][0], ["/usr/bin/steam", "-applaunch", "123"])
        self.assertTrue(calls[0][1]["start_new_session"])

    def test_steam_flatpak_fallback(self) -> None:
        calls = []
        game = Game("Steam Game", category="Steam", target="steam://rungameid/123", external_id="steam:123")
        launch_game(game, which=lambda command: "/usr/bin/flatpak" if command == "flatpak" else None,
                    popen=lambda command, **kwargs: calls.append(command))
        self.assertEqual(calls[0], ["/usr/bin/flatpak", "run", "com.valvesoftware.Steam", "-applaunch", "123"])

    def test_windows_exe_uses_wine_when_available(self) -> None:
        import shutil
        with tempfile.TemporaryDirectory() as temporary:
            executable = Path(temporary) / "game.exe"
            executable.write_text("placeholder", encoding="utf-8")
            calls = []
            wine = shutil.which("python3")
            game = Game("Wine Game", target=str(executable), launch_kind="file")
            launch_game(game, which=lambda command: wine if command == "wine" else None,
                        popen=lambda command, **kwargs: calls.append(command))
            self.assertEqual(calls[0], [wine, str(executable)])

    def test_launcher_uri_fallback_and_uninstalled_guard(self) -> None:
        opened = []
        game = Game("Heroic Game", category="Heroic", target="heroic://launch/example", external_id="heroic:example")
        launch_game(game, which=lambda _command: None, uri_launcher=lambda uri: opened.append(uri) or True)
        self.assertEqual(opened, ["heroic://launch/example"])
        game.installed = False
        with self.assertRaisesRegex(RuntimeError, "nicht installiert"):
            launch_game(game, uri_launcher=lambda _uri: True)

    def test_generic_launch_uses_argument_list_and_working_directory(self) -> None:
        with tempfile.TemporaryDirectory() as temporary:
            executable = Path(temporary) / "game"
            executable.write_text("#!/bin/sh\\n", encoding="utf-8")
            executable.chmod(0o755)
            calls = []
            game = Game("Custom Game", target=str(executable), launch_kind="file", arguments="--fullscreen 'save slot'",
                        working_directory=temporary)
            launch_game(game, popen=lambda command, **kwargs: calls.append((command, kwargs)))
            self.assertEqual(calls[0][0], [str(executable), "--fullscreen", "save slot"])
            self.assertEqual(calls[0][1]["cwd"], temporary)

    def test_installed_scan_links_owned_name_entry_without_duplicates(self) -> None:
        owned = Game("My Game", category="Steam", installed=False, external_id="owned-list:steam:my game")
        installed = Game("My Game", category="Steam", target="steam://rungameid/77", launch_kind="uri", external_id="steam:77")
        result, added = merge_installed([owned], [installed])
        self.assertEqual(added, 0)
        self.assertEqual(len(result), 1)
        self.assertTrue(result[0].installed)
        self.assertEqual(result[0].external_id, "steam:77")


if __name__ == "__main__":
    unittest.main()
