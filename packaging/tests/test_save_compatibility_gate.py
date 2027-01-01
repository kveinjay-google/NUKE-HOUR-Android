import copy
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest import mock

from packaging.audit_save_compatibility import CALLBACK_BODY_UPGRADES, RESOURCE_BODY_UPGRADES, RESOURCE_LOADERS, check_baselines, compare_schema, inspector_environment, validate_schema


def construction_fixture():
    return {
        "methods": [{"member": "Game.Resource::.ctor()", "bodyHash": "3" * 64}],
        "fieldAttributes": [{"member": "Game.Resource::Name", "attributes": [{
            "constructor": "OpenRA.FieldLoader+SerializeAttribute::.ctor()",
            "arguments": [], "namedArguments": [{
                "member": "FromYamlKey", "value": {"type": "System.Boolean", "value": True}}],
        }]}],
    }


def fixture():
    return {
        "format": "OpenRA.TrustedSnapshotSchema", "version": 1,
        "bodyHashFormat": 1, "resourceKeyVersion": 1, "migrations": [],
        "types": [{"id": "world", "schema": 1, "kind": "object", "runtimeType": "Game.World",
                   "fields": [{"id": "tick", "declaringType": "Game.World", "name": "tick", "type": "System.Int32"}]}],
        "callbacks": [{"id": "move", "declaringType": "Game.Move", "name": "Run", "isStatic": False,
                       "returnType": "System.Void", "parameters": [], "genericArguments": [], "bodyHash": "1" * 64}],
        "resourceTypes": [{"id": "actor-info", "runtimeType": "Game.ActorInfo",
                           "construction": construction_fixture(),
                           "fields": [{"declaringType": "Game.ActorInfo", "name": "Name", "type": "System.String"}]}],
        "resourceLoading": [{"runtimeType": name, "construction": construction_fixture()}
                            for name in RESOURCE_LOADERS],
    }


