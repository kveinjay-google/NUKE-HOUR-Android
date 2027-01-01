"""Guard the Android system share bridge, including the exact-map archive lifetime."""
from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[2]

class AndroidSaveShareTest(unittest.TestCase):
    def test_host_connects_shared_save_browser(self):
        host = (ROOT / 'android/OpenRA.Android/AndroidOpenRaHost.cs').read_text()
        self.assertIn('GameSaveBrowserLogic.PresentSaveShare = nativeActivity.ShareGameSaveAsync', host)

    def test_shared_copy_survives_browser_temporary_cleanup(self):
        path = ROOT / 'android/OpenRA.Android/MainActivitySaveShare.cs'
        self.assertTrue(path.is_file(), 'Android save share bridge is missing')
        text = path.read_text()
        self.assertIn('File.Copy(source, destination', text)
        self.assertIn('GrantReadUriPermission', text)
        self.assertIn('ClipData.NewRawUri', text)
        self.assertIn('TaskCompletionSource', text)

    def test_provider_grants_only_read_access_to_a_single_archive(self):
        path = ROOT / 'android/OpenRA.Android/SaveShareProvider.cs'
        self.assertTrue(path.is_file(), 'Read-only save provider is missing')
        text = path.read_text()
        self.assertIn('Guid.TryParseExact', text)
        self.assertIn('mode != "r"', text)
        self.assertIn('Exported = false', text)
        self.assertIn('GrantUriPermissions = true', text)
        self.assertIn('"save.orasav.zip"', text)
