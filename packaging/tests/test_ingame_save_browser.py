import unittest
import hashlib
import json
import re
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]


class IngameSaveBrowserTests(unittest.TestCase):
    def test_ra2_uses_fullscreen_save_browser_with_command_skin(self):
        mod = (ROOT / "mods/ra2/mod.yaml").read_text()
        layout = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        self.assertIn("ra2|chrome/gamesave-browser.yaml", mod)
        self.assertNotIn("common|chrome/gamesave-browser.yaml", mod)
        self.assertIn("ColorBlock@ARCHIVE_SURFACE:", layout)
        self.assertEqual(layout.count("CoverToFit:"), 2)
        self.assertRegex(layout, r"Image@DETAIL_BATTLEFIELD:\n(?:\s+[^\n]+\n){2}\s+CoverToFit: true")
        self.assertRegex(layout, r"Image@BATTLEFIELD:\n(?:\s+[^\n]+\n){2}\s+CoverToFit: true")
        self.assertIn("Image@TITLE_ACCENT:", layout)
        self.assertIn("ScrollBar: Hidden", layout)
        self.assertNotIn("EnableContentDragging: true", layout)
        for widget in ("PREVIOUS_PAGE", "NEXT_PAGE", "PAGE_NUMBER"):
            self.assertIn("@" + widget + ":", layout)
        self.assertIn("Logic: GameSaveBrowserLogic", layout)
        for widget in ("GAME_LIST", "NEW_TEMPLATE", "GAME_TEMPLATE", "SAVE_TEXTFIELD",
                       "SAVE_BUTTON", "LOAD_BUTTON", "CANCEL_BUTTON", "RENAME_BUTTON",
                       "DELETE_BUTTON", "DELETE_ALL_BUTTON"):
            self.assertIn("@" + widget + ":", layout)

    def test_share_selected_save_is_wired_for_both_android_editions(self):
        layout = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        self.assertIn("LobbyPosterButton@SHARE_BUTTON:", layout)
        for language in ("", "zh-CN/"):
            strings = (ROOT / f"mods/ra2/fluent/{language}chrome.ftl").read_text()
            for key in ("button-gamesave-share", "notification-save-share-failed"):
                self.assertEqual(strings.count(key + " = "), 1)
        host = (ROOT / "android/OpenRA.Android/AndroidOpenRaHost.cs").read_text()
        self.assertIn("GameSaveBrowserLogic.PresentSaveShare = nativeActivity.ShareGameSaveAsync", host)

    def test_open_gallery_reflows_on_viewport_safe_area_and_native_point_changes(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        tick = source.split("public override void Tick()", 1)[1].split("void LayoutArchive()", 1)[0]
        for change in ("size != archiveSize", "snapshot.SafeBounds != archiveSafe",
                       "snapshot.NativePointSize != archivePoints"):
            self.assertIn(change, tick)
        self.assertIn("LayoutArchive();", tick)
        self.assertNotIn("LoadGames(", tick)
        self.assertIn("row.Bounds = new WidgetBounds(", source)
        self.assertIn("archivePageItems.Contains(item)", source)

    def test_first_save_is_listed_without_preexisting_save_directory(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        self.assertIn("refreshGames();", source)
        self.assertIn("SaveDirectory.List(baseSavePath, out var failed)", source)
        self.assertIn("SaveDirectory.EmptyMessage(baseSavePath, failed)", source)
        self.assertIn("Select(isSavePanel ? null : games.FirstOrDefault(MatchesSaveSearch))", source)

    def test_load_menu_opens_without_local_slots_and_preserves_session_guards(self):
        logic = ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic"
        source = (logic / "Ingame/IngameMenuLogic.cs").read_text()
        load = source.split("void CreateLoadGameButton()", 1)[1].split("void CreateSaveGameButton()", 1)[0]
        self.assertIn("!world.LobbyInfo.GlobalSettings.GameSavesEnabled || world.IsReplay", load)
        self.assertIn("button.IsDisabled = () => leaving;", load)
        self.assertIn('Ui.OpenWindow("GAMESAVE_BROWSER_PANEL"', load)
        browser = (logic / "GameSaveBrowserLogic.cs").read_text()
        self.assertIn("Busy || searching || selectedSave == null", browser)
        self.assertIn('Order.FromTargetString("LoadGameSave", key, true)', browser)
        self.assertIn("SaveDirectory.Resolve(baseSavePath, key, true)", browser)
        self.assertIn("Game.RunTime >= loadDeadline", browser)
        self.assertIn("ReferenceEquals(Game.ActiveOrderManager, manager)", browser)
        self.assertIn("AbortLocalLoad(manager);", browser)

    def test_load_validates_before_replacing_the_session(self):
        game = (ROOT / "engine/OpenRA.Game/Game.cs").read_text()
        body = game.split("void CreateAndStartLocalServer(", 1)[1].split("void LobbyReady()", 1)[0]
        start = body.index("CreateLocalServer(")
        self.assertLess(body.index("new GameSave(SaveDirectory.Resolve("), start)
        self.assertLess(body.index("preparedMap.WithSavedRules("), start)
        self.assertRegex(body, r"if \(prepared.Snapshot == null\)\s+GameSaveProgress.Cancel\(\);")
        self.assertLess(body.index("server.PreparedLocalSave ="), body.index("JoinServer("))

    def test_save_and_load_busy_states_share_clear_footer_bounds(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        self.assertIn('var primaryAction = panel.Get(isSavePanel ? "SAVE_BUTTON" : "LOAD_BUTTON");', source)
        self.assertIn("primaryAction.Bounds.X - footerLeft - gap", source)
        self.assertIn("busyLabel.Bounds = new WidgetBounds(footerLeft, footerY, busyWidth, control - progressHeight - 4);", source)
        self.assertIn('panel.Get("SAVE_PROGRESS").Bounds = new WidgetBounds(footerLeft, footerY + control - progressHeight, busyWidth, progressHeight);', source)
        self.assertIn("bool ShowPagination() => !Busy &&", source)
        self.assertIn("searchPage.IsVisible = () => searching && !Busy;", source)
        self.assertIn("searchButton.IsVisible = () => !Busy;", source)
        self.assertIn("loadButton.IsDisabled = () => Busy || searching || selectedSave == null;", source)

    def test_save_row_label_fields_are_nested_under_the_label_widget(self):
        layout = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        self.assertIn("\t\t\t\t\t\tLabel@TITLE:\n\t\t\t\t\t\t\tX: 16", layout)
        self.assertIn("\t\t\t\t\t\tLabelWithTooltip@TITLE:\n\t\t\t\t\t\t\tX: 16", layout)

    def test_scripted_map_save_error_precedes_overwrite_and_snapshot_requests(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        save = source.split("void Save(World world)", 1)[1].split("void OnSaveCompleted", 1)[0]
        self.assertIn("world.WorldActor.TraitOrDefault<GameSaveSnapshotProvider>() != null", save)
        self.assertIn("!GameSaveSnapshotProvider.SupportsRuntimeState(world)", save)
        preflight = save.index("ShowLoadError(ScriptedMapSaveUnsupported)")
        self.assertLess(preflight, save.index("world.RequestGameSave(filename)"))
        self.assertLess(preflight, save.index("if (File.Exists(testPath))"))
        self.assertLess(preflight, save.index("saving = true"))
        for language in ("", "zh-CN/"):
            strings = (ROOT / f"mods/ra2/fluent/{language}chrome.ftl").read_text()
            self.assertEqual(strings.count("notification-save-scripted-map-unsupported = "), 1)

    def test_archive_art_and_layout_are_registered_for_release(self):
        paths = ("mods/ra2/uibits/cc-save-reference-soviet.png", "mods/ra2/uibits/cc-save-reference-allied.png",
                 "mods/ra2/uibits/cc-save-gallery-frame-soviet.png", "mods/ra2/uibits/cc-save-gallery-frame-allied.png", "mods/ra2/chrome.yaml",
                 "mods/ra2/chrome/gamesave-browser.yaml", "mods/ra2/chrome/gamesave-loading.yaml",
                 "mods/ra2/uibits/lobby-posters/machined-chamfer-silver.png",
                 "mods/ra2/uibits/lobby-posters/machined-chamfer-active.png",
                 "mods/ra2/uibits/lobby-posters/tactical-rounded-controls.png")
        for manifest in ("public-content-manifest.json", "ios/public_clean_manifest.json",
                         "macos/public_clean_manifest.json"):
            entries = json.loads((ROOT / "packaging" / manifest).read_text())["files"]
            for path in paths:
                with self.subTest(manifest=manifest, path=path):
                    entry = next(e for e in entries if e.get("source", e.get("path")) == path)
                    data = (ROOT / path).read_bytes()
                    self.assertEqual(entry["sha256"], hashlib.sha256(data).hexdigest())
                    self.assertEqual(entry["size"], len(data))

    def test_reference_header_badge_and_saved_battlefield_are_used_in_game(self):
        for page in ("browser", "loading"):
            layout = (ROOT / f"mods/ra2/chrome/gamesave-{page}.yaml").read_text()
            self.assertIn("Image@BATTLEFIELD:", layout)
            self.assertIn("SaveGalleryFrame@ARCHIVE_BODY:", layout)
            self.assertIn("ImageCollection: cc-save-reference", layout)
        browser = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        self.assertNotIn("Image@SELECTED:", browser)
        self.assertNotIn("ImageName: badge", browser)

    def test_gallery_cards_and_loading_share_generated_chrome(self):
        browser = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        loading = (ROOT / "mods/ra2/chrome/gamesave-loading.yaml").read_text()
        chrome = (ROOT / "mods/ra2/chrome.yaml").read_text()
        self.assertIn("MapPreview@CARD_MAP:", browser)
        self.assertIn("MapPreview@CARD_MAP:", loading)
        for suffix in ("frame", "card", "card-highlighted", "track", "fill"):
            name = f"cc-gamesave-control-gallery-{suffix}"
            for prefix, theme in (("", "soviet"), ("tactical-theme-", "allied")):
                self.assertIn(f"\n{prefix}{name}:\n\tImage: cc-save-gallery-frame-{theme}.png", chrome)
        self.assertIn("Bar: cc-gamesave-control-gallery-fill", loading)

    def test_save_actions_have_separate_soviet_and_allied_artwork(self):
        layout = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        chrome = (ROOT / "mods/ra2/chrome.yaml").read_text()
        for button in ("SHARE", "RENAME", "DELETE", "DELETE_ALL", "LOAD", "SAVE"):
            block = re.search(r"\n\t\tLobbyPosterButton@" + button + r"_BUTTON:\n((?:\t\t\t[^\n]+\n)+)", layout)
            self.assertIsNotNone(block, button)
            self.assertIn("Background: lobby-metal-control\n", block.group(1))
            self.assertNotIn("Image@FACE", block.group(1))
        manage = re.search(r"Button@MANAGE_BUTTON:\n((?:\t\t\t[^\n]+\n)+)", layout).group(1)
        self.assertIn('Background: ""', manage)
        self.assertIn("Background: cc-save-chassis", layout)
        self.assertIn("Background: cc-save-footer", layout)
        self.assertIn("SaveGalleryFrame@ARCHIVE_BODY:", layout)
        frame = (ROOT / "engine/OpenRA.Mods.Common/Widgets/SaveGalleryFrameWidget.cs").read_text()
        self.assertIn("DrawGrain(sprite, new Rectangle(left, top, width, height), scale, col == 1, row == 1)", frame)
        states = ("", "-hover", "-pressed", "-disabled", "-highlighted")
        for theme in ("", "tactical-theme-"):
            atlas = "cc-save-reference-" + ("allied" if theme else "soviet") + ".png"
            for name in ("chassis", "footer"):
                self.assertIn(f"\n{theme}cc-save-{name}:\n\tImage: {atlas}\n\tPanelRegion:", chrome)
            for state in states:
                name = theme + "lobby-metal-control" + state
                block = re.search(r"\n" + name + r":\n((?:\t[^\n]+\n)+)", chrome)
                self.assertIsNotNone(block, name)
                if not theme and state:
                    inherited = "lobby-metal-primary" if state == "-highlighted" else "lobby-metal-control"
                    self.assertIn("Inherits: " + inherited + "\n", block.group(1))
                    block = re.search(r"\n" + inherited + r":\n((?:\t[^\n]+\n)+)", chrome)
                image = "tactical-rounded-controls.png" if theme else (
                    "machined-chamfer-active.png" if state == "-highlighted" else "machined-chamfer-silver.png")
                self.assertIn("Image: lobby-posters/" + image + "\n", block.group(1), name)
                self.assertRegex(block.group(1), r"PanelRegion: (?:\d+, ){7}\d+\n")

    def test_rename_preserves_nested_save_directory_and_title_tooltip(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        rename = source.split("void Rename(", 1)[1].split("void Delete(", 1)[0]
        self.assertIn("var oldPath = selectedSave;", rename)
        self.assertIn('Path.Combine(Path.GetDirectoryName(oldPath), newName + ".orasav")', rename)
        self.assertIn('BindSaveTitle(item.Get<LabelWithTooltipWidget>("TITLE"), () => title)', rename)
        binding = source.split("static void BindSaveTitle(", 1)[1].split("bool MatchesSaveSearch", 1)[0]
        self.assertIn("Math.Max(1, label.Bounds.Width)", binding)
        self.assertIn("Game.Renderer.Fonts[label.Font]", binding)
        self.assertIn("label.GetTooltipText = getTitle;", binding)
        self.assertIn("SaveDirectory.DisplayName(baseSavePath, newPath)", rename)
        self.assertIn("Select(newPath)", rename)
        self.assertIn('Path.Combine(Path.GetDirectoryName(selectedSave), newName + ".orasav")', source)

    def test_tactical_load_search_filters_current_names_and_reflows_rows(self):
        source = (ROOT / "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs").read_text()
        layout = (ROOT / "mods/ra2/chrome/gamesave-browser.yaml").read_text()
        self.assertIn("TextField@SAVE_SEARCH:", layout)
        self.assertIn("Label@SAVE_SEARCH_HINT:", layout)
        self.assertIn("Background@SAVE_SEARCH_PAGE:", layout)
        for action in ("SEARCH_APPLY", "SEARCH_BACK"):
            handler = source.split(f'panel.Get<ButtonWidget>("{action}").OnClick = () =>', 1)[1].split("};", 1)[0]
            self.assertIn("searching = false;", handler)
            self.assertIn("ApplySaveFilter();", handler)
            if action == "SEARCH_BACK":
                self.assertIn("search.Text = previousSearch;", handler)
        self.assertIn("MatchesSaveSearch(row.ItemKey)", source)
        self.assertIn("CollapseHiddenChildren: true", layout)
        self.assertIn("games.FirstOrDefault(MatchesSaveSearch)", source)
        self.assertIn("StringComparison.OrdinalIgnoreCase", source)

    def test_loading_uses_same_homepage_style_without_fixed_width_overflow(self):
        layout = (ROOT / "mods/ra2/chrome/gamesave-loading.yaml").read_text()
        self.assertIn("ColorBlock@ARCHIVE_SURFACE:", layout)
        self.assertEqual(layout.count("CoverToFit:"), 1)
        self.assertRegex(layout, r"Image@BATTLEFIELD:\n(?:\s+[^\n]+\n){2}\s+CoverToFit: true")
        self.assertIn("Image@TITLE_ACCENT:", layout)
        self.assertIn("ProgressBar@PROGRESS:", layout)
        self.assertNotIn("Background@PANEL:", layout)
        self.assertNotIn("Width: 720", layout)



if __name__ == "__main__":
    unittest.main()
