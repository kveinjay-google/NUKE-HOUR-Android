#!/usr/bin/env python3
"""Prepare a reviewed Android runtime allowlist and audit the actual final APK.

Source assets remain untouched. PublicClean builds must consume generated props.
"""
import argparse
import hashlib
import json
import re
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT))
from packaging import public_bundle_audit as policy

LONGMEN_SCOPE = 'mods/ra2/bits/longmen'
# Bind the Android allowance to the reviewed 21-building export, independently
# of any inventory generated while assembling the APK.
LONGMEN_TREE_SHA256 = '6cacc60204053547c80a313fe4f410f7f34a3f474520bcecfacdfdf38c3de90d'
IDENTITY = ('category', 'license', 'origin', 'size', 'sha256')
MODEL_EXTENSIONS = ('.vxl', '.hva')
PUBLIC_CATEGORIES = {'engine-source', 'project-original', 'redistributable-third-party'}
VIDEO_NAMES = ('menu-background.mp4', 'ios-home-background.mp4')
REVIEWED_TYPOGRAPHY = {
    'mods/ra2/uibits/supporter-emoji/atlas.png': 'b6f1c18d6507d2d613ce6c51a5e31b933a5d795665a52a0c28f043f256db8ff7',
    'mods/ra2/uibits/supporter-emoji/catalog.json': 'd9eb48f027ca2c874257f781c97d842b874737e17305c03bdad6f327acffdc32',
    'mods/ra2/uibits/supporter-emoji/LICENSE-GRAPHICS': '8ae9438818c26e4873b91d8c6ad620526c011e27e125677f13031eda903f007c',
}
FORBIDDEN = ('.mix', '.bag', '.idx', '.bik', '.vqa', '.vxl', '.hva', '.aud', '.oramap', '.map', '.yrm', '.mpr', '.mmx', '.yro')


def sha(data):
    return hashlib.sha256(data).hexdigest()


def latest_approvals(manifests):
    # The latest reviewed policy is authoritative, including explicit denials.
    return {entry['path']: entry for manifest in manifests for entry in manifest['files']}


def protected_path(path):
    name = path.casefold()
    return (name == policy.EASTASIA_NOTICE.casefold()
            or name.startswith((policy.EASTASIA_SCOPE + '/', LONGMEN_SCOPE + '/'))
            or policy._frontier_path(name))


def reviewed_actor_assets(manifest):
    """Cross-check both independent actor ledgers, the attribution and the Longmen tree."""
    entries = policy._manifest_entries(manifest)
    east = policy._eastasia_records()
    frontier = policy._frontier_records()
    for name, record in east.items():
        if not policy._eastasia_entry_matches(entries.get(name), record, name):
            raise ValueError('East Asia ledger mismatch: ' + name)
    for name, record in frontier.items():
        if any(entries.get(name, {}).get(key) != record[key] for key in IDENTITY):
            raise ValueError('Frontiers ledger mismatch: ' + name)
    notice = entries.get(policy.EASTASIA_NOTICE, {})
    if (notice.get('sha256') != policy.EASTASIA_NOTICE_SHA256 or notice.get('origin') != 'notice'
            or notice.get('license') != 'East Asia Storm credits and license notices'
            or notice.get('category') != 'project-original'):
        raise ValueError('Missing or changed East Asia attribution')

    tree = policy._manifest_trees(manifest).get(LONGMEN_SCOPE, {})
    longmen = sorted(name for name in entries if name.startswith(LONGMEN_SCOPE + '/'))
    digest = hashlib.sha256()
    total = 0
    for name in longmen:
        entry = entries[name]
        if (entry.get('category') != 'project-original' or entry.get('license') != 'NUKE HOUR project'
                or entry.get('origin') is not None):
            raise ValueError('Longmen origin mismatch: ' + name)
        total += entry['size']
        relative = name.removeprefix(LONGMEN_SCOPE + '/')
        digest.update(f"{relative}\0{entry['size']}\0{entry['sha256']}\n".encode())
    if (tree.get('public') is not True or tree.get('bundle', True) is not True
            or tree.get('category') != 'project-original' or tree.get('license') != 'NUKE HOUR project'
            or tree.get('sha256') != LONGMEN_TREE_SHA256 or digest.hexdigest() != LONGMEN_TREE_SHA256
            or tree.get('fileCount') != len(longmen) or tree.get('size') != total):
        raise ValueError('Longmen reviewed tree mismatch')

    required = east.keys() | frontier.keys() | set(longmen) | {policy.EASTASIA_NOTICE}
    extras = {path for path in entries if protected_path(path)} - required
    if extras:
        raise ValueError('Unreviewed actor resource: ' + min(extras))
    reviewed = {}
    for name in sorted(required):
        entry = entries[name]
        if (entry['path'] != name or entry.get('public') is not True or entry.get('bundle', True) is not True
                or entry.get('category') not in PUBLIC_CATEGORIES):
            raise ValueError('Denied or noncanonical actor resource: ' + name)
        reviewed[name] = dict(entry)
    return reviewed


