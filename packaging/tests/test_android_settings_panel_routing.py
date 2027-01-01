"""Guard the renderer route that crashed Build 49 settings dropdowns."""
import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
WIDGETS = ROOT / 'engine/OpenRA.Mods.Common/Widgets'

class SettingsPanelRoutingTests(unittest.TestCase):
    def test_scroll_items_draw_procedural_background_before_sprite_lookup(self):
        source = (WIDGETS / 'ScrollItemWidget.cs').read_text()
        draw = source.split('public override void Draw()', 1)[1].split('public override Widget Clone()', 1)[0]
        self.assertIn('AndroidSettingsAppearance.TryDraw', draw)
        self.assertLess(draw.index('AndroidSettingsAppearance.TryDraw'), draw.index('getPanelCache.Update'))
        self.assertRegex(draw, r'if \(AndroidSettingsAppearance.TryDraw\(.*?\)\)\s*return;')
        self.assertIn('GetStatefulImageName', draw)
        self.assertIn('"-highlighted"', draw)
        self.assertIn('IsSelected() || IsHighlighted()', draw)

    def test_release_build_runs_regression_guard(self):
        source = (ROOT / 'packaging/android/build-public-clean.sh').read_text()
        self.assertIn('test_android_settings_panel_routing.py', source)

if __name__ == '__main__':
    unittest.main()