class SaveCompatibilityGateTest(unittest.TestCase):
    def test_inspector_does_not_inherit_parent_msbuild_sdk(self):
        inherited = {
            "MSBuildSDKsPath": "/parent/sdk/Sdks",
            "MSBuildExtensionsPath": "/parent/sdk",
            "MSBUILD_EXE_PATH": "/parent/MSBuild.dll",
            "DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR": "/parent/sdk",
            "DOTNET_ROOT": "/parent",
            "DOTNET_HOST_PATH": "/parent/dotnet",
            "IOS_DOTNET_ROOT": "/ios-runtime",
        }
        with mock.patch.dict(os.environ, inherited, clear=True):
            env = inspector_environment(Path("/inspector/dotnet"), Path("/external/cache"))
            self.assertEqual(inherited, dict(os.environ))
        self.assertFalse(any(name.upper().startswith(("MSBUILD", "DOTNET_MSBUILD_SDK_RESOLVER_")) for name in env))
        self.assertEqual("/inspector", env["DOTNET_ROOT"])
        self.assertEqual("/inspector/dotnet", env["DOTNET_HOST_PATH"])
        self.assertEqual("/external/cache/dotnet", env["DOTNET_CLI_HOME"])
        self.assertEqual("/ios-runtime", env["IOS_DOTNET_ROOT"])

    def test_retains_published_ids_while_adding_new_types(self):
        old = fixture()
        current = copy.deepcopy(old)
        extra = copy.deepcopy(current["types"][0])
        extra.update(id="effect", runtimeType="Game.Effect", fields=[])
        current["types"].append(extra)
        compare_schema(current, old)

    def test_rejects_removal_rebinding_layout_and_version_only_changes(self):
        mutations = [
            lambda doc: doc["types"].clear(),
            lambda doc: doc["types"][0].update(runtimeType="Other.World"),
            lambda doc: doc["types"][0].update(schema=2),
            lambda doc: doc["types"][0]["fields"].clear(),
            lambda doc: doc["types"][0]["fields"][0].update(type="System.Int64"),
            lambda doc: doc["types"][0]["fields"][0].update(name="nextTick"),
            lambda doc: doc["types"][0]["fields"].append(
                {"id": "new", "declaringType": "Game.World", "name": "newField", "type": "System.Boolean"}),
            lambda doc: doc["callbacks"][0].update(bodyHash="2" * 64),
            lambda doc: doc["callbacks"][0].update(name="OtherRun"),
            lambda doc: doc.update(resourceKeyVersion=2),
            lambda doc: doc.update(migrations=[{"type": "world", "from": 1}]),
        ]
        for mutation in mutations:
            with self.subTest(mutation=mutation):
                old = fixture()
                current = copy.deepcopy(old)
                mutation(current)
                with self.assertRaises(ValueError):
                    compare_schema(current, old)

    def test_only_reviewed_callback_body_upgrade_preserves_old_identity(self):
        for upgrade in CALLBACK_BODY_UPGRADES:
            with self.subTest(callback=upgrade["id"]):
                self.check_callback_upgrade(upgrade)

    def check_callback_upgrade(self, upgrade):
        old = fixture()
        old["callbacks"][0].update(id=upgrade["id"], bodyHash=upgrade["from"])
        current = copy.deepcopy(old)
        current["callbacks"][0]["bodyHash"] = upgrade["to"]
        current["migrations"] = [copy.deepcopy(upgrade)]
        compare_schema(current, old)
        for mutation in (
            lambda doc: doc["callbacks"][0].update(name="DifferentMethod"),
            lambda doc: doc["migrations"][0].update({"from": "0" * 64}),
            lambda doc: doc["migrations"][0].update(to="0" * 64),
            lambda doc: doc["migrations"].append(copy.deepcopy(upgrade)),
            lambda doc: doc["migrations"].clear(),
        ):
            changed = copy.deepcopy(current)
            mutation(changed)
            with self.assertRaises(ValueError):
                compare_schema(changed, old)

    def test_only_reviewed_lobby_resource_body_upgrade_preserves_old_state(self):
        old = fixture()
        migration = RESOURCE_BODY_UPGRADES[0]
        resource = old["resourceTypes"][0]
        resource["id"] = migration["id"]
        resource["construction"]["methods"] = [
            {"member": migration["member"], "bodyHash": migration["from"]}]
        current = copy.deepcopy(old)
        current["migrations"] = [dict(migration)]
        current["resourceTypes"][0]["construction"]["methods"][0]["bodyHash"] = migration["to"]
        compare_schema(current, old)
        for mutate in (
            lambda doc: doc.update(migrations=[]),
            lambda doc: doc["resourceTypes"][0]["fields"][0].update(name="Changed"),
            lambda doc: doc["resourceTypes"][0]["construction"]["methods"][0].update(bodyHash="9" * 64),
            lambda doc: doc["resourceTypes"][0]["construction"]["methods"].append(
                {"member": "Unexpected", "bodyHash": "8" * 64}),
        ):
            changed = copy.deepcopy(current)
            mutate(changed)
            with self.assertRaises(ValueError):
                compare_schema(changed, old)

    def test_impact_query_upgrade_only_accepts_the_two_reviewed_method_lists(self):
        from packaging.audit_save_compatibility import BASELINES, IMPACT_QUERY_UPGRADE, ROOT, SCHEMA

        def resource(path):
            resources = json.loads(path.read_text())["resourceTypes"]
            return next(r for r in resources if r["id"] == IMPACT_QUERY_UPGRADE["id"])

        old = fixture()
        old["resourceTypes"] = [resource(ROOT / BASELINES / "v1-initial-205.json")]
        current = fixture()
        current["resourceTypes"] = [resource(ROOT / SCHEMA)]
        current["migrations"] = [dict(IMPACT_QUERY_UPGRADE)]
        compare_schema(current, old)
        compare_schema(current, current)
        for side in (old, current):
            for mutate in (
                lambda r: r["fields"][0].update(name="Changed"),
                lambda r: r["construction"]["methods"].pop(),
                lambda r: r["construction"]["methods"].reverse(),
                lambda r: r["construction"]["methods"][0].update(bodyHash="8" * 64),
            ):
                changed = copy.deepcopy(side)
                mutate(changed["resourceTypes"][0])
                with self.assertRaises(ValueError):
                    if side is old:
                        compare_schema(current, changed)
                    else:
                        compare_schema(changed, old)
        for mutate in (
            lambda doc: doc["migrations"].clear(),
            lambda doc: doc["migrations"][0].update(to="0" * 64),
            lambda doc: doc["migrations"][0].update(id="unrelated"),
            lambda doc: doc["callbacks"][0].update(bodyHash="7" * 64),
        ):
            changed = copy.deepcopy(current)
            mutate(changed)
            with self.assertRaises(ValueError):
                compare_schema(changed, old)

    def test_rejects_duplicate_ids_and_missing_callback_body_hash(self):
        for group in ("types", "callbacks"):
            with self.subTest(group=group):
                doc = fixture()
                doc[group].append(copy.deepcopy(doc[group][0]))
                with self.assertRaisesRegex(ValueError, "Duplicate"):
                    validate_schema(doc)
        doc = fixture()
        doc["callbacks"][0].pop("bodyHash")
        with self.assertRaisesRegex(ValueError, "fingerprint"):
            validate_schema(doc)

    def test_requires_every_retained_baseline(self):
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary)
            with self.assertRaisesRegex(ValueError, "baseline is missing"):
                check_baselines(fixture(), path)
            (path / "v1.json").write_text(json.dumps(fixture()))
            self.assertEqual(["v1.json"], check_baselines(fixture(), path)["baselines"])
            changed = fixture()
            changed["callbacks"][0]["bodyHash"] = "2" * 64
            (path / "v2.json").write_text(json.dumps(changed))
            with self.assertRaisesRegex(ValueError, "v2.json"):
                check_baselines(fixture(), path)

    def test_packed_struct_field_order_is_a_compatibility_contract(self):
        old = fixture()
        old["types"][0]["kind"] = "struct"
        old["types"][0]["fields"].append(
            {"id": "x", "declaringType": "Game.World", "name": "x", "type": "System.Int32"})
        current = copy.deepcopy(old)
        current["types"][0]["fields"].reverse()
        with self.assertRaisesRegex(ValueError, "verified migration"):
            compare_schema(current, old)

    def test_resource_bindings_retain_every_published_field_path(self):
        mutations = [
            lambda doc: doc.pop("resourceTypes"),
            lambda doc: doc["resourceTypes"].clear(),
            lambda doc: doc["resourceTypes"][0].update(runtimeType="Game.OtherInfo"),
            lambda doc: doc["resourceTypes"][0]["fields"].clear(),
            lambda doc: doc["resourceTypes"][0]["fields"][0].update(name="OtherName"),
            lambda doc: doc["resourceTypes"][0]["fields"].append(
                {"declaringType": "Game.ActorInfo", "name": "NewCache", "type": "Game.World"}),
        ]
        for mutation in mutations:
            with self.subTest(mutation=mutation):
                old = fixture()
                current = copy.deepcopy(old)
                mutation(current)
                with self.assertRaises(ValueError):
                    compare_schema(current, old)

    def test_resource_bindings_reject_duplicates_and_invalid_fields(self):
        for mutation in (
            lambda records: records.append(copy.deepcopy(records[0])),
            lambda records: records.append(dict(copy.deepcopy(records[0]), id="other")),
            lambda records: records[0]["fields"].append(copy.deepcopy(records[0]["fields"][0])),
            lambda records: records[0]["fields"][0].update(type=None),
        ):
            with self.subTest(mutation=mutation):
                doc = fixture()
                mutation(doc["resourceTypes"])
                with self.assertRaises(ValueError):
                    validate_schema(doc)

    def test_allows_new_resource_type_without_changing_retained_paths(self):
        old = fixture()
        current = copy.deepcopy(old)
        current["resourceTypes"].append({"id": "weapon-info", "runtimeType": "Game.WeaponInfo", "fields": [],
                                         "construction": construction_fixture()})
        compare_schema(current, old)

    def test_resource_construction_is_a_compatibility_contract(self):
        mutations = (
            lambda record: record.pop("construction"),
            lambda record: record["construction"]["methods"][0].update(bodyHash="4" * 64),
            lambda record: record["construction"]["methods"].clear(),
            lambda record: record["construction"]["fieldAttributes"].clear(),
            lambda record: record["construction"]["fieldAttributes"][0]["attributes"][0]
                ["namedArguments"][0]["value"].update(value=False),
        )
        for group in ("resourceTypes", "resourceLoading"):
            for mutation in mutations:
                with self.subTest(group=group, mutation=mutation):
                    old = fixture()
                    current = copy.deepcopy(old)
                    mutation(current[group][0])
                    with self.assertRaises(ValueError):
                        compare_schema(current, old)

    def test_resource_loading_requires_all_reviewed_loaders_in_order(self):
        for mutation in (
            lambda doc: doc.pop("resourceLoading"),
            lambda doc: doc["resourceLoading"].pop(),
            lambda doc: doc["resourceLoading"].reverse(),
            lambda doc: doc["resourceLoading"][0].update(runtimeType="Unexpected.Loader"),
        ):
            with self.subTest(mutation=mutation):
                doc = fixture()
                mutation(doc)
                with self.assertRaisesRegex(ValueError, "loading contract"):
                    validate_schema(doc)

    def test_rejects_malformed_construction_fingerprints(self):
        for mutation in (
            lambda item: item["methods"][0].update(bodyHash="bad"),
            lambda item: item["methods"].append(copy.deepcopy(item["methods"][0])),
            lambda item: item["fieldAttributes"].append(copy.deepcopy(item["fieldAttributes"][0])),
            lambda item: item["fieldAttributes"][0].update(attributes=[]),
            lambda item: item["fieldAttributes"][0]["attributes"][0].update(constructor=None),
            lambda item: item["fieldAttributes"][0]["attributes"][0].update(namedArguments=None),
        ):
            with self.subTest(mutation=mutation):
                doc = fixture()
                mutation(doc["resourceTypes"][0]["construction"])
                with self.assertRaises(ValueError):
                    validate_schema(doc)



