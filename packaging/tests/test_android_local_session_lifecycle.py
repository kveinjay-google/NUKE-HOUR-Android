import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]

class AndroidLocalSessionLifecycleTest(unittest.TestCase):
    def test_pause_marks_local_session_before_sdl_pause(self):
        source = (ROOT / "android/OpenRA.Android/MainActivity.cs").read_text()
        pause = source[source.index("protected override void OnPause()"):source.index("protected override void OnPause()") + 1800]
        self.assertLess(pause.index("OpenRA.Game.NotifyLocalSessionInactive();"), pause.index('CallBridge("pauseManagedHost");'))

    def test_resume_marks_local_session_activated(self):
        source = (ROOT / "android/OpenRA.Android/MainActivity.cs").read_text()
        resume = source[source.index("protected override void OnResume()"):source.index("protected override void OnResume()") + 1200]
        self.assertLess(resume.index("OpenRA.Game.NotifyLocalSessionActivated();"), resume.index('CallBridge("resumeManagedHost");'))

if __name__ == "__main__":
    unittest.main()
