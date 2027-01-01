import tempfile
import unittest
from pathlib import Path


class NetworkPayloadGateTest(unittest.TestCase):
    def fixture(self, folder):
        source, package = Path(folder) / 'source', Path(folder) / 'package'
        for mod in (source, package):
            (mod / 'rules').mkdir(parents=True)
            (mod / 'sequences').mkdir()
            (mod / 'mod.yaml').write_text('Rules:\n\tra2|rules/test.yaml\nSequences:\n\tra2|sequences/test.yaml\n')
            (mod / 'rules/test.yaml').write_text('tank:\n\tHealth:\n\t\tHP: 100\n')
            (mod / 'sequences/test.yaml').write_text('radar:\n\tmake:\n\t\tFilename: original.shp\n\t\tLength: 13\n\t\tTick: 40\n')
        return source, package

    def test_rejects_simulation_rules_modified_after_core_hash(self):
        from packaging.audit_network_payload import audit
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            audit(package, source)
            (package / 'rules/test.yaml').write_text('tank:\n\tHealth:\n\t\tHP: 200\n')
            with self.assertRaisesRegex(ValueError, 'simulation rules'):
                audit(package, source)

    def test_art_replacement_may_not_change_state_animation_timing(self):
        from packaging.audit_network_payload import audit
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            path = package / 'sequences/test.yaml'
            path.write_text(path.read_text().replace('original.shp', 'replacement.shp'))
            audit(package, source)
            path.write_text(path.read_text().replace('Length: 13', 'Length: 24'))
            with self.assertRaisesRegex(ValueError, 'radar.make'):
                audit(package, source)

    def test_inherited_default_tick_and_missing_sequence_are_rejected(self):
        from packaging.audit_network_payload import audit
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            content = '^Base:\n\tDefaults:\n\t\tTick: 80\nradar:\n\tInherits: ^Base\n\tmake:\n\t\tLength: 13\n'
            for mod in (source, package): (mod / 'sequences/test.yaml').write_text(content)
            audit(package, source)
            (package / 'sequences/test.yaml').write_text(content.replace('Tick: 80', 'Tick: 40'))
            with self.assertRaisesRegex(ValueError, 'radar.make'): audit(package, source)
            (package / 'sequences/test.yaml').write_text('radar:\n\tidle:\n\t\tLength: 13\n')
            with self.assertRaisesRegex(ValueError, 'radar.make'): audit(package, source)

    def test_explicit_frames_removal_resets_inherited_sequence_only(self):
        from packaging.audit_network_payload import animations, audit
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            content = ('^Base:\n\tmake:\n\t\tFrames: 0, 4, 7\n\t\tTick: 80\n'
                       'radar:\n\tInherits: ^Base\n\tmake:\n\t\t-Frames:\n'
                       'plant:\n\tInherits: ^Base\n')
            for mod in (source, package):
                (mod / 'sequences/test.yaml').write_text(content)
            timings = animations(package)
            self.assertEqual(timings['radar.make'][1:3], ('80', ''))
            self.assertEqual(timings['plant.make'][1:3], ('80', '0, 4, 7'))
            audit(package, source)
            (package / 'sequences/test.yaml').write_text(content.replace('\t\t-Frames:\n', ''))
            with self.assertRaisesRegex(ValueError, 'radar.make'):
                audit(package, source)

    def test_added_or_removed_rule_file_is_rejected(self):
        from packaging.audit_network_payload import audit
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            (package / 'mod.yaml').write_text('Rules:\nSequences:\n\tra2|sequences/test.yaml\n')
            with self.assertRaisesRegex(ValueError, 'simulation rule list'): audit(package, source)

    def test_core_rotation_accepts_only_reviewed_animation_timing(self):
        import json
        import shutil
        from packaging.audit_network_payload import audit, animations
        with tempfile.TemporaryDirectory() as folder:
            source, package = self.fixture(folder)
            canonical = Path(folder) / 'mods/ra2'
            shutil.copytree(source, canonical)
            for mod in (canonical, package):
                p = mod / 'mod.yaml'
                p.write_text('Metadata:\n\tCompatibility: test-core\n' + p.read_text())
            contracts = Path(folder) / 'packaging'
            contracts.mkdir()
            (contracts / 'network-animation-contract.json').write_text(json.dumps({
                'schema': 1, 'animations': animations(canonical)}))
            audit(package, canonical)
            for mod in (canonical, package):
                p = mod / 'mod.yaml'
                p.write_text(p.read_text().replace('test-core', 'next-core'))
            audit(package, canonical)
            package_metadata = package / 'mod.yaml'
            package_metadata.write_text(package_metadata.read_text().replace('next-core', 'test-core'))
            with self.assertRaisesRegex(ValueError, 'Packaged multiplayer compatibility'):
                audit(package, canonical)
            package_metadata.write_text(package_metadata.read_text().replace('test-core', 'next-core'))
            for mod in (canonical, package):
                p = mod / 'sequences/test.yaml'
                p.write_text(p.read_text().replace('Length: 13', 'Length: 24'))
            with self.assertRaisesRegex(ValueError, 'contract changed'):
                audit(package, canonical)
