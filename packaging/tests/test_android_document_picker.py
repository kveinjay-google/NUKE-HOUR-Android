from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]

class AndroidDocumentPickerTest(unittest.TestCase):
    def test_imports_use_shared_system_picker(self):
        for name in ("MainActivity.cs", "MainActivityMapImport.cs", "MainActivityModManagement.cs"):
            source = (ROOT / "android/OpenRA.Android" / name).read_text()
            self.assertIn("StartDocumentPicker(intent,", source, name)

    def test_system_picker_retains_intent_and_fallback(self):
        source = (ROOT / "android/OpenRA.Android/MainActivityDocumentPicker.cs").read_text()
        for marker in ('"com.google.android.documentsui"', '"com.android.documentsui"',
                       "new Intent(intent)", "SetPackage(package)",
                       "catch (ActivityNotFoundException)", "StartActivityForResult(intent, requestCode)"):
            self.assertIn(marker, source)
        self.assertNotIn("RequestedOrientation", source)
