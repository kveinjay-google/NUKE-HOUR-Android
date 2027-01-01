import tempfile
import unittest
from unittest.mock import patch
from pathlib import Path
import struct
from packaging.audit_hd_production_icons import audit, audit_selector

class HighDefinitionProductionGateTest(unittest.TestCase):
    def test_imported_restorations_cannot_shadow_generated_art(self):
        root = Path(__file__).resolve().parents[2]
        from tools.production_cameos.audit_buildables import nodes
        imported = nodes(root/'mods/ra2/sequences/production-cameos-imported.yaml')
        for key in imported:
            if '-production-' not in key: continue
            self.assertTrue(key.startswith('restored-'), key)

    def test_rejects_old_selector_even_when_hd_files_exist(self):
        source = Path(__file__).resolve().parents[2] / 'engine/OpenRA.Mods.Common/Widgets/ProductionIconPresentation.cs'
        with tempfile.TemporaryDirectory() as temp:
            broken = Path(temp)/'selector.cs'
            broken.write_text(source.read_text().replace('if (exists(LargeActorImage(actor))) return LargeActorImage(actor);', ''))
            with self.assertRaisesRegex(ValueError, 'selector regression'): audit_selector(broken)

    def test_rejects_imported_priority_before_generated_fallback(self):
        root = Path(__file__).resolve().parents[2]
        source = (root/'engine/OpenRA.Mods.Common/Widgets/ProductionIconPresentation.cs').read_text()
        fallback = 'if (exists(LargeActorImage(actor))) return LargeActorImage(actor);'
        with tempfile.TemporaryDirectory() as temp:
            broken = Path(temp)/'selector.cs'
            broken.write_text(source.replace(fallback, '').replace('return null;', fallback + '\nreturn null;', 1))
            with self.assertRaisesRegex(ValueError, 'selector regression'):
                audit_selector(broken)

    @patch("packaging.audit_hd_production_icons.audit_english_identity", return_value=1)
    @patch("packaging.audit_hd_production_icons.audit_classic_identity", return_value=118)
    def test_packaged_generated_fallback_and_missing_low_resolution_or_unregistered_rejection(self, identity, english):
        with tempfile.TemporaryDirectory() as temp:
            mod = Path(temp)
            (mod/'fluent/zh-CN').mkdir(parents=True)
            (mod/'fluent/zh-CN/rules.ftl').write_text('')
            (mod/'fluent/rules.ftl').write_text('')
            (mod/'mod.yaml').write_text('Rules:\n\tra2|rules.yaml\nSequences:\n\tra2|icons.yaml\n')
            (mod/'rules.yaml').write_text('tank:\n\tBuildable:\n\t\tQueue: Vehicle\n')
            sequence = mod/'icons.yaml'
            sequence.write_text('large-production-tank:\n\ticon:\n\t\tFilename: ra2|tank.png\nhd-production-tank-en:\n\ticon:\n\t\tFilename: ra2|tank.png\n')
            image = mod/'tank.png'
            def png(w,h): image.write_bytes(b'\x89PNG\r\n\x1a\n'+b'\x00\x00\x00\x0dIHDR'+struct.pack('>II',w,h))
            png(640,512)
            self.assertEqual(1, audit(mod)['buildables'])
            png(60,48)
            with self.assertRaisesRegex(ValueError,'tank'): audit(mod)
            image.unlink()
            with self.assertRaisesRegex(ValueError,'tank'): audit(mod)
            png(640,512)
            sequence.write_text('large-production-tank:\n\ticon:\n\t\tFilename: ra2|tank.png\nhd-production-tank-en:\n\ticon:\n\t\tFilename: ra2|tank.png\nrestored-hd-production-tank:\n\ticon:\n\t\tFilename: content|restored.png\n')
            self.assertEqual(8, audit(mod)['selection_cases'])
            sequence.write_text(sequence.read_text().replace('restored-hd-production-tank:', 'hd-production-tank:'))
            with self.assertRaisesRegex(ValueError, 'shadows generated'): audit(mod)
            png(640,512); sequence.write_text('')
            with self.assertRaisesRegex(ValueError,'tank'): audit(mod)
