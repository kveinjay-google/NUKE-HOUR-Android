import os
from pathlib import Path
import re
import unittest


class AndroidSnapshotSafetyTest(unittest.TestCase):
    def test_only_renderer_can_copy_world_buffer_without_guard(self):
        root = Path(os.environ.get("NUKEHOUR_SNAPSHOT_TEST_ROOT", Path(__file__).resolve().parents[2]))
        engine = root / "engine"
        renderer = engine / "OpenRA.Game/Renderer.cs"
        self.assertRegex(renderer.read_text(), r"private ITexture WorldBufferSnapshot\(")
        for assembly in ("OpenRA.Mods.Common", "OpenRA.Mods.Cnc"):
            for path in (engine / assembly).rglob("*.cs"):
                self.assertIsNone(re.search(r"\bWorldBufferSnapshot\s*\(", path.read_text(encoding="utf-8")), str(path))
