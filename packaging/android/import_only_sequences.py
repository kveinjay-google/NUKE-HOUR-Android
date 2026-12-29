"""Stage resource-import-only sequence adapters without changing gameplay rules.

Soviet radar/service-depot animation definitions are already used by the game and
load their SHPs exclusively from the user's retail import. Donor blocks supply valid retail art metadata; make timing retains the reviewed
canonical contract because completion changes synchronized gameplay state.
The owning player palette still supplies faction colours.
"""
import hashlib
import re
from pathlib import Path

CAMEO_FALLBACKS = {
    'bits/cameos/diskicon.shp': 'cameomd|diskicon.shp',
    'bits/cameos/ggunicon.shp': 'cameomd|ggunicon.shp',
    'bits/cameos/gtncicon.shp': 'cameomd|gtncicon.shp',
    # Slaves have no retail build button; use their mining vehicle's cameo.
    'bits/cameos/slavicon.shp': 'cameomd|sminicon.shp',
    'bits/cameos/ydomicon.shp': 'nradicon.shp',
    'bits/cameos/yfixicon.shp': 'rfixicon.shp',
    'bits/cameos/yhvricon.shp': 'hovricon.shp',
    'bits/cameos/yrcyicon.png': 'cameomd|grndicon.shp',
    'bits/cameos/ytnkicon.shp': 'cameomd|ytnkicon.shp',
}


# Low-resolution retail cameos are also safe at the HD/wide/large sequence IDs;
# the image widget scales a single icon frame and no animation fields change.
PNG_FALLBACKS = {
    'uibits/production-cameos-additions/bfrt.png': 'bfrticon.shp',
    'uibits/production-cameos-additions/garobo.png': 'rbccicon.shp',
    'uibits/production-cameos-additions/robo.png': 'roboicon.shp',
    'uibits/production-cameos-additions/nabnkr.png': 'cameomd|bnkricon.shp',
    'uibits/production-cameos-hd/yuri/yacnst.png': 'cameomd|ypcvicon.shp',
    'uibits/production-cameos-wide/yuri/yacnst.png': 'cameomd|ypcvicon.shp',
}


def blocks(text):
    """Return top-level MiniYaml spans, including the separating whitespace."""
    matches = list(re.finditer(r'(?m)^([^\s#][^:\n]*):[^\n]*\n', text))
    return {m.group(1): (m.start(), matches[i + 1].start() if i + 1 < len(matches) else len(text))
            for i, m in enumerate(matches)}


def donor_block(text, donor, target):
    start, end = blocks(text)[donor]
    return target + text[start + len(donor):end]


def rewrite_sequences(path, text, soviet_text, excluded):
    if path == 'mods/ra2/sequences/yuri-structures.yaml':
        # These complete blocks replace all excluded temperate/snow depot/dome
        # art and their make/repair/bib sequences with known retail definitions.
        for target, donor in (('yadome', 'naradr'), ('yadept', 'nadept')):
            prefix = 'mods/ra2/bits/structures/yg' + ('dome' if target == 'yadome' else 'dept')
            if not any(p.startswith(prefix) for p in excluded):
                continue
            start, end = blocks(text)[target]
            replacement = donor_block(soviet_text, donor, target)
            # Art substitutions must never alter lockstep build completion.
            canonical = text[start:end]
            pattern = r"(?m)^\tmake:\n.*?(?=^\t[^\t]|\Z)"
            original_make = re.search(pattern, canonical, re.S).group()
            replacement_make = re.search(pattern, replacement, re.S).group()
            for field in ("Length", "Tick"):
                value = re.search(r"(?m)^\t\t" + field + r": .+$", original_make)
                if value:
                    replacement_make = re.sub(r"(?m)^\t\t" + field + r": .+\n", "", replacement_make)
                    replacement_make = replacement_make.rstrip("\n") + "\n" + value.group() + "\n"
            replacement = re.sub(pattern, lambda _: replacement_make, replacement, flags=re.S)
            text = text[:start] + replacement + text[end:]
    for source, replacement in {**CAMEO_FALLBACKS, **PNG_FALLBACKS}.items():
        if 'mods/ra2/' + source in excluded:
            text = text.replace(source, replacement)
    return text


def transform_sequences(entries, out, excluded):
    by_path = {e['path']: e for e in entries}
    donor = by_path['mods/ra2/sequences/soviet-structures.yaml']
    soviet_text = Path(donor['source']).read_text()
    result = []
    for original in entries:
        entry = dict(original)
        path = entry['path']
        if path.startswith('mods/ra2/sequences/') and path.endswith('.yaml'):
            source = Path(entry['source'])
            text = source.read_text()
            rewritten = rewrite_sequences(path, text, soviet_text, excluded)
            if rewritten != text:
                staged = Path(out) / 'import-only-sequences' / path
                staged.parent.mkdir(parents=True, exist_ok=True)
                data = rewritten.encode('utf-8')
                staged.write_bytes(data)
                entry.update(source=str(staged), sha256=hashlib.sha256(data).hexdigest(),
                             size=len(data), generated_from=str(source),
                             provenance='Retail-import animation and cameo fallback; no bundled retail art')
        result.append(entry)
    return result
