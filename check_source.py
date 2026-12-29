"""Offline checks for a clean Android 233 source snapshot. Requires Python 3.11."""
import ast
import hashlib
import json
from pathlib import Path
import re
import stat

HERE = Path(__file__).resolve().parent
INDEX = 'SOURCE-SHA256.txt'


def require(value, reason):
    if not value:
        raise ValueError(reason)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def verify(root):
    root = root.resolve(strict=True)
    files = {}
    pending = [root]
    while pending:
        directory = pending.pop()
        for entry in directory.iterdir():
            rel = entry.relative_to(root).as_posix()
            st = entry.lstat()
            if rel == '.git' and (stat.S_ISDIR(st.st_mode) or stat.S_ISREG(st.st_mode)):
                continue
            require(not entry.is_symlink(), 'Symlink')
            if stat.S_ISDIR(st.st_mode):
                pending.append(entry)
                continue
            require(stat.S_ISREG(st.st_mode) and 0 < st.st_size <= 12 * 1024**2, 'Unexpected input')
            require(re.fullmatch('[A-Za-z0-9._/-]+', rel), 'Unexpected filename')
            data = entry.read_bytes()
            require('\0' not in data.decode(), 'Binary input')
            files[rel] = data
    require(len(files) == 2550, 'File count')
    index = ''.join(f'{sha(files[k])}  {k}\n' for k in sorted(files) if k != INDEX).encode()
    require(index == files[INDEX], 'Source inventory or file digest')
    meta = json.loads(files['SOURCE-ORIGIN.json'])
    require(json.loads(files['packaging/nukehour-version.json']) == dict(
            schema=1, version='1.0', platform='android', build=233, channel='stable'), 'Version')
    require(sha(files['LICENSE']) == sha(files['engine/COPYING']) ==
            'e79e9c8a0c85d735ff98185918ec94ed7d175efc377012787aebcf3b80f0d90b', 'License')
    texts = json.loads(files['public-text-licenses.json'])
    require(len(texts) == 378 and all(row['license'].strip() and row['sha256'] == sha(files[k])
                                     for k,row in texts.items()), 'Text ledger')
    schema = files['engine/OpenRA.Mods.Common/Saves/snapshot-schema-v1.json']
    require(schema == files['packaging/save-snapshot-baselines/v1-mac25-ios232.json']
            and sha(schema) == meta['saves']['schemaSha256'], 'Save schema')
    paths = set()
    items = [x.strip() for x in files['packaging/nukehour-compatibility-inputs.txt'].decode().splitlines()
             if x.strip() and not x.strip().startswith('#')]
    for pattern in sorted(items, key=lambda p:p.startswith('!')):
        glob = pattern.lstrip('!')
        require(not glob.startswith('/') and '..' not in glob.split('/') and not glob.startswith('.'), 'Glob')
        hits = {p.relative_to(root).as_posix() for p in root.glob(glob) if p.is_file()}
        if pattern.startswith('!'):
            paths.difference_update(hits)
        else:
            require(hits, 'Network input')
            paths.update(hits)
    h = hashlib.sha256()
    for k in sorted(paths):
        for chunk in (k.encode(), files[k]):
            h.update(len(chunk).to_bytes(8, 'big'))
            h.update(chunk)
    require(len(paths) == 257 and h.hexdigest() == meta['network']['sha256']
            and h.hexdigest().encode() in files['mods/ra2/mod.yaml'], 'Network agreement')
    source = files['packaging/android/prepare_vip_candidate.py']
    [changes] = [ast.literal_eval(n.value) for n in ast.parse(source).body if isinstance(n, ast.Assign)
                 and len(n.targets) == 1 and isinstance(n.targets[0], ast.Name) and n.targets[0].id == 'replacements']
    expected = json.loads(files['edition-changes.json'])
    require(len(changes) == 6 and changes.keys() == expected.keys() and not paths.intersection(changes), 'Edit scope')
    for k, edits in changes.items():
        data = files[k]
        for old, new in edits:
            require(old.encode() in data, 'Edition input')
            data = data.replace(old.encode(), new.encode())
        require(dict(standard=sha(files[k]), deluxe=sha(data)) == expected[k], 'Edition output')
    return {'status':'PASS', 'sourceFiles':len(files), 'networkInputs':len(paths), 'runtimeTexts':len(texts),
            'editionDifferences':len(changes), 'indexSha256':sha(index)}


if __name__ == '__main__':
    print(json.dumps(verify(HERE), indent=2))
