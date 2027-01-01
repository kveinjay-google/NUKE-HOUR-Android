import importlib.util
import json
import re
import pathlib
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('import_only_sequences', ROOT / 'packaging/android/import_only_sequences.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class ImportOnlySequencesTest(unittest.TestCase):
    def setUp(self):
        self.excluded = {f['path'] for f in json.loads((ROOT / 'docs/legal/public-bits-provenance.json').read_text())['files']
                         if f['origin'] == 'romanovs-vengeance'}
        self.soviet = (ROOT / 'mods/ra2/sequences/soviet-structures.yaml').read_text()

    def test_donor_art_preserves_canonical_make_timing_and_other_metadata(self):
        path = 'mods/ra2/sequences/yuri-structures.yaml'
        result = module.rewrite_sequences(path, (ROOT / path).read_text(), self.soviet, self.excluded)
        for target, donor in [('yadome', 'naradr'), ('yadept', 'nadept')]:
            start, end = module.blocks(result)[target]
            original = (ROOT / path).read_text()
            original_start, original_end = module.blocks(original)[target]
            pattern = r"(?m)^\tmake:\n.*?(?=^\t[^\t]|\Z)"
            expected_make = re.search(pattern, original[original_start:original_end], re.S).group()
            actual_make = re.search(pattern, result[start:end], re.S).group()
            for field in ("Length", "Tick"):
                field_pattern = r"(?m)^\t\t" + field + r": .+$"
                self.assertEqual(re.findall(field_pattern, expected_make), re.findall(field_pattern, actual_make), target)
            self.assertEqual(re.sub(pattern, "", result[start:end], flags=re.S),
                             re.sub(pattern, "", module.donor_block(self.soviet, donor, target), flags=re.S))
        for item in self.excluded:
            if '/structures/' in item:
                self.assertNotIn(pathlib.Path(item).name, result)

    def test_excluded_cameos_use_imported_resources(self):
        for path in (ROOT / 'mods/ra2/sequences').glob('*.yaml'):
            result = module.rewrite_sequences('mods/ra2/sequences/' + path.name, path.read_text(), self.soviet, self.excluded)
            for item in self.excluded:
                self.assertNotIn(item.removeprefix('mods/ra2/'), result)

    def test_all_excluded_png_references_use_single_frame_retail_icons(self):
        excluded = {'mods/ra2/' + name for name in module.PNG_FALLBACKS}
        replacements = 0
        for path in (ROOT / 'mods/ra2/sequences').glob('*.yaml'):
            original = path.read_text()
            result = module.rewrite_sequences('mods/ra2/sequences/' + path.name, original, self.soviet, excluded)
            for name, fallback in module.PNG_FALLBACKS.items():
                count = original.count(name)
                replacements += count
                self.assertNotIn(name, result)
                if count:
                    self.assertGreaterEqual(result.count(fallback), count)
            self.assertEqual([line for line in original.splitlines() if 'Filename:' not in line],
                             [line for line in result.splitlines() if 'Filename:' not in line])
        self.assertGreaterEqual(replacements, len(module.PNG_FALLBACKS))

    def test_no_exclusions_preserves_sequences(self):
        path = 'mods/ra2/sequences/yuri-structures.yaml'
        text = (ROOT / path).read_text()
        self.assertEqual(text, module.rewrite_sequences(path, text, self.soviet, set()))


if __name__ == '__main__':
    unittest.main()
