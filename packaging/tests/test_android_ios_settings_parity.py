from pathlib import Path
import hashlib
import json
import unittest

ROOT = Path(__file__).resolve().parents[2]

class AndroidIosSettingsParityTest(unittest.TestCase):
    def test_settings_match_verified_ios_reference_with_mobile_platform_entry(self):
        reference = json.loads((ROOT / 'packaging/tests/fixtures/ios_phone_settings_reference.json').read_text())
        for path, expected in reference['files'].items():
            with self.subTest(path=path):
                content = (ROOT / path).read_bytes().replace(b'Platform.IsIOS', b'Platform.UsesMobileLayout')
                self.assertEqual(hashlib.sha256(content).hexdigest(), expected,
                    'Refresh the iOS reference after verifying a deliberate layout change.')

    def test_settings_background_uses_the_same_mobile_route_as_its_controls(self):
        source = (ROOT / 'OpenRA.Mods.RA2/Widgets/StretchBackgroundWidget.cs').read_text()
        settings = source.split('if (SettingsSurface)', 1)[1].split('if (OpaqueSurface)', 1)[0]
        self.assertIn('Platform.UsesMobileLayout', settings)
        self.assertNotIn('Platform.IsIOS', settings)

    def test_android_uses_approved_iphone_frame_for_both_themes(self):
        source = (ROOT / 'OpenRA.Mods.RA2/Widgets/StretchBackgroundWidget.cs').read_text()
        settings = source.split('if (SettingsSurface)', 1)[1].split('if (OpaqueSurface)', 1)[0]
        self.assertIn('compactSidebar: Platform.IsAndroid', settings)
        self.assertIn('if (layout.CompactSidebar)', settings)
        self.assertIn('TryGetPanelImages("settings-v3-background")', settings)
        self.assertNotIn('settings-command-', settings)
        self.assertNotIn('LobbyPosterArt.DrawPanel', settings)
        chrome = (ROOT / 'mods/ra2/chrome.yaml').read_text()
        for theme in ('soviet', 'allied'):
            self.assertIn(f'Image: settings-approved-{theme}-sealed.png', chrome)