def local_actor_assets():
    return reviewed_actor_assets(json.loads((ROOT / 'packaging/ios/public_clean_manifest.json').read_text()))


def validate_reviewed_inventory(entries, reviewed):
    """Validate both path columns. A forged runtime-assets.json cannot authorize a model."""
    paths, names = set(), set()
    for entry in entries:
        path, name = entry['path'], entry['apk_path']
        if (path in paths or name in names or name != apk_path(path)
                or Path(path).as_posix() != path or Path(path).is_absolute()
                or '..' in Path(path).parts or '\\' in path):
            raise ValueError('Duplicate or noncanonical inventory path: ' + name)
        paths.add(path)
        names.add(name)
        if path in reviewed:
            if any(entry.get(k) != reviewed[path].get(k) for k in IDENTITY):
                raise ValueError('Changed reviewed inventory: ' + path)
        elif protected_path(path) or path.lower().endswith(MODEL_EXTENSIONS):
            raise ValueError('Unreviewed inventory resource: ' + path)
    missing = reviewed.keys() - paths
    if missing:
        raise ValueError(f'Missing {len(missing)} reviewed resources, first: {min(missing)}')


def validate_archive_names(names, reviewed):
    allowed_models = {apk_path(path) for path in reviewed if path.endswith(MODEL_EXTENSIONS)}
    seen = set()
    for name in names:
        if name in seen:
            raise ValueError('Duplicate APK member: ' + name)
        seen.add(name)
        if name.lower().endswith(FORBIDDEN) and name not in allowed_models:
            raise ValueError('Forbidden resource: ' + name)
    missing = allowed_models - seen
    if missing:
        raise ValueError('Missing reviewed model: ' + min(missing))


def reviewed_category(entry):
    # The wallpaper catalogue records project-generated source images, unlike
    # restored retail cameos. Keep this exception tied to its reviewed manifest.
    if (entry.get("category") == "user-reference-restored"
            and re.fullmatch(r"mods/ra2/uibits/startup-wallpapers/wallpaper-0[1-9]\.png", entry["path"])
            and entry.get("license") == "User-provided generated wallpaper; lossless NUKE HOUR texture packing"
            and entry.get("sourceReference") == "mods/ra2/uibits/startup-wallpapers/catalog.json"):
        return "project-original"
    return entry.get("category")


def resource_allowed(entry, origins, reviewed=None):
    path = entry['path']
    if not entry.get('public') or not entry.get('bundle', True):
        return False
    record = origins.get(path)
    if record and record.get('origin') not in ('openra-ra2', 'nuke-hour-original'):
        return False
    if record and record.get('sha256') and entry.get('sha256') != record['sha256']:
        return False
    if protected_path(path):
        return reviewed is not None and reviewed.get(path) == entry
    if path.lower().endswith(FORBIDDEN):
        return False
    category = reviewed_category(entry)
    if category not in PUBLIC_CATEGORIES:
        return False
    if (category == 'redistributable-third-party'
            and path == 'mods/ra2/uibits/launcher-home-v2/wall1.png'
            and entry.get('sha256') == 'c19afd382ab669d7688697accdc7c7c73074ee46f85dd12f9ac3b3b5d4ae4785'
            and entry.get('license') == 'User-supplied artwork, explicitly authorized by project owner for inclusion as launcher background (2026-11-10)'):
        return True
    if category == 'redistributable-third-party':
        # A redistributable licence does not establish original game-art origin.
        return (path.startswith('mods/ra2/fonts/') or bool(record and record.get('origin') == 'openra-ra2')
                or path in REVIEWED_TYPOGRAPHY and entry.get('sha256') == REVIEWED_TYPOGRAPHY[path]
                and entry.get('license') == 'CC-BY-4.0 / Twemoji v16.0.1, Twitter and contributors')
    if category == 'engine-source':
        return (path in ('VERSION', 'global mix database.dat')
                or path.startswith(('glsl/', 'mods/common/', 'mods/common-content/'))
                or (path.startswith(('mods/ra2/', 'mods/ra2-content/')) and path.endswith(('.yaml', '.ftl'))))
    provenance = str(entry.get('provenance', '')).lower()
    if any(term in provenance for term in ('retail-derived', 'romanov', 'user-reference-restored')):
        return False
    return True


