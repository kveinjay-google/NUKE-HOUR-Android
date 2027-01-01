"""Offline Android 1.0 (235) snapshot verifier. Python 3.11 or later."""
import ast
import hashlib
import json
import posixpath
from pathlib import Path
import re
import stat
import sys
import xml.etree.ElementTree as ET

INDEX = 'SOURCE-SHA256.txt'
META = 'SOURCE-ORIGIN.json'
APP = 'android/OpenRA.Android/'
SOURCE = '19753384b6c960fbd3379cad80b36b877f905eec7fb976c3c505238920883e29'
DELUXE = 'd6c606244dafcb98cd3eed7ef1193b6c67dd51ffa14b48b6e12649f11dd5df01'
CORE = 'fb875f0e66dee7a5bdf88e95afe89d9a89c0af6835c31d27fc6b7a270338c0a8'
SCHEMA = 'engine/OpenRA.Mods.Common/Saves/snapshot-schema-v1.json'
SCHEMA_DIGEST = 'ba7d45697e098d41ceb0a3bf6cf21d15d55cf47e319eaf91828913d2931cec88'
GPL = 'e79e9c8a0c85d735ff98185918ec94ed7d175efc377012787aebcf3b80f0d90b'
NETWORK = 'packaging/nukehour-compatibility-inputs.txt'
TRANSFORM = 'packaging/android/prepare_vip_candidate.py'
MANIFEST = 'packaging/ios/public_clean_manifest.json'
DISCLOSURES = {INDEX, META, 'edition-changes.json', 'README.md', 'check_source.py',
               'public-text-licenses.json', 'BUILD.md', 'build-inputs.json', 'prepare_source.py'}
RECEIPT = '6f54aea7010a5dc5e6e21d85151657ba36c2b03cd0c866707b9df92cdcb50244'
APKS = {'standard':'3d22854bc306c0a45303f0087edab2e03ec60eeb52c19c7da36b90c69e5e5f74',
        'deluxe':'fdd838b78d6efcb9d694609ec9f5a478c03dc506ee4fd1c6f4e8037da3dfcd81'}
ADDITIONS = set("""
engine/OpenRA.Platforms.Default/OpenRA.Platforms.Default.dll.config
android/native/tests/bitmap-pixels-test.c
android/tests/test_gles3_feature_contract.py
packaging/tests/test_android_video_native_pixels.py
packaging/tests/test_ingame_save_browser.py
packaging/tests/test_mobile_memory_startup.py
packaging/tests/test_save_compatibility_gate.py
packaging/tests/test_android_document_picker.py
packaging/tests/test_android_local_session_lifecycle.py
""".split())
HD = 'mods/ra2/sequences/production-cameos-hd.yaml'
OVERRIDE = 'packaging/ios/public-resources/sequences/production-cameos-hd.yaml'
RETIRED = 'mods/ra2/sequences/production-cameos-large.yaml'
CLEAN = 'packaging/android/clean_runtime_assets.py'
PRODUCTION_ADD = set("""
OpenRA.Mods.RA2/Content/RetailGeneratedPackage.cs
OpenRA.Mods.RA2/Content/RetailInstallPass.cs
OpenRA.Mods.RA2/Widgets/SovietHomeButtonWidget.cs
OpenRA.Mods.RA2/Widgets/SovietHomeWidget.cs
android/OpenRA.Android/AndroidRuntimeInventory.cs
android/OpenRA.Android/AndroidStartupMetrics.cs
android/OpenRA.Android/MainActivityStartup.cs
engine/OpenRA.Game/Network/LocalSavePreflight.cs
engine/OpenRA.Game/Network/SaveDirectory.cs
engine/OpenRA.Game/Support/MobileStartup.cs
engine/OpenRA.Mods.Common/Widgets/SovietFrontEnd.cs
""".split())


