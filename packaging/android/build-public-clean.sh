#!/bin/sh
set -eu
SCRIPT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
ROOT=$(CDPATH= cd -- "$SCRIPT_DIR/../.." && pwd)
OUT="${NUKEHOUR_ANDROID_EXPORT_DIR:-$ROOT/artifacts/android-public-clean}"
SHARED_MANIFEST="${NUKEHOUR_SHARED_PUBLIC_MANIFEST:-$ROOT/packaging/ios/public_clean_manifest.json}"
ANDROID_SDK="${ANDROID_HOME:?Set ANDROID_HOME}"
DOTNET="$HOME/.dotnet/dotnet"
DOTNET_ROOT="$HOME/.dotnet"
PATH="$DOTNET_ROOT:$PATH"
JAVA_HOME="${JAVA_HOME:?Set JAVA_HOME}"
export DOTNET_ROOT PATH JAVA_HOME
mkdir -p "$OUT"
for check in test_android_reviewed_actor_assets test_android_resource_release_gate test_hd_production_gate test_network_payload_gate; do
    python3 -B -m unittest discover -s "$ROOT/packaging/tests" -p "$check.py"
done
python3 -B -m unittest discover -s "$ROOT/packaging/tests" -p test_resource_dependencies.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_settings_panel_routing.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_import_only_sequences.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_snapshot_safety.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_save_share.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_ios_settings_parity.py
DOTNET_ROLL_FORWARD=LatestMajor python3 "$SCRIPT_DIR/run_bounded.py" --seconds 600 --log "$OUT/settings-regression.log" -- "${NUKEHOUR_TEST_DOTNET:-$DOTNET}" test "$ROOT/engine/OpenRA.Test/OpenRA.Test.csproj" -c Release -m:2 -nodeReuse:false -p:UseSharedCompilation=false -p:ProduceReferenceAssembly=false --filter "ProductionIconPresentationTest|NukeHourNetworkProtocol|Reconnect|AndroidThermal|SpecialThanksLayoutTest|ClassicColorGridContainsExactlyNineTouchSwatchesWithoutCustomMixer|AndroidUpdatePolicyTest|GameWorldTransitionTest|MenuTransitionSoundTest|ChromeResourceFallbackTest|IosMapChooserLayoutTest|CampaignBrowserLayoutTest|ReleaseEditionPolicyTest|GameSave|Snapshot|SaveProgress|IosSettings|ApprovedSettings|SettingsPresentationLayoutTest|SettingsFontVariantTest|SettingsFrame|AndroidSettings|SharedMetalPanelRenderingTest|IosTouchDialogLayoutTest|LobbyDifficultyGridTest|LobbyPosterLayoutTest|GraphicsFailureDiagnosticsTest|GameRecommendationsLayoutTest|AndroidSettingsPanelRenderingTest|ChronosphereInfantryRulesTest|RecentActorSequenceContractTest|AttachedBombFuseTest|GroundRadiationAltitudeTest|ActorMembershipSafetyTest|MissileLaunchReservationTest" -- NUnit.NumberOfTestWorkers=1

python3 "$SCRIPT_DIR/run_bounded.py" --seconds 120 --log "$OUT/native-build.log" -- sh "$ROOT/android/scripts/build-video-pixels.sh"

python3 "$SCRIPT_DIR/clean_runtime_assets.py" prepare --out "$OUT" --shared-manifest "$SHARED_MANIFEST"
python3 "$SCRIPT_DIR/run_bounded.py" --seconds 1800 --log "$OUT/build.log" -- "$DOTNET" build "$ROOT/android/OpenRA.Android/OpenRA.Android.csproj" -c Release -t:SignAndroidPackage -m:2 -nodeReuse:false -p:UseSharedCompilation=false \
    -p:PublicClean=true \
    "-p:NukeHourAndroidAssetsProps=$OUT/runtime-assets.props" \
    "-p:BaseOutputPath=$OUT/build/" \
    "-p:NukeHourEngineOutputPath=$OUT/engine-bin/" \
    '-p:DefaultItemExcludes=**/obj/**' \
    "-p:AndroidSdkDirectory=$ANDROID_SDK/" \
    -p:RunAOTCompilation=false

APK="$OUT/build/Release/net8.0-android/android-arm64/com.openra.android.personal-Signed.apk"
python3 "$SCRIPT_DIR/clean_runtime_assets.py" audit --apk "$APK" --manifest "$OUT/runtime-assets.json" --report "$OUT/apk-audit.json"
# Validate the APK's actual rule bytes with OpenRA's own parser and inheritance merger.
python3 "$SCRIPT_DIR/run_bounded.py" --seconds 120 --log "$OUT/yaml-validator-build.log" -- "$DOTNET" build "$SCRIPT_DIR/ValidateMiniYaml/ValidateMiniYaml.csproj" "-p:EngineAssembly=$OUT/engine-bin/OpenRA.Game.dll" -m:2 -nodeReuse:false -p:UseSharedCompilation=false
# Mutation tests prove the resource gate rejects broken packages before it audits this APK.
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_legacy_chrome_coordinates.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_chrome_resource_gate.py
python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_shared_panel_rendering.py
python3 "$SCRIPT_DIR/run_bounded.py" --seconds 90 --log "$OUT/packaged-yaml.log" -- "$DOTNET" "$SCRIPT_DIR/ValidateMiniYaml/bin/Debug/net8.0/ValidateMiniYaml.dll" "$APK"
NUKEHOUR_ANDROID_AUDIT_APK="$APK" python3 -m unittest discover -s "$ROOT/packaging/tests" -p test_android_clean_ui_apk.py
"$ANDROID_SDK/build-tools/36.0.0/apksigner" verify "$APK"
python3 "$SCRIPT_DIR/audit_snapshot_assemblies.py" "$APK"

"$ANDROID_SDK/build-tools/36.0.0/zipalign" -c -P 16 4 "$APK"
shasum -a 256 "$APK" > "$OUT/apk.sha256"
printf 'Audited ARM64 Release APK: %s\n' "$APK"
