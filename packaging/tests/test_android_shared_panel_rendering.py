"""Shared generated metal panels must bypass the legacy fixed-size tiler."""
import unittest
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
class SharedPanelRenderingTest(unittest.TestCase):
    def test_generated_panels_use_shared_scaled_slices_before_legacy_tiler(self):
        source = (ROOT/'engine/OpenRA.Mods.Common/Widgets/WidgetUtils.cs').read_text()
        self.assertIn('internal static bool UsesStretchedMetalPanel', source)
        self.assertIn('collection.StartsWith("lobby-metal-", StringComparison.Ordinal)', source)
        self.assertIn('collection.StartsWith("cc-gamesave-control", StringComparison.Ordinal)', source)
        draw = source[source.index('public static void DrawPanel(string collection'):]
        self.assertLess(draw.index('LobbyPosterArt.DrawPanel(collection, bounds, collection == "soviet-console-fill" ? 0 : 10)'), draw.index('ChromeProvider.TryGetPanelImages(collection)'))
        self.assertIn('LobbyPosterArt.DrawPanel(collection, bounds, 18)', draw)
        self.assertLess(draw.index('UsesStretchedSettingsPanel(collection)'), draw.index('ChromeProvider.TryGetPanelImages(collection)'))
        self.assertNotIn('AndroidSettingsAppearance.TryDraw(collection, bounds)', draw)
if __name__ == '__main__': unittest.main()