def check_archive(path, data):
    if not path.lower().endswith('.zip'):
        return
    # Only the independently generated demo archive is a reviewed ZIP input.
    if path != 'demo/NukeHourDemo.zip':
        raise ValueError('Unreviewed resource archive: ' + path)
    import io
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        for name in archive.namelist():
            member = Path(name)
            if member.is_absolute() or '..' in member.parts or name.lower().endswith(FORBIDDEN):
                raise ValueError('Original or unsafe archive member: ' + name)


def source_for(path):
    if path == policy.EASTASIA_NOTICE:
        return ROOT / 'ios/OpenRA.iOS' / path
    if path in ('VERSION', 'global mix database.dat') or path.startswith(('glsl/', 'mods/common/', 'mods/common-content/')):
        return ROOT / 'engine' / path
    return ROOT / path


def apk_path(path):
    if path == 'VERSION' or path.startswith(('glsl/', 'mods/common/', 'mods/common-content/')):
        return 'assets/runtime/engine/' + path
    return 'assets/runtime/' + path


def legacy_touch(path):
    name = Path(path).name
    return bool(re.fullmatch(r'ios-touch-.+-(?:allies|soviets|yuri)(?:-2x)?\.png', name)
                or re.fullmatch(r'ios-touch-.+-v3(?:-2x)?\.png', name)
                or re.fullmatch(r'ios-commandbar-glyphs-.+-v3\.png', name))


def chrome_image_path(image):
    image = image.strip()
    if image.startswith('ra2|'):
        return 'mods/ra2/' + image.removeprefix('ra2|')
    return 'mods/ra2/' + image if image.startswith('uibits/') else 'mods/ra2/uibits/' + image


def filter_chrome(text, removed):
    blocks = []
    for match in re.finditer(r'(?m)^([^\s#][^\n]*):[^\n]*\n', text):
        blocks.append((match.start(), match.group(1)))
    dropped = set()
    for index, (start, name) in enumerate(blocks):
        end = blocks[index + 1][0] if index + 1 < len(blocks) else len(text)
        block = text[start:end]
        for image in re.findall(r'(?m)^\s+Image(?:2x|3x)?:\s*(.+)$', block):
            canonical = chrome_image_path(image)
            if canonical in removed:
                dropped.add(name)
    changed = True
    while changed:
        changed = False
        for index, (start, name) in enumerate(blocks):
            end = blocks[index + 1][0] if index + 1 < len(blocks) else len(text)
            parents = re.findall(r'(?m)^\s+Inherits(?:@[^:]*)?:\s*(.+)$', text[start:end])
            if name not in dropped and any(p.strip() in dropped for p in parents):
                dropped.add(name)
                changed = True
    result = text[:blocks[0][0]] if blocks else text
    for index, (start, name) in enumerate(blocks):
        end = blocks[index + 1][0] if index + 1 < len(blocks) else len(text)
        if name not in dropped:
            result += text[start:end]
    return result, sorted(dropped)


