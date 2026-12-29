"""Derive Deluxe CE from a verified Standard source checkpoint without changing simulation."""
from pathlib import Path
import argparse, hashlib, json, subprocess
p = argparse.ArgumentParser()
p.add_argument('--standard-release', required=True, type=Path)
p.add_argument('--out', required=True, type=Path)
a = p.parse_args()
proof = json.loads((a.standard_release / 'verification-complete.json').read_text())
assert proof['resourceLint'] == 'PASS, all six theaters'
assert hashlib.sha256(Path(proof['apk']).read_bytes()).hexdigest() == proof['sha256']
assert not (a.out / 'source').exists(), 'Candidate source already exists; preserve it and choose a new output'
a.out.mkdir(parents=True, exist_ok=True)
subprocess.run(['cp', '-cR', str(a.standard_release / 'source'), str(a.out / 'source')], check=True)
replacements = {
 'android/OpenRA.Android/OpenRA.Android.csproj': [('com.openra.android.personal','com.nukehour.android.vip'),('<ApplicationTitle>NUKE HOUR</ApplicationTitle>','<ApplicationTitle>NUKE HOUR Deluxe CE</ApplicationTitle>')],
 'android/OpenRA.Android/Properties/AndroidManifest.xml': [('com.openra.android.personal','com.nukehour.android.vip'),('android:label="NUKE HOUR"','android:label="NUKE HOUR Deluxe CE"')],
 'android/OpenRA.Android/MainActivity.cs': [('Label = "NUKE HOUR",','Label = "NUKE HOUR Deluxe CE",')],
 'OpenRA.Mods.RA2/Content/AndroidUpdatePolicy.cs': [('updates/android.json','updates/android-vip.json'),('downloads.html#android','downloads.html#android-vip'),('com.openra.android.personal','com.nukehour.android.vip')],
 'engine/OpenRA.Test/AndroidUpdatePolicyTest.cs': [('com.openra.android.personal','com.nukehour.android.vip')],
 'packaging/android/build-public-clean.sh': [('com.openra.android.personal-Signed.apk','com.nukehour.android.vip-Signed.apk'),('GraphicsFailureDiagnosticsTest|','AndroidUpdatePolicyTest|ReleaseEditionPolicyTest|GraphicsFailureDiagnosticsTest|')],
}
changes = []
for name, pairs in replacements.items():
 f = a.out / 'source' / name
 text = f.read_text()
 before = hashlib.sha256(f.read_bytes()).hexdigest()
 for old, new in pairs:
  assert old in text, (name, old)
  text = text.replace(old, new)
 f.write_text(text)
 changes.append(dict(path=name, before=before, after=hashlib.sha256(f.read_bytes()).hexdigest()))
(a.out / 'edition-source-transform.json').write_text(json.dumps(dict(edition='Deluxe CE', standardProof=proof, changes=changes), indent=2)+'\n')
print('Prepared VIP candidate; run the normal package and actual-package verification gates.')
