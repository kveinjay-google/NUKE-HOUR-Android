"""Prepare an isolated Android build source copy with the retired sequence read removed."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('index_sha256', help='Expected SHA-256 from the release source receipt')
    parser.add_argument('destination', nargs='?', type=Path, help='New sibling or separate directory')
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    index = (root / 'SOURCE-SHA256.txt').read_bytes()
    if hashlib.sha256(index).hexdigest() != args.index_sha256:
        parser.error('Unexpected source index')
    verifier = root / 'check_source.py'
    expected = hashlib.sha256(verifier.read_bytes()).hexdigest() + '  check_source.py'
    if verifier.is_symlink() or expected not in index.decode().splitlines():
        parser.error('Unexpected source verifier')
    sys.path.insert(0, str(root))
    import check_source as check
    files = check.read_tree(root)
    check.verify_files(root, files, args.index_sha256)
    source = {k: data for k, data in files.items() if k not in check.DISCLOSURES}
    source[check.CLEAN] = check.adapted_clean(files)
    check.require([k for k in source if source[k] != files[k]] == [check.CLEAN], 'Copy boundary')
    result = dict(files=len(source), prepared=False, inputSha256=check.sha(files[check.CLEAN]),
                  stagingScriptSha256=check.sha(source[check.CLEAN]))
    if args.destination is not None:
        dest = args.destination.absolute()
        check.require(dest.parent.resolve(strict=True) == dest.parent and dest.name not in ('.', '..') and
                      not dest.is_relative_to(root), 'Use a new directory outside this source tree')
        os.umask(0o077)
        dest.mkdir(mode=0o700)
        for k, data in sorted(source.items()):
            path = dest / k
            path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
            with path.open('xb') as handle:
                handle.write(data)
        check.require(check.read_tree(dest) == source, 'Build copy readback')
        result['prepared'] = True
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    main()