def prepare(out, shared_manifest):
    out.mkdir(parents=True, exist_ok=True)
    inactive = json.loads((ROOT / 'packaging/android/inactive_ui_assets.json').read_text())
    removed = set(inactive['exclude_from_package'])
    manifests = [json.loads((ROOT / 'packaging/public-content-manifest.json').read_text()),
                 json.loads(shared_manifest.read_text())]
    reviewed = reviewed_actor_assets(manifests[-1])
    if reviewed != local_actor_assets():
        raise ValueError('Shared and Android reviewed actor records differ')
    approvals = latest_approvals(manifests)
    provenance_file = shared_manifest.resolve().parents[2] / 'docs/legal/public-bits-provenance.json'
    if not provenance_file.is_file():
        raise ValueError('Missing exact game-art provenance ledger: ' + str(provenance_file))
    origins = {e['path']: e for e in json.loads(provenance_file.read_text())['files']}
    provenance_excluded = {p for p, e in approvals.items() if not resource_allowed(e, origins, reviewed)}
    removed.update(provenance_excluded)
    allowed_prefixes = ('glsl/', 'mods/common/', 'mods/common-content/', 'mods/ra2-content/', 'mods/ra2/')
    entries = []
    for path in sorted(approvals):
        if path in provenance_excluded:
            continue
        if path not in ('VERSION', 'global mix database.dat', policy.EASTASIA_NOTICE) and not path.startswith(allowed_prefixes):
            continue
        if path.startswith(('mods/ra2/maps/', 'mods/ra2/chrome/')) and not path.endswith('.yaml'):
            continue
        if path.startswith('mods/ra2/media/') or path.endswith(('.svg', '.DS_Store')) or path in removed or legacy_touch(path):
            removed.add(path)
            continue
        source = source_for(path)
        if path in reviewed and (not source.is_file() or source.resolve() != source):
            raise ValueError('Missing or linked reviewed resource: ' + path)
        if not source.is_file():
            continue
        data = source.read_bytes()
        digest = sha(data)
        approved = approvals[path] if approvals[path]['sha256'] == digest else None
        if path in reviewed and (approved is None or len(data) != approved['size']):
            raise ValueError('Changed reviewed source: ' + path)
        if approved is None:
            # Source-authored rules/layout/localization are editable GPL source;
            # raster/support/audio/font data requires an exact provenance hash.
            if source.suffix not in ('.yaml', '.ftl') and path not in ('VERSION', 'mods/ra2/AUTHORS'):
                raise ValueError('Unapproved changed resource: ' + path)
            approved = approvals[path]
        check_archive(path, data)
        entries.append({'path': path, 'apk_path': apk_path(path), 'source': str(source),
                        'source_sha256': digest, 'sha256': digest, 'size': len(data),
                        'category': reviewed_category(approved), 'license': approved.get('license', ''),
                        'provenance': approved.get('provenance', 'Exact reviewed Android/iOS manifest and game-art provenance ledger'),
                        'origin': reviewed.get(path, origins.get(path, {})).get('origin')})
    for name in VIDEO_NAMES:
        path = 'mods/ra2/media/' + name
        source = ROOT / path
        data = source.read_bytes()
        entries.append({'path': path, 'apk_path': apk_path(path), 'source': str(source),
                        'source_sha256': sha(data), 'sha256': sha(data), 'size': len(data),
                        'category': 'project-original', 'license': 'Project original',
                        'provenance': 'User explicitly confirmed both background videos are original project assets on 2026-10-05'})
    # Legacy touch files absent from public manifests are intentionally excluded;
    # current V4 bindings and every selectable style are checked independently.
    for source in (ROOT / 'mods/ra2/uibits').rglob('*'):
        if source.is_file() and legacy_touch(source.as_posix()):
            removed.add(source.relative_to(ROOT).as_posix())
    chrome_source = ROOT / 'mods/ra2/chrome.yaml'
    chrome, dropped = filter_chrome(chrome_source.read_text(), removed)
    staged = out / 'staged/mods/ra2/chrome.yaml'
    staged.parent.mkdir(parents=True, exist_ok=True)
    staged.write_text(chrome)
    for e in entries:
        if e['path'] == 'mods/ra2/chrome.yaml':
            e.update(source=str(staged), sha256=sha(staged.read_bytes()), size=staged.stat().st_size,
                     generated_from=str(chrome_source), provenance='Approved Chrome definitions minus reviewed inactive collections')
    for sequence_name in ('production-cameos-hd.yaml', 'production-cameos-large.yaml'):
        public_sequence = shared_manifest.parent / 'public-resources/sequences' / sequence_name
        if not public_sequence.is_file():
            raise ValueError('Missing public-safe cameo sequence override: ' + str(public_sequence))
        staged_sequence = out / 'staged/mods/ra2/sequences' / sequence_name
        staged_sequence.parent.mkdir(parents=True, exist_ok=True)
        staged_sequence.write_bytes(public_sequence.read_bytes())
        for entry in entries:
            if entry['path'] == 'mods/ra2/sequences/' + sequence_name:
                entry.update(source=str(staged_sequence), sha256=sha(staged_sequence.read_bytes()),
                             size=staged_sequence.stat().st_size, generated_from=str(public_sequence),
                             provenance='Reviewed public-safe sequences; retail cameo resources resolved only after user import')
    from import_only_sequences import transform_sequences
    entries = transform_sequences(entries, out, provenance_excluded)
    validate_reviewed_inventory(entries, reviewed)
    retained = {e['path'] for e in entries}
    # Every retained collection must resolve its own registered PNG image.
    for image in re.findall(r'(?m)^\s+Image(?:2x|3x)?:\s*(.+)$', chrome):
        image = image.strip()
        if not image.endswith('.png'):
            continue
        canonical = chrome_image_path(image)
        if canonical not in retained:
            raise ValueError('Retained Chrome image missing from whitelist: ' + canonical)
    for entry in entries:
        if entry['path'].startswith('mods/ra2/sequences/') and entry['path'].endswith('.yaml'):
            text = Path(entry['source']).read_text()
            for image in re.findall(r'(?m)^\s+Filename:\s*(uibits/[^\n]+\.png)\s*$', text):
                canonical = 'mods/ra2/' + image.strip()
                if canonical not in retained:
                    raise ValueError('Retained sequence image missing from whitelist: ' + canonical)
    from packaging.audit_resource_dependencies import require_dependencies
    require_dependencies({entry['path']: Path(entry['source']) for entry in entries}, ROOT, 'android',
                         out / 'resource-dependencies-preflight.json')
    # Audit the exact whitelist view, not the unfiltered canonical asset tree.
    import tempfile
    from packaging.audit_hd_production_icons import audit as audit_hd_icons
    with tempfile.TemporaryDirectory(dir=out, prefix='hd-cameo-check-') as temp:
        view = Path(temp)
        for entry in entries:
            target = view / entry['path']
            target.parent.mkdir(parents=True, exist_ok=True)
            target.symlink_to(Path(entry['source']).resolve())
        hd_icons = audit_hd_icons(view / 'mods/ra2', require_approved=True)
        from packaging.audit_building_registration import audit as audit_registration
        audit_registration(view / 'mods/ra2')
        from packaging.audit_network_payload import audit as audit_network
        audit_network(view / 'mods/ra2')
    props = ET.Element('Project')
    group = ET.SubElement(props, 'ItemGroup')
    for e in entries:
        item = ET.SubElement(group, 'AndroidAsset', Include=e['source'])
        ET.SubElement(item, 'Link').text = e['apk_path'].removeprefix('assets/')
    ET.indent(props)
    ET.ElementTree(props).write(out / 'runtime-assets.props', encoding='utf-8', xml_declaration=True)
    payload = {'schemaVersion': 1, 'source_root': str(ROOT), 'files': entries,
               'reviewed_actor_assets': len(reviewed), 'hd_icons': hd_icons,
               'excluded_provenance_files': sorted(provenance_excluded), 'excluded_ui_files': sorted(removed), 'excluded_chrome_collections': dropped,
               'preserved_interface_styles': ['Classic', 'ClassicHD'],
               'preserved_factions': ['allies', 'soviets', 'yuri']}
    (out / 'runtime-assets.json').write_text(json.dumps(payload, ensure_ascii=False, indent=2) + '\n')
    print(f'Prepared {len(entries)} hash-locked resources; {len(dropped)} inactive Chrome collections omitted.')


