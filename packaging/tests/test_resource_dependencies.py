import json
import hashlib
from pathlib import Path
import struct
import sys
import tempfile
import unittest
import zipfile
import zlib

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))

from packaging.audit_resource_dependencies import audit_files, audit_archive, audit_inventory, manifest_files


def png():
    def chunk(kind, data):
        return struct.pack('>I', len(data)) + kind + data + struct.pack('>I', zlib.crc32(kind + data))
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', 1, 1, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(b'\0\0\0\0\xff')) + chunk(b'IEND', b''))


class ResourceDependenciesTest(unittest.TestCase):
    def test_missing_image_absent_from_manifest_is_rejected(self):
        result = audit_files({'mods/ra2/chrome.yaml': b'heading:\n\tImage: cc-save-browser-headings.png\n'})
        self.assertFalse(result['passed'])
        self.assertIn('cc-save-browser-headings.png', json.dumps(result['errors']))

    def test_all_chrome_files_and_density_fields_are_checked(self):
        files = {'mods/ra2/extra-chrome.yaml': b'heading:\n\tImage2x: common|double.png\n\tImage3x: uibits/triple.png\n'}
        self.assertEqual(len(audit_files(files)['errors']), 2)
        files.update({'mods/common/double.png': png(), 'mods/ra2/uibits/triple.png': png()})
        self.assertTrue(audit_files(files)['passed'])

    def test_sequences_fonts_and_image_lists_are_checked(self):
        files = {'mods/ra2/mod.yaml': b'LoadScreen: Splash\n\tImages: ra2|uibits/a.png, ra2|uibits/b.png\nFonts:\n\tRegular:\n\t\tFont: ra2|fonts/regular.otf\n',
                 'mods/ra2/sequences/test.yaml': b'unit:\n\ticon:\n\t\tFilename: uibits/c.png\n',
                 'mods/ra2/chrome/home.yaml': b'MenuVideoBackground:\n\tVideo: ra2|media/home.mp4\n'}
        result = audit_files(files)
        self.assertEqual(len(result['errors']), 5)
        files.update({'mods/ra2/uibits/' + name + '.png': png() for name in 'abc'})
        files.update({'mods/ra2/fonts/regular.otf': b'font', 'mods/ra2/media/home.mp4': b'video'})
        self.assertTrue(audit_files(files)['passed'])

    def test_content_aliases_resolve_without_overlapping_replacement(self):
        files = {'mods/ra2-content/mod.yaml': b'Chrome:\n\tcontent|chrome.yaml\n\tra2content|chrome-images.yaml\n',
                 'mods/common-content/chrome.yaml': b'common:\n\tImage: chrome.png\n',
                 'mods/common-content/chrome.png': png(),
                 'mods/ra2-content/chrome-images.yaml': b'game:\n\tImage: ra2|uibits/game.png\n',
                 'mods/ra2/uibits/game.png': png()}
        result = audit_files(files)
        self.assertTrue(result['passed'], result['errors'])
        files.pop('mods/ra2-content/chrome-images.yaml')
        self.assertFalse(audit_files(files)['passed'])

    def test_declared_custom_chrome_inheritance_and_collections_are_checked(self):
        files = {'mods/ra2/mod.yaml': b'Chrome:\n\tra2|custom/artwork.yaml\n',
                 'mods/ra2/custom/artwork.yaml': b'child:\n\tInherits: missing-parent\n',
                 'mods/ra2/chrome/page.yaml': b'Image@TITLE:\n\tImageCollection: child\n'}
        result = audit_files(files)
        self.assertFalse(result['passed'])
        self.assertEqual([error.get('collection') for error in result['errors']], ['missing-parent'])

    def test_imported_retail_resources_remain_import_only(self):
        files = {'mods/ra2/sequences/test.yaml': b'unit:\n\tidle:\n\t\tFilename: unit.shp\n\ticon:\n\t\tFilename: cameomd|uniticon.shp\n'}
        self.assertTrue(audit_files(files)['passed'])

    def test_config_references_are_transitive_and_case_sensitive(self):
        files = {'mods/ra2/mod.yaml': b'Chrome:\n\tra2|extra.yaml\n',
                 'mods/ra2/extra.yaml': b'heading:\n\tImage: Test.png\n',
                 'mods/ra2/uibits/test.png': png()}
        self.assertFalse(audit_files(files)['passed'])
        files['mods/ra2/uibits/Test.png'] = files.pop('mods/ra2/uibits/test.png')
        self.assertTrue(audit_files(files)['passed'])
        files.pop('mods/ra2/extra.yaml')
        self.assertFalse(audit_files(files)['passed'])

    def test_corrupt_png_is_rejected_and_report_records_hashes(self):
        files = {'mods/ra2/chrome.yaml': b'heading:\n\tImage: test.png\n', 'mods/ra2/uibits/test.png': b'corrupt'}
        self.assertFalse(audit_files(files)['passed'])
        files['mods/ra2/uibits/test.png'] = png()
        result = audit_files(files)
        self.assertTrue(result['passed'])
        self.assertEqual(len(result['resources'][0]['sha256']), 64)
        damaged = bytearray(png())
        damaged[29] ^= 1
        files['mods/ra2/uibits/test.png'] = bytes(damaged)
        self.assertFalse(audit_files(files)['passed'])

    def test_explicit_code_resource_paths_do_not_depend_on_whitelist(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            code = root / 'OpenRA.Mods.RA2/Widgets/Menu.cs'
            code.parent.mkdir(parents=True)
            code.write_text('string Video = "ra2|media/home.mp4";\nstring Art = "mods/ra2/uibits/art.png";')
            files = {'mods/ra2/mod.yaml': b'Chrome:\n'}
            self.assertEqual(len(audit_files(files, root)['errors']), 2)
            files.update({'mods/ra2/media/home.mp4': b'video', 'mods/ra2/uibits/art.png': png()})
            self.assertTrue(audit_files(files, root)['passed'])

    def test_android_runtime_prefixed_artwork_is_required(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            code = root / 'android/OpenRA.Android/MainActivityLauncherHome.cs'
            code.parent.mkdir(parents=True)
            code.write_text('DecodeImporterArtwork("runtime/mods/ra2/uibits/launcher-home-v2/wall1.png");')
            files = {'mods/ra2/mod.yaml': b'Chrome:\n'}
            self.assertFalse(audit_files(files, root, platform='android')['passed'])
            files['mods/ra2/uibits/launcher-home-v2/wall1.png'] = png()
            self.assertTrue(audit_files(files, root, platform='android')['passed'])

    def test_manifest_view_does_not_admit_unlisted_or_excluded_images(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            path = root / 'mods/ra2/chrome.yaml'
            path.parent.mkdir(parents=True)
            path.write_text('heading:\n\tImage: missing.png\n')
            asset = root / 'mods/ra2/uibits/missing.png'
            asset.parent.mkdir()
            asset.write_bytes(png())
            manifest = {'files': [{'path': 'mods/ra2/chrome.yaml', 'public': True},
                                  {'path': 'mods/ra2/uibits/missing.png', 'public': True, 'bundle': False}]}
            files = manifest_files(root, manifest)
            self.assertFalse(audit_files(files)['passed'])
            manifest['files'][1]['bundle'] = True
            self.assertTrue(audit_files(manifest_files(root, manifest))['passed'])

    def test_actual_ipa_and_apk_contents_are_audited(self):
        with tempfile.TemporaryDirectory() as directory:
            for suffix, prefix in [('ipa', 'Payload/Game.app/'), ('apk', 'assets/runtime/')]:
                path = Path(directory) / ('client.' + suffix)
                with zipfile.ZipFile(path, 'w') as archive:
                    archive.writestr(prefix + 'mods/ra2/chrome.yaml', b'heading:\n\tImage: missing.png\n')
                self.assertFalse(audit_archive(path)['passed'])
                with zipfile.ZipFile(path, 'a') as archive:
                    archive.writestr(prefix + 'mods/ra2/uibits/missing.png', png())
                result = audit_archive(path)
                self.assertTrue(result['passed'])
                self.assertEqual(len(result['artifact_sha256']), 64)

    def test_filtered_chrome_collection_cannot_hide_a_missing_code_dependency(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            code = root / 'engine/OpenRA.Mods.Common/Widgets/Save.cs'
            code.parent.mkdir(parents=True)
            code.write_text('heading.ImageCollection = "cc-save-browser-headings";')
            files = {'mods/ra2/chrome.yaml': b'other:\n\tImage: other.png\n',
                     'mods/ra2/uibits/other.png': png()}
            result = audit_files(files, root)
            self.assertFalse(result['passed'])
            self.assertIn('missing-chrome-collection', json.dumps(result['errors']))

    def test_code_collection_absent_from_source_and_package_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            chrome = root / 'mods/ra2/chrome.yaml'
            chrome.parent.mkdir(parents=True)
            chrome.write_text('other:\n')
            code = root / 'OpenRA.Mods.RA2/Widgets/Menu.cs'
            code.parent.mkdir(parents=True)
            code.write_text('ChromeProvider.TryGetImage("missing-icon", key);\nheading.ImageCollection = "missing-heading";')
            result = audit_files({'mods/ra2/chrome.yaml': chrome}, root)
            self.assertFalse(result['passed'])
            self.assertEqual({'missing-icon', 'missing-heading'}, {e.get('collection') for e in result['errors']})

    def test_layout_collection_and_inherited_parent_must_exist(self):
        files = {'mods/ra2/chrome.yaml': b'child:\n\tInherits: missing-parent\n',
                 'mods/ra2/chrome/page.yaml': b'Image@TITLE:\n\tImageCollection: missing-heading\n'}
        self.assertEqual(len(audit_files(files)['errors']), 2)

    def test_search_package_and_map_local_paths_are_resolved(self):
        files = {'mods/common-content/chrome.yaml': b'base:\n\tImage: chrome.png\n',
                 'mods/common-content/chrome.png': png(),
                 'mods/ra2/showcases/demo/map.yaml': b'Title: Demo\n',
                 'mods/ra2/showcases/demo/sequences.yaml': b'flag:\n\tidle:\n\t\tFilename: flag.png\n',
                 'mods/ra2/showcases/demo/flag.png': png(),
                 'mods/ra2/sequences/misc.yaml': b'chevron:\n\tidle:\n\t\tFilename: cameo-chevron.png\n',
                 'mods/ra2/bits/cameos/cameo-chevron.png': png()}
        self.assertTrue(audit_files(files)['passed'])

    def test_stale_prepared_inventory_is_rejected_before_compilation(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            chrome = root / 'chrome.yaml'
            original = b'heading:\n\tImage: missing.png\n'
            chrome.write_bytes(original)
            payload = {'files': [{'path': 'mods/ra2/chrome.yaml', 'source': str(chrome),
                                  'size': len(original), 'sha256': hashlib.sha256(original).hexdigest()}]}
            inventory = root / 'runtime-assets.json'
            inventory.write_text(json.dumps(payload))
            self.assertFalse(audit_inventory(inventory, None)['passed'])
            chrome.write_text('heading:\n')
            result = audit_inventory(inventory, None)
            self.assertIn('stale-prepared-resource', json.dumps(result['errors']))

    def test_archive_without_runtime_is_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'empty.apk'
            with zipfile.ZipFile(path, 'w') as archive:
                archive.writestr('AndroidManifest.xml', b'manifest')
            self.assertFalse(audit_archive(path)['passed'])


if __name__ == '__main__':
    unittest.main()