def require(value, message):
    if not value:
        raise ValueError(message)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read_tree(root):
    require(root.is_dir() and not root.is_symlink(), 'Root')
    files, dirs, folded = {}, set(), set()
    pending = [root]
    while pending:
        for entry in pending.pop().iterdir():
            rel = entry.relative_to(root).as_posix()
            st = entry.lstat()
            if rel == '.git' and (stat.S_ISDIR(st.st_mode) or stat.S_ISREG(st.st_mode)):
                continue
            require(len(folded) < 4800 and rel.casefold() not in folded and len(rel) <= 512 and
                    re.fullmatch(r'[A-Za-z0-9._/-]+', rel) and not entry.name.startswith('.') and
                    not entry.name.endswith('.'), 'Unexpected path')
            folded.add(rel.casefold())
            if stat.S_ISDIR(st.st_mode):
                dirs.add(rel)
                pending.append(entry)
                continue
            require(stat.S_ISREG(st.st_mode) and st.st_nlink == 1 and
                    0 < st.st_size <= 12 * 1024**2, 'Unexpected input')
            data = entry.read_bytes()
            require(len(data) == st.st_size and b'\0' not in data, 'Binary or changed file')
            data.decode('utf-8')
            files[rel] = data
    require(dirs == {p.as_posix() for k in files for p in Path(k).parents if p.as_posix() != '.'},
            'Unexpected directory')
    return files


def network(root, files):
    paths = set()
    items = [x.strip() for x in files[NETWORK].decode().splitlines()
             if x.strip() and not x.strip().startswith('#')]
    for pattern in sorted(items, key=lambda p:p.startswith('!')):
        glob = pattern.lstrip('!')
        require(not glob.startswith('/') and '..' not in glob.split('/') and not glob.startswith('.'), 'Glob')
        hits = {p.relative_to(root).as_posix() for p in root.glob(glob) if p.is_file()}
        if pattern.startswith('!'):
            paths.difference_update(hits)
        else:
            require(hits, 'Network inputs')
            paths.update(hits)
    h = hashlib.sha256()
    for k in sorted(paths):
        for chunk in (k.encode(), files[k]):
            h.update(len(chunk).to_bytes(8, 'big'))
            h.update(chunk)
    require(len(paths) == 257 and h.hexdigest() == CORE and CORE.encode() in files['mods/ra2/mod.yaml'],
            'Network agreement')
    return paths


def variants(files):
    pairs = [ast.literal_eval(n.value) for n in ast.parse(files[TRANSFORM]).body if
             isinstance(n, ast.Assign) and len(n.targets) == 1 and
             isinstance(n.targets[0], ast.Name) and n.targets[0].id == 'replacements']
    require(len(pairs) == 1 and len(pairs[0]) == 6, 'Edition definition')
    result = {}
    for k, edits in pairs[0].items():
        data = files[k]
        for old, new in edits:
            require(old and old.encode() in data, 'Edition input')
            data = data.replace(old.encode(), new.encode())
        require(data != files[k], 'Edition output')
        result[k] = data
    return result


def build_inputs(files):
    """Resolve local Android, test, validator and audit project inputs, without MSBuild."""
    projects, packages, native = {}, {}, []
    for path in sorted(k for k in files if k.endswith(('.csproj', '.props'))):
        xml = ET.fromstring(files[path])
        engine = xml.findtext('.//EngineRootPath')
        refs = set()
        for node in xml.iter():
            if node.tag == 'PackageReference':
                name, version = node.attrib['Include'], node.attrib['Version']
                row = packages.setdefault(name, dict(version=version, declaredIn=[]))
                require(row['version'] == version, 'Package version drift')
                row['declaredIn'].append(path)
                continue
            if node.tag not in {'Import','ProjectReference','Compile','Content','None',
                                'EmbeddedResource','AndroidAsset','AndroidNativeLibrary','AndroidJavaSource'}:
                continue
            ref = node.get('Project') if node.tag == 'Import' else node.get('Include')
            if not ref or ref == '$(NukeHourAndroidAssetsProps)':
                continue
            ref = ref.replace('$(EngineRootPath)', engine or '$(EngineRootPath)').replace('\\', '/')
            normalized = posixpath.normpath(posixpath.join(posixpath.dirname(path), ref))
            require('$(' not in normalized and not normalized.startswith(('/', '../')), 'Project path')
            if node.tag == 'AndroidNativeLibrary':
                native.append(normalized)
            elif '/**/*.' in normalized or normalized.startswith('**/*.'):
                prefix, ext = normalized.split('**/*.')
                require(any(k.startswith(prefix) and k.endswith('.'+ext) for k in files), 'Empty project glob')
            else:
                require(normalized in files, 'Missing project input '+normalized)
                refs.add(normalized)
        projects[path] = sorted(refs)
    require(len(projects) == 14 and len(native) == 3, 'Project count')
    return dict(projects=projects, directPackageReferences=packages, nativeOutputs=sorted(native),
                additionalFrozenInputs=sorted(ADDITIONS), omittedRuntimeFiles=2282,
                omittedLauncherIcon=APP+'Resources/mipmap-nodpi/nuke_hour.png',
                generatedProps='NukeHourAndroidAssetsProps', compileTarget='net8.0-android',
                generatedValidatorInput='EngineAssembly', abi='android-arm64')