class SaveTraitCoverageTest(unittest.TestCase):
    # World.CaptureSnapshotState saves all live traits. A census from ordinary
    # matches misses factories used only by imported maps and optional rules.
    @staticmethod
    def produced_types(text, path):
        import re

        # Only the two direct patterns currently used by this mod are supported.
        # Flag unfamiliar factories for review. Never add types to the allowlist.
        literals = r'''//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*' '''
        code = re.sub(literals, " ", text, flags=re.S | re.X)
        forms = (r"\bCreate\s*\(\s*(?:(?:global::)?[\w.]+\.)?ActorInitializer\b|"
                 r"\bclass\s+\w+\s*:\s*(?:(?:global::)?[\w.]+\.)?TraitInfo\s*<")
        namespaces = re.findall(r"\bnamespace\s+([\w.]+)", code)
        for start in re.finditer(forms, code):
            tail = code[start.end():]
            if start[0].startswith("class"):
                result = re.match(r"\s*(\w+)\s*>", tail)
            else:
                method = re.match(r"\s+\w+\s*\)\s*(?:=>\s*([^;]+);|\{([^{}]*)\})", tail)
                returns = []
                if method:
                    returns = [method[1]] if method[1] else re.findall(r"\breturn\b\s*([^;]+);", method[2])
                result = (re.fullmatch(r"new\s+(\w+)\s*\((?:[^();]|\([^();]*\))*\)\s*", returns[0])
                          if len(returns) == 1 else None)
            if not result or len(namespaces) != 1:
                raise ValueError(f"Review snapshot factory in {path} near {start[0]}")
            if result[1] == "object":
                yield "System.Object, System.Private.CoreLib"
            else:
                yield f"{namespaces[0]}.{result[1]}, OpenRA.Mods.RA2"

    def test_all_mod_trait_factories_have_snapshot_records(self):
        from packaging.audit_save_compatibility import ROOT, SCHEMA

        schema = json.loads((ROOT / SCHEMA).read_bytes())
        registered = {r["runtimeType"].split(", Version=")[0] for r in schema["types"]
                      if r["kind"] == "object" and r["schema"] == 1}
        factories = {}
        mod = ROOT / "OpenRA.Mods.RA2"
        for path in sorted(mod.rglob("*.cs")):
            relative = path.relative_to(mod)
            if {"bin", "obj"} & set(relative.parts):
                continue
            for name in self.produced_types(path.read_text(encoding="utf-8-sig"), relative):
                factories[name] = str(relative)
        self.assertIn("OpenRA.Mods.RA2.Traits.LegacyMapCompatibility, OpenRA.Mods.RA2", factories)
        missing = {name: path for name, path in factories.items() if name not in registered}
        self.assertFalse(missing, f"Missing live snapshot types in {SCHEMA}: {missing}")

    def test_new_trait_factories_and_unrecognized_bodies(self):
        source = """
        namespace Sample;
        class NewInfo : TraitInfo { public override object Create(ActorInitializer i) => new New(i); }
        class TimerInfo : TraitInfo<Timer> {}
        // class IgnoreInfo : TraitInfo<Ignore> {}
        """
        self.assertEqual(list(self.produced_types(source, "test.cs")),
                         ["Sample.New, OpenRA.Mods.RA2", "Sample.Timer, OpenRA.Mods.RA2"])
        for body in ("=> SelectType(i);", "{ if (flag) return(SelectType(i)); return new New(i); }"):
            with self.subTest(body=body), self.assertRaisesRegex(ValueError, "Review snapshot factory"):
                list(self.produced_types(source.replace("=> new New(i);", body), "test.cs"))
