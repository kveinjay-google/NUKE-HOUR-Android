from pathlib import Path
import unittest
ROOT = Path(__file__).resolve().parents[2]

class MobileMemoryStartupTest(unittest.TestCase):
    def test_probe_precedes_native_views_and_survives_engine_start(self):
        activity = (ROOT / 'android/OpenRA.Android/MainActivity.cs').read_text()
        create = activity[activity.index('protected override void OnCreate'):]
        self.assertLess(create.index('ConfigureStartupMemory();'), create.index('RefreshNativeLanguage();'))
        engine = (ROOT / 'engine/OpenRA.Game/Game.cs').read_text()
        self.assertIn('IosMemoryPolicy.StartSession(Platform.UsesMobileLayout, Settings.Graphics.IosMemoryMode)', engine)

    def test_detection_uses_physical_ram_not_available_memory_or_storage(self):
        source = (ROOT / 'android/OpenRA.Android/MainActivityMemory.cs').read_text()
        self.assertIn('info.TotalMem > 0 ? (ulong)info.TotalMem : 0', source)
        self.assertIn('manager.IsLowRamDevice', source)
        self.assertNotIn('info.AvailMem', source)
        self.assertIn('catch (Exception error)', source)
        self.assertLess(source.index('catch (Exception error)'), source.index('IosMemoryPolicy.StartSession'))

    def test_art_is_sampled_before_allocation_and_both_entry_points_use_it(self):
        source = (ROOT / 'android/OpenRA.Android/MainActivityMemory.cs').read_text()
        self.assertIn('InSampleSize = IosMemoryPolicy.Current.LowMemory ? 2 : 1', source)
        for file in ['MainActivityImporterArtwork.cs', 'MainActivityImporterShell.cs']:
            source = (ROOT / 'android/OpenRA.Android' / file).read_text()
            self.assertIn('DecodeImporterArtwork(', source)
            self.assertNotIn('BitmapFactory.DecodeStream(', source)

    def test_display_selection_and_diagnostics_are_wired(self):
        source = (ROOT / 'engine/OpenRA.Mods.Common/Widgets/Logic/Settings/DisplaySettingsLogic.cs').read_text()
        self.assertIn('IsVisible = () => Platform.UsesMobileLayout', source)
        self.assertIn('ds.IosMemoryMode = dds.IosMemoryMode', source)
        self.assertIn('return (Platform.UsesMobileLayout && ds.IosMemoryMode != IosMemoryPolicy.Current.Mode)', source)
        source = (ROOT / 'android/OpenRA.Android/AndroidFailureDiagnostics.cs').read_text()
        for field in ['memoryMode=', 'lowMemory=', 'physicalMemoryBytes=', 'systemLowRam=']:
            self.assertIn(field, source)

if __name__ == '__main__': unittest.main()