def adapted_clean(files):
    """Only omit the unused staging read when all release-specific conditions hold."""
    require(sha(files[CLEAN]) == '9030dc42b31790dfacd8f57c78f5c3144b81f765e8460e079d53a69de8b81f30',
            'Unexpected Android staging script')
    for name in (MANIFEST, 'packaging/public-content-manifest.json'):
        rows = json.loads(files[name])['files']
        require([x for x in rows if x['path'] == RETIRED] ==
                [dict(path=RETIRED, public=False, bundle=False)], 'Retired sequence policy')
    require(RETIRED not in files and not any('production-cameos-large' in k for k in files) and
            b'production-cameos-large' not in files['mods/ra2/mod.yaml'] and
            b'ra2|sequences/production-cameos-hd.yaml' in files['mods/ra2/mod.yaml'] and
            files[HD] == files[OVERRIDE] and
            sha(files[HD]) == '09d634294edc7cd5ae09b59c5ede238842744a8d5657125ec99abd08e0a2270c',
            'Active sequence policy')
    ledger = json.loads(files['public-text-licenses.json'])
    require(all('production-cameos-large' not in x['runtimePath'] for x in ledger.values()) and
            ledger[HD]['packagedSha256'] == '491b7cb9c44caf44afed9035d5186450b4921223cce4943a3f3e2e819b4073c3',
            'Runtime sequence policy')
    before = b"for sequence_name in ('production-cameos-hd.yaml', 'production-cameos-large.yaml'):"
    after = b"for sequence_name in ('production-cameos-hd.yaml',):"
    require(files[CLEAN].count(before) == 1, 'Sequence loop')
    result = files[CLEAN].replace(before, after)
    ast.parse(result)
    return result


