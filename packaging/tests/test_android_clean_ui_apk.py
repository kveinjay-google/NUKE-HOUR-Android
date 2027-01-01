"""Regression checks against a real APK; all selectable UI styles must survive."""
import hashlib
import json
import os
import re
import sys
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
from packaging import public_bundle_audit as public_policy

APK = Path(os.environ['NUKEHOUR_ANDROID_AUDIT_APK'])
PREFIX = 'assets/runtime/mods/ra2/uibits/'


class AndroidCleanUiApkTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.archive = zipfile.ZipFile(APK)
        cls.names = set(cls.archive.namelist())
        cls.policy = json.loads((APK.parents[4] / 'runtime-assets.json').read_text())
        cls.approved = {item['path'] for item in cls.policy['files']}

    @classmethod
    def tearDownClass(cls):
        cls.archive.close()

    def test_lan_import_runtime_and_license_are_packaged(self):
        self.assertTrue('assets/lan-import.html' in self.names)
        self.assertTrue('assets/licenses/NanoHTTPD.txt' in self.names)
        dex = b''.join(self.archive.read(name) for name in self.names if name.endswith('.dex'))
        for runtime in (b'Lorg/nukehour/LanImportServer;', b'Lfi/iki/elonen/NanoHTTPD;'):
            self.assertTrue(runtime in dex, 'JNI upload server must survive packaging')

    def test_manifest_source_references_are_packaged(self):
        for mod in ('ra2', 'ra2-content'):
            manifest = self.archive.read(f'assets/runtime/mods/{mod}/mod.yaml').decode()
            references = re.findall(r'(?:^|\s)(ra2|ra2-content|common|common-content)\|([^\s:#]+)', manifest)
            for package, relative in references:
                if not relative.endswith(('.yaml', '.ftl')):
                    continue
                base = 'assets/runtime/engine/mods/' if package.startswith('common') else 'assets/runtime/mods/'
                self.assertTrue(base + package + '/' + relative in self.names,
                              f'{mod}/mod.yaml references missing {package}|{relative}')

    def test_no_duplicate_raster_directory_is_packaged(self):
        copies = [n for n in self.names if n.startswith('assets/runtime/mods/ra2/chrome/') and n.endswith('.png')]
        self.assertEqual([], copies, 'PNG loading uses uibits; duplicated chrome copies must not ship')

    def test_inactive_menu_backgrounds_do_not_ship(self):
        for name in ('menubg1.png', 'menubg2.png', 'menubg3.png', 'menubg4.png', 'NUCLEAR-CRISIS-BG-04.png'):
            self.assertFalse(PREFIX + name in self.names, name)
        self.assertIn(PREFIX + 'NUCLEAR-CRISIS-BG-06.png', self.names)
        self.assertIn(PREFIX + 'NUCLEAR-CRISIS-BG-05.png', self.names)
        for i in range(1, 10):
            self.assertIn(PREFIX + f'startup-wallpapers/wallpaper-{i:02d}.png', self.names)

    def test_classic_hd_and_faction_resources_all_survive(self):
        for path in (ROOT / 'mods/ra2/uibits').rglob('*.png'):
            relative = path.relative_to(ROOT / 'mods/ra2/uibits').as_posix()
            if relative.startswith(('classic-', 'hd-sidebar-', 'production-', 'commandbar-', 'mac-dock-', 'mobile-')):
                canonical = 'mods/ra2/uibits/' + relative
                if canonical in self.approved:
                    self.assertIn(PREFIX + relative, self.names, relative)
                else:
                    self.assertNotIn(PREFIX + relative, self.names, relative)
        for faction in ('allies', 'soviets', 'yuri'):
            self.assertIn(PREFIX + f'ios-commandbar-glyphs-{faction}-v4.png', self.names)
            for kind in ('actions', 'joystick', 'quickbar'):
                for density in ('', '-2x'):
                    self.assertIn(PREFIX + f'ios-touch-{kind}-{faction}-v4{density}.png', self.names)

    def test_approved_production_icons_survive_and_excluded_art_does_not_ship(self):
        catalog = json.loads((ROOT / 'artsrc/production-cameos-hd/catalog.json').read_text())
        for group in ('actors', 'support_powers', 'ui_glyphs'):
            for item in catalog[group]:
                name = 'assets/runtime/' + item['runtime_path']
                if item['runtime_path'] in self.approved:
                    self.assertIn(name, self.names)
                else:
                    self.assertNotIn(name, self.names)
        for path in self.policy['excluded_provenance_files']:
            if path.endswith(('.png', '.shp', '.vxl', '.hva', '.mix', '.oramap')):
                self.assertTrue('assets/runtime/' + path not in self.names, path)

    def test_original_background_videos_remain_seekable(self):
        for name in ('menu-background.mp4', 'ios-home-background.mp4'):
            entry = self.archive.getinfo('assets/runtime/mods/ra2/media/' + name)
            self.assertEqual(zipfile.ZIP_STORED, entry.compress_type, name)

    def test_faction_quickbar_utility_atlases_are_bound_and_packaged(self):
        chrome = self.archive.read('assets/runtime/mods/ra2/chrome.yaml').decode()
        for faction in ('allies', 'soviets', 'yuri'):
            collection = f'mobile-quickbar-actions-{faction}-v6'
            match = re.search(r'(?m)^' + collection + r':\n\tImage: ([^\n]+)', chrome)
            self.assertIsNotNone(match, collection)
            asset = match.group(1)
            self.assertTrue(asset.startswith(collection), asset)
            self.assertIn(PREFIX + asset, self.names)

    def test_expanded_quickbar_auto_repair_sprite_survives_clean_packaging(self):
        chrome = self.archive.read('assets/runtime/mods/ra2/chrome.yaml').decode()
        for faction in ('allies', 'soviets', 'yuri'):
            collection = 'generated-button-active-' + faction
            match = re.search(r'(?ms)^' + collection + r':\n(.*?)(?=^\S|\Z)', chrome)
            self.assertIsNotNone(match, collection)
            self.assertIn('auto-repair-normal:', match.group(1))
            image = re.search(r'Image: ([^\n]+)', match.group(1)).group(1)
            self.assertIn(PREFIX + image.removeprefix('uibits/'), self.names)

    def test_retail_archives_are_never_packaged(self):
        self.assertFalse(any(n.lower().endswith(('.mix', '.bag', '.idx', '.bik', '.vqa', '.aud')) for n in self.names))
        self.assertFalse(any(n.startswith('assets/runtime/mods/ra2/maps/') for n in self.names))

    def test_only_exact_ledger_models_and_required_notice_ship(self):
        self.assertEqual(len(self.names), len(self.archive.namelist()), 'Duplicate APK members')
        records = public_policy._eastasia_records() | public_policy._frontier_records()
        expected = {'assets/runtime/' + name: entry for name, entry in records.items()
                    if name.endswith(('.vxl', '.hva'))}
        actual = {name for name in self.names if name.lower().endswith(('.vxl', '.hva'))}
        self.assertSetEqual(set(expected), actual)
        voxels = {name[:-4] for name in actual if name.endswith('.vxl')}
        self.assertEqual(188, len(voxels))
        self.assertSetEqual(voxels, {name[:-4] for name in actual if name.endswith('.hva')})
        for name, entry in expected.items():
            self.assertEqual(entry['size'], self.archive.getinfo(name).file_size, name)
            self.assertEqual(entry['sha256'], hashlib.sha256(self.archive.read(name)).hexdigest(), name)
        notice = self.archive.read('assets/runtime/' + public_policy.EASTASIA_NOTICE)
        self.assertEqual(public_policy.EASTASIA_NOTICE_SHA256, hashlib.sha256(notice).hexdigest())


if __name__ == '__main__':
    unittest.main()
