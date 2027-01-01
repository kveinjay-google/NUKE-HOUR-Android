"""Mutation tests for final-package Chrome dependency validation (no retail data)."""
import json, os, struct, subprocess, tempfile, unittest, zipfile
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
VALIDATOR = ROOT / 'packaging/android/ValidateMiniYaml/bin/Debug/net8.0/ValidateMiniYaml.dll'

class ChromeResourceGateTest(unittest.TestCase):
    def check(self, chrome, image=True, strict=False):
        with tempfile.TemporaryDirectory() as tmp:
            apk=Path(tmp)/'fixture.apk'; report=Path(tmp)/'audit.json'
            with zipfile.ZipFile(apk,'w') as z:
                z.writestr('assets/runtime/mods/ra2/chrome.yaml',chrome)
                if image:
                    # Header-only image: metadata audit does not pretend to decode pixels.
                    z.writestr('assets/runtime/mods/ra2/uibits/test.png', b'\x89PNG\r\n\x1a\n'+struct.pack('>I',13)+b'IHDR'+struct.pack('>II',32,32)+b'\x08\x06\0\0\0')
            result=subprocess.run([str(Path.home()/'.dotnet/dotnet'),str(VALIDATOR),'--chrome-runtime' if strict else '--chrome-only',str(apk),str(report)],capture_output=True,text=True,timeout=20)
            return result.returncode, json.loads(report.read_text()) if report.exists() else {'errors':[result.stderr]}

    def test_valid_package_and_inherited_regions_pass(self):
        code,result=self.check('^base:\n\tImage: test.png\n\tRegions:\n\t\ticon: 0, 0, 32, 32\nchild:\n\tInherits: ^base\n')
        self.assertEqual(0,code,result)
        self.assertTrue(result['passed'])

    def test_missing_texture_is_rejected(self):
        code,result=self.check('test:\n\tImage: test.png\n\tRegions:\n\t\ticon: 0, 0, 32, 32\n',False)
        self.assertNotEqual(0,code)
        self.assertIn('Missing texture',str(result))

    def test_out_of_bounds_region_is_rejected(self):
        code,result=self.check('test:\n\tImage: test.png\n\tRegions:\n\t\ticon: 31, 0, 32, 32\n')
        self.assertNotEqual(0,code)
        self.assertIn('Out of bounds',str(result))

    def test_explicit_ra2_package_alias_resolves(self):
        code,result=self.check('test:\n\tImage: ra2|uibits/test.png\n\tRegions:\n\t\ticon: 0, 0, 32, 32\n')
        self.assertEqual(0,code,result)

    def test_density_variant_bounds_are_checked(self):
        code,result=self.check('test:\n\tImage: test.png\n\tImage2x: test.png\n\tRegions:\n\t\ticon: 0, 0, 32, 32\n')
        self.assertNotEqual(0,code)
        self.assertIn('Out of bounds',str(result))

    def test_panel_bounds_are_checked(self):
        code,result=self.check('test:\n\tImage: test.png\n\tPanelRegion: 0, 0, 8, 8, 24, 24, 8, 8\n')
        self.assertNotEqual(0,code)
        self.assertIn('Out of bounds panel',str(result))

    def test_texture_path_escape_is_rejected(self):
        code,result=self.check('test:\n\tImage: ../test.png\n')
        self.assertNotEqual(0,code)
        self.assertIn('Unsafe texture path',str(result))

    def test_removing_dynamic_faction_collection_is_rejected(self):
        code,result=self.check('test:\n\tImage: test.png\n',strict=True)
        self.assertNotEqual(0,code)
        for faction in ('allies','soviets','yuri'):
            self.assertIn('generated-button-active-'+faction,str(result))

    def test_removing_auto_repair_region_is_rejected(self):
        code,result=self.check('generated-button-active-soviets:\n\tImage: test.png\n\tRegions:\n\t\tother: 0, 0, 32, 32\n',strict=True)
        self.assertNotEqual(0,code)
        self.assertIn('Missing required runtime region: generated-button-active-soviets/auto-repair-normal',str(result))

    def test_official_package_script_enforces_gate_before_success(self):
        script=(ROOT/'packaging/android/build-public-clean.sh').read_text()
        self.assertIn('set -eu',script)
        self.assertLess(script.index('test_android_chrome_resource_gate.py'),script.index('packaged-yaml.log'))
        self.assertLess(script.index('packaged-yaml.log'),script.index('apksigner'))
        self.assertLess(script.index('test_android_clean_ui_apk.py'),script.index('Audited ARM64 Release APK'))

if __name__=='__main__': unittest.main()