def audit(apk, manifest, report):
    payload = json.loads(manifest.read_text())
    expected = {e['apk_path']: e for e in payload['files']}
    errors = []
    reviewed = local_actor_assets()
    try:
        validate_reviewed_inventory(payload['files'], reviewed)
    except ValueError as error:
        errors.append(str(error))
    with zipfile.ZipFile(apk) as archive:
        try:
            validate_archive_names(archive.namelist(), reviewed)
        except ValueError as error:
            errors.append(str(error))
        actual = {n for n in archive.namelist() if n.startswith('assets/runtime/') and not n.endswith('/')}
        for name in sorted(actual - expected.keys()):
            errors.append('Unlisted resource: ' + name)
        for name in sorted(expected.keys() - actual):
            errors.append('Missing resource: ' + name)
        for name in sorted(actual & expected.keys()):
            entry = expected[name]
            data = archive.read(name)
            if sha(data) != entry['sha256'] or len(data) != entry['size']:
                errors.append('Hash or size mismatch: ' + name)
            if entry['category'] not in PUBLIC_CATEGORIES or entry.get('origin') == 'romanovs-vengeance':
                errors.append('Forbidden resource: ' + name)
            try:
                check_archive(entry['path'], data)
            except ValueError as error:
                errors.append(str(error))
            if name.endswith('.mp4') and archive.getinfo(name).compress_type != zipfile.ZIP_STORED:
                errors.append('Video cannot be opened using Android asset FD: ' + name)
        if archive.testzip():
            errors.append('ZIP CRC check failed')
    import tempfile
    from packaging.audit_hd_production_icons import audit as audit_hd_icons
    hd_icons = None
    with tempfile.TemporaryDirectory(dir=report.parent, prefix='hd-cameo-apk-') as temp:
        view = Path(temp)
        with zipfile.ZipFile(apk) as archive:
            for name in actual:
                relative = Path(name.removeprefix('assets/runtime/'))
                if relative.is_absolute() or '..' in relative.parts:
                    errors.append('Unsafe runtime path: ' + name)
                    continue
                target = view / relative
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(archive.read(name))
        try:
            hd_icons = audit_hd_icons(view / 'mods/ra2', require_approved=True)
            from packaging.audit_building_registration import audit as audit_registration
            audit_registration(view / 'mods/ra2')
            from packaging.audit_network_payload import audit as audit_network
            audit_network(view / 'mods/ra2')
        except (ValueError, OSError, KeyError) as exc:
            errors.append('Packaged resource/network audit: ' + str(exc))
    from packaging.audit_resource_dependencies import audit_archive
    dependencies = audit_archive(apk, ROOT, 'android')
    dependency_report = report.parent / 'resource-dependencies-apk.json'
    dependency_report.write_text(json.dumps(dependencies, ensure_ascii=False, indent=2) + '\n')
    errors.extend('Resource dependency: ' + json.dumps(error, ensure_ascii=False) for error in dependencies['errors'])
    save_compatibility = None
    try:
        from packaging.audit_save_compatibility import audit_apk
        save_compatibility = audit_apk(apk, report.parent, ROOT)
    except (ValueError, OSError, KeyError) as exc:
        errors.append('Packaged save compatibility audit: ' + str(exc))
    result = {'passed': not errors, 'errors': errors, 'apk': str(apk),
              'apk_bytes': apk.stat().st_size, 'apk_sha256': policy.sha256_file(apk),
              'reviewed_actor_assets': len(reviewed), 'hd_icons': hd_icons,
              'save_compatibility': save_compatibility,
              'resource_dependency_report': str(dependency_report),
              'expected_resource_files': len(expected), 'actual_resource_files': len(actual)}
    report.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n')
    print(json.dumps({k: v for k, v in result.items() if k != 'apk_sha256'}, ensure_ascii=False))
    return 0 if not errors else 1


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest='mode', required=True)
    build = sub.add_parser('prepare')
    build.add_argument('--out', type=Path, required=True)
    build.add_argument('--shared-manifest', type=Path, required=True)
    check = sub.add_parser('audit')
    check.add_argument('--apk', type=Path, required=True)
    check.add_argument('--manifest', type=Path, required=True)
    check.add_argument('--report', type=Path, required=True)
    args = parser.parse_args()
    if args.mode == 'prepare':
        prepare(args.out.resolve(), args.shared_manifest.resolve())
    else:
        sys.exit(audit(args.apk.resolve(), args.manifest.resolve(), args.report.resolve()))
