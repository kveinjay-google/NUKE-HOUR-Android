"""Check release allowlisting using metadata only, without loading the artwork."""
import importlib.util
import json
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('android_gate', ROOT / 'packaging/android/clean_runtime_assets.py')
gate = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(gate)
policy = gate.policy


class ReviewedActorAssetsTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        path = Path(policy.__file__).parent / 'ios/public_clean_manifest.json'
        cls.manifest = json.loads(path.read_text())
        cls.reviewed = gate.reviewed_actor_assets(cls.manifest)
        cls.model = next(p for p in cls.reviewed if p.endswith('.vxl'))
        cls.east = next(p for p, e in cls.reviewed.items() if e.get('origin') == 'adapted-photo-and-model')
        cls.frontier = next(p for p in cls.reviewed if policy._frontier_path(p))
        cls.longmen = next(p for p in cls.reviewed if p.startswith(gate.LONGMEN_SCOPE + '/'))
        cls.inventory = {p: dict(e, apk_path=gate.apk_path(p)) for p, e in cls.reviewed.items()}
        cls.names = [e['apk_path'] for e in cls.inventory.values()]

    def change(self, path, **changes):
        files = [dict(e, **changes) if e['path'] == path else e for e in self.manifest['files']]
        return dict(self.manifest, files=files)

    def test_release_231_ledger_coverage_and_pairing(self):
        self.assertEqual(1075, len(self.reviewed))
        voxels = {p[:-4] for p in self.reviewed if p.endswith('.vxl')}
        self.assertEqual(188, len(voxels))
        self.assertSetEqual(voxels, {p[:-4] for p in self.reviewed if p.endswith('.hva')})
        self.assertEqual(3, sum(e.get('origin') == 'adapted-photo-and-model' for e in self.reviewed.values()))
        for path, entry in self.reviewed.items():
            self.assertTrue(gate.resource_allowed(entry, {}, self.reviewed), path)
            self.assertFalse(gate.resource_allowed(entry, {}), path)
        self.assertEqual(ROOT / 'ios/OpenRA.iOS/licenses/EastAsia.txt', gate.source_for(policy.EASTASIA_NOTICE))
        gate.validate_reviewed_inventory(self.inventory.values(), self.reviewed)
        gate.validate_archive_names(self.names, self.reviewed)

    def test_missing_credits_or_actor_cannot_pass(self):
        for path in (self.east, self.frontier, self.longmen, policy.EASTASIA_NOTICE):
            with self.subTest(path=path):
                without = [e for e in self.manifest['files'] if e['path'] != path]
                with self.assertRaises(ValueError):
                    gate.reviewed_actor_assets(dict(self.manifest, files=without))
                with self.assertRaises(ValueError):
                    gate.validate_reviewed_inventory([e for k, e in self.inventory.items() if k != path], self.reviewed)

    def test_changed_provenance_and_denials_are_binding(self):
        for path in (self.east, self.frontier, self.longmen, policy.EASTASIA_NOTICE):
            for field, value in (('license', 'changed'), ('sha256', 'f' * 64), ('public', False),
                                 ('origin', 'unknown'), ('bundle', False)):
                with self.subTest(path=path, field=field), self.assertRaises(ValueError):
                    gate.reviewed_actor_assets(self.change(path, **{field: value}))

    def test_provenance_veto_and_other_models_stay_forbidden(self):
        record = self.reviewed[self.model]
        for origin in ({'origin': 'romanovs-vengeance'}, {'origin': 'openra-ra2', 'sha256': 'changed'}):
            self.assertFalse(gate.resource_allowed(record, {self.model: origin}, self.reviewed))
        for path in ('mods/ra2/extra.vxl', 'mods/ra2/custom.HVA', 'mods/ra2/extra.mix',
                     self.frontier + '.fake.shp', self.longmen + '.fake.png', self.east.upper()):
            self.assertFalse(gate.resource_allowed(dict(record, path=path), {}, self.reviewed), path)
        for extra in (record, dict(record, path=self.model + '.png')):
            with self.assertRaises(ValueError):
                gate.reviewed_actor_assets(dict(self.manifest, files=[*self.manifest['files'], extra]))

    def test_inventory_cannot_relabel_a_model_or_change_its_hash(self):
        original = self.inventory[self.model]
        others = [e for path, e in self.inventory.items() if path != self.model]
        for field, value in (('sha256', 'f' * 64), ('origin', 'unknown'), ('size', 1),
                             ('apk_path', 'assets/runtime/substitute.vxl'), ('path', 'mods/ra2/other.vxl')):
            with self.subTest(field=field), self.assertRaises(ValueError):
                gate.validate_reviewed_inventory([*others, dict(original, **{field: value})], self.reviewed)
        with self.assertRaises(ValueError):
            gate.validate_reviewed_inventory([*self.inventory.values(), original], self.reviewed)

    def test_archive_cannot_add_duplicate_rename_or_omit_models(self):
        name = gate.apk_path(self.model)
        for extra in ('assets/rogue.hva', 'assets/runtime/foreign.VXL', name, name.upper(),
                      'assets/ra2.mix', 'assets/other.bik'):
            with self.subTest(extra=extra), self.assertRaises(ValueError):
                gate.validate_archive_names([*self.names, extra], self.reviewed)
        with self.assertRaises(ValueError):
            gate.validate_archive_names([item for item in self.names if item != name], self.reviewed)


if __name__ == '__main__':
    unittest.main()