def verify_files(root, files, pin=None):
    index = ''.join(f'{sha(files[k])}  {k}\n' for k in sorted(files) if k != INDEX).encode()
    require(files[INDEX] == index and (pin is None or sha(index) == pin), 'File index or pin')
    meta = json.loads(files[META])
    require(len(files) == 3158 and meta['sourceIndices'] == {'standard':SOURCE, 'deluxe':DELUXE} and
            set(meta['sources']) == files.keys() - DISCLOSURES and PRODUCTION_ADD <= files.keys() and
            meta['scope'] == 'release-source' and 'published' not in meta and
            meta['product'] == 'NUKE HOUR Android 1.0 (235)' and meta['buildReceiptSha256'] == RECEIPT and
            meta['apkSha256'] == APKS and meta['networkSha256'] == CORE and
            meta['runtimeFiles'] == 2664 and meta['runtimeTexts'] == 382, 'Source identity')
    require(ADDITIONS <= files.keys() and json.loads(files['build-inputs.json']) == build_inputs(files),
            'Build inputs')
    require(set(meta['adapted']) == {k for k, row in meta['sources'].items()
                                   if row['exportedSha256'] != row['inputSha256']}, 'Source adjustments')
    adapted_clean(files)
    for k, row in meta['sources'].items():
        require(row['exportedSha256'] == sha(files[k]) and
                re.fullmatch('[a-f0-9]{64}', row['inputSha256']), 'Source identity row')
    require(json.loads(files['packaging/nukehour-version.json']) ==
            dict(schema=1, version='1.0', platform='android', build=235, channel='stable'), 'Version')
    props = ET.fromstring(files['packaging/nukehour-version.props'])
    require(props.findtext('.//NukeHourBuildNumber') == '235' and
            props.findtext('.//NukeHourProductVersion') == '1.0', 'Version properties')
    for k in ['LICENSE', 'engine/COPYING', APP+'Assets/licenses/OpenRA.txt', APP+'Assets/licenses/NUKE-HOUR.txt']:
        require(sha(files[k]) == GPL, 'GPL notice')
    texts = json.loads(files['public-text-licenses.json'])
    require(len(texts) == 382 and len({x['runtimePath'] for x in texts.values()}) == 382 and
            all(row['license'].strip() and row['sha256'] == sha(files[k]) for k,row in texts.items()) and
            sum(row['sha256'] != row['packagedSha256'] for row in texts.values()) == 6, 'Text ledger')
    require('mods/ra2/production-cameo-restoration.tsv' in texts and
            all(k in texts for k in ('engine/VERSION', 'mods/ra2/AUTHORS',
                                     'mods/ra2/uibits/supporter-emoji/LICENSE-GRAPHICS')), 'Other text')
    require(sha(files[SCHEMA]) == SCHEMA_DIGEST and
            {k:sha(files[k]) for k in files if k.startswith('packaging/save-snapshot-baselines/')} ==
            meta['baselines'] and len(meta['baselines']) == 4, 'Save snapshots')
    schema = json.loads(files[SCHEMA])
    require([len(schema[k]) for k in ('types', 'callbacks', 'resourceTypes')] == [2353,1518,558],
            'Save schema')
    paths = network(root, files)
    alt = variants(files)
    require(not paths.intersection(alt) and SCHEMA not in alt and
            {k:dict(standard=sha(files[k]),deluxe=sha(v)) for k,v in alt.items()} ==
            json.loads(files['edition-changes.json']), 'Edition output')
    project = APP + 'OpenRA.Android.csproj'
    for tree, package in ((files, 'com.openra.android.personal'), (alt, 'com.nukehour.android.vip')):
        xml = ET.fromstring(tree[project])
        require(xml.findtext('.//ApplicationId') == package and xml.findtext('.//PublicClean') == 'true',
                'Edition configuration')
    word = files['engine/OpenRA.Mods.Common/Widgets/SovietFrontEnd.cs']
    require(b'WordBreak = 1008;' in word and b'WordSpace = 112;' in word, 'Wordmark')
    invoked = set(re.findall(r'\btest_[a-z_]+', files['packaging/android/build-public-clean.sh'].decode()))
    require(len(invoked) == 14 and all(f'packaging/tests/{name}.py' in files for name in invoked),
            'Packaging tests')
    require(sum(k.startswith('engine/OpenRA.Test/') and k.endswith('.cs') for k in files) == 560,
            'Engine test sources')
    require({'packaging/audit_ios_native_metal.py', 'packaging/refresh_ios_public_manifest.py'} <= files.keys(),
            'Shared imports')
    for k in [MANIFEST, 'packaging/public-content-manifest.json']:
        d = json.loads(files[k])
        require(all('sourceReview' not in x for x in d.get('trees', []) + d['files']) and
                all(x.get('public') and x.get('bundle', True) or set(x) == {'path','public','bundle'}
                    for x in d['files']), 'Manifest sanitization')
    return dict(status='PASS',sourceFiles=len(files),networkInputs=len(paths),runtimeTexts=len(texts),
                editionDifferences=len(alt),indexSha256=sha(index),scope='release-source')


def verify(root, pin=None):
    return verify_files(root, read_tree(root), pin)


if __name__ == '__main__':
    require(len(sys.argv) <= 2, 'Usage: check_source.py [expected-index-sha256]')
    print(json.dumps(verify(Path(__file__).resolve().parent, sys.argv[1] if len(sys.argv) > 1 else None), indent=2))
