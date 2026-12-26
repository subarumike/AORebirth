"""Focused offline contract regressions; no engines, clients or remote services."""
import copy
from concurrent.futures import ThreadPoolExecutor
from contextlib import redirect_stderr, redirect_stdout
import importlib.util
import io
import json
import lzma
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time
import unittest
from unittest import mock
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("windows_release_contract", ROOT / "tools/windows_release_contract.py")
gate = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(gate)
PUBLIC, DUMP = "a" * 40, "b" * 40


def make_generated_fixture(root, data=b"new generated fixture"):
    """Synthetic receipt exercises metadata guards; no real RDB/exporter is used."""
    root = Path(root)
    stage = root / "ignored-stage"
    stage.mkdir(exist_ok=True)
    (stage / "items.dat").write_bytes(data)
    database = root / "client/cd_image/data/db"
    database.mkdir(parents=True, exist_ok=True)
    inputs = []
    for name in ("ResourceDatabase.idx", "ResourceDatabase.dat", "ResourceDatabase.dat.001"):
        path = database / name
        path.write_bytes(("synthetic " + name).encode())
        state = gate.file_state(path)
        inputs.append({"path": name, "size": state[2], "BEFORE_STATE": state, "AFTER_STATE": state})
    inputs[0]["sha256"] = gate.digest((database / inputs[0]["path"]).read_bytes())
    output = root / gate.EXPORTER_OUTPUT
    output.mkdir(parents=True, exist_ok=True)
    for name in ("RDBDataExtractor.exe", "RDBDataExtractor.dll", "AODB.dll", "MsgPack.dll", "RDBDataExtractor.deps.json", "RDBDataExtractor.runtimeconfig.json", "FunctionSets.cfg"):
        (output / name).write_bytes(("synthetic output " + name).encode())
    binaries, _ = gate.inventory(output)
    binaries = [{**row, "path": gate.EXPORTER_OUTPUT + "/" + row["path"]} for row in binaries]
    assembly = next(row["sha256"] for row in binaries if row["path"].endswith("/RDBDataExtractor.dll"))
    validation = {"CURRENT_ITEMS_DAT_READER": "PASS", "ITEM_TEMPLATE_CATALOG": "DEFERRED_TO_REAL_WINDOWS_STARTUP",
        "EXPORTER_ASSEMBLY_SHA256": assembly, "ITEMS_DAT_SHA256": gate.digest(data), "ITEMS_DAT_SIZE": len(data),
        "HEADER": {"version": "RDBDataExtractor", "packCount": 10000, "templateCount": 3, "slices": 1,
                   "sliceStates": [{"index": 0, "compressedBytes": 10, "uncompressedBytes": 20}]},
        "SOURCE_POPULATION": {"itemRecords": 2, "nanoRecords": 1, "expected": 3}, "DECODED_POPULATION": 3,
        "DISTINCT_IDS": 3, "NAMED_TEMPLATES": 2, "UNNAMED_IDS": [3], "BOSS_MODIFIER_COUNT": 1,
        "BOSS_MODIFIERS": [{"id": 1, "name": "Boss Modifier Item Fixture"}],
        "CURRENT_FIELDS": {key: 3 if key == "fullRdb" else 0 if key == "positiveMultipleCount" else 1 for key in ("fullRdb", "stats", "attack", "defend",
            "eventsOrActions", "shops", "shopLines", "rawFallback", "nanoFields", "positiveAmmoType", "positiveMaxEnergy",
            "positiveMultipleCount", "negativeOneTickFunctions", "periodicFunctions")},
        "AURA_OF_REVIVAL_212161": [{"eventType": 1, "functionType": 1, "tickCount": -1, "tickInterval": 100}]}
    receipt = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": PUBLIC, "CREATED_UTC": "2025-12-31T23:59:59Z",
        "EXPORTER_SOURCE_CLOSURE": [gate.content_identity(b"synthetic project", gate.EXPORTER_PROJECT)],
        "TOOL_BUILD": {"COMMAND": ["dotnet", *gate.EXPORTER_BUILD_ARGS], "STARTED_UTC": "2025-12-31T23:59:50Z",
            "FINISHED_UTC": "2025-12-31T23:59:52Z", "EXIT_CODE": 0, "BINARIES": binaries},
        "RDB_INPUTS": {"ROOT": str(database), "INDEX": inputs[0], "SHARDS": inputs[1:]},
        "EXPORT": {"COMMAND": [str(output / "RDBDataExtractor.exe"), "extract", "--ao-path", str(root / "client"),
            "--gamedata-dir", str(stage), *gate.EXPORTER_SKIP_ARGS], "STARTED_UTC": "2025-12-31T23:59:53Z",
            "FINISHED_UTC": "2025-12-31T23:59:58Z", "EXIT_CODE": 0, "OUTPUT_ABSENT_BEFORE": True},
        "OUTPUT": {"STAGED_PATH": str(stage / "items.dat"), **gate.content_identity(data)}, "VALIDATION": validation}
    path = root / "generated-receipt.json"
    gate.write_json(path, receipt)
    profile = {"CANONICAL_GAMEDATA_ROOT": str(root / "canonical")}
    with mock.patch.object(gate, "git", return_value=b"ignored"), mock.patch.object(gate, "exporter_source_closure", return_value=receipt["EXPORTER_SOURCE_CLOSURE"]):
        proof, _, _ = gate.generated_items_receipt(root, profile, path, PUBLIC)
    return path, receipt, proof


def make_portable_fixture(root, generated=False, catalogs=False, *, date="2026-01-01", catalog=b'{"upstream":1,"private":2}\n', additional_files=None, public_data=False):
    """Synthetic dataset and measured-looking fixture; never a real release."""
    content_sha = PUBLIC if public_data else DUMP
    root = Path(root)
    canonical = root / "canonical"
    canonical.mkdir(parents=True)
    (canonical / "catalog.json").write_bytes(catalog)
    (canonical / "items.dat").write_bytes(b"generated-fixture")
    for name, data in (additional_files or {}).items():
        (canonical / name).write_bytes(data)
    required = gate.release_catalog_contract().required_catalog_paths(ROOT) if catalogs else ()
    for path in required:
        target = canonical / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(gate.encoded({"fixture": path}))
    rows, _ = gate.inventory(canonical)
    index = gate.validate_manifest(rows)
    bundle = root / "bundle"
    bundle.mkdir()
    gate.write_json(bundle / "before-manifest.json", rows)
    gate.write_json(bundle / "manifest.json", rows)
    snapshots = {authority: {"BASE_SHA": sha, "CURRENT_SHA": sha, "BEFORE": {}, "AFTER": {}}
                 for authority, sha in (("PRIVATE_CONTENT_UPSTREAM", content_sha), ("PUBLIC_PRODUCT_DATA", PUBLIC))}
    catalog_source = {row["path"]: {key: row[key] for key in ("blob", "size")}
                      for row in rows if row["path"] in required or row["path"] in (additional_files or {})}
    snapshots["PUBLIC_PRODUCT_DATA" if public_data else "PRIVATE_CONTENT_UPSTREAM"].update(
        BEFORE=catalog_source, AFTER=catalog_source)
    reconciliation = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": content_sha,
                      "CANONICAL_BEFORE_MANIFEST": index, "WINDOWS_GAMEDATA_MANIFEST": index,
                      "SOURCE_SNAPSHOTS": snapshots, "CHANGES": [], "PROTECTED_GENERATED_FILES": ["items.dat"],
                      "BEFORE_MANIFEST": gate.descriptor(bundle, bundle / "before-manifest.json"),
                      "CANONICAL_MANIFEST": gate.descriptor(bundle, bundle / "manifest.json")}
    gate.write_json(bundle / "reconciliation.json", reconciliation)
    summary = gate.summarize_reconciliation(bundle, reconciliation)
    if generated:
        _, _, proof = make_generated_fixture(root, (canonical / "items.dat").read_bytes())
        summary["GENERATED_ITEMS_PROVENANCE"] = proof
    gate.write_json(bundle / "reconciliation-summary.json", summary)
    binaries = []
    for path in gate.OUTPUTS:
        target = root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        data = ("synthetic output " + path).encode()
        target.write_bytes(data)
        binaries.append({"path": path, "bytes": len(data), "sha256": gate.digest(data)})
    attempt_id = "c" * 32
    attempt = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": PUBLIC, "LOCAL_WINDOWS_SOURCE_SHA": PUBLIC,
               "CONTENT_DUMP_SHA": content_sha, "WINDOWS_GAMEDATA_MANIFEST": index, "ATTEMPT_ID": attempt_id,
               "ATTEMPT_STARTED_UTC": f"{date}T00:00:00Z", "CREATED_UTC": f"{date}T00:00:03Z",
               "PUBLIC_FETCH": {"ROLE": "PUBLIC_PRODUCT", "METHOD": "GIT_FETCH", "RESULT": "SUCCESS",
                                "TIP_SHA": PUBLIC, "ATTEMPT_ID": attempt_id, "FETCHED_AT_UTC": f"{date}T00:00:01Z"},
               "CONTENT_DUMP_FETCH": {"ROLE": "PRIVATE_CONTENT_UPSTREAM", "METHOD": "AUTHENTICATED_GITHUB_API",
                                      "RESULT": "SUCCESS", "TIP_SHA": DUMP, "ATTEMPT_ID": attempt_id,
                                      "FETCHED_AT_UTC": f"{date}T00:00:02Z"},
               "BUILD_STARTED_UTC": f"{date}T00:00:04Z", "BUILD_FINISHED_UTC": f"{date}T00:00:05Z",
               "WINDOWS_BUILD": "PASS", "WINDOWS_BUILD_EXIT_CODE": 0, "WINDOWS_USER_ACCEPTED": "NO",
               "APPROVED_BUILD_ENTRYPOINT": "NewZoneEngineBuild/build.cmd",
               "PRODUCT_COMPILER_HOOKS": ["ChatEngine.WinNet10", "LoginEngine.WinNet10", "WorldEngine", "ZoneEngine_New"],
               "BINARIES": binaries, "LAUNCHER_SHA256": gate.digest(b"synthetic launcher"),
               "RECONCILIATION": gate.descriptor(bundle, bundle / "reconciliation-summary.json"),
               "WINDOWS_CONTENT_VALIDATION": {"METHOD": "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT",
                   "SUMMARY_SHA256": gate.digest(gate.encoded(summary)), "LOCAL_REPLAY_SHA256": summary["LOCAL_REPLAY_SHA256"],
                   "CANONICAL_MANIFEST": index, "VALIDATED_AT_UTC": f"{date}T00:00:05Z"},
               "CANONICAL_MANIFEST": gate.descriptor(bundle, bundle / "manifest.json")}
    if public_data:
        attempt["CONTENT_DUMP_FETCH"].update(ROLE="PUBLIC_PRODUCT_DATA", METHOD="GIT_TREE",
                                             TIP_SHA=PUBLIC, TREE_SHA="f" * 40)
    if catalogs:
        attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"] = gate.catalog_manifest_validation(required, rows, reconciliation)
    gate.write_json(bundle / "build-attempt.json", attempt)
    held = []
    selected_root = "C:/canonical-fixture/GameData"
    for number, engine in enumerate(("ChatEngine", "LoginEngine", "WorldEngine", "ZoneEngine_New"), 100):
        exe = next(path for path in gate.OUTPUTS if path.endswith("/" + engine + ".exe"))
        held.append({"engine": engine, "pid": number, "executable": "C:/product-fixture/" + exe,
                     "expected_executable": "C:/product-fixture/" + exe, "handle_opened": True,
                     "start_time_utc": f"{date}T00:00:06Z"})
    ready = {"PUBLIC_MASTER_SHA": PUBLIC, "FAILURE": None, "HELD_PROCESSES": held,
             "COMMANDS": {"startup": {"exit_code": 0, "started_utc": f"{date}T00:00:06Z"},
                          "status": {"exit_code": 0}}}
    world = {"world": {"epoch": 123, "recovering": False,
                       "instances": [{"role": role, "connected": True, "heartbeatAgeMs": 1}
                                     for role in ("RoleChat", "RoleZone")]}}
    capture = bundle / "capture"
    capture.mkdir()
    gate.write_json(capture / "startup-ready.json", ready)
    gate.write_json(capture / "world-status.json", world)
    gate.write_json(capture / "world-status-observation.json", {"source": PUBLIC,
                    "requested_utc": f"{date}T00:00:07Z", "captured_utc": f"{date}T00:00:08Z",
                    "sha256": gate.digest((capture / "world-status.json").read_bytes())})
    (capture / "status.log").write_text("\n".join(f"engine={row['engine']} processPid={row['pid']} port=1 ownership=PASS" for row in held))
    (capture / "LoginEngine.out.full.log").write_text("[Info] LoginEngine GameData root: " + selected_root + " \n")
    (capture / "ZoneEngine_New.out.delta.log").write_text("[Info] GameData ready root=" + selected_root + " mobs=1 hashTemplates=1\n" +
        ("[Info] Loaded 3 item templates from " + selected_root + "/items.dat\n[Info] ItemTemplateCatalog ready with 3 templates\n" if generated else ""))
    evidence = {path.relative_to(bundle).as_posix(): gate.digest(path.read_bytes()) for path in capture.iterdir()}
    raw = {"FORMAT_VERSION": 1, "CREATED_UTC": f"{date}T00:00:09Z", "PUBLIC_MASTER_SHA": PUBLIC,
           "WINDOWS_PRODUCT_SOURCE_SHA": PUBLIC, "CONTENT_DUMP_SHA": content_sha,
           "WINDOWS_GAMEDATA_MANIFEST": index, "WINDOWS_BUILD": "PASS", "WINDOWS_STARTUP": "PASS",
           "WORLD_RECOVERY_COMPLETE": True, "WORLD_EPOCH": 123, "WORLD_LEASE_TTL_MS": 15000,
           "WINDOWS_SOURCE_CLEAN": True, "WINDOWS_RUNTIME_DIFFS": 0, "WINDOWS_LOCAL_CHANGES": [],
           "BINARIES": binaries, "EVIDENCE": evidence}
    gate.write_json(bundle / "raw-windows-receipt.json", raw)
    windows = {**raw, "BUILD_ATTEMPT_RECEIPT": gate.descriptor(bundle, bundle / "build-attempt.json"),
               "RAW_WINDOWS_RECEIPT": gate.descriptor(bundle, bundle / "raw-windows-receipt.json"),
               "WINDOWS_USER_ACCEPTED": "NO", "CANONICAL_GAMEDATA_ROOT_AT_STARTUP": selected_root,
               "STARTUP_GAMEDATA_MANIFEST": attempt["CANONICAL_MANIFEST"], "GAMEDATA_SELECTION_EVIDENCE": []}
    for row in held:
        selection = {"Engine": row["engine"], "Pid": row["pid"], "Path": row["executable"],
                     "ProcessStartUtc": row["start_time_utc"], "CapturedUtc": f"{date}T00:00:06Z",
                     "InheritedGameData": selected_root, "InheritedOverride": "", "ResolvedGameDataRoot": selected_root,
                     "BuildAttemptSha256": windows["BUILD_ATTEMPT_RECEIPT"]["SHA256"], "PublicMasterSha": PUBLIC,
                     "GameDataManifest": index, "LauncherSha256": attempt["LAUNCHER_SHA256"]}
        path = bundle / "startup-selection" / (row["engine"] + ".json")
        gate.write_json(path, selection)
        windows["GAMEDATA_SELECTION_EVIDENCE"].append(gate.descriptor(bundle, path))
    gate.write_json(bundle / "windows-receipt.json", windows)
    expected = {**{key: attempt[key] for key in gate.TUPLE},
                "WINDOWS_RECEIPT_SHA256": gate.digest((bundle / "windows-receipt.json").read_bytes())}
    human = {**expected, "AUTHOR": "Mike", "ROLE": "user", "MESSAGE_ID": "synthetic-fixture-user-message",
             "RECORDED_UTC": f"{date}T00:00:10Z", "TEXT": "I accept this Windows build for the frozen inputs.",
             "EXPLICIT_ACCEPTANCE": True, "FIXTURE_ONLY": True}
    gate.write_json(bundle / "human.json", human)
    acceptance = {"FORMAT_VERSION": 1, **expected, "WINDOWS_USER_ACCEPTED": "YES", "ACCEPTED_BY": "Mike",
                  "ACCEPTED_UTC": f"{date}T00:00:11Z", "EXPLICIT_ACCEPTANCE_EVIDENCE": gate.descriptor(bundle, bundle / "human.json"),
                  "BUILD_ATTEMPT_RECEIPT": windows["BUILD_ATTEMPT_RECEIPT"],
                  "WINDOWS_RECEIPT": gate.descriptor(bundle, bundle / "windows-receipt.json")}
    gate.write_json(bundle / "acceptance.json", acceptance)
    return bundle, {"CANONICAL_GAMEDATA_ROOT": str(canonical), "LOCAL_CONFIG_OVERRIDES": []}


class ReleaseContractTests(unittest.TestCase):
    def test_byte_identical_projected_content_keeps_its_existing_file_identity(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        target = canonical / "Xp.json"
        original = b'{ "retained": true }\n'
        target.write_bytes(original)
        rows, states = gate.inventory(canonical)
        bundle = self.root / "bundle"
        gate.write_json(bundle / "before-manifest.json", rows)
        gate.write_json(bundle / "manifest.json", rows)
        plan = {"CHANGES": []}
        gate.write_json(bundle / "reconciliation.json", plan)
        attempt = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                   "WINDOWS_GAMEDATA_MANIFEST": gate.validate_manifest(rows)}
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root)}
        before = gate.file_state(target)
        with mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, {"Xp.json": original}, states)):
            gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)))
        self.assertEqual(target.read_bytes(), original)
        self.assertEqual(gate.file_state(target), before)

    def test_explicit_whole_file_retention_preserves_uncontested_updates_and_deletes(self):
        private = b'{ "upstream": 1, "private": true }\n'
        for incoming in (b'{"replacement":2}', None):
            hashes = {"BASE": gate.value_hash(json.loads(private)),
                      "UPSTREAM": gate.value_hash(gate.MISSING if incoming is None else json.loads(incoming)),
                      "PRIVATE": gate.value_hash(json.loads(private))}
            row = {"INPUT_HASHES": hashes, "APPROVAL": "fixture owner preserves unrelated content",
                   "ACTION": "PRESERVE_PRIVATE", "RETAIN_UNCHANGED": True}
            self.assertEqual(gate.merge_bytes(private, incoming, private, {"": row}), private)
            gate.verify_merge_bytes(private, incoming, private, {"": row}, private)
            legacy = {key: value for key, value in row.items() if key != "RETAIN_UNCHANGED"}
            self.assertEqual(gate.merge_bytes(private, incoming, private, {"": legacy}), incoming)
            gate.verify_merge_bytes(private, incoming, private, {"": legacy}, incoming, historical_checkpoint=True)

    def test_whole_file_retention_rejects_stale_or_missing_owner_bindings(self):
        private = b'{"x":1}'
        row = {"INPUT_HASHES": {"BASE": gate.value_hash({"x": 1}), "UPSTREAM": "MISSING",
                                "PRIVATE": gate.value_hash({"x": 1})},
               "APPROVAL": "fixture owner", "ACTION": "PRESERVE_PRIVATE", "RETAIN_UNCHANGED": True}
        for field, value in (("APPROVAL", ""), ("ACTION", "RESOLVED_VALUE"),
                             ("RETAIN_UNCHANGED", False), ("RETAIN_UNCHANGED", "true"),
                             ("INPUT_HASHES", {"PRIVATE": "0" * 64})):
            with self.assertRaises(gate.ContentConflict):
                gate.merge_bytes(private, None, private, {"": {**row, field: value}})
        with self.assertRaises(gate.ContentConflict):
            gate.merge_bytes(private, None, b'{"x":2}', {"": row})
        with self.assertRaises(gate.ContentConflict):
            gate.merge_bytes(None, private, None, {"": row})

    def test_inventory_drift_keeps_guard_and_identifies_the_affected_tree(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / "Xp.json").write_bytes(b'{}')
            files, directories = gate.content_states(root)
            changed = dict(directories)
            changed[""] = [*changed[""][:-1], changed[""][-1] + 1]
            with mock.patch.object(gate, "content_states", side_effect=[(files, directories), (files, changed)]):
                with self.assertRaisesRegex(ValueError, "directory state changed") as error:
                    gate.inventory(root)
            self.assertIn(str(root), str(error.exception))
            self.assertIn("directories=['']", str(error.exception))

    def test_verified_merge_reuse_rechecks_changed_payloads_and_approvals(self):
        gate._verified_merge_proofs.clear()
        inputs = (b'{"public":1,"private":1}', b'{"public":2,"private":1}', b'{"public":1,"private":2}')
        result = gate.merge_bytes(*inputs, {})
        with mock.patch.object(gate, "merge_bytes", wraps=gate.merge_bytes) as replay:
            gate.verify_merge_bytes(*inputs, {}, result)
            gate.verify_merge_bytes(*inputs, {}, result)
            self.assertEqual(replay.call_count, 1)
            for position in range(3):
                changed = list(inputs)
                changed[position] = b'{"tampered":9}'
                with self.assertRaises((gate.ContentConflict, ValueError)):
                    gate.verify_merge_bytes(*changed, {}, result)
            with self.assertRaisesRegex(ValueError, "guarded three-way"):
                gate.verify_merge_bytes(*inputs, {}, b'{"tampered":9}')
            count = replay.call_count
            gate.verify_merge_bytes(*inputs, {"unused": {"APPROVAL": "different instruction"}}, result)
            self.assertEqual(replay.call_count, count + 1)

    def test_historical_merge_proof_cannot_authorize_current_key_order(self):
        gate._verified_merge_proofs.clear()
        inputs = (b'{"x":1}', b'{"x":2}', b'{"x":3}')
        hashes = {key: gate.value_hash(value) for key, value in (("BASE", 1), ("UPSTREAM", 2), ("PRIVATE", 3))}
        resolution = {"/x": {"INPUT_HASHES": hashes, "APPROVAL": "fixture owner", "ACTION": "RESOLVED_VALUE",
                              "VALUE": {"A": 1, "Z": 2}}}
        historical = b'{\n  "x": {\n    "Z": 2,\n    "A": 1\n  }\n}\n'
        gate.verify_merge_bytes(*inputs, resolution, historical, historical_checkpoint=True)
        with self.assertRaisesRegex(ValueError, "guarded three-way"):
            gate.verify_merge_bytes(*inputs, resolution, historical)

    def test_merge_decodes_each_input_once_and_preserves_both_owners(self):
        with mock.patch.object(gate.json, "loads", wraps=gate.json.loads) as decode:
            result = gate.merge_bytes(b'{"public":1,"private":1}', b'{"public":2,"private":1}',
                                      b'{"public":1,"private":2}', {})
        self.assertEqual(decode.call_count, 3)
        self.assertEqual(json.loads(result), {"public": 2, "private": 2})
        for index in range(3):
            inputs = [b'{"key":1}', b'{"key":2}', b'{"private":3}']
            inputs[index] = b'{"key":1,"key":2}'
            with self.assertRaisesRegex(ValueError, "Duplicate JSON key"):
                gate.merge_bytes(*inputs, {})

    def test_conflict_fingerprints_are_computed_once_without_changing_approval(self):
        hashes = {"BASE": gate.value_hash(1), "UPSTREAM": gate.value_hash(2), "PRIVATE": gate.value_hash(3)}
        resolution = {"": {"INPUT_HASHES": hashes, "APPROVAL": "fixture owner",
                           "ACTION": "PRESERVE_PRIVATE"}}
        with mock.patch.object(gate, "value_hash", wraps=gate.value_hash) as fingerprint:
            self.assertEqual(gate.merge_value(1, 2, 3, resolution), 3)
        self.assertEqual(fingerprint.call_count, 3)
        resolution[""]["INPUT_HASHES"]["PRIVATE"] = "0" * 64
        with self.assertRaises(gate.ContentConflict):
            gate.merge_value(1, 2, 3, resolution)

    def test_long_history_replays_every_checkpoint_and_rejects_ancestor_tampering(self):
        with tempfile.TemporaryDirectory() as temporary:
            state = Path(temporary)
            rows = [gate.content_identity(b'{}', "Xp.json")]
            manifest = gate.validate_manifest(rows)
            prior = None
            depth = sys.getrecursionlimit() + 10
            for index in range(depth):
                bundle = state / str(index)
                gate.write_json(bundle / "before.json", rows)
                gate.write_json(bundle / "after.json", rows)
                plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                    "CANONICAL_BEFORE_MANIFEST": manifest, "WINDOWS_GAMEDATA_MANIFEST": manifest,
                    "BEFORE_MANIFEST": gate.descriptor(bundle, bundle / "before.json"),
                    "CANONICAL_MANIFEST": gate.descriptor(bundle, bundle / "after.json"),
                    "SOURCE_SNAPSHOTS": {authority: {"BASE_SHA": sha, "CURRENT_SHA": sha, "BEFORE": {}, "AFTER": {}}
                        for authority, sha in (("PRIVATE_CONTENT_UPSTREAM", DUMP), ("PUBLIC_PRODUCT_DATA", PUBLIC))},
                    "CHANGES": [], "PROTECTED_GENERATED_FILES": [], "RUNTIME_EXCLUSIONS": []}
                if prior is not None:
                    plan["PRIOR_LOCAL_RECONCILIATION"] = {"STATE_ROOT": str(state),
                        "RECONCILIATION": gate.descriptor(state, prior)}
                prior = bundle / "reconciliation.json"
                gate.write_json(prior, plan)
            with mock.patch.object(gate, "validate_reconciliation_checkpoint",
                                   wraps=gate.validate_reconciliation_checkpoint) as replay:
                self.assertEqual(gate.validate_reconciliation(bundle, plan), rows)
            self.assertEqual(replay.call_count, depth)
            (state / "0" / "after.json").write_bytes(b'[]')
            with self.assertRaisesRegex(ValueError, "Evidence digest mismatch"):
                gate.validate_reconciliation(bundle, plan)

    def test_repeated_history_bundle_is_rejected(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            bundle = root / "bundle"
            bundle.mkdir()
            gate.write_json(bundle / "reconciliation.json", {})
            plan = {"PRIOR_LOCAL_RECONCILIATION": {"STATE_ROOT": str(root),
                    "RECONCILIATION": gate.descriptor(root, bundle / "reconciliation.json")}}
            with self.assertRaisesRegex(ValueError, "history repeats"):
                gate.validate_reconciliation(bundle, plan)

    def test_pet_catalog_admission_is_exact_and_requires_a_source_snapshot_for_restoration(self):
        path = "NpcPetSummons.json"
        self.assertTrue(gate.runtime_content_path(path))
        for unknown in ("NpcPetSummons.backup.json", "NpcPetSummons.JSON", "Arbitrary.json"):
            self.assertFalse(gate.runtime_content_path(unknown), unknown)

        bundle, _ = make_portable_fixture(self.root)
        plan = gate.read_json(bundle / "reconciliation.json")
        plan["REQUIRED_CURRENT_CATALOGS"] = [{"AUTHORITY": "PRIVATE_CONTENT_UPSTREAM", "PATH": path,
                                             "APPROVAL": "fixture explicit catalog requirement"}]
        with self.assertRaisesRegex(ValueError, "no current source identity"):
            gate.validate_reconciliation(bundle, plan)

    def test_pet_catalog_has_the_same_identity_in_local_and_packaging_manifests(self):
        path = "NpcPetSummons.json"
        content = b'{"Version":1}\n'
        source = {path: {"blob": gate.blob(content), "size": len(content)}}
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"existing runtime data")
        rows, _ = gate.inventory(canonical)
        bundle = self.root / "bundle"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        profile = {"STATE_ROOT": str(self.root), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}
        with mock.patch.object(gate, "tree_files", side_effect=[{}, source, {}, {}]), \
                mock.patch.object(gate, "source_blob", return_value=content):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, "d" * 40, baseline, rows)
        self.assertEqual(projected, {path: content})
        after = gate.validate_reconciliation(bundle, plan)
        self.assertIn(gate.content_identity(content, path), after)
        summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), after)
        summary["CHANGES"][0]["CANONICAL_AFTER"]["sha256"] = "0" * 64
        with self.assertRaises(ValueError):
            gate.validate_reconciliation_summary(bundle, summary)

    def test_new_admission_does_not_reclassify_prior_exclusion_or_allow_current_exclusion(self):
        path = "NpcPetSummons.json"
        data = b'{"Version":1}\n'
        row = gate.content_identity(data, path)
        bundle = self.root / "bundle"
        bundle.mkdir()
        gate.write_json(bundle / "before.json", [])
        plan = {"BEFORE_MANIFEST": gate.descriptor(bundle, bundle / "before.json"),
                "RUNTIME_EXCLUSIONS": [{"PATH": path, "CANONICAL_BEFORE": None,
                    "EXCLUDED_CONTENT": gate.stash(bundle, "archived", data), "REASON": "DENIED_ADMISSION"}]}
        historical = {path: row}
        gate.validate_runtime_exclusions(bundle, plan, historical, historical_checkpoint=True)
        self.assertEqual(historical, {})
        with self.assertRaisesRegex(ValueError, "denied path"):
            gate.validate_runtime_exclusions(bundle, plan, {path: row})
        with self.assertRaisesRegex(ValueError, "projected identities"):
            gate.validate_runtime_exclusions(bundle, plan, {path: gate.content_identity(b"changed", path)},
                                             historical_checkpoint=True)

    def test_resolved_json_replays_deterministically_and_preserves_only_approved_historical_order(self):
        base = b'{"Template":[0],"Private":{"Z":0,"A":0}}'
        incoming = b'{"Template":[1],"Private":{"Z":0,"A":0}}'
        private = b'{"Template":[2],"Private":{"Z":2,"A":0}}'
        approved = [{"Z": 3, "A": {"Z": 4, "A": 5}}]
        resolutions = {"/Template": {"ACTION": "RESOLVED_VALUE", "APPROVAL": "fixture decision",
            "INPUT_HASHES": {key: gate.value_hash([i]) for i, key in enumerate(("BASE", "UPSTREAM", "PRIVATE"))},
            "VALUE": approved}}
        stored_resolutions = json.loads(gate.encoded(resolutions))
        current = gate.merge_bytes(base, incoming, private, resolutions)
        self.assertEqual(current, gate.merge_bytes(base, incoming, private, stored_resolutions))
        self.assertEqual(current, gate.merge_bytes(incoming, incoming, current, stored_resolutions))
        self.assertEqual(list(json.loads(current)["Template"][0]), ["A", "Z"])

        old = {"Template": approved, "Private": {"Z": 2, "A": 0}}
        historical_bytes = (json.dumps(old, indent=2) + "\n").encode()
        self.assertNotEqual(current, historical_bytes)
        self.assertEqual(gate.value_hash(json.loads(current)), gate.value_hash(old))
        args = (base, incoming, private, stored_resolutions)
        with self.assertRaisesRegex(ValueError, "guarded three-way reconciliation"):
            gate.verify_merge_bytes(*args, historical_bytes)
        gate.verify_merge_bytes(*args, historical_bytes, historical_checkpoint=True)
        self.assertEqual(gate.content_identity(historical_bytes),
                         gate.content_identity(gate.merge_bytes(*args, recorded_resolution_order=historical_bytes)))

        for unrelated in ({"A": 0, "Z": 2}, {"Z": 2, "A": 99}):
            changed = (json.dumps({**old, "Private": unrelated}, indent=2) + "\n").encode()
            with self.assertRaisesRegex(ValueError, "guarded three-way reconciliation"):
                gate.verify_merge_bytes(*args, changed, historical_checkpoint=True)
        with self.assertRaisesRegex(ValueError, "guarded three-way reconciliation"):
            gate.verify_merge_bytes(*args, historical_bytes.replace(b'"Z": 3', b'"Z": 9'),
                                    historical_checkpoint=True)
        with self.assertRaises(gate.ContentConflict):
            gate.merge_bytes(base, incoming, private, {})

    @unittest.skipUnless(os.environ.get("AOREBIRTH_TEST_APPLIED_CONTENT_STATE"), "requires a local applied checkpoint")
    def test_retained_applied_checkpoint_replays_recorded_payload_bytes(self):
        state_path = Path(os.environ["AOREBIRTH_TEST_APPLIED_CONTENT_STATE"]).resolve(strict=True)
        original_state = state_path.read_bytes()
        state = gate.read_json(state_path)
        bundle = Path(state["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
        self.assertTrue(bundle.is_relative_to(state_path.parent))
        checkpoint = bundle / "reconciliation.json"
        original = checkpoint.read_bytes()
        self.assertEqual(gate.digest(original), state["APPLIED_RECONCILIATION_SHA256"])
        plan = gate.read_json(checkpoint)
        gate._verified_merge_proofs.clear()
        started = time.perf_counter()
        manifest = gate.validate_reconciliation(bundle, plan, historical_checkpoint=True)
        cold = time.perf_counter() - started
        with mock.patch.object(gate, "merge_bytes", wraps=gate.merge_bytes) as replay:
            started = time.perf_counter()
            self.assertEqual(gate.validate_reconciliation(bundle, plan, historical_checkpoint=True), manifest)
            warm = time.perf_counter() - started
        print(f"APPLIED_CONTENT_REPLAY_COLD_SECONDS={cold:.3f} WARM_SECONDS={warm:.3f} WARM_MERGES={replay.call_count}")
        self.assertEqual(gate.validate_manifest(manifest), state["WINDOWS_GAMEDATA_MANIFEST"])
        self.assertEqual(checkpoint.read_bytes(), original)
        self.assertEqual(state_path.read_bytes(), original_state)

    def test_pvp_and_pork_catalog_admission_is_exact_in_local_and_portable_plans(self):
        required = ("Breed.json", "GoverningForms.json", "Profession.json", "Progression.json", "PvpLegacyTitles.json",
                    "Sex.json", "Side.json", "Text.json")
        unknown = ("Arbitrary.json", "PvpLegacyTitles.JSON", "Progression.JSON", "Text.backup.json", "Other/Breed.json")
        for path in required:
            self.assertTrue(gate.runtime_content_path(path), path)
        for path in unknown:
            self.assertFalse(gate.runtime_content_path(path), path)

        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"existing runtime data")
        rows, _ = gate.inventory(canonical)
        bundle = self.root / "bundle"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        payloads = {path: gate.encoded({"fixture": path}) for path in (*required, *unknown)}
        blobs = {gate.blob(payload): payload for payload in payloads.values()}
        snapshot = {path: {"blob": gate.blob(payload), "size": len(payload)} for path, payload in payloads.items()}
        profile = {"STATE_ROOT": str(self.root), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}
        with mock.patch.object(gate, "tree_files", side_effect=[{}, snapshot, {}, {}]), \
                mock.patch.object(gate, "source_blob", side_effect=lambda r, p, a, identity: blobs[identity]):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, "d" * 40, baseline, rows)

        self.assertEqual({path: projected[path] for path in required}, {path: payloads[path] for path in required})
        self.assertEqual({row["PATH"] for row in plan["RUNTIME_EXCLUSIONS"]}, set(unknown))
        after = gate.validate_reconciliation(bundle, plan)
        self.assertEqual({row["path"] for row in after}, {*required, "items.dat"})
        summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), after)
        self.assertEqual(gate.inventory(canonical)[0], rows)

    def test_authoritative_catalog_validation_admits_exact_dungeon_archive_members(self):
        root = "Missions/DungeonContent"
        identity = "a" * 64
        style = f"{root}/{identity}"
        required = [f"{root}/Current.json"]
        required.extend(f"{root}/NpcCatalog/{identity}/{name}" for name in ("NpcTemplates.json", "MonsterCombatRules.json"))
        required.extend(f"{style}/{name}" for name in (
            "DungeonGeneration.json", "DungeonDoorStyles.json", "DungeonEntrances.json", "DynelCollision.json", "NpcCatalog.json"))
        required.extend(f"{style}/Playfields/1/{name}" for name in (
            "metadata.json", "Rooms.json", "Districts.json", "Surfaces.dat", "DCGA.png", "GNDA.png"))
        unapproved_paths = (f"{root}/current.json", f"{root}/{'A' * 64}/DungeonGeneration.json")
        with self.assertRaisesRegex(ValueError, "path traversal rejected"):
            gate.runtime_content_path(f"{style}/../DungeonGeneration.json")
        excluded = [
            f"{style}/GameData/NpcCatalog.json",
            f"{style}/Playfields/01/Rooms.json", f"{style}/Playfields/1/Rooms.json.bak",
            f"{style}/Playfields/1/screenshot.png", f"{root}/NpcCatalog/{identity}/Readme.json",
        ]
        for path in required:
            self.assertTrue(gate.runtime_content_path(path), path)
        for path in (*excluded, *unapproved_paths):
            self.assertFalse(gate.runtime_content_path(path), path)

        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"existing runtime data")
        rows, _ = gate.inventory(canonical)
        bundle = self.root / "bundle"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        payloads = {path: gate.encoded({"fixture": path}) for path in (*required, *excluded)}
        blobs = {gate.blob(payload): payload for payload in payloads.values()}
        snapshot = {path: {"blob": gate.blob(payload), "size": len(payload)} for path, payload in payloads.items()}
        profile = {"STATE_ROOT": str(self.root), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}
        with mock.patch.object(gate, "tree_files", side_effect=[{}, snapshot, {}, {}]), \
                mock.patch.object(gate, "source_blob", side_effect=lambda r, p, a, identity: blobs[identity]):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, "d" * 40, baseline, rows)

        self.assertEqual({path: projected[path] for path in required}, {path: payloads[path] for path in required})
        self.assertEqual({row["PATH"] for row in plan["RUNTIME_EXCLUSIONS"]}, set(excluded))
        after = gate.validate_reconciliation(bundle, plan)
        self.assertEqual({row["path"] for row in after}, {*required, "items.dat"})
        summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), after)
        self.assertEqual(gate.inventory(canonical)[0], rows)

    def test_admits_typed_mission_content_and_excludes_recorded_packets(self):
        for path in ("Missions/MissionOffers.json", "Missions/Keys.json"):
            self.assertTrue(gate.runtime_content_path(path), path)
        for path in ("Missions/RollBodies.json", "Missions/RollTemplate.json"):
            self.assertFalse(gate.runtime_content_path(path), path)

    def test_hash_bound_prior_checkpoint_can_replay_and_retire_mission_packet_catalogs(self):
        retired = ("Missions/RollBodies.json", "Missions/RollTemplate.json")
        replacement = ("Missions/Keys.json", "Missions/MissionOffers.json")
        old_data = {path: gate.encoded({"historical": path}) for path in retired}
        new_data = {path: gate.encoded({"typed": path}) for path in replacement}
        canonical = self.root / "canonical"
        (canonical / "Missions").mkdir(parents=True)
        for path, payload in old_data.items():
            (canonical / path).write_bytes(payload)
        (canonical / "items.dat").write_bytes(b"independent runtime data")
        rows, _ = gate.inventory(canonical)
        old_index = gate.validate_manifest(rows)
        prior = self.root / "prior"
        prior.mkdir()
        gate.write_json(prior / "before-manifest.json", rows)
        gate.write_json(prior / "manifest.json", rows)

        def source_index(data):
            return {path: {"blob": gate.blob(payload), "size": len(payload)} for path, payload in data.items()}

        old_source, new_source = source_index(old_data), source_index(new_data)
        old_plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                    "CANONICAL_BEFORE_MANIFEST": old_index, "WINDOWS_GAMEDATA_MANIFEST": old_index,
                    "BEFORE_MANIFEST": gate.descriptor(prior, prior / "before-manifest.json"),
                    "CANONICAL_MANIFEST": gate.descriptor(prior, prior / "manifest.json"),
                    "SOURCE_SNAPSHOTS": {
                        "PRIVATE_CONTENT_UPSTREAM": {"BASE_SHA": DUMP, "CURRENT_SHA": DUMP, "BEFORE": {}, "AFTER": {}},
                        "PUBLIC_PRODUCT_DATA": {"BASE_SHA": PUBLIC, "CURRENT_SHA": PUBLIC,
                                                "BEFORE": old_source, "AFTER": old_source}},
                    "CHANGES": [], "PROTECTED_GENERATED_FILES": ["items.dat"], "RUNTIME_EXCLUSIONS": []}
        gate.write_json(prior / "reconciliation.json", old_plan)
        baseline = {**{key: old_plan[key] for key in gate.TUPLE},
                    "APPLIED_RECONCILIATION_BUNDLE": str(prior),
                    "APPLIED_RECONCILIATION_SHA256": gate.digest((prior / "reconciliation.json").read_bytes())}

        for historical in (old_plan, {key: value for key, value in old_plan.items() if key != "RUNTIME_EXCLUSIONS"}):
            with self.assertRaisesRegex(ValueError, "Canonical runtime admission is incomplete"):
                gate.validate_reconciliation(prior, historical)
            self.assertEqual(gate.validate_reconciliation(prior, historical, historical_checkpoint=True), rows)
            wrong_source = copy.deepcopy(historical)
            for index in ("BEFORE", "AFTER"):
                wrong_source["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"][index][retired[0]]["blob"] = "c" * 40
            with self.assertRaisesRegex(ValueError, "Canonical runtime admission is incomplete"):
                gate.validate_reconciliation(prior, wrong_source, historical_checkpoint=True)

        target = "d" * 40
        bundle = self.root / "current"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        blobs = {gate.blob(payload): payload for payload in (old_data | new_data).values()}
        with mock.patch.object(gate, "tree_files", side_effect=[{}, {}, old_source, new_source]), \
                mock.patch.object(gate, "source_blob", side_effect=lambda r, p, a, identity: blobs[identity]):
            plan, projected = gate.reconcile_plan(self.root,
                {"STATE_ROOT": str(self.root), "CANONICAL_GAMEDATA_ROOT": str(canonical),
                 "PROTECTED_GENERATED_FILES": ["items.dat"]}, bundle, target, DUMP, baseline, rows)
        self.assertEqual(projected, {**dict.fromkeys(retired), **new_data})
        after = gate.validate_reconciliation(bundle, plan)
        self.assertEqual({row["path"] for row in after}, {*replacement, "items.dat"})
        self.assertEqual(gate.validate_reconciliation_summary(bundle, gate.summarize_reconciliation(bundle, plan)), after)
        self.assertEqual(gate.inventory(canonical)[0], rows)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)

    def tearDown(self):
        self.temp.cleanup()

    def test_explicit_developer_compile_needs_no_private_profile_or_receipt(self):
        environment = {key: value for key, value in os.environ.items()
                       if key not in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE")}
        output = io.StringIO()
        with mock.patch.dict(os.environ, environment, clear=True), redirect_stdout(output), \
                mock.patch.object(gate, "profile_for") as profile, \
                mock.patch.object(gate, "verify_build_token") as verify:
            result = gate.main(["verify-build-token", "--repository-root", str(self.root), "--developer-build"])
        self.assertEqual(result, 0)
        profile.assert_not_called()
        verify.assert_not_called()
        self.assertIn("WINDOWS_BUILD_SCOPE=DEVELOPER", output.getvalue())
        self.assertIn("PRIVATE_RELEASE_PROFILE=NOT_REQUIRED", output.getvalue())
        self.assertIn("DEPLOYABLE=NO", output.getvalue())
        self.assertIn("WINDOWS_USER_ACCEPTED=NO", output.getvalue())
        self.assertEqual(list(self.root.iterdir()), [])

    def test_developer_compile_cannot_claim_release_actions_or_active_capability(self):
        environment = {key: value for key, value in os.environ.items()
                       if key not in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE")}
        invalid = [
            ["verify-build-token", "--publishing"],
            ["verify-build-token", "--entrypoint", "NewZoneEngineBuild/build.cmd", "--build-attempt", "fixture"],
            ["verify-build-token", "--profile", str(self.root / "private.json")],
            ["prepare-build"], ["run-build"], ["record-startup"], ["accept-windows"],
        ]
        for arguments in invalid:
            with self.subTest(arguments=arguments), mock.patch.dict(os.environ, environment, clear=True), \
                    redirect_stderr(io.StringIO()), mock.patch.object(gate, "profile_for") as profile:
                self.assertEqual(gate.main([*arguments, "--repository-root", str(self.root), "--developer-build"]), 1)
                profile.assert_not_called()
        for marker in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE"):
            for value in ("1", "0"):
                with self.subTest(marker=marker, value=value), \
                        mock.patch.dict(os.environ, {**environment, marker: value}, clear=True), \
                        redirect_stderr(io.StringIO()), mock.patch.object(gate, "profile_for") as profile:
                    self.assertEqual(gate.main(["verify-build-token", "--repository-root", str(self.root),
                                                "--developer-build", "--publishing"]), 1)
                    profile.assert_not_called()
        self.assertEqual(list(self.root.iterdir()), [])

    def test_default_token_check_still_requires_private_profile(self):
        with redirect_stderr(io.StringIO()), \
                mock.patch.object(gate, "profile_for", side_effect=FileNotFoundError("missing private fixture")) as profile, \
                mock.patch.object(gate, "verify_build_token") as verify:
            self.assertEqual(gate.main(["verify-build-token", "--repository-root", str(self.root)]), 1)
        profile.assert_called_once_with(self.root, None)
        verify.assert_not_called()

    def private_catalog_fixture(self):
        # Replay historical approvals on an admitted runtime catalog. New release
        # intake uses the complete selected product tree before reconciliation.
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "ChatChannels.json").write_bytes(b'{"repair":true}')
        (canonical / "items.dat").write_bytes(b"old generated fixture")
        stage = self.root / "ignored-policy-inputs"
        stage.mkdir()
        text = "Stage the reviewed private policies: " + ", ".join(Path(name).name for name in sorted(gate.PRIVATE_CHEST_CATALOGS))
        instruction = stage / "authorization.txt"
        instruction.write_bytes(text.encode())
        mappings = []
        for name in sorted(gate.PRIVATE_CHEST_CATALOGS):
            path = stage / Path(name).name
            path.write_bytes(gate.encoded({"Version": 1, "Entries": [{"fixture": name}]}))
            mappings.append({"PATH": name, "STAGED_PATH": str(path), "SHA256": gate.digest(path.read_bytes()),
                "APPROVAL": {"BY": "Mike", "INSTRUCTION_PATH": str(instruction),
                             "INSTRUCTION_SHA256": gate.digest(instruction.read_bytes()), "TEXT": text}})
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
                   "PROTECTED_GENERATED_FILES": ["items.dat"], "PRIVATE_CATALOG_ADOPTIONS": mappings}
        placeholder = gate.encoded({"Version": 1, "Entries": []})
        source = {name: {"size": len(placeholder), "blob": gate.blob(placeholder)} for name in gate.PRIVATE_CHEST_CATALOGS}
        def trees(root, selected, authority, sha):
            return source if authority == "PUBLIC_PRODUCT_DATA" and sha == PUBLIC else {}
        return canonical, profile, placeholder, trees

    def test_private_catalog_adoption_replays_public_placeholders_and_preserves_applied_chain(self):
        canonical, profile, placeholder, trees = self.private_catalog_fixture()
        receipt_path, receipt, _ = make_generated_fixture(self.root)
        profile["REQUIRE_GENERATED_ITEMS"] = True
        rows, states = gate.inventory(canonical)
        bundle = self.root / "catalog-plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        baseline = {"PUBLIC_MASTER_SHA": "c" * 40, "CONTENT_DUMP_SHA": DUMP}
        with mock.patch.object(gate, "tree_files", side_effect=trees), mock.patch.object(gate, "source_blob", return_value=placeholder), \
                mock.patch.object(gate, "git", return_value=b"ignored"), \
                mock.patch.object(gate, "exporter_source_closure", return_value=receipt["EXPORTER_SOURCE_CLOSURE"]):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP, baseline, rows, generated_receipt=receipt_path)
            gate.validate_reconciliation(bundle, plan)
            summary = gate.summarize_reconciliation(bundle, plan)
            self.assertEqual(len(summary["PRIVATE_CATALOG_ADOPTIONS"]), 3)
            self.assertNotIn("STAGED_PATH", gate.encoded(summary).decode())
            self.assertNotIn(str(self.root), gate.encoded(summary).decode())
            attempt = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP, "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"]}
            with mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, projected, states)):
                gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)))
            self.assertEqual((canonical / "ChatChannels.json").read_bytes(), b'{"repair":true}')
            for mapping in profile["PRIVATE_CATALOG_ADOPTIONS"]:
                self.assertEqual(gate.digest((canonical / mapping["PATH"]).read_bytes()), mapping["SHA256"])
            next_bundle = self.root / "next-catalog-plan"
            next_bundle.mkdir()
            current, _ = gate.inventory(canonical)
            gate.write_json(next_bundle / "before-manifest.json", current)
            carried, projected = gate.reconcile_plan(self.root, profile, next_bundle, PUBLIC, DUMP,
                gate.read_json(self.root / "canonical-state.json"), current)
            self.assertEqual(projected, {})
            self.assertIn("PRIOR_LOCAL_RECONCILIATION", carried)
            gate.summarize_reconciliation(next_bundle, carried)
        for mutate in (lambda value: value["PRIVATE_CATALOG_ADOPTIONS"].pop(),
                       lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0].update(PATH="items.dat"),
                       lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0]["APPROVAL"].update(BY="Agent"),
                       lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0]["APPROVAL"].update(INSTRUCTION_SHA256="f" * 64),
                       lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0]["CANONICAL_AFTER"].update(sha256="f" * 64),
                       lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0].update(CANONICAL_BEFORE=None)):
            bad = copy.deepcopy(summary)
            mutate(bad)
            with self.assertRaises(ValueError):
                gate.validate_reconciliation_summary(bundle, bad)

    def test_private_catalog_adoption_rejects_tampered_source_and_instruction(self):
        canonical, profile, placeholder, trees = self.private_catalog_fixture()
        rows, _ = gate.inventory(canonical)
        for number, mutation in enumerate((lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0].update(SHA256="f" * 64),
                lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0]["APPROVAL"].update(TEXT="Not the actual instruction for MissionChestRKAllowlist.json"),
                lambda value: value["PRIVATE_CATALOG_ADOPTIONS"][0].update(PATH="items.dat"))):
            selected = copy.deepcopy(profile)
            mutation(selected)
            bundle = self.root / ("invalid-policy-" + str(number))
            bundle.mkdir()
            gate.write_json(bundle / "before-manifest.json", rows)
            with mock.patch.object(gate, "tree_files", side_effect=trees), mock.patch.object(gate, "source_blob", return_value=placeholder), \
                    mock.patch.object(gate, "git", return_value=b"ignored"), self.assertRaises(ValueError):
                plan, _ = gate.reconcile_plan(self.root, selected, bundle, PUBLIC, DUMP,
                    {"PUBLIC_MASTER_SHA": "c" * 40, "CONTENT_DUMP_SHA": DUMP}, rows)
                gate.validate_reconciliation(bundle, plan)
        self.assertEqual(gate.inventory(canonical)[0], rows)

    def test_private_catalog_adoption_cannot_overwrite_different_private_entries(self):
        canonical, profile, placeholder, trees = self.private_catalog_fixture()
        existing = canonical / sorted(gate.PRIVATE_CHEST_CATALOGS)[0]
        existing.parent.mkdir()
        existing.write_bytes(gate.encoded({"Version": 1, "Entries": [{"private": "preserve"}]}))
        rows, _ = gate.inventory(canonical)
        bundle = self.root / "conflicting-private-policy"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        with mock.patch.object(gate, "tree_files", return_value={}), mock.patch.object(gate, "git", return_value=b"ignored"), self.assertRaises(ValueError):
            plan, _ = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP,
                {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}, rows)
            gate.validate_reconciliation(bundle, plan)
        self.assertEqual(gate.inventory(canonical)[0], rows)

    @staticmethod
    def object_state_machine_catalog():
        return {"SchemaVersion": 1, "Machines": [{"Id": 1, "InitialState": 0,
            "InitialStateCompatibility": "INFERRED: reviewed synthetic initial-state binding",
            "States": [{"Id": 0, "EntrySpells": [], "SignalTimers": [], "Transitions": []}]}],
            "SignalPolicies": [{"SignalMask": 1, "DoorOperations": ["Unlock", "Open"],
                "Compatibility": "INFERRED: reviewed synthetic server signal policy"}]}

    def test_object_state_machine_adoption_uses_existing_hash_approval_and_portable_chain(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"existing generated fixture")
        before_rows, _ = gate.inventory(canonical)
        stage = self.root / "ignored-object-inputs"
        stage.mkdir()
        data = stage / "ObjectStateMachines.json"
        data.write_bytes(gate.encoded(self.object_state_machine_catalog()))
        text = "Adopt the reviewed ObjectStateMachines.json runtime catalog."
        instruction = stage / "authorization.txt"
        instruction.write_bytes(text.encode())
        mapping = {"PATH": data.name, "STAGED_PATH": str(data), "SHA256": gate.digest(data.read_bytes()),
            "APPROVAL": {"BY": "Mike", "INSTRUCTION_PATH": str(instruction),
                "INSTRUCTION_SHA256": gate.digest(instruction.read_bytes()), "TEXT": text}}
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
            "PROTECTED_GENERATED_FILES": [], "PRIVATE_CATALOG_ADOPTIONS": [mapping]}
        bundle = self.root / "object-plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", before_rows)
        with mock.patch.object(gate, "tree_files", return_value={}), mock.patch.object(gate, "git", return_value=b"ignored"):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP,
                {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}, before_rows)
            gate.validate_reconciliation(bundle, plan)
            summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(projected, {data.name: data.read_bytes()})
        self.assertEqual(summary["PRIVATE_CATALOG_ADOPTIONS"][0]["SHA256"], mapping["SHA256"])
        self.assertNotIn("STAGED_PATH", gate.encoded(summary).decode())
        self.assertNotIn(str(self.root), gate.encoded(summary).decode())
        for mutation in (lambda row: row.update(SHA256="f" * 64),
                         lambda row: row["APPROVAL"].update(BY="Agent"),
                         lambda row: row["APPROVAL"].update(TEXT="Invented approval for ObjectStateMachines.json"),
                         lambda row: row["APPROVAL"].update(INSTRUCTION_SHA256="f" * 64)):
            changed = copy.deepcopy(plan)
            mutation(changed["PRIVATE_CATALOG_ADOPTIONS"][0])
            with self.assertRaises(ValueError):
                gate.validate_reconciliation(bundle, changed)
        # A second intake may recognize identical bytes, but cannot overwrite private edits.
        identical = {data.name: gate.content_identity(data.read_bytes(), data.name)}
        row = copy.deepcopy(plan["PRIVATE_CATALOG_ADOPTIONS"][0])
        row["CANONICAL_BEFORE"] = row["CANONICAL_AFTER"]
        replay = {**plan, "PRIVATE_CATALOG_ADOPTIONS": [row]}
        gate.validate_private_catalog_adoptions(bundle, replay, dict(identical))
        altered = copy.deepcopy(replay)
        different = gate.encoded({**self.object_state_machine_catalog(), "SchemaVersion": 2})
        altered["PRIVATE_CATALOG_ADOPTIONS"][0]["CANONICAL_BEFORE"] = gate.stash(bundle, "different-private", different)
        with self.assertRaisesRegex(ValueError, "overwrite unexplained private content"):
            gate.validate_private_catalog_adoptions(bundle, altered,
                {data.name: gate.content_identity(different, data.name)})

    def test_object_state_machine_adoption_requires_nonempty_classified_valid_states(self):
        invalid = (
            lambda row: row.update(SchemaVersion=2),
            lambda row: row.update(SchemaVersion=True),
            lambda row: row.update(Machines=[]),
            lambda row: row.update(SignalPolicies=None),
            lambda row: row["Machines"][0].update(States=[]),
            lambda row: row["Machines"][0].update(InitialState=99),
            lambda row: row["Machines"][0].update(InitialStateCompatibility=" "),
            lambda row: row["Machines"].append(copy.deepcopy(row["Machines"][0])),
            lambda row: row["Machines"][0]["States"].append(copy.deepcopy(row["Machines"][0]["States"][0])),
            lambda row: row["Machines"][0]["States"][0].update(Transitions=[{"TargetState": 2, "Criteria": []}]),
            lambda row: row["SignalPolicies"][0].update(Compatibility=""),
            lambda row: row["SignalPolicies"][0].update(SignalMask=0),
            lambda row: row["SignalPolicies"][0].update(DoorOperations=["Invented"]),
            lambda row: row["SignalPolicies"][0].update(DoorOperations=[]),
            lambda row: row["SignalPolicies"][0].update(UseEnabled=1),
            lambda row: row["SignalPolicies"].append(copy.deepcopy(row["SignalPolicies"][0])),
        )
        for index, mutate in enumerate(invalid):
            content = self.object_state_machine_catalog()
            mutate(content)
            with self.subTest(case=index), self.assertRaises(ValueError):
                gate.validate_object_state_machine_adoption(content)
        valid = self.object_state_machine_catalog()
        valid["SignalPolicies"][0].update(DoorOperations=[], UseEnabled=False)
        gate.validate_object_state_machine_adoption(valid)
        gate.validate_object_state_machine_adoption(json.loads(json.dumps(valid).replace('"SchemaVersion"', '"schemaVersion"')))

    def test_private_catalog_adoption_paths_preserve_chest_group_and_independent_catalogs(self):
        for paths in ([], ["ObjectStateMachines.json"], ["QuestRewards.json"],
                      ["Playfields/17/Spawns.json"], ["Playfields/17/Spawns.json", "ObjectStateMachines.json"],
                      sorted(gate.INDEPENDENT_PRIVATE_CATALOGS), sorted(gate.PRIVATE_CHEST_CATALOGS),
                      sorted(gate.PRIVATE_CHEST_CATALOGS | gate.INDEPENDENT_PRIVATE_CATALOGS)):
            gate.validate_private_catalog_paths([{"PATH": path} for path in paths])
        for paths in (["ObjectStateMachines.json", "ObjectStateMachines.json"], ["items.dat"],
                      ["Playfields/17/Spawns.json", "Playfields/17/Spawns.json"],
                      ["Playfields/0/Spawns.json"], ["Playfields/17/../Spawns.json"],
                      ["Playfields/17/Spawns.json/extra"], ["Playfields/17/Rooms.json"],
                      ["Playfields/../17/Spawns.json"], ["/Playfields/17/Spawns.json"],
                      ["Playfields\\17\\Spawns.json"], ["Playfields/non-numeric/Spawns.json"],
                      ["ObjectStateMachines.json", sorted(gate.PRIVATE_CHEST_CATALOGS)[0]]):
            with self.subTest(paths=paths), self.assertRaises(ValueError):
                gate.validate_private_catalog_paths([{"PATH": path} for path in paths])

    def spawn_catalog_fixture(self):
        path = "Playfields/17/Spawns.json"
        before = {"SchemaVersion": 1, "PlayfieldId": 17, "Spawns": [
            {"Hash": 1, "HashText": "fixture-a", "Position": [1, 2, 3],
             "Extensions": {"Events": [{"Name": "fixture", "Active": True}]}},
            {"Hash": 2, "HashText": "fixture-b", "Position": [4, 5, 6]}]}
        after = copy.deepcopy(before)
        for entry in after["Spawns"]:
            entry.update(MinLevel=1, MaxLevel=2, RespawnTime=30)
        after["Spawns"][0]["Extensions"]["Events"][0]["Unknown1"] = 0
        canonical = self.root / "canonical"
        target = canonical / path
        target.parent.mkdir(parents=True)
        target.write_bytes(gate.encoded(before))
        stage = self.root / "ignored-spawn-inputs"
        stage.mkdir()
        data = stage / "Spawns.json"
        data.write_bytes(gate.encoded(after))
        text = "Approve " + path
        instruction = stage / "authorization.txt"
        instruction.write_bytes(text.encode())
        mapping = {"PATH": path, "STAGED_PATH": str(data), "SHA256": gate.digest(data.read_bytes()),
            "APPROVAL": {"BY": "Mike", "INSTRUCTION_PATH": str(instruction),
                "INSTRUCTION_SHA256": gate.digest(instruction.read_bytes()), "TEXT": text}}
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
            "PROTECTED_GENERATED_FILES": [], "PRIVATE_CATALOG_ADOPTIONS": [mapping]}
        rows, _ = gate.inventory(canonical)
        bundle = self.root / "spawn-plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        with mock.patch.object(gate, "tree_files", return_value={}), mock.patch.object(gate, "git", return_value=b"ignored"):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP,
                {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}, rows)
        return path, bundle, plan, projected, before, after, target

    def test_spawn_adoption_preserves_existing_fields_and_portable_approval_chain(self):
        path, bundle, plan, projected, before, after, target = self.spawn_catalog_fixture()
        gate.validate_reconciliation(bundle, plan)
        summary = gate.summarize_reconciliation(bundle, plan)
        gate.validate_reconciliation_summary(bundle, summary)
        self.assertEqual(projected, {path: gate.encoded(after)})
        self.assertEqual(target.read_bytes(), gate.encoded(before))
        self.assertEqual(summary["PRIVATE_CATALOG_ADOPTIONS"][0]["APPROVAL"]["TEXT"], "Approve " + path)
        self.assertNotIn("STAGED_PATH", gate.encoded(summary).decode())
        self.assertNotIn(str(self.root), gate.encoded(summary).decode())
        lower = json.loads(json.dumps(after).replace('"SchemaVersion"', '"schemaVersion"')
                           .replace('"PlayfieldId"', '"playfieldId"').replace('"Spawns"', '"spawns"'))
        gate.validate_spawn_catalog_adoption(path, lower, copy.deepcopy(lower))

    def test_spawn_adoption_rejects_destructive_and_malformed_approved_bytes(self):
        path, bundle, plan, _, before, after, _ = self.spawn_catalog_fixture()
        mutations = (
            lambda value: value["Spawns"][0].pop("Hash"),
            lambda value: value["Spawns"][0].update(Hash=9),
            lambda value: value["Spawns"][0].update(Hash=True),
            lambda value: value["Spawns"][0].update(Hash=1.0),
            lambda value: value["Spawns"].reverse(),
            lambda value: value["Spawns"].append(copy.deepcopy(value["Spawns"][0])),
            lambda value: value["Spawns"].pop(),
            lambda value: value["Spawns"][0]["Position"].reverse(),
            lambda value: value["Spawns"][0]["Extensions"]["Events"][0].update(Active=False),
            lambda value: value["Spawns"][0].update(hash=9),
            lambda value: value.update(Spawns=[]),
            lambda value: value.update(Spawns=[None]),
            lambda value: value.update(Spawns=[{}]),
            lambda value: value.update(SchemaVersion=True),
            lambda value: value.update(PlayfieldId=18),
        )
        actual = {path: gate.content_identity(gate.encoded(before), path)}
        for index, mutate in enumerate(mutations):
            changed, payload = copy.deepcopy(plan), copy.deepcopy(after)
            mutate(payload)
            data = gate.encoded(payload)
            row = changed["PRIVATE_CATALOG_ADOPTIONS"][0]
            row.update(SHA256=gate.digest(data), CANONICAL_AFTER=gate.stash(bundle, "rejected-" + str(index), data))
            with self.subTest(case=index), self.assertRaises(ValueError):
                gate.validate_private_catalog_adoptions(bundle, changed, dict(actual))
        for malformed in (None, {}, [], {"SchemaVersion": 1, "Spawns": []}):
            with self.subTest(existing=malformed), self.assertRaises(ValueError):
                gate.validate_spawn_catalog_adoption(path, malformed, after)

    def test_spawn_adoption_retains_hash_bound_actual_path_approval(self):
        path, bundle, plan, _, before, _, _ = self.spawn_catalog_fixture()
        actual = {path: gate.content_identity(gate.encoded(before), path)}
        mutations = (
            lambda row: row.update(SHA256="f" * 64),
            lambda row: row["APPROVAL"].update(BY="Agent"),
            lambda row: row["APPROVAL"].update(TEXT="Approve Spawns.json"),
            lambda row: row["APPROVAL"].update(TEXT="Invented approval for " + path),
            lambda row: row["APPROVAL"].update(INSTRUCTION_SHA256="f" * 64),
            lambda row: row.update(CANONICAL_BEFORE=None),
        )
        for index, mutate in enumerate(mutations):
            changed = copy.deepcopy(plan)
            mutate(changed["PRIVATE_CATALOG_ADOPTIONS"][0])
            with self.subTest(case=index), self.assertRaises(ValueError):
                gate.validate_private_catalog_adoptions(bundle, changed, dict(actual))

    def test_portable_acceptance_survives_location_change_without_windows_binaries(self):
        bundle, _ = make_portable_fixture(self.root)
        relocated = self.root / "private-source" / "evidence"
        shutil.copytree(bundle, relocated)
        loaded = gate.load_accepted_release(self.root / "private-source", "evidence/acceptance.json")
        self.assertEqual(loaded["acceptance"]["WINDOWS_USER_ACCEPTED"], "YES")
        self.assertEqual(loaded["build_attempt"]["PUBLIC_MASTER_SHA"], PUBLIC)
        self.assertFalse((relocated / "binaries").exists())

    def test_data_only_reuse_measures_binaries_and_cannot_accept_before_new_startup(self):
        old, _ = make_portable_fixture(self.root / "old")
        root = self.root / "target"
        bundle, profile = make_portable_fixture(root, catalogs=True, date="2026-01-02",
                                                catalog=b'{"upstream":2,"private":2}\n')
        path = bundle / "build-attempt.json"
        attempt = gate.read_json(path)
        for field in ("WINDOWS_BUILD_EXIT_CODE", "WINDOWS_CONTENT_VALIDATION"):
            del attempt[field]
        attempt["PHASE_TIMINGS"] = {}
        path.unlink()
        (bundle / "reconciliation-summary.json").unlink()
        plan = gate.read_json(bundle / "reconciliation.json")
        _, states = gate.inventory(Path(profile["CANONICAL_GAMEDATA_ROOT"]))
        approved = old / "acceptance.json"
        with (mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, {}, states)),
              mock.patch.object(gate, "data_only_source_changes", return_value=["docs/WORKFLOW.md"]) as source,
              mock.patch.object(gate, "validate_runtime_catalogs", return_value=attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"]),
              mock.patch.object(gate, "now", side_effect=["2026-01-02T00:00:04Z", "2026-01-02T00:00:05Z"]),
              redirect_stdout(io.StringIO())):
            gate.reuse_data_only_windows(root, profile, approved, gate.digest(approved.read_bytes()))
            receipt = gate.read_json(path)
            self.assertEqual(receipt["WINDOWS_BUILD_METHOD"], gate.DATA_ONLY_BUILD_METHOD)
            self.assertEqual(receipt["WINDOWS_USER_ACCEPTED"], "NO")
            self.assertEqual(receipt["DEPLOYABLE"], "NO")
            self.assertEqual(receipt["PRODUCT_COMPILER_HOOKS"], [])
            self.assertNotIn("WINDOWS_BUILD_EXIT_CODE", receipt)
            with self.assertRaises(ValueError):
                gate.load_accepted_release(root, bundle / "acceptance.json")
            wrong = copy.deepcopy(receipt)
            wrong["BINARIES"][0]["sha256"] = "0" * 64
            with self.assertRaisesRegex(ValueError, "binary bytes differ"):
                gate.require_successful_attempt(bundle, wrong, repository_root=root)

            windows_path = bundle / "windows-receipt.json"
            windows = gate.read_json(windows_path)
            windows["BUILD_ATTEMPT_RECEIPT"] = gate.descriptor(bundle, path)
            windows["WINDOWS_BUILD_METHOD"] = gate.DATA_ONLY_BUILD_METHOD
            selections = []
            for item in windows["GAMEDATA_SELECTION_EVIDENCE"]:
                selection_path = gate.load_descriptor(bundle, item)
                selection = gate.read_json(selection_path)
                selection["BuildAttemptSha256"] = windows["BUILD_ATTEMPT_RECEIPT"]["SHA256"]
                gate.write_json(selection_path, selection)
                selections.append(gate.descriptor(bundle, selection_path))
            windows["GAMEDATA_SELECTION_EVIDENCE"] = selections
            gate.write_json(windows_path, windows)
            acceptance_path = bundle / "acceptance.json"
            acceptance = gate.read_json(acceptance_path)
            acceptance.update(BUILD_ATTEMPT_RECEIPT=windows["BUILD_ATTEMPT_RECEIPT"],
                              WINDOWS_RECEIPT=gate.descriptor(bundle, windows_path),
                              WINDOWS_RECEIPT_SHA256=gate.digest(windows_path.read_bytes()))
            human_path = bundle / "human.json"
            human = gate.read_json(human_path)
            human["WINDOWS_RECEIPT_SHA256"] = acceptance["WINDOWS_RECEIPT_SHA256"]
            gate.write_json(human_path, human)
            acceptance["EXPLICIT_ACCEPTANCE_EVIDENCE"] = gate.descriptor(bundle, human_path)
            gate.write_json(acceptance_path, acceptance)

            source.reset_mock()
            portable = gate.export_accepted_bundle(root, bundle, acceptance_path)
            external = self.root / "transport"
            shutil.move(portable.parent, external)
            accepted = gate.load_accepted_release(external, external / "acceptance.json")
            self.assertIs(accepted["data_only_reuse"], True)
            self.assertEqual(source.call_count, 3)
            self.assertTrue(all(call.args[0] == ROOT for call in source.call_args_list))

    def test_data_only_reuse_compares_git_objects_and_rejects_dependency_drift(self):
        git = lambda *args: gate.git(self.root, *args).decode().strip()
        git("init", "-b", "master")
        git("config", "user.name", "Release gate fixture")
        git("config", "user.email", "fixture@example.invalid")
        (self.root / "Directory.Build.props").write_text("<Project />")
        git("add", ".")
        git("commit", "-m", "Accepted Windows inputs")
        base = git("rev-parse", "HEAD")
        (self.root / "docs").mkdir()
        (self.root / "docs/WORKFLOW.md").write_text("Documentation")
        git("add", ".")
        git("commit", "-m", "Documentation-only update")
        self.assertEqual(gate.data_only_source_changes(self.root, base, git("rev-parse", "HEAD")),
                         ["docs/WORKFLOW.md"])
        (self.root / "Directory.Build.props").write_text("<Project><PropertyGroup /></Project>")
        git("add", ".")
        git("commit", "-m", "Dependency inputs changed")
        with self.assertRaisesRegex(ValueError, "Directory.Build.props"):
            gate.data_only_source_changes(self.root, base, git("rev-parse", "HEAD"))

    def test_portable_export_omits_local_payload_history_and_requires_one_summary_schema(self):
        bundle, _ = make_portable_fixture(self.root)
        local = bundle / "reconciliation-payload" / "large-catalog"
        local.parent.mkdir()
        with local.open("wb") as stream:
            stream.truncate(87359781)
        prior = bundle / "prior-history" / "catalog.json"
        prior.parent.mkdir()
        prior.write_bytes(b"ignored old local replay")
        exported = gate.export_accepted_bundle(self.root, bundle, bundle / "acceptance.json")
        self.assertLess(sum(path.stat().st_size for path in exported.parent.rglob("*") if path.is_file()), 100000)
        self.assertFalse((exported.parent / "reconciliation-payload").exists())
        self.assertFalse((exported.parent / "prior-history").exists())
        self.assertFalse((exported.parent / "reconciliation.json").exists())
        loaded = gate.load_accepted_release(self.root, exported)
        self.assertEqual(loaded["reconciliation"]["PROOF_KIND"], "PORTABLE_MEASURED_RECONCILIATION_V1")
        original = gate.read_json(bundle / "build-attempt.json")
        original["RECONCILIATION"] = gate.descriptor(bundle, bundle / "reconciliation.json")
        with self.assertRaises(ValueError):
            gate.require_successful_attempt(bundle, original)

    def test_hash_or_frozen_tuple_tampering_fails(self):
        bundle, _ = make_portable_fixture(self.root)
        for target in ("windows-receipt.json", "build-attempt.json", "manifest.json", "human.json", "capture/status.log"):
            path, original = bundle / target, (bundle / target).read_bytes()
            path.write_bytes(original + b" ")
            with self.assertRaises(ValueError, msg=target):
                gate.load_accepted_release(self.root, "bundle/acceptance.json")
            path.write_bytes(original)
        accepted = gate.read_json(bundle / "acceptance.json")
        accepted["CONTENT_DUMP_SHA"] = "f" * 40
        gate.write_json(bundle / "acceptance.json", accepted)
        with self.assertRaises(ValueError):
            gate.load_accepted_release(self.root, "bundle/acceptance.json")

    def test_failed_prepared_missing_hooks_or_stale_fetch_cannot_be_accepted(self):
        bundle, _ = make_portable_fixture(self.root)
        original = gate.read_json(bundle / "build-attempt.json")
        for update in ({"WINDOWS_BUILD": "NOT_RUN"}, {"WINDOWS_BUILD": "FAIL"},
                       {"WINDOWS_BUILD_EXIT_CODE": 7}, {"BUILD_FINISHED_UTC": None},
                       {"PRODUCT_COMPILER_HOOKS": []}, {"APPROVED_BUILD_ENTRYPOINT": "other.cmd"}):
            with self.assertRaises(ValueError):
                gate.require_successful_attempt(bundle, {**original, **update})
        for key in ("PUBLIC_FETCH", "CONTENT_DUMP_FETCH"):
            for value in ({"RESULT": "FAIL"}, {"ATTEMPT_ID": "d" * 32},
                          {"FETCHED_AT_UTC": "2025-01-01T00:00:00Z"}, {"TIP_SHA": "f" * 40}):
                bad = copy.deepcopy(original)
                bad[key].update(value)
                with self.assertRaises(ValueError):
                    gate.require_successful_attempt(bundle, bad)

    def test_authoritative_catalog_validation_is_bound_to_current_portable_acceptance(self):
        bundle, _ = make_portable_fixture(self.root, catalogs=True)
        attempt_path = bundle / "build-attempt.json"
        original = gate.read_json(attempt_path)
        measured = original["WINDOWS_RUNTIME_CATALOG_VALIDATION"]
        with mock.patch.object(gate, "release_catalog_contract", side_effect=AssertionError("current source consulted")):
            loaded = gate.load_accepted_release(self.root, "bundle/acceptance.json")
        self.assertEqual(loaded["build_attempt"]["WINDOWS_RUNTIME_CATALOG_VALIDATION"], measured)

        for mutation in (None, [], measured + measured[:1]):
            changed = {**original, "WINDOWS_RUNTIME_CATALOG_VALIDATION": mutation}
            with self.assertRaises(ValueError):
                gate.require_successful_attempt(bundle, changed)

        wrong_hash = copy.deepcopy(original)
        wrong_hash["WINDOWS_RUNTIME_CATALOG_VALIDATION"][0]["sha256"] = "0" * 64
        with self.assertRaisesRegex(ValueError, "catalog validation differs"):
            gate.require_successful_attempt(bundle, wrong_hash)

        gate.write_json(attempt_path, {**original, "WINDOWS_RUNTIME_CATALOG_VALIDATION": measured[:-1]})
        with self.assertRaises(ValueError):
            gate.load_accepted_release(self.root, "bundle/acceptance.json")
        gate.write_json(attempt_path, original)

        no_proof = {key: value for key, value in original.items() if key != "WINDOWS_RUNTIME_CATALOG_VALIDATION"}
        with mock.patch.object(gate, "source_declares_runtime_catalog_validation", return_value=True):
            with self.assertRaisesRegex(ValueError, "required by the accepted source"):
                gate.require_successful_attempt(bundle, no_proof)

        required = gate.release_catalog_contract().required_catalog_paths(ROOT)
        reconciliation = loaded["reconciliation"]
        unsupported = copy.deepcopy(reconciliation)
        unsupported["SOURCE_SNAPSHOTS"]["PRIVATE_CONTENT_UPSTREAM"]["AFTER"].pop(required[0])
        with self.assertRaisesRegex(ValueError, "missing from current authority=" + re.escape(required[0])):
            gate.catalog_manifest_validation(required, loaded["manifest"], unsupported)

    def test_stealth_multiplier_catalog_restores_an_unchanged_public_blob(self):
        name = gate.STEALTH_MULTIPLIERS
        payload = (ROOT / "GameData" / name).read_bytes()
        identity = gate.content_identity(payload, name)
        canonical = self.root / "canonical"
        canonical.mkdir()
        shipped = canonical / name
        shipped.write_bytes(payload)
        unrelated = canonical / "Research.json"
        unrelated.write_bytes(b'{"private":true}')
        shipped.unlink()  # Reproduce the accepted incomplete baseline in the disposable stage.
        before, states = gate.inventory(canonical)
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root)}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}
        source = {name: {key: identity[key] for key in ("blob", "size")}}
        bundle = self.root / "plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", before)
        with mock.patch.object(gate, "tree_files", side_effect=[{}, {}, source, source]), \
             mock.patch.object(gate, "source_blob", return_value=payload) as source_blob:
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP, baseline, before)
        source_blob.assert_called_once_with(self.root, profile, "PUBLIC_PRODUCT_DATA", identity["blob"])
        self.assertEqual(plan["CHANGES"], [])
        self.assertEqual(projected, {name: payload})
        with self.assertRaisesRegex(ValueError, "missing from canonical manifest=" + re.escape(name)):
            gate.catalog_manifest_validation((name,), before, plan)

        summary = gate.summarize_reconciliation(bundle, plan)
        replayed = gate.validate_reconciliation_summary(bundle, summary)
        self.assertEqual(gate.catalog_manifest_validation((name,), replayed, summary), [identity])
        self.assertEqual(summary["CATALOG_RESTORATIONS"], [
            {**gate.STEALTH_MULTIPLIER_RESTORATION, "CANONICAL_BEFORE": None, "CANONICAL_AFTER": identity}
        ])
        self.assertEqual([entry for entry in replayed if entry["path"] != name], before)

        attempt = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                   "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"]}
        with mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, projected, states)):
            gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)))
        self.assertEqual(shipped.read_bytes(), payload)
        self.assertEqual(gate.inventory(canonical)[0], replayed)

        altered = copy.deepcopy(summary)
        altered["CATALOG_RESTORATIONS"][0]["CANONICAL_AFTER"]["blob"] = "0" * 40
        with self.assertRaisesRegex(ValueError, "differs from exact current source bytes"):
            gate.validate_reconciliation_summary(bundle, altered)

    def test_actual_binary_and_data_changes_invalidate_pre_acceptance(self):
        bundle, profile = make_portable_fixture(self.root, catalogs=True, public_data=True)
        attempt = gate.read_json(bundle / "build-attempt.json")
        required = gate.release_catalog_contract().required_catalog_paths(ROOT)
        contract = mock.Mock()
        contract.required_catalog_paths.return_value = required
        with mock.patch.object(gate, "source_exact"), mock.patch.object(gate, "release_catalog_contract", return_value=contract):
            gate.current_matches(self.root, profile, bundle, attempt)
            with mock.patch.object(contract, "required_catalog_paths", return_value=required[:-1]):
                with self.assertRaisesRegex(ValueError, "catalog validation scope differs"):
                    gate.current_matches(self.root, profile, bundle, attempt)
            output = self.root / gate.OUTPUTS[0]
            old = output.read_bytes()
            output.write_bytes(b"modified")
            with self.assertRaises(ValueError):
                gate.current_matches(self.root, profile, bundle, attempt)
            output.write_bytes(old)
            (Path(profile["CANONICAL_GAMEDATA_ROOT"]) / "catalog.json").write_bytes(b'{"upstream":9,"private":2}\n')
            with self.assertRaises(ValueError):
                gate.current_matches(self.root, profile, bundle, attempt)

    def test_yes_boolean_and_unrelated_or_negative_human_text_are_not_acceptance(self):
        bundle, _ = make_portable_fixture(self.root)
        human = gate.read_json(bundle / "human.json")
        expected = {key: human[key] for key in (*gate.TUPLE, "WINDOWS_RECEIPT_SHA256")}
        for text in ("", "hello", "not accepted", "I do not accept", "yes", "Is this approved?",
                     "I haven't approved this", "I have not accepted this", "I approve this?", "looks good?"):
            with self.assertRaises(ValueError):
                gate.explicit_mike_acceptance({**human, "TEXT": text}, expected)
        gate.explicit_mike_acceptance(human, expected)
        gate.explicit_mike_acceptance({**human, "TEXT": "works on Windows, update Linux, rebuild and deploy to live"}, expected)
        gate.explicit_mike_acceptance({**human, "TEXT": "I accept this Windows build. Do not deploy yet."}, expected)
        gate.explicit_mike_acceptance({**human, "TEXT": "I explicitly accept this Windows build. Do not deploy yet."}, expected)
        with self.assertRaises(ValueError):
            gate.explicit_mike_acceptance({**human, "TEXT": "I do not explicitly accept this Windows build."}, expected)
        bad = {**human, "WINDOWS_GAMEDATA_MANIFEST": "e" * 64}
        with self.assertRaises(ValueError):
            gate.explicit_mike_acceptance(bad, expected)
        human["RECORDED_UTC"] = "2025-01-01T00:00:00Z"
        gate.write_json(bundle / "human.json", human)
        accepted = gate.read_json(bundle / "acceptance.json")
        accepted["EXPLICIT_ACCEPTANCE_EVIDENCE"] = gate.descriptor(bundle, bundle / "human.json")
        gate.write_json(bundle / "acceptance.json", accepted)
        with self.assertRaises(ValueError):
            gate.load_accepted_release(self.root, "bundle/acceptance.json")

    def test_declared_pass_without_actual_generation_or_selection_fails(self):
        bundle, _ = make_portable_fixture(self.root)
        windows, attempt = gate.read_json(bundle / "windows-receipt.json"), gate.read_json(bundle / "build-attempt.json")
        for update in ({"EVIDENCE": {}}, {"GAMEDATA_SELECTION_EVIDENCE": []}, {"WORLD_EPOCH": 999}):
            with self.assertRaises(ValueError):
                gate.validate_startup(bundle, {**windows, **update}, attempt)
        selection_path = gate.load_descriptor(bundle, windows["GAMEDATA_SELECTION_EVIDENCE"][0])
        selection = gate.read_json(selection_path)
        selection["InheritedOverride"] = "C:/different-overlay"
        gate.write_json(selection_path, selection)
        windows["GAMEDATA_SELECTION_EVIDENCE"][0] = gate.descriptor(bundle, selection_path)
        with self.assertRaises(ValueError):
            gate.validate_startup(bundle, windows, attempt)

    def test_approved_whole_document_removal_preserves_private_metadata_and_shops(self):
        base = {"SchemaVersion": 1, "PlayfieldId": 99, "Npcs": [{"Key": "synthetic"}],
                "StandaloneShops": [{"Key": "synthetic-shop"}]}
        private = copy.deepcopy(base)
        private["Npcs"][0]["HasDialogue"] = True
        resolution = {"": {"INPUT_HASHES": {"BASE": gate.value_hash(base),
            "UPSTREAM": "MISSING", "PRIVATE": gate.value_hash(private)},
            "ACTION": "PRESERVE_PRIVATE", "APPROVAL": "Synthetic test approval"}}
        original = json.dumps(private).encode()
        self.assertEqual(gate.merge_bytes(json.dumps(base).encode(), None, original, resolution), original)
        with self.assertRaises(gate.ContentConflict):
            gate.merge_value(base, gate.MISSING, private, {})

    def test_whole_document_resolution_rejects_changed_input_hashes(self):
        base, private = {"a": 1}, {"a": 2}
        resolution = {"": {"INPUT_HASHES": {"BASE": gate.value_hash(base),
            "UPSTREAM": "MISSING", "PRIVATE": gate.value_hash(private)},
            "ACTION": "PRESERVE_PRIVATE", "APPROVAL": "Synthetic test approval"}}
        for key in ("BASE", "UPSTREAM", "PRIVATE"):
            invalid = copy.deepcopy(resolution)
            invalid[""]["INPUT_HASHES"][key] = "f" * 64
            with self.subTest(key=key), self.assertRaises(gate.ContentConflict):
                gate.merge_value(base, gate.MISSING, private, invalid)

    def test_whole_document_resolution_requires_approval_and_known_action(self):
        base, private = {"a": 1}, {"a": 2}
        resolution = {"": {"INPUT_HASHES": {"BASE": gate.value_hash(base),
            "UPSTREAM": "MISSING", "PRIVATE": gate.value_hash(private)},
            "ACTION": "PRESERVE_PRIVATE", "APPROVAL": "Synthetic test approval"}}
        for key, value in (("APPROVAL", ""), ("ACTION", "UNKNOWN")):
            invalid = copy.deepcopy(resolution)
            invalid[""][key] = value
            with self.subTest(key=key), self.assertRaises(gate.ContentConflict):
                gate.merge_value(base, gate.MISSING, private, invalid)

    def test_reconcile_add_modify_delete_preserves_private_and_detects_conflicts(self):
        base = {"a": 1, "remove": 2, "repaired": 3}
        private = {"a": 1, "remove": 2, "repaired": 7, "private": {"x": 8}}
        incoming = {"a": 4, "repaired": 3, "new": 5}
        self.assertEqual(gate.merge_value(base, incoming, private, {}),
                         {"a": 4, "repaired": 7, "private": {"x": 8}, "new": 5})
        self.assertEqual(gate.merge_value({"a": 1}, gate.MISSING, {"a": 1, "private": 2}, {}), {"private": 2})
        self.assertEqual(gate.merge_value({"a": 1, "b": 2}, {}, {"a": 1}, {}), {})
        self.assertIs(gate.merge_value(1, True, 1, {}), True)
        with self.assertRaises(ValueError):
            gate.merge_value(1, 2, True, {})
        self.assertEqual(gate.merge_bytes(b'{"n":1}', b'{"n":true}', b'{"n":1,"private":2}', {}), b'{\n  "n": true,\n  "private": 2\n}\n')
        with self.assertRaises(ValueError):
            gate.merge_value({"repair": 1}, {"repair": 2}, {"repair": 3}, {})
        with self.assertRaises(ValueError):
            gate.merge_value([1], [1, 2], [1, 3], {})
        hashes = {"BASE": gate.value_hash(1), "UPSTREAM": gate.value_hash(2), "PRIVATE": gate.value_hash(3)}
        resolution = {"/repair": {"ACTION": "PRESERVE_PRIVATE", "INPUT_HASHES": hashes, "APPROVAL": "approved scope"}}
        self.assertEqual(gate.merge_value({"repair": 1}, {"repair": 2}, {"repair": 3}, resolution), {"repair": 3})
        with self.assertRaises(ValueError):
            gate.merge_value({"repair": 1}, {"repair": 2}, {"repair": 4}, resolution)

    def test_report_bool_or_missing_upstream_transition_cannot_authorize_stale_data(self):
        bundle, _ = make_portable_fixture(self.root)
        report = gate.read_json(bundle / "reconciliation.json")
        report["SOURCE_SNAPSHOTS"]["PRIVATE_CONTENT_UPSTREAM"]["AFTER"]["new.json"] = {"blob": "c" * 40, "size": 2}
        report["ALL_CHANGES_RECONCILED"] = True
        with self.assertRaises(ValueError):
            gate.validate_reconciliation(bundle, report)

    def existing_content_fixture(self):
        state = self.root / "state"
        canonical = self.root / "GameData"
        state.mkdir()
        canonical.mkdir()
        (self.root / "start-engines.ps1").write_bytes(b"launcher")
        path = "Knubot/OwnerAuthored.json"
        authored = b'{"owner":"reviewed"}\n'
        fallback = b'{"owner":"public fallback"}\n'
        old_catalog = b'{"current":"prior"}\n'
        new_catalog = b'{"current":"next"}\n'
        archive = "Missions/DungeonContent/Current.json"
        archive_bytes = b'{"Version":1}\n'
        protected = b"existing generated items"
        target = canonical / path
        target.parent.mkdir()
        target.write_bytes(fallback)
        (canonical / "Sex.json").write_bytes(old_catalog)
        (canonical / "items.dat").write_bytes(protected)
        baseline_rows, _ = gate.inventory(canonical)
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                    "WINDOWS_GAMEDATA_MANIFEST": gate.validate_manifest(baseline_rows)}
        profile = {"STATE_ROOT": str(state), "CANONICAL_GAMEDATA_ROOT": str(canonical),
                   "PROTECTED_GENERATED_FILES": ["items.dat"]}
        private_sha = "c" * 40
        states = {("PUBLIC_PRODUCT_DATA", PUBLIC): {path: fallback},
                  ("PRIVATE_CONTENT_UPSTREAM", DUMP): {"Sex.json": old_catalog},
                  ("PRIVATE_CONTENT_UPSTREAM", private_sha): {
                      path: authored, "Sex.json": new_catalog, archive: archive_bytes}}
        blobs = {gate.blob(data): data for snapshot in states.values() for data in snapshot.values()}

        def tree_files(root, profile, authority, sha):
            return {path: {"size": len(data), "blob": gate.blob(data)}
                    for path, data in states[authority, sha].items()}

        self.enterContext(mock.patch.object(gate, "tree_files", side_effect=tree_files))
        self.enterContext(mock.patch.object(gate, "source_blob", side_effect=lambda r, p, a, sha: blobs[sha]))
        self.enterContext(mock.patch.object(gate, "fresh_sources", side_effect=lambda *args: (PUBLIC, private_sha, {}, {})))
        self.enterContext(mock.patch.object(gate, "git", return_value=b"ignored"))
        previous = state / "applied"
        previous.mkdir()
        gate.write_json(previous / "before-manifest.json", baseline_rows)
        previous_plan, _ = gate.reconcile_plan(self.root, profile, previous, PUBLIC, DUMP, baseline, baseline_rows)
        gate.validate_reconciliation(previous, previous_plan)
        gate.write_json(state / "canonical-state.json",
            {**baseline, "APPLIED_RECONCILIATION_BUNDLE": str(previous),
             "APPLIED_RECONCILIATION_SHA256": gate.digest((previous / "reconciliation.json").read_bytes())})
        target.write_bytes(authored)
        instruction = f"I approve the exact authored bytes for {path}: {gate.digest(authored)}."
        (self.root / "human.txt").write_bytes(instruction.encode())
        request = self.root / "owner.json"
        gate.write_json(request, {"FORMAT_VERSION": 1, "FILES": [{"PATH": path, "SHA256": gate.digest(authored)}],
            "APPROVAL": {"BY": "Mike", "INSTRUCTION_PATH": "human.txt",
                         "INSTRUCTION_SHA256": gate.digest(instruction.encode()), "TEXT": instruction}})
        return profile, canonical, request, target, authored, archive, archive_bytes, new_catalog, protected

    def historical_plan(self, profile, request=None):
        """Exercise the historical replay schema independently of new public intake."""
        state = Path(profile["STATE_ROOT"])
        baseline = gate.read_json(state / "canonical-state.json")
        rows, states = gate.inventory(profile["CANONICAL_GAMEDATA_ROOT"])
        bundle = Path(tempfile.mkdtemp(dir=state))
        gate.write_json(bundle / "before-manifest.json", rows)
        plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, "c" * 40,
                                               baseline, rows, already_present=request)
        gate.validate_reconciliation(bundle, plan)
        return bundle, {key: plan[key] for key in gate.TUPLE}, plan, projected, states

    def test_already_present_content_preserves_owner_bytes_and_replays_applied_chain(self):
        profile, canonical, request, target, authored, archive, archive_bytes, catalog, protected = (
            self.existing_content_fixture())
        measured, _ = gate.inventory(canonical)
        retained_state = gate.file_state(target)
        with self.assertRaisesRegex(ValueError, "Review and commit"):
            gate.intake(self.root, profile, already_present=request)
        bundle, _, plan, _, _ = self.historical_plan(profile, request)
        self.assertEqual(plan["CANONICAL_BEFORE_MANIFEST"], gate.validate_manifest(measured))
        self.assertEqual(plan["ALREADY_PRESENT_CONTENT"]["FILES"][0]["CHECKPOINT_ROW"]["sha256"],
                         gate.digest(b'{"owner":"public fallback"}\n'))
        path = target.relative_to(canonical).as_posix()
        self.assertEqual(next(row["STATUS"] for row in plan["CHANGES"] if row["PATH"] == path), "A")
        after = gate.validate_reconciliation(bundle, plan)
        summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), after)
        with mock.patch.object(gate, "intake", side_effect=lambda *a, **k: self.historical_plan(profile, request)):
            with self.assertRaisesRegex(ValueError, "differs from the approved plan"):
                gate.apply_content(self.root, profile, "f" * 64, already_present=request)
            self.assertEqual(gate.inventory(canonical)[0], measured)
            applied = gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)), already_present=request)
        self.assertEqual(gate.inventory(canonical)[0], after)
        self.assertEqual(gate.file_state(target), retained_state)
        self.assertEqual(target.read_bytes(), authored)
        self.assertEqual((canonical / archive).read_bytes(), archive_bytes)
        self.assertEqual((canonical / "Sex.json").read_bytes(), catalog)
        self.assertEqual((canonical / "items.dat").read_bytes(), protected)
        self.assertEqual(gate.read_json(Path(profile["STATE_ROOT"]) / "canonical-state.json")[
            "APPLIED_RECONCILIATION_BUNDLE"], str(applied))
        next_bundle, _, next_plan, _, _ = self.historical_plan(profile)
        self.assertEqual(gate.validate_reconciliation(next_bundle, next_plan), after)
        self.assertNotIn("ALREADY_PRESENT_CONTENT", next_plan)

    def test_already_present_content_rejects_stale_drift_and_tampered_proofs(self):
        profile, canonical, request, target, authored, _, _, _, _ = self.existing_content_fixture()
        bundle, _, plan, _, _ = self.historical_plan(profile, request)
        summary = gate.summarize_reconciliation(bundle, plan)
        for document, validate in ((plan, gate.validate_reconciliation), (summary, gate.validate_reconciliation_summary)):
            for mutation in (
                    lambda changed: changed.pop("ALREADY_PRESENT_CONTENT"),
                    lambda changed: changed["ALREADY_PRESENT_CONTENT"]["FILES"][0]["CHECKPOINT_ROW"].update(sha256="e" * 64),
                    lambda changed: changed["ALREADY_PRESENT_CONTENT"]["FILES"][0].update(SHA256="e" * 64),
                    lambda changed: changed["ALREADY_PRESENT_CONTENT"]["APPROVAL"].update(INSTRUCTION_SHA256="e" * 64)):
                changed = copy.deepcopy(document)
                mutation(changed)
                with self.assertRaises(ValueError):
                    validate(bundle, changed)
        (canonical / "items.dat").write_bytes(b"unapproved unrelated modification")
        with self.assertRaisesRegex(ValueError, "outside the owner-approved checkpoint"):
            self.historical_plan(profile, request)
        (canonical / "items.dat").write_bytes(b"existing generated items")
        target.write_bytes(authored + b"changed")
        with self.assertRaises(ValueError):
            self.historical_plan(profile, request)
        target.write_bytes(authored)
        (self.root / "human.txt").write_bytes(b"unapproved replacement evidence")
        with self.assertRaisesRegex(ValueError, "approval instruction differs"):
            self.historical_plan(profile, request)

    def test_content_source_worktree_requires_owning_git_identity_and_never_authorizes_build(self):
        source = self.root / ".local" / "source"
        tool = source / gate.PATCH_TOOL
        tool.parent.mkdir(parents=True)
        tool.write_bytes(b"fixture committed tool")
        common = str(self.root / ".git").encode()
        with mock.patch.object(gate, "__file__", str(tool)), mock.patch.object(
                gate, "git", side_effect=[str(source).encode(), common, common, b"ignored", b""]):
            self.assertEqual(gate.canonical_content_source_worktree(self.root, source), source.resolve(strict=True))
        with mock.patch.object(gate, "__file__", str(tool)), mock.patch.object(
                gate, "git", side_effect=[str(source).encode(), b"different", common]):
            with self.assertRaisesRegex(ValueError, "clean, local linked worktree"):
                gate.canonical_content_source_worktree(self.root, source)
        with mock.patch.object(gate, "__file__", str(tool)), mock.patch.object(
                gate, "git", side_effect=[str(source).encode(), common, common, b"ignored", b" M script"]):
            with self.assertRaisesRegex(ValueError, "clean, local linked worktree"):
                gate.canonical_content_source_worktree(self.root, source)
        with mock.patch.object(gate, "profile_for") as profile, redirect_stderr(io.StringIO()):
            result = gate.main(["run-build", "--repository-root", str(self.root),
                                "--content-source-worktree", str(source)])
        self.assertEqual(result, 1)
        profile.assert_not_called()

    def test_historical_receipt_replay_requires_applied_baseline_projection(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        catalog = "ItemTemplates.json"
        prior_upstream = b'{"drop":1}'
        new_upstream = b'{"drop":2}'
        prior_canonical = b'{"drop":1,"private":true}'
        quest = b'{"unchanged":true}'
        (canonical / catalog).write_bytes(prior_canonical)
        (canonical / "Quests.json").write_bytes(quest)
        (canonical / "items.dat").write_bytes(b"independently generated")
        rows, _ = gate.inventory(canonical)
        authority = "PRIVATE_CONTENT_UPSTREAM"
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
                   "PRIVATE_CONTENT_REPOSITORY": "fixture/replacement", "PRIVATE_CONTENT_PREFIX": "Output",
                   "PROTECTED_GENERATED_FILES": ["items.dat"]}
        old_files = {catalog: prior_upstream, "Quests.json": quest}
        old_projection = {path: {"blob": gate.blob(data), "size": len(data)} for path, data in old_files.items()}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP,
                    "WINDOWS_GAMEDATA_MANIFEST": gate.validate_manifest(rows)}
        prior_bundle = self.root / "applied"
        prior_bundle.mkdir()
        gate.write_json(prior_bundle / "before-manifest.json", rows)
        with mock.patch.object(gate, "tree_files", side_effect=[old_projection, old_projection, {}, {}]):
            gate.reconcile_plan(self.root, profile, prior_bundle, PUBLIC, DUMP, baseline, rows)
        baseline.update(APPLIED_RECONCILIATION_BUNDLE=str(prior_bundle),
                        APPLIED_RECONCILIATION_SHA256=gate.digest((prior_bundle / "reconciliation.json").read_bytes()))
        target = "d" * 40

        new_projection = {**old_projection, catalog: {"blob": gate.blob(new_upstream), "size": len(new_upstream)}}
        rejected = self.root / "rejected-plan"
        rejected.mkdir()
        gate.write_json(rejected / "before-manifest.json", rows)
        wrong_prefix = {**profile, "PRIVATE_CONTENT_PREFIX": "Raw"}
        with mock.patch.object(gate, "source_blob") as fetch_blob:
            with self.assertRaisesRegex(ValueError, "baseline projection differs from the applied checkpoint"):
                gate.reconcile_plan(self.root, wrong_prefix, rejected, PUBLIC, target, baseline, rows)
            fetch_blob.assert_not_called()
            self.assertFalse((rejected / "reconciliation.json").exists())

        accepted = self.root / "replacement-plan"
        accepted.mkdir()
        gate.write_json(accepted / "before-manifest.json", rows)
        blobs = {gate.blob(data): data for data in (prior_upstream, new_upstream)}
        with mock.patch.object(gate, "tree_files", side_effect=[old_projection, new_projection, {}, {}]), \
                mock.patch.object(gate, "source_blob", side_effect=lambda root, profile, role, identity: blobs[identity]) as fetch_blob:
            plan, projected = gate.reconcile_plan(self.root, profile, accepted, PUBLIC, target, baseline, rows)
            self.assertEqual(fetch_blob.call_args_list, [mock.call(self.root, profile, authority, identity) for identity in blobs])
        self.assertEqual(set(projected), {catalog})
        self.assertEqual(json.loads(projected[catalog]), {"drop": 2, "private": True})
        self.assertEqual(gate.inventory(canonical)[0], rows)
        gate.summarize_reconciliation(accepted, plan)

    def test_approved_physical_add_modify_remove_replays_and_preserves_coexisting_content(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "Breed.json").write_bytes(b'{"a":1,"remove":3,"repaired":8,"private":2}')
        (canonical / "Sex.json").write_bytes(b'{"upstream":1,"private":2}')
        (canonical / "items.dat").write_bytes(b"independently generated")
        before_rows, states = gate.inventory(canonical)
        old_data = {"Breed.json": b'{"a":1,"remove":3,"repaired":1}', "Sex.json": b'{"upstream":1}'}
        new_data = {"Breed.json": b'{"a":4,"repaired":1,"new":5}', "Side.json": b'{"fresh":6}'}
        source = {gate.blob(raw): raw for raw in [*old_data.values(), *new_data.values()]}
        old_tree = {path: {"blob": gate.blob(raw), "size": len(raw)} for path, raw in old_data.items()}
        new_tree = {path: {"blob": gate.blob(raw), "size": len(raw)} for path, raw in new_data.items()}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": PUBLIC}
        bundle = self.root / "plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", before_rows)
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root), "PROTECTED_GENERATED_FILES": ["items.dat"]}
        def tree(root, profile, authority, sha):
            return {} if authority == "PRIVATE_CONTENT_UPSTREAM" else old_tree if sha == PUBLIC else new_tree
        with mock.patch.object(gate, "tree_files", tree), mock.patch.object(gate, "source_blob", side_effect=lambda r,p,a,b: source[b]):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, "d" * 40, "d" * 40, baseline, before_rows)
        gate.validate_reconciliation(bundle, plan)
        summary = gate.summarize_reconciliation(bundle, plan)
        self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), gate.read_json(bundle / "manifest.json"))
        missing_removal = copy.deepcopy(summary)
        missing_removal["CHANGES"] = [row for row in summary["CHANGES"] if row["STATUS"] != "D"]
        with self.assertRaises(ValueError):
            gate.validate_reconciliation_summary(bundle, missing_removal)
        wrong_size = copy.deepcopy(summary)
        next(row for row in wrong_size["CHANGES"] if row["UPSTREAM_AFTER"] is not None)["UPSTREAM_AFTER"]["size"] += 1
        with self.assertRaises(ValueError):
            gate.validate_reconciliation_summary(bundle, wrong_size)
        raw_payload = copy.deepcopy(summary)
        raw_payload["RAW_PAYLOAD"] = "unexpected catalog bytes"
        with self.assertRaises(ValueError):
            gate.validate_reconciliation_summary(bundle, raw_payload)
        attempt = {"PUBLIC_MASTER_SHA": "d" * 40, "CONTENT_DUMP_SHA": "d" * 40, "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"]}
        with mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, projected, states)):
            gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)))
        self.assertEqual(gate.read_json(canonical / "Breed.json"), {"a": 4, "repaired": 8, "private": 2, "new": 5})
        self.assertEqual(gate.read_json(canonical / "Sex.json"), {"private": 2})
        self.assertEqual(gate.read_json(canonical / "Side.json"), {"fresh": 6})
        self.assertEqual((canonical / "items.dat").read_bytes(), b"independently generated")
        state = gate.read_json(self.root / "canonical-state.json")
        next_bundle = self.root / "next-plan"
        next_bundle.mkdir()
        current_rows, _ = gate.inventory(canonical)
        gate.write_json(next_bundle / "before-manifest.json", current_rows)
        with mock.patch.object(gate, "tree_files", tree), mock.patch.object(gate, "source_blob", side_effect=lambda r,p,a,b: source[b]):
            next_plan, _ = gate.reconcile_plan(self.root, profile, next_bundle, "d" * 40, "d" * 40, state, current_rows)
        next_summary = gate.summarize_reconciliation(next_bundle, next_plan)
        self.assertEqual(next_summary["PRIOR_CHECKPOINT"]["WINDOWS_GAMEDATA_MANIFEST"], plan["WINDOWS_GAMEDATA_MANIFEST"])
        self.assertFalse((next_bundle / "prior-reconciliation").exists())
        self.assertFalse((next_bundle / "reconciliation-payload").exists())
        forged = copy.deepcopy(plan)
        forged["CHANGES"] = forged["CHANGES"][:-1]
        with self.assertRaises(ValueError):
            gate.validate_reconciliation(bundle, forged)

    def test_inventory_rejects_lfs_pointer_and_full_path_set_races(self):
        data = self.root / "data"
        data.mkdir()
        target = data / "x.json"
        target.write_bytes(b"version https://git-lfs.github.com/spec/v1\n")
        with self.assertRaises(ValueError):
            gate.inventory(data)
        target.write_bytes(b"{}")
        original_open, changed = Path.open, []
        def changing_open(path, *args, **kwargs):
            if path == target and args and args[0] == "rb" and not changed:
                changed.append(True)
                (data / "new-directory").mkdir()
                with original_open(data / "added.json", "wb") as stream:
                    stream.write(b"{}")
            return original_open(path, *args, **kwargs)
        with mock.patch.object(Path, "open", changing_open), self.assertRaises(ValueError):
            gate.inventory(data)

    def test_generated_receipt_rejects_stale_source_output_tool_and_rdb_states(self):
        path, receipt, proof = make_generated_fixture(self.root)
        profile = {"CANONICAL_GAMEDATA_ROOT": str(self.root / "canonical")}
        closure = receipt["EXPORTER_SOURCE_CLOSURE"]
        def measured_closure(root, revision, **kwargs):
            # A distinct SHA alone permits reuse when exporter inputs are identical.
            return closure if revision == PUBLIC else [gate.content_identity(b"different project", gate.EXPORTER_PROJECT)]
        with mock.patch.object(gate, "git", return_value=b"ignored"), \
                mock.patch.object(gate, "exporter_source_closure", side_effect=measured_closure):
            gate.generated_items_receipt(self.root, profile, path, PUBLIC)
            for mutate in (lambda value: value.update(PUBLIC_MASTER_SHA="f" * 40),
                           lambda value: value["EXPORT"].update(OUTPUT_ABSENT_BEFORE=False),
                           lambda value: value["TOOL_BUILD"].update(EXIT_CODE=1),
                           lambda value: value["VALIDATION"].update(CURRENT_ITEMS_DAT_READER="FAIL"),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].update(fullRdb=0),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].update(positiveMultipleCount=-1),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].update(positiveMultipleCount=True),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].pop("positiveMultipleCount"),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].update(rawFallback=-1),
                           lambda value: value["VALIDATION"]["CURRENT_FIELDS"].update(rawFallback=True),
                           lambda value: value["EXPORTER_SOURCE_CLOSURE"][0].update(sha256="f" * 64),
                           lambda value: value["RDB_INPUTS"]["SHARDS"][0]["BEFORE_STATE"].__setitem__(3, 0)):
                bad = copy.deepcopy(receipt)
                mutate(bad)
                gate.write_json(path, bad)
                with self.assertRaises(ValueError):
                    gate.generated_items_receipt(self.root, profile, path, PUBLIC)
            gate.write_json(path, receipt)
            for target in (Path(receipt["OUTPUT"]["STAGED_PATH"]), self.root / gate.EXPORTER_OUTPUT / "RDBDataExtractor.dll",
                           Path(receipt["RDB_INPUTS"]["ROOT"]) / "ResourceDatabase.dat.001"):
                original = target.read_bytes()
                target.write_bytes(original + b"changed")
                with self.assertRaises(ValueError):
                    gate.generated_items_receipt(self.root, profile, path, PUBLIC)
                target.write_bytes(original)
            extra = Path(receipt["RDB_INPUTS"]["ROOT"]) / "ResourceDatabase.dat.002"
            extra.write_bytes(b"unexpected shard")
            with self.assertRaises(ValueError):
                gate.generated_items_receipt(self.root, profile, path, PUBLIC)
        bad_proof = copy.deepcopy(proof)
        bad_proof["VALIDATION"]["RAW_CATALOG"] = "raw bytes are forbidden"
        with self.assertRaises(ValueError):
            gate.validate_generated_items_provenance(bad_proof, PUBLIC)

    def test_generated_adoption_and_exact_current_missing_catalogs_share_existing_plan(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"previous generated fixture")
        (canonical / "ChatChannels.json").write_bytes(b'{"repair":true}')
        (canonical / "Faction.json").write_bytes(b'{"private":true}')
        receipt_path, receipt, proof = make_generated_fixture(self.root)
        rows, states = gate.inventory(canonical)
        bundle = self.root / "plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        data = {"Research.json": b'{"research":true}', "NpcTemplates.json": b'{"npc":true}', "Faction.json": b'{"upstream":true}'}
        source = {gate.blob(raw): raw for raw in data.values()}
        def tree(root, profile, authority, sha):
            return {path: {"blob": gate.blob(raw), "size": len(raw)} for path, raw in data.items()
                    if authority == "PUBLIC_PRODUCT_DATA"}
        mappings = [{"AUTHORITY": "PUBLIC_PRODUCT_DATA",
                     "PATH": path, "APPROVAL": "Explicit synthetic required-catalog approval"} for path in data]
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
                   "PROTECTED_GENERATED_FILES": ["items.dat"], "REQUIRE_GENERATED_ITEMS": True, "REQUIRED_CURRENT_CATALOGS": mappings}
        baseline = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": PUBLIC}
        with mock.patch.object(gate, "tree_files", tree), mock.patch.object(gate, "source_blob", side_effect=lambda r,p,a,b: source[b]), \
                mock.patch.object(gate, "git", return_value=b"ignored"), mock.patch.object(gate, "exporter_source_closure", return_value=receipt["EXPORTER_SOURCE_CLOSURE"]):
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, PUBLIC, baseline, rows, generated_receipt=receipt_path)
            gate.validate_reconciliation(bundle, plan)
            summary = gate.summarize_reconciliation(bundle, plan)
            self.assertEqual(gate.validate_reconciliation_summary(bundle, summary), gate.read_json(bundle / "manifest.json"))
            self.assertEqual({row["PATH"] for row in plan["CATALOG_RESTORATIONS"]}, {"Research.json", "NpcTemplates.json"})
            self.assertEqual(set(projected), {"Research.json", "NpcTemplates.json", "items.dat"})
            self.assertNotIn("STAGED_PATH", gate.encoded(summary).decode())
            self.assertNotIn(str(self.root / "client"), gate.encoded(summary).decode())
            attempt = {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": PUBLIC, "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"]}
            with mock.patch.object(gate, "intake", return_value=(bundle, attempt, plan, projected, states)):
                gate.apply_content(self.root, profile, gate.digest(gate.encoded(plan)))
            self.assertEqual((canonical / "items.dat").read_bytes(), b"new generated fixture")
            self.assertEqual((canonical / "Faction.json").read_bytes(), b'{"private":true}')
            self.assertEqual((canonical / "ChatChannels.json").read_bytes(), b'{"repair":true}')
            next_bundle = self.root / "next-plan"
            next_bundle.mkdir()
            current, _ = gate.inventory(canonical)
            gate.write_json(next_bundle / "before-manifest.json", current)
            carried, projected = gate.reconcile_plan(self.root, profile, next_bundle, PUBLIC, PUBLIC,
                gate.read_json(self.root / "canonical-state.json"), current)
            self.assertEqual(carried["GENERATED_ITEMS_PROVENANCE"], proof)
            self.assertEqual(projected, {})
            gate.summarize_reconciliation(next_bundle, carried)
        for mutate in (lambda value: value["CATALOG_RESTORATIONS"].pop(),
                       lambda value: value["REQUIRED_CURRENT_CATALOGS"][0].update(PATH="unapproved.json"),
                       lambda value: value["GENERATED_ITEMS_ADOPTION"]["CANONICAL_AFTER"].update(size=1),
                       lambda value: value["GENERATED_ITEMS_PROVENANCE"].update(PUBLIC_MASTER_SHA="f" * 40)):
            bad = copy.deepcopy(summary)
            mutate(bad)
            with self.assertRaises(ValueError):
                gate.validate_reconciliation_summary(bundle, bad)

    def test_fresh_byte_identical_generation_is_valid_and_missing_current_receipt_blocks(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "items.dat").write_bytes(b"new generated fixture")
        receipt_path, receipt, _ = make_generated_fixture(self.root)
        rows, _ = gate.inventory(canonical)
        profile = {"CANONICAL_GAMEDATA_ROOT": str(canonical), "STATE_ROOT": str(self.root),
                   "PROTECTED_GENERATED_FILES": ["items.dat"], "REQUIRE_GENERATED_ITEMS": True}
        bundle = self.root / "plan"
        bundle.mkdir()
        gate.write_json(bundle / "before-manifest.json", rows)
        with mock.patch.object(gate, "tree_files", return_value={}), mock.patch.object(gate, "git", return_value=b"ignored"), \
                mock.patch.object(gate, "exporter_source_closure", return_value=receipt["EXPORTER_SOURCE_CLOSURE"]):
            with self.assertRaises(ValueError):
                gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP, {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}, rows)
            plan, projected = gate.reconcile_plan(self.root, profile, bundle, PUBLIC, DUMP,
                {"PUBLIC_MASTER_SHA": PUBLIC, "CONTENT_DUMP_SHA": DUMP}, rows, generated_receipt=receipt_path)
        self.assertNotIn("GENERATED_ITEMS_ADOPTION", plan)
        self.assertEqual(projected, {})
        self.assertEqual(plan["CANONICAL_BEFORE_MANIFEST"], plan["WINDOWS_GAMEDATA_MANIFEST"])
        gate.summarize_reconciliation(bundle, plan)

    def test_generated_items_require_real_current_catalog_startup_and_remain_portable(self):
        bundle, _ = make_portable_fixture(self.root, generated=True)
        loaded = gate.load_accepted_release(self.root, "bundle/acceptance.json")
        self.assertEqual(loaded["reconciliation"]["GENERATED_ITEMS_PROVENANCE"]["VALIDATION"]["DECODED_POPULATION"], 3)
        exported = gate.export_accepted_bundle(self.root, bundle, bundle / "acceptance.json")
        self.assertFalse((exported.parent / "ignored-stage").exists())
        self.assertFalse(any(path.suffix in (".dat", ".dll", ".exe") for path in exported.parent.rglob("*")))
        windows, attempt = gate.read_json(bundle / "windows-receipt.json"), gate.read_json(bundle / "build-attempt.json")
        zone = bundle / "capture/ZoneEngine_New.out.delta.log"
        original = zone.read_text()
        for text in (original.replace("Loaded 3", "Loaded 2"), original.replace("ready with 3", "ready with 0"),
                     original.replace("/items.dat", "/stale-items.dat"), original + "Failed to load GameData items.dat\n"):
            zone.write_text(text)
            bad_windows = copy.deepcopy(windows)
            bad_windows["EVIDENCE"][zone.relative_to(bundle).as_posix()] = gate.digest(zone.read_bytes())
            raw = gate.read_json(bundle / "raw-windows-receipt.json")
            raw["EVIDENCE"] = bad_windows["EVIDENCE"]
            gate.write_json(bundle / "raw-windows-receipt.json", raw)
            bad_windows["RAW_WINDOWS_RECEIPT"] = gate.descriptor(bundle, bundle / "raw-windows-receipt.json")
            with self.assertRaises(ValueError):
                gate.validate_startup(bundle, bad_windows, attempt)

    def test_direct_product_build_cannot_use_prepared_receipt_or_arbitrary_child(self):
        profile = {"STATE_ROOT": str(self.root)}
        with mock.patch.dict(os.environ, {"AO_REBIRTH_BUILD_STATE": "", "AO_REBIRTH_BUILD_TOKEN": ""}):
            with self.assertRaises(ValueError):
                gate.verify_build_token(self.root, profile)
        with mock.patch.object(gate, "intake") as intake:
            with self.assertRaises(ValueError):
                gate.run_build(self.root, profile, ["cmd", "/c", "exit", "0"])
            intake.assert_not_called()

    def test_parallel_product_hooks_keep_immutable_state_and_all_observations(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "one.json").write_bytes(b"{}")
        files, directories = gate.content_states(canonical)
        active = self.root / "active.json"
        token = "synthetic-live-capability"
        gate.write_json(active, {"TOKEN_SHA256": gate.digest(token.encode()), "OWNER_PID": os.getpid(),
                        "PUBLIC_MASTER_SHA": PUBLIC, "FILE_STATES": files, "DIRECTORY_STATES": directories,
                        "CREATED_UTC": gate.now()})
        original = active.read_bytes()
        profile = {"STATE_ROOT": str(self.root), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        names = ["ChatEngine.WinNet10", "LoginEngine.WinNet10", "WorldEngine", "ZoneEngine_New"] * 8
        with mock.patch.dict(os.environ, {"AO_REBIRTH_BUILD_STATE": str(active), "AO_REBIRTH_BUILD_TOKEN": token}), \
                mock.patch.object(gate, "source_exact"):
            with ThreadPoolExecutor(max_workers=12) as workers:
                list(workers.map(lambda name: gate.verify_build_token(self.root, profile, product=name), names))
            gate.verify_build_token(self.root, profile, entrypoint="NewZoneEngineBuild/build.cmd")
        self.assertEqual(active.read_bytes(), original)
        observed = gate.collect_build_observations(active)
        self.assertTrue(observed["WRAPPER_ENTERED"])
        self.assertEqual(set(observed["PRODUCT_HOOKS"]), set(names))
        self.assertEqual(len(list((self.root / "build-observations").glob("*.json"))), len(names) + 1)

    def test_feature_command_cannot_publish_escape_or_execute_an_engine_or_migration(self):
        project = self.root / "AORebirth/Server/Fixture.Tests/Fixture.Tests.csproj"
        project.parent.mkdir(parents=True)
        project.write_text("<Project />")
        accepted = ["dotnet", "test", "AORebirth/Server/Fixture.Tests/Fixture.Tests.csproj"]
        self.assertEqual(gate.feature_command(self.root, accepted), project)
        for child in (["cmd", "/c", "exit", "0"], ["dotnet", "publish", accepted[2]],
                      [*accepted, "--no-build"], ["dotnet", "build", "../outside.csproj"],
                      ["dotnet", "run", "--project", accepted[2]]):
            with self.assertRaises(ValueError):
                gate.feature_command(self.root, child)

    def test_feature_source_records_dirty_changes_and_requires_feature_branch(self):
        (self.root / "NewSource.cs").write_bytes(b"feature source")
        answers = [PUBLIC.encode(), b"codex/feature", b"tracked feature diff", b"NewSource.cs\0"]
        with mock.patch.object(gate, "git", side_effect=answers):
            source = gate.feature_source(self.root)
        self.assertEqual(source["HEAD"], PUBLIC)
        self.assertEqual(source["TRACKED_DIFF_SHA256"], gate.digest(b"tracked feature diff"))
        self.assertEqual(source["UNTRACKED_SOURCE"][0]["sha256"], gate.digest(b"feature source"))
        with mock.patch.object(gate, "git", side_effect=[PUBLIC.encode(), b"master"]), self.assertRaises(ValueError):
            gate.feature_source(self.root)

    def test_feature_existing_chest_wrappers_are_exact_and_own_the_engine_paths(self):
        paths = ("Tools/run_mission_dao_validation.cmd", "Tools/run_newengine_connected_acceptance.cmd",
                 "Tools/MissionDaoValidation/MissionDaoValidation.csproj", "Tools/ZoneEngineSchemaValidation/ZoneEngineSchemaValidation.csproj",
                 "AORebirth/Built/Debug/ZoneEngine_New/ZoneEngine_New.dll", "AORebirth/Built/Debug/LoginEngine.exe",
                 "AORebirth/Built/Debug/WorldEngine/WorldEngine.dll",
                 "AORebirth/Built/Debug/ChatEngine.exe", "AORebirth/Built/Debug/ChatEngine.dll")
        for name in paths:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"synthetic wrapper/project/output fixture")
        prefix = [os.environ.get("ComSpec", r"C:\Windows\System32\cmd.exe"), "/d", "/c"]
        dao = [*prefix, str(self.root / paths[0]), "--chests-only"]
        self.assertEqual(gate.feature_command(self.root, dao), self.root / paths[2])
        acceptance = [*prefix, str(self.root / paths[0]), "--mission-acceptance-only"]
        self.assertEqual(gate.feature_command(self.root, acceptance), self.root / paths[2])
        connected = [*prefix, str(self.root / paths[1]), "--engine", str(self.root / paths[4]),
                     "--login-engine", str(self.root / paths[5]), "--chests-only", "--world-engine", str(self.root / paths[6])]
        self.assertEqual(gate.feature_command(self.root, connected), self.root / paths[3])
        team = [*connected[:8], "--team-missions", *connected[9:], "--chat-engine"]
        for chat_path in paths[7:]:
            self.assertEqual(gate.feature_command(self.root, [*team, str(self.root / chat_path)]), self.root / paths[3])
        with tempfile.TemporaryDirectory() as external:
            foreign_chat = Path(external) / "ChatEngine.exe"
            foreign_chat.write_bytes(b"synthetic foreign engine")
            with self.assertRaises(ValueError):
                gate.feature_command(self.root, [*team, str(foreign_chat)])
        for child in ([*dao, "extra"], [*acceptance, "extra"], [*prefix, str(self.root / paths[0]), "--isolated-sources"],
                      [*connected[:5], str(self.root / paths[5]), *connected[6:]], [*connected, "extra"],
                      team[:-1], [*team, str(self.root / paths[5])], [*team, paths[7]],
                      [*team, str(self.root / paths[7]), "extra"]):
            with self.assertRaises(ValueError):
                gate.feature_command(self.root, child)

    def test_source_only_dao_wrapper_records_real_output_without_fabricating_product_hooks(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "one.json").write_bytes(b"{}")
        for name in ("Tools/run_mission_dao_validation.cmd", "Tools/run_newengine_connected_acceptance.cmd",
                     "Tools/MissionDaoValidation/MissionDaoValidation.csproj"):
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"synthetic source-only validation fixture")
        profile = {"STATE_ROOT": str(self.root / "ignored"), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        source = {"HEAD": PUBLIC, "BRANCH": "codex/fixture", "TRACKED_DIFF_SHA256": gate.digest(b"draft"), "UNTRACKED_SOURCE": []}
        output = self.root / "Tools/MissionDaoValidation/bin/Release/net10.0/MissionDaoValidation.dll"
        def run_child(child, cwd, env, check):
            self.assertEqual(env["MSBUILDDISABLENODEREUSE"], "1")
            self.assertEqual(env["DOTNET_CLI_USE_MSBUILD_SERVER"], "0")
            output.parent.mkdir(parents=True)
            output.write_bytes(b"synthetic compiled assembly for offline receipt test")
            return subprocess.CompletedProcess(child, 0)
        child = [os.environ.get("ComSpec", r"C:\Windows\System32\cmd.exe"), "/d", "/c",
                 str(self.root / "Tools/run_mission_dao_validation.cmd"), "--chests-only"]
        with mock.patch.object(gate, "feature_source", return_value=source), mock.patch.object(gate.subprocess, "run", side_effect=run_child):
            self.assertEqual(gate.run_feature_validation(self.root, profile, child), 0)
        attempt = gate.read_json(next((self.root / "ignored").glob("feature-validation-*/feature-validation.json")))
        self.assertEqual(attempt["PRODUCT_COMPILER_HOOKS"], [])
        self.assertEqual(attempt["SOURCE_ONLY_VALIDATION_TOOL"]["sha256"], gate.digest(output.read_bytes()))
        self.assertFalse(attempt["DEPLOYABLE"])

    def test_feature_validation_owns_real_capability_and_cannot_be_release_acceptance(self):
        canonical = self.root / "canonical"
        canonical.mkdir()
        (canonical / "one.json").write_bytes(b"{}")
        project = self.root / "AORebirth/Server/Fixture.Tests/Fixture.Tests.csproj"
        project.parent.mkdir(parents=True)
        project.write_text("<Project />")
        profile = {"STATE_ROOT": str(self.root / "ignored"), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        source = {"HEAD": PUBLIC, "BRANCH": "codex/fixture", "TRACKED_DIFF_SHA256": gate.digest(b"draft"), "UNTRACKED_SOURCE": []}
        def run_child(child, cwd, env, check):
            self.assertEqual(env["MSBUILDDISABLENODEREUSE"], "1")
            self.assertEqual(env["DOTNET_CLI_USE_MSBUILD_SERVER"], "0")
            with mock.patch.dict(os.environ, env):
                gate.verify_build_token(self.root, profile, product="Fixture.Tests")
                with self.assertRaisesRegex(ValueError, "cannot publish"):
                    gate.verify_build_token(self.root, profile, product="Fixture.Tests", publishing=True)
                with self.assertRaisesRegex(ValueError, "another checkout"):
                    gate.verify_build_token(self.root / "another-checkout", profile)
                with mock.patch.object(gate, "feature_source", return_value={**source, "HEAD": "f" * 40}):
                    with self.assertRaisesRegex(ValueError, "source changed"):
                        gate.verify_build_token(self.root, profile)
            return subprocess.CompletedProcess(child, 0)
        with mock.patch.object(gate, "feature_source", return_value=source), mock.patch.object(gate.subprocess, "run", side_effect=run_child):
            self.assertEqual(gate.run_feature_validation(self.root, profile,
                ["dotnet", "test", "AORebirth/Server/Fixture.Tests/Fixture.Tests.csproj"]), 0)
        receipt_path = next((self.root / "ignored").glob("feature-validation-*/feature-validation.json"))
        attempt = gate.read_json(receipt_path)
        self.assertEqual(attempt["VALIDATION_RESULT"], "PASS")
        self.assertEqual(attempt["WINDOWS_USER_ACCEPTED"], "NO")
        self.assertFalse(attempt["DEPLOYABLE"])
        self.assertFalse((receipt_path.parent / "active.json").exists())
        self.assertFalse((receipt_path.parent / "build-attempt.json").exists())
        with self.assertRaisesRegex(ValueError, "not a production build"):
            gate.require_successful_attempt(receipt_path.parent, attempt)

    def test_authority_fetch_uses_only_the_selected_public_tree(self):
        profile = {"PRIVATE_CONTENT_REPOSITORY": "owner/obsolete", "PRIVATE_CONTENT_BRANCH": "main"}
        with (mock.patch.object(gate, "fresh_public", return_value=PUBLIC),
              mock.patch.object(gate, "source_exact"),
              mock.patch.object(gate, "git", return_value=b"e" * 40) as git):
            code, data, _, fetch = gate.fresh_sources(self.root, profile)
        git.assert_called_once_with(self.root, "--no-replace-objects", "rev-parse", PUBLIC + ":GameData")
        self.assertEqual((code, data, fetch["TREE_SHA"]), (PUBLIC, PUBLIC, "e" * 40))
        self.assertEqual((fetch["ROLE"], fetch["METHOD"]), ("PUBLIC_PRODUCT_DATA", "GIT_TREE"))

    def test_fresh_authority_fetch_failures_do_not_fall_back_to_cached_state(self):
        remote = b"https://github.com/subarumike/AORebirth.git"
        for results in ([remote, ValueError("fetch failed")], [remote, b"", PUBLIC.encode(), ValueError("tree missing")]):
            with (mock.patch.object(gate, "git", side_effect=results),
                  mock.patch.object(gate, "source_exact"), self.assertRaises(ValueError)):
                gate.fresh_sources(self.root, {})

    def test_source_head_or_runtime_drift_is_rejected(self):
        for answers in ((b"f" * 40,), (PUBLIC.encode(), b"AORebirth/Server/ZoneEngine_New/Program.cs\n", b""),
                        (PUBLIC.encode(), b"", b"AORebirth/Server/ZoneEngine_New/Added.cs\n")):
            with mock.patch.object(gate, "git", side_effect=answers), self.assertRaises(ValueError):
                gate.source_exact(self.root, PUBLIC)

    def test_portable_descriptor_escape_is_denied(self):
        bundle, _ = make_portable_fixture(self.root)
        for path in ("../outside", "/absolute", "C:/absolute", "folder\\file", "a/../file"):
            with self.assertRaises(ValueError):
                gate.checked(bundle, path)

    def test_public_hook_scopes_real_products_and_blocks_linux_publish_before_copy(self):
        xml = ET.parse(ROOT / "Directory.Build.targets").getroot()
        self.assertEqual(set(xml.attrib["TreatAsLocalProperty"].split(";")), {"AORebirthProductEntry", "AORebirthNormalizedProjectDirectory", "AORebirthServerOwner", "AORebirthLibraryOwner"})
        targets = {item.attrib["Name"]: item for item in xml.findall("Target")}
        for platform in ("Windows", "OnlineLinux"):
            compile_target = targets["RequireGoverned" + platform + "ProductBuild"]
            publish_target = targets["RequireGoverned" + platform + "ProductPublish"]
            self.assertIn("AORebirthProductEntry", compile_target.attrib["Condition"])
            self.assertIn("SkipCompilerExecution", compile_target.attrib["Condition"])
            self.assertEqual(compile_target.attrib["BeforeTargets"], "PrepareForBuild;CoreCompile")
            self.assertIn("AORebirthProductEntry", publish_target.attrib["Condition"])
            self.assertNotIn("SkipCompilerExecution", publish_target.attrib["Condition"])
            self.assertNotIn("DesignTimeBuild", publish_target.attrib["Condition"])
            self.assertEqual(publish_target.attrib["BeforeTargets"], "PrepareForPublish;ComputeFilesToPublish;Publish")
        self.assertIsNotNone(targets["RequireGovernedOnlineLinuxProductBuild"].find("Error"))
        self.assertIsNotNone(targets["RequireGovernedOnlineLinuxProductPublish"].find("Error"))
        self.assertNotIn("ChatEngine.Linux", (ROOT / "Directory.Build.targets").read_text())
        self.assertNotIn("LoginEngine.Linux", (ROOT / "Directory.Build.targets").read_text())
        self.assertIn("AORebirthLibraryOwner", (ROOT / "Directory.Build.targets").read_text())
        script = (ROOT / "NewZoneEngineBuild/build.cmd").read_text()
        branch = script.index('if not "%AO_REBIRTH_BUILD_CHILD%"=="1"')
        developer = script.index("verify-build-token --developer-build", branch)
        governed = script.index("verify-build-token --repository-root", developer)
        restore = script.index("call :RestorePackagesConfig")
        self.assertIn("if errorlevel 1 exit /b 1", script[developer:governed])
        self.assertIn("if errorlevel 1 exit /b 1", script[governed:restore])
        self.assertLess(governed, restore)
        self.assertLess(governed, script.index("stop-engines.cmd"))


class ScopedDataOnlyTests(unittest.TestCase):
    """Synthetic offline receipts exercise governance; they never authorize a release."""

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.old, self.profile = make_portable_fixture(self.root, catalogs=True,
            additional_files={"WaterExits.json": b'{"water":1}', "Tradeskills.json": b'{"legacy":true}'})
        self.canonical = Path(self.profile["CANONICAL_GAMEDATA_ROOT"])
        self.state = self.root / "state"
        self.state.mkdir()
        self.profile.update(STATE_ROOT=str(self.state), PROTECTED_GENERATED_FILES=["items.dat"])
        self.baseline = self.old / "acceptance.json"
        original = gate.read_json(self.old / "reconciliation-summary.json")
        before = gate.read_json(self.old / "manifest.json")
        recorded_rows = [gate.content_identity(b'{"modern":true}', row['path']) if row['path'] == 'Tradeskills.json' else row for row in before]
        recorded = self.state / "recorded"
        recorded.mkdir()
        gate.write_json(recorded / "manifest.json", recorded_rows)
        old_plan = {**original, "CANONICAL_MANIFEST": gate.descriptor(recorded, recorded / "manifest.json"),
                    "WINDOWS_GAMEDATA_MANIFEST": gate.validate_manifest(recorded_rows)}
        gate.write_json(recorded / "reconciliation.json", old_plan)
        gate.write_json(self.state / "canonical-state.json", {**{k: old_plan[k] for k in gate.TUPLE},
            "APPLIED_RECONCILIATION_BUNDLE": str(recorded),
            "APPLIED_RECONCILIATION_SHA256": gate.digest((recorded / "reconciliation.json").read_bytes())})
        self.travel = b'{"approvedPublicAddition":true}'
        (self.canonical / "ShadowlandsTravel.json").write_bytes(self.travel)
        self.instruction = self.root / "instruction.txt"
        self.instruction.write_text("Implement scoped DATA_ONLY WaterExits.json with the accepted runtime; preserve legacy Tradeskills.json.", encoding="utf-8")
        self.request = {"FORMAT_VERSION": 1, "BASELINE_ACCEPTANCE": {"PATH": str(self.baseline), "SHA256": gate.digest(self.baseline.read_bytes())},
            "RECOVERY_PUBLIC_ADDITIONS": ["ShadowlandsTravel.json"],
            "CONTENT_PATHS": {"PUBLIC_PRODUCT_DATA": [], "PRIVATE_CONTENT_UPSTREAM": ["WaterExits.json"]},
            "CONSUMER_PATHS": ["AORebirth/Server/ZoneEngine_New/Core/WorldSimulation/WaterExitCatalog.cs"],
            "APPROVAL": {"BY": "Mike", "INSTRUCTION_PATH": str(self.instruction),
                "INSTRUCTION_SHA256": gate.digest(self.instruction.read_bytes()), "TEXT": self.instruction.read_text(encoding="utf-8")}}
        self.request_path = self.root / "request.json"
        gate.write_json(self.request_path, self.request)
        self.blobs = {gate.blob(b'{"water":1}'): b'{"water":1}', gate.blob(b'{"water":2}'): b'{"water":2}'}
        self.sources = {role: dict(row["AFTER"]) for role, row in original["SOURCE_SNAPSHOTS"].items()}
        self.sources["PRIVATE_CONTENT_UPSTREAM"].update({"WaterExits.json": {"blob": gate.blob(b'{"water":2}'), "size": len(b'{"water":2}')},
            "Tradeskills.json": {"blob": gate.blob(b'{"modern":true}'), "size": len(b'{"modern":true}')}})
        self.sources["PUBLIC_PRODUCT_DATA"]["ShadowlandsTravel.json"] = {"blob": gate.blob(self.travel), "size": len(self.travel)}
        self.request["CONTENT_EXPECTATIONS"] = {"PUBLIC_PRODUCT_DATA": {}, "PRIVATE_CONTENT_UPSTREAM": {
            "WaterExits.json": self.sources["PRIVATE_CONTENT_UPSTREAM"]["WaterExits.json"]}}
        gate.write_json(self.request_path, self.request)
        (self.root / "start-engines.ps1").write_bytes(b"synthetic scoped launcher")
        def fetch(*args, **kwargs):
            stamp = gate.now()
            return ("c" * 40, "d" * 40,
                {"ROLE": "PUBLIC_PRODUCT", "METHOD": "GIT_FETCH", "RESULT": "SUCCESS", "TIP_SHA": "c" * 40, "FETCHED_AT_UTC": stamp},
                {"ROLE": "PRIVATE_CONTENT_UPSTREAM", "METHOD": "AUTHENTICATED_GITHUB_API", "RESULT": "SUCCESS", "TIP_SHA": "d" * 40, "FETCHED_AT_UTC": stamp})
        patches = [mock.patch.object(gate, "ignored_content_evidence", side_effect=lambda root, path: Path(path).resolve()),
                   mock.patch.object(gate, "public_ancestor"), mock.patch.object(gate, "data_only_source_changes", return_value=[]),
                   mock.patch.object(gate, "git", side_effect=lambda root, *args: ("f" * 40).encode() if args[0] == "rev-parse" else b""),
                   mock.patch.object(gate, "fresh_sources", side_effect=fetch),
                   mock.patch.object(gate, "tree_files", side_effect=lambda root, profile, role, sha: self.sources[role]),
                   mock.patch.object(gate, "source_blob", side_effect=lambda root, profile, role, oid: self.blobs[oid])]
        for patch in patches:
            patch.start()
            self.addCleanup(patch.stop)

    def tearDown(self):
        self.temp.cleanup()

    def prepare(self):
        return gate.prepare_scoped_data_only(self.root, self.profile, self.request_path)

    def test_scoped_recovery_preserves_legacy_and_unselected_identity(self):
        legacy = self.canonical / "Tradeskills.json"
        original_identity = gate.file_state(legacy)
        bundle, attempt, plan, _, _ = self.prepare()
        self.assertEqual([r['PATH'] for r in plan['SCOPED_DATA_ONLY']['DRIFT_BEFORE_IMAGES']], ['ShadowlandsTravel.json', 'Tradeskills.json'])
        self.assertEqual(plan['SCOPED_DATA_ONLY']['DEFERRED_SOURCE_CHANGES']['PRIVATE_CONTENT_UPSTREAM'], [{'PATH': 'Tradeskills.json', 'STATUS': 'M'}])
        gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        self.assertEqual(legacy.read_bytes(), b'{"legacy":true}')
        self.assertEqual(gate.file_state(legacy), original_identity)
        self.assertEqual((self.canonical / 'WaterExits.json').read_bytes(), b'{"water":2}')
        with redirect_stdout(io.StringIO()):
            gate.reuse_scoped_data_only(self.root, self.profile, self.baseline, gate.digest(self.baseline.read_bytes()), self.request_path)
        built = gate.read_json(bundle / 'build-attempt.json')
        self.assertEqual(built['PUBLIC_MASTER_SHA'], PUBLIC)
        self.assertEqual(built['PUBLIC_FETCH']['TIP_SHA'], 'c' * 40)
        self.assertEqual(built['PRODUCT_COMPILER_HOOKS'], [])
        self.assertEqual(built['PHASE_TIMINGS']['WINDOWS_COMPILATION_SECONDS'], 0)
        self.assertEqual(built['WINDOWS_USER_ACCEPTED'], 'NO')
        gate.require_successful_attempt(bundle, built, repository_root=self.root)
        bad_cache = copy.deepcopy(built)
        bad_cache['SCOPED_CANONICAL_FILE_STATES']['SHA256'] = '0' * 64
        with self.assertRaisesRegex(ValueError, 'Evidence digest mismatch'):
            gate.require_successful_attempt(bundle, bad_cache, repository_root=self.root)
        # A retained two-authority build can prove a historical rollback. New
        # governed startups require the full projection of a single commit.
        with self.assertRaisesRegex(ValueError, "single public code and GameData revision"):
            gate.current_matches(self.root, self.profile, bundle, built)
        with self.assertRaises((ValueError, OSError)):
            gate.load_accepted_release(self.root, bundle / 'acceptance.json')

    def test_scoped_recovery_rejects_unexplained_drift(self):
        (self.canonical / 'Tradeskills.json').write_bytes(b'{"notAccepted":true}')
        with self.assertRaisesRegex(ValueError, 'drift is not covered'):
            self.prepare()

    def test_scoped_recovery_rejects_changed_before_image(self):
        bundle, _, plan, _, _ = self.prepare()
        row = plan['SCOPED_DATA_ONLY']['DRIFT_BEFORE_IMAGES'][1]
        gate.checked(bundle, row['CONTENT']['PATH']).write_bytes(b'tampered')
        with self.assertRaises(ValueError):
            gate.validate_reconciliation(bundle, plan)

    def test_scoped_apply_rejects_drift_after_preflight(self):
        _, _, plan, _, _ = self.prepare()
        (self.canonical / 'Tradeskills.json').write_bytes(b'{"drift":true}')
        with self.assertRaisesRegex(ValueError, 'file identities changed'):
            gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        self.assertEqual((self.canonical / 'WaterExits.json').read_bytes(), b'{"water":1}')

    def test_scoped_apply_rolls_back_failed_activation(self):
        _, _, plan, _, _ = self.prepare()
        state = (self.state / 'canonical-state.json').read_bytes()
        with mock.patch.object(gate.os, 'replace', side_effect=OSError('injected activation failure')):
            with self.assertRaisesRegex(OSError, 'injected activation'):
                gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        self.assertEqual((self.canonical / 'WaterExits.json').read_bytes(), b'{"water":1}')
        self.assertEqual((self.state / 'canonical-state.json').read_bytes(), state)
        self.assertFalse(list(self.canonical.glob('*.release-contract-tmp')))

    def test_scoped_closure_rejects_missing_selected_change_and_forged_consumer(self):
        bundle, _, plan, _, _ = self.prepare()
        for mutate in ('closure', 'consumer'):
            bad = copy.deepcopy(plan)
            if mutate == 'closure':
                bad['SOURCE_SNAPSHOTS']['PRIVATE_CONTENT_UPSTREAM']['AFTER']['Tradeskills.json'] = self.sources['PRIVATE_CONTENT_UPSTREAM']['Tradeskills.json']
            else:
                bad['SCOPED_DATA_ONLY']['CONSUMERS'][0].update(RUNTIME_BLOB='e' * 40, AUTHORITY_BLOB='e' * 40)
            with self.assertRaises(ValueError):
                gate.validate_reconciliation(bundle, bad)

    def test_scoped_preflight_rejects_changed_validated_inputs_and_authority(self):
        self.sources['PRIVATE_CONTENT_UPSTREAM']['WaterExits.json'] = {'blob': 'e' * 40, 'size': 7}
        with self.assertRaisesRegex(ValueError, 'Validated selected content identities changed'):
            self.prepare()

    def test_scoped_file_removal_and_addition_preserve_complete_manifest(self):
        self.sources['PRIVATE_CONTENT_UPSTREAM'].pop('WaterExits.json')
        self.request['CONTENT_EXPECTATIONS']['PRIVATE_CONTENT_UPSTREAM']['WaterExits.json'] = None
        self.request['CONTENT_EXPECTATIONS']['PRIVATE_CONTENT_UPSTREAM']['SpawnExclusions.json'] = {'blob': gate.blob(b'[]'), 'size': 2}
        self.request['CONTENT_PATHS']['PRIVATE_CONTENT_UPSTREAM'] = ['SpawnExclusions.json', 'WaterExits.json']
        self.sources['PRIVATE_CONTENT_UPSTREAM']['SpawnExclusions.json'] = {'blob': gate.blob(b'[]'), 'size': 2}
        self.blobs[gate.blob(b'[]')] = b'[]'
        text = self.instruction.read_text(encoding='utf-8') + ' Add SpawnExclusions.json.'
        self.instruction.write_text(text, encoding='utf-8')
        self.request['APPROVAL'].update(TEXT=text, INSTRUCTION_SHA256=gate.digest(self.instruction.read_bytes()))
        gate.write_json(self.request_path, self.request)
        _, _, plan, _, _ = self.prepare()
        with redirect_stdout(io.StringIO()):
            gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        self.assertFalse((self.canonical / 'WaterExits.json').exists())
        self.assertEqual((self.canonical / 'SpawnExclusions.json').read_bytes(), b'[]')
        actual, _ = gate.inventory(self.canonical)
        self.assertEqual(gate.validate_manifest(actual), plan['WINDOWS_GAMEDATA_MANIFEST'])

    def test_scoped_changed_binary_cannot_reuse_acceptance(self):
        _, _, plan, _, _ = self.prepare()
        with redirect_stdout(io.StringIO()):
            gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        (self.root / gate.OUTPUTS[0]).write_bytes(b'changed binary')
        with self.assertRaisesRegex(ValueError, 'binary bytes differ'):
            gate.reuse_scoped_data_only(self.root, self.profile, self.baseline, gate.digest(self.baseline.read_bytes()), self.request_path)

    def test_scoped_unknown_runtime_and_approval_tampering_fail_closed(self):
        self.instruction.write_text('unrelated owner text', encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'actual owner instruction'):
            self.prepare()

    def test_scoped_root_switch_requires_governed_shared_checkout(self):
        source = (ROOT / 'start-engines.ps1').read_text(encoding='utf-8')
        wrapper = (ROOT / 'start-engines.cmd').read_text(encoding='utf-8')
        self.assertIn('alternate engine repository root requires an exact governed release attempt', source)
        self.assertIn('$commonSource -ne $commonRuntime', source)
        self.assertIn('Join-Path $sourceRoot "tools\\windows_release_contract.cmd"', source)
        self.assertIn('%ENGINE_REPOSITORY_ROOT%\\preflight-database.cmd', wrapper)
        self.assertIn('$null -ne $releaseAttemptInfo.WINDOWS_SCOPED_DATA_ONLY', source)
        self.assertIn("Preserving other checkouts' engines", source)

    def test_scoped_deferred_catalog_is_visible_to_the_next_ordinary_reconciliation(self):
        _, _, plan, _, _ = self.prepare()
        with redirect_stdout(io.StringIO()):
            gate.apply_scoped_data_only(self.root, self.profile, self.request_path, gate.digest(gate.encoded(plan)))
        checkpoint = gate.read_json(self.state / 'canonical-state.json')
        bundle = self.state / 'next-ordinary'
        bundle.mkdir()
        rows, _ = gate.inventory(self.canonical)
        gate.write_json(bundle / 'before-manifest.json', rows)
        for data in (b'{"legacy":true}', b'{"modern":true}'):
            self.blobs[gate.blob(data)] = data
        next_plan, projected = gate.reconcile_plan(self.root, self.profile, bundle, 'c' * 40, 'd' * 40, checkpoint, rows)
        # Ordinary intake also excludes the deliberately unclassified catalog.json fixture.
        self.assertEqual(projected, {'Tradeskills.json': b'{"modern":true}', 'catalog.json': None})
        self.assertEqual([r['PATH'] for r in next_plan['CHANGES']], ['Tradeskills.json'])
        gate.validate_reconciliation(bundle, next_plan)

    def test_scoped_before_image_reuses_receipt_payload_without_linking_canonical_data(self):
        source_bundle = self.root / 'source-image'
        source_bundle.mkdir()
        data = b'previous immutable receipt bytes'
        image = gate.stash(source_bundle, 'old', data)
        target_bundle = self.root / 'target-image'
        target_bundle.mkdir()
        result = gate.scoped_before_image(target_bundle, 'before', source_bundle,
            {'CHANGES': [{'PATH': 'Tradeskills.json', 'CANONICAL_BEFORE': image}]}, 'Tradeskills.json', data)
        self.assertEqual(gate.load_optional(target_bundle, result), data)
        self.assertEqual(gate.load_descriptor(target_bundle, result).stat().st_ino, gate.load_descriptor(source_bundle, image).stat().st_ino)

    def test_scoped_preparation_uses_only_a_fresh_monitored_output_in_release_state(self):
        output = self.state / ('attempt-' + 'e' * 32)
        output.mkdir()
        bundle, *_ = gate.prepare_scoped_data_only(self.root, self.profile, self.request_path, bundle_path=output)
        self.assertEqual(bundle, output)
        with self.assertRaisesRegex(ValueError, 'fresh empty monitored bundle'):
            gate.prepare_scoped_data_only(self.root, self.profile, self.request_path, bundle_path=output)
        outside = self.root / ('attempt-' + 'f' * 32)
        outside.mkdir()
        with self.assertRaisesRegex(ValueError, 'fresh empty monitored bundle'):
            gate.prepare_scoped_data_only(self.root, self.profile, self.request_path, bundle_path=outside)


class PackedArchiveTests(unittest.TestCase):
    def test_only_reviewed_archive_is_excluded_from_mesh_inventory(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            packed = root / "GameData.Packed"
            packed.mkdir()
            mesh = b"AONMfixture"
            payload = lzma.compress(mesh)
            (packed / "1.xz").write_bytes(payload)
            gate.write_json(packed / "index.json", {"1": {"packed": gate.digest(payload),
                            "sha256": gate.digest(mesh), "size": len(mesh)}})
            archive = packed / "Tradeskills.zip"
            original = (ROOT / "GameData.Packed/Tradeskills.zip").read_bytes()
            archive.write_bytes(original)
            entries = {file.name: {"blob": gate.blob(file.read_bytes()), "size": file.stat().st_size}
                       for file in packed.iterdir()}
            rows = [{"path": "Playfields/1/Navmesh.dat", "size": len(mesh),
                     "sha256": gate.digest(mesh), "blob": gate.blob(mesh)}]

            def verify():
                with mock.patch.object(gate, "repository_files", side_effect=[{}, dict(entries)]):
                    return gate.verify_repository_gamedata(root, PUBLIC, rows)

            self.assertEqual(verify(), gate.validate_manifest(rows))
            archive.write_bytes(b"unexpected")
            with self.assertRaisesRegex(ValueError, "Unreviewed packed"):
                verify()
            archive.write_bytes(original)
            entries["Other.zip"] = entries["Tradeskills.zip"]
            with self.assertRaisesRegex(ValueError, "Missing or extra packed mesh"):
                verify()
            del entries["Other.zip"]
            del entries["1.xz"]
            with self.assertRaisesRegex(ValueError, "Missing or extra packed mesh"):
                verify()


class PatchSourceSelectionTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.parent = Path(temporary.name)
        self.root = self.parent / "product"
        self.root.mkdir()
        self.git("init", "-b", "master")
        self.git("config", "user.name", "Release gate fixture")
        self.git("config", "user.email", "fixture@example.invalid")
        self.git("config", "core.autocrlf", "false")
        self.tool = self.root / gate.PATCH_TOOL
        self.tool.parent.mkdir()
        self.tool.write_bytes(b"old gate\n")
        self.zone = self.root / "AORebirth/Server/ZoneEngine_New/Zone.cs"
        self.zone.parent.mkdir(parents=True)
        self.zone.write_bytes(b"old Zone\n")
        self.base = self.commit("installed")
        self.zone.write_bytes(b"selected Zone\n")
        self.selected = self.commit("selected")
        self.tool.write_bytes(b"approved gate\n")
        self.tool_sha = self.commit("reviewed tooling")
        (self.root / "unrelated.txt").write_bytes(b"later unrelated work\n")
        self.authority = self.commit("latest master")
        self.git("checkout", "--detach", self.selected)
        self.tool.write_bytes(b"approved gate\n")
        self.path = self.parent / "selection.json"
        change = {"PATH": self.zone.relative_to(self.root).as_posix(), "BEFORE": ["100644", "blob", "1" * 40],
                  "AFTER": ["100644", "blob", "2" * 40]}
        self.selection = {
            "FORMAT_VERSION": 1, "PATCH_CLASS": "RUNTIME_PATCH", "EXISTING_BUILDER_SCOPE": "ZONE_ONLY",
            "INSTALLED_BASELINE_SHA256": "1" * 64, "INSTALLED_PUBLIC_SHA": self.base, "INSTALLED_LINUX_SHA": "2" * 40,
            "INSTALLED_CONTENT_DUMP_SHA": DUMP, "INSTALLED_GAMEDATA_MANIFEST": "3" * 64,
            "TARGET_PUBLIC_SHA": self.selected, "TARGET_PUBLIC_TREE": self.git("rev-parse", self.selected + "^{tree}"),
            "TARGET_LINUX_SHA": "4" * 40, "TARGET_CONTENT_DUMP_SHA": DUMP, "TARGET_GAMEDATA_MANIFEST": "3" * 64,
            "SELECTED_PUBLIC_COMMITS": [self.selected], "SOURCE_CHANGES": [change],
            "IMPACTED_ENGINES": ["zoneengine"], "REUSED_ENGINES": ["chatengine", "loginengine", "worldengine"],
            "REQUIRED_MIGRATIONS": [], "SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED": False,
            "ENGINE_INPUTS": {
                name: {"BEFORE_INPUTS_SHA256": "5" * 64, "AFTER_INPUTS_SHA256": ("6" if name == "zoneengine" else "5") * 64,
                       "CHANGED_INPUTS": [change] if name == "zoneengine" else []}
                for name in ("zoneengine", "chatengine", "loginengine", "worldengine")
            },
        }
        planner = mock.patch.object(gate, "verify_patch_planner")
        self.verify_planner = planner.start()
        self.addCleanup(planner.stop)

    def git(self, *args):
        return gate.git(self.root, *args).decode().strip()

    def commit(self, message):
        self.git("add", "--all")
        self.git("commit", "-m", message)
        return self.git("rev-parse", "HEAD")

    def store_selection(self):
        raw = gate.encoded(self.selection) + b"\n"
        self.path.write_bytes(raw)
        return gate.digest(raw)

    def verify(self, expected=None):
        return gate.verify_patch_source(self.root, {}, self.authority, self.path,
                                        expected if expected is not None else self.store_selection(), self.tool_sha)

    def test_full_release_rejects_ancestor_patch_and_accepts_exact_current_master(self):
        with self.assertRaisesRegex(ValueError, "LOCAL_WINDOWS_SOURCE_SHA"):
            gate.source_exact(self.root, self.authority)
        self.git("checkout", "--force", "--detach", self.authority)
        gate.source_exact(self.root, self.authority)

    def test_selected_ancestor_stays_valid_when_master_advances(self):
        expected = self.store_selection()
        self.assertEqual(self.verify(expected), self.selection)
        self.git("checkout", "--force", "--detach", self.authority)
        (self.root / "unrelated.txt").write_bytes(b"another newer tip\n")
        self.authority = self.commit("more master advancement")
        self.git("checkout", "--detach", self.selected)
        self.tool.write_bytes(b"approved gate\n")
        self.assertEqual(self.verify(expected), self.selection)
        self.verify_planner.assert_called_with({}, self.path, expected, self.selection, self.authority)

    def test_local_only_commit_outside_master_is_rejected(self):
        self.zone.write_bytes(b"unpublished Zone\n")
        local = self.commit("local branch")
        self.selection.update(TARGET_PUBLIC_SHA=local, TARGET_PUBLIC_TREE=self.git("rev-parse", local + "^{tree}"),
                              SELECTED_PUBLIC_COMMITS=[local])
        with self.assertRaisesRegex(ValueError, "outside freshly fetched public master"):
            self.verify()
        self.verify_planner.assert_not_called()

    def test_altered_checkout_and_modified_gate_are_rejected(self):
        self.zone.write_bytes(b"working tree drift\n")
        with self.assertRaisesRegex(ValueError, "runtime/build source differs"):
            self.verify()
        self.git("restore", "--", self.zone.relative_to(self.root).as_posix())
        self.tool.write_bytes(b"altered gate\n")
        with self.assertRaisesRegex(ValueError, "tooling differs"):
            self.verify()

    def test_incorrect_selection_digest_is_rejected(self):
        self.store_selection()
        with self.assertRaisesRegex(ValueError, "selection SHA-256 differs"):
            self.verify("0" * 64)

    def test_unauthorized_game_data_or_schema_paths_are_rejected(self):
        for path in ("GameData/ItemTemplates.json", "GameData.Packed/index.json", "AORebirth/GameData/ItemTemplates.json", "AORebirth/Libraries/Source/AORebirth.Database/Migrations/change.sql"):
            with self.subTest(path=path):
                self.selection["SOURCE_CHANGES"][0]["PATH"] = path
                with self.assertRaisesRegex(ValueError, "unauthorized GameData or schema"):
                    self.verify()

    def test_unexpected_game_data_or_migrations_are_rejected(self):
        for key, changed in (("TARGET_GAMEDATA_MANIFEST", "8" * 64), ("REQUIRED_MIGRATIONS", ["new.sql"])):
            with self.subTest(key=key):
                old, self.selection[key] = self.selection[key], changed
                with self.assertRaisesRegex(ValueError, "unchanged GameData|unchanged schema"):
                    self.verify()
                self.selection[key] = old

    def test_runtime_patch_can_check_a_new_dump_with_the_same_manifest(self):
        self.selection["TARGET_CONTENT_DUMP_SHA"] = "9" * 40
        self.assertEqual(self.verify(), self.selection)

    def test_combined_patch_requires_fresh_master_and_actual_content_transition(self):
        self.selection.update(PATCH_CLASS="RUNTIME_CONTENT_PATCH", TARGET_CONTENT_DUMP_SHA="9" * 40,
                              TARGET_GAMEDATA_MANIFEST="8" * 64)
        with self.assertRaisesRegex(ValueError, "freshly fetched public master tip"):
            self.verify()
        self.git("checkout", "--force", "--detach", self.authority)
        self.selection.update(TARGET_PUBLIC_SHA=self.authority, TARGET_PUBLIC_TREE=self.git("rev-parse", "HEAD^{tree}"))
        self.assertEqual(self.verify(), self.selection)
        self.selection["TARGET_GAMEDATA_MANIFEST"] = self.selection["INSTALLED_GAMEDATA_MANIFEST"]
        with self.assertRaisesRegex(ValueError, "verified GameData"):
            self.verify()

    def test_combined_patch_keeps_every_public_projection_change_in_the_source_delta(self):
        self.git("checkout", "--force", "--detach", self.base)
        data = self.root / gate.PUBLIC_CONTENT_PREFIX
        data.mkdir()
        modified = data / "Sex.json"
        removed = data / "Breed.json"
        added = data / "Side.json"
        modified.write_bytes(b'{"fixture":"before"}\n')
        removed.write_bytes(b'{"fixture":"removed"}\n')
        installed = self.commit("installed projections")
        modified.write_bytes(b'{"fixture":"after"}\n')
        removed.unlink()
        added.write_bytes(b'{"fixture":"added"}\n')
        self.zone.write_bytes(b"selected Zone\n")
        self.tool.write_bytes(b"approved gate\n")
        target = self.commit("combined runtime and projection changes")
        before = gate.tree_files(self.root, {}, "PUBLIC_PRODUCT_DATA", installed)
        after = gate.tree_files(self.root, {}, "PUBLIC_PRODUCT_DATA", target)
        projections = []
        for name in sorted(before.keys() | after.keys()):
            old, new = before.get(name), after.get(name)
            projections.append({"PATH": gate.PUBLIC_CONTENT_PREFIX + name,
                                "BEFORE": ["100644", "blob", old["blob"]] if old else None,
                                "AFTER": ["100644", "blob", new["blob"]] if new else None})
        self.selection.update(PATCH_CLASS="RUNTIME_CONTENT_PATCH", TARGET_CONTENT_DUMP_SHA="9" * 40,
                              TARGET_GAMEDATA_MANIFEST="8" * 64, INSTALLED_PUBLIC_SHA=installed,
                              TARGET_PUBLIC_SHA=target, TARGET_PUBLIC_TREE=self.git("rev-parse", "HEAD^{tree}"),
                              SELECTED_PUBLIC_COMMITS=[target])
        complete_delta = projections + [
            {"PATH": name, "BEFORE": ["100644", "blob", self.git("rev-parse", installed + ":" + name)],
             "AFTER": ["100644", "blob", self.git("rev-parse", target + ":" + name)]}
            for name in (self.zone.relative_to(self.root).as_posix(), gate.PATCH_TOOL)
        ]
        self.selection["SOURCE_CHANGES"] = complete_delta
        self.selection["ENGINE_INPUTS"]["zoneengine"]["CHANGED_INPUTS"] = complete_delta[:-1]
        self.authority = self.tool_sha = target
        observed = self.verify()
        self.assertEqual(observed["SOURCE_CHANGES"], complete_delta)
        summary = {"SOURCE_SNAPSHOTS": {"PUBLIC_PRODUCT_DATA": {"BEFORE": before, "AFTER": after},
                   "PRIVATE_CONTENT_UPSTREAM": {"AFTER": {"Sex.json": {"size": 7, "blob": "b" * 40}}}}}
        gate.validate_patch_source_projections(observed, summary)
        unexpected = {**projections[-1], "PATH": "GameData/Perks.json"}
        for invalid in (complete_delta[1:], complete_delta + [unexpected]):
            with self.subTest(changes=invalid), self.assertRaisesRegex(
                    ValueError, "Complete public GameData projection delta differs"):
                gate.validate_patch_source_projections(dict(observed, SOURCE_CHANGES=invalid), summary)
        changed = copy.deepcopy(observed)
        changed["SOURCE_CHANGES"][2]["AFTER"][2] = "f" * 40
        with self.assertRaisesRegex(ValueError, "Complete public GameData projection delta differs"):
            gate.validate_patch_source_projections(changed, summary)

    def test_automated_schema_selection_is_not_zone_only_build_authority(self):
        row = {"PATH": "AORebirth/Libraries/Source/AORebirth.Database/Migrations/20260101_example.sql",
               "BEFORE": None, "AFTER": ["100644", "blob", "a" * 40]}
        self.selection.update(PATCH_CLASS="SCHEMA_PATCH", TARGET_CONTENT_DUMP_SHA=self.selected,
                              EXISTING_BUILDER_SCOPE="DATABASE_MIGRATION", REQUIRED_MIGRATIONS=[row],
                              SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED=True)
        self.selection["SOURCE_CHANGES"].append(row)
        approved = self.store_selection()
        self.assertEqual(gate.read_patch_selection(self.path, approved, schema=True), self.selection)
        with self.assertRaises(ValueError):
            gate.read_patch_selection(self.path, approved)
        for change in ({"REQUIRED_MIGRATIONS": []}, {"REUSED_ENGINES": []},
                       {"SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED": False}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                with mock.patch.dict(self.selection, change):
                    gate.read_patch_selection(self.path, self.store_selection(), schema=True)
        row["BEFORE"] = ["100644", "blob", "b" * 40]
        with self.assertRaises(ValueError):
            gate.read_patch_selection(self.path, self.store_selection(), schema=True)

    def test_combined_patch_rejects_non_runtime_paths_and_invalid_projection_identities(self):
        self.selection.update(PATCH_CLASS="RUNTIME_CONTENT_PATCH", TARGET_CONTENT_DUMP_SHA="9" * 40,
                              TARGET_GAMEDATA_MANIFEST="8" * 64)
        valid_entry = ["100644", "blob", "d" * 40]
        projection = {"PATH": "GameData/Sex.json", "BEFORE": None, "AFTER": valid_entry}
        for bad in ({"PATH": "GameData/Unknown.json"}, {"PATH": "gamedata/Sex.json"},
                    {"AFTER": ["120000", "blob", "d" * 40]}, {"AFTER": ["100644", "blob", None]},
                    {"AFTER": ["100644", "blob", "D" * 40]}, {"BEFORE": ["100755", "blob", "d" * 40]}):
            with self.subTest(invalid=bad):
                self.selection["SOURCE_CHANGES"] = [{**projection, **bad}]
                with self.assertRaisesRegex(ValueError, "public GameData path|Git blob"):
                    gate.read_patch_selection(self.path, self.store_selection())
        self.selection["SOURCE_CHANGES"] = [projection, projection]
        with self.assertRaisesRegex(ValueError, "duplicate public GameData path"):
            gate.read_patch_selection(self.path, self.store_selection())
        self.selection["SOURCE_CHANGES"] = [{**projection, "PATH": "GameData/NpcScripts/Test.json"},
                                           {**projection, "PATH": "GameData/NpcScripts/test.json"}]
        with self.assertRaisesRegex(ValueError, "duplicate public GameData path"):
            gate.read_patch_selection(self.path, self.store_selection())
        self.selection["SOURCE_CHANGES"] = [projection]
        self.selection["TARGET_CONTENT_DUMP_SHA"] = self.selection["INSTALLED_CONTENT_DUMP_SHA"]
        with self.assertRaisesRegex(ValueError, "changed public revision and verified GameData"):
            gate.read_patch_selection(self.path, self.store_selection())

    def test_mixed_intake_requires_the_exact_public_projection_and_packed_mesh(self):
        name = "Perks.json"
        common, public_bytes, drift = b"[1]\n", b"[3]\n", b"[1,2]\n"
        self.git("checkout", "--force", "--detach", self.base)
        projection = self.root / gate.PUBLIC_CONTENT_PREFIX / name
        projection.parent.mkdir()
        projection.write_bytes(common)
        (self.root / "start-engines.ps1").write_bytes(b"fixture launcher")
        packed = self.root / "GameData.Packed"
        packed.mkdir()
        (self.root / "Tools").mkdir(exist_ok=True)
        shutil.copyfile(ROOT / "Tools/canonical_gamedata.py", self.root / "Tools/canonical_gamedata.py")
        (self.root / ".gitignore").write_bytes(b"/GameData/Playfields/*/Navmesh.dat\n")
        mesh = b"AONMfixture mesh"
        payload = lzma.compress(mesh)
        (packed / "1.xz").write_bytes(payload)
        gate.write_json(packed / "index.json", {"1": {"packed": gate.digest(payload),
                        "sha256": gate.digest(mesh), "size": len(mesh)}})
        installed = self.commit("installed shared catalog")
        state, canonical = self.parent / "state", self.root / "GameData"
        playfield = canonical / "Playfields/1"
        playfield.mkdir(parents=True)
        (playfield / "Navmesh.dat").write_bytes(mesh)
        before, _ = gate.inventory(canonical)
        (playfield / "Navmesh.dat").unlink()
        baseline = {"PUBLIC_MASTER_SHA": installed, "CONTENT_DUMP_SHA": installed,
                    "WINDOWS_GAMEDATA_MANIFEST": gate.validate_manifest(before)}
        profile = {"STATE_ROOT": str(state), "CANONICAL_GAMEDATA_ROOT": str(canonical)}
        self.authority = installed
        with mock.patch.object(gate, "fresh_public", side_effect=lambda *_: self.authority):
            old_bundle, _, old_plan, _, _ = gate.intake(self.root, profile)
            accepted_plan = gate.summarize_reconciliation(old_bundle, old_plan)
            self.assertEqual((playfield / "Navmesh.dat").read_bytes(), mesh)
            (playfield / "Navmesh.dat").write_bytes(b"AONMnewer mesh")
            with self.assertRaisesRegex(ValueError, "Local mesh differs"):
                gate.intake(self.root, profile)
            self.assertEqual((playfield / "Navmesh.dat").read_bytes(), b"AONMnewer mesh")
            (playfield / "Navmesh.dat").write_bytes(mesh)
            projection.write_bytes(public_bytes)
            self.zone.write_bytes(b"selected Zone\n")
            self.authority = self.tool_sha = target = self.commit("mixed source")
            (canonical / name).write_bytes(drift)
            with self.assertRaisesRegex(ValueError, "differs from the admitted public commit"):
                gate.intake(self.root, profile)
            (canonical / name).write_bytes(public_bytes)
            (packed / "1.xz").write_bytes(b"invalid")
            with self.assertRaisesRegex(ValueError, "runtime/build source differs"):
                gate.intake(self.root, profile)
            (packed / "1.xz").write_bytes(payload)
            _, _, new_plan, _, _ = gate.intake(self.root, profile)
            self.selection.update(PATCH_CLASS="RUNTIME_CONTENT_PATCH", INSTALLED_PUBLIC_SHA=installed,
                                  INSTALLED_CONTENT_DUMP_SHA=installed,
                                  INSTALLED_GAMEDATA_MANIFEST=baseline["WINDOWS_GAMEDATA_MANIFEST"],
                                  TARGET_PUBLIC_SHA=target, TARGET_PUBLIC_TREE=self.git("rev-parse", "HEAD^{tree}"),
                                  TARGET_CONTENT_DUMP_SHA=target, SELECTED_PUBLIC_COMMITS=[target],
                                  TARGET_GAMEDATA_MANIFEST=new_plan["WINDOWS_GAMEDATA_MANIFEST"])
            entry = {"PATH": gate.PUBLIC_CONTENT_PREFIX + name, "BEFORE": ["100644", "blob", gate.blob(common)],
                     "AFTER": ["100644", "blob", gate.blob(public_bytes)]}
            self.selection["SOURCE_CHANGES"].append(entry)
            prior = {"acceptance": baseline, "manifest": before, "reconciliation": accepted_plan}
            patch = (self.path, self.store_selection(), self.tool_sha)
            _, _, summary, _, _ = gate.intake(self.root, profile, patch=patch, reused_context=prior)
            self.assertEqual((canonical / name).read_bytes(), public_bytes)
            self.assertEqual(summary["SOURCE_SNAPSHOTS"]["PRIVATE_CONTENT_UPSTREAM"]["AFTER"], {})
            self.assertEqual(summary["CHANGES"][0]["CANONICAL_AFTER"]["blob"], gate.blob(public_bytes))
            self.assertEqual(summary["PRIOR_CHECKPOINT"]["PUBLIC_MASTER_SHA"], installed)
            entry["AFTER"][2] = "e" * 40
            with self.assertRaisesRegex(ValueError, "Complete public GameData projection delta differs"):
                gate.intake(self.root, profile, patch=(self.path, self.store_selection(), self.tool_sha), reused_context=prior)
            entry["AFTER"][2] = gate.blob(public_bytes)
            self.selection["TARGET_CONTENT_DUMP_SHA"] = DUMP
            with self.assertRaisesRegex(ValueError, "must use the same approved revision"):
                gate.intake(self.root, profile, patch=(self.path, self.store_selection(), self.tool_sha), reused_context=prior)

    def test_combined_patch_can_preserve_the_exact_runtime_under_tooling_only_master(self):
        self.selection.update(PATCH_CLASS="RUNTIME_CONTENT_PATCH", TARGET_CONTENT_DUMP_SHA="9" * 40,
                              TARGET_GAMEDATA_MANIFEST="8" * 64)
        self.authority = self.tool_sha
        self.assertEqual(self.verify(), self.selection)
        proof = gate.release_tooling_overlay(self.root, self.selected, self.authority)
        self.assertEqual([row["PATH"] for row in proof["CHANGES"]], [gate.PATCH_TOOL])
        gate.validate_release_tooling_overlay(proof, self.selected, self.authority)
        proof["CHANGES"][0]["PATH"] = self.zone.relative_to(self.root).as_posix()
        with self.assertRaisesRegex(ValueError, "unauthorized or invalid paths"):
            gate.validate_release_tooling_overlay(proof, self.selected, self.authority)

    def test_content_reconciliation_keeps_selected_authority_under_reviewed_tooling(self):
        self.git("checkout", "--force", "--detach", self.selected)
        data = self.root / "GameData"
        data.mkdir()
        (data / "Side.json").write_bytes(b"[]")
        self.selected = self.commit("selected public data")
        self.tool.write_bytes(b"approved gate\n")
        self.tool_sha = self.commit("reviewed gate")
        (self.root / "unrelated.txt").write_bytes(b"unrelated")
        self.authority = self.commit("subsequent advance")
        self.git("checkout", "--detach", self.selected)
        self.tool.write_bytes(b"approved gate\n")
        profile = {}
        with mock.patch.object(gate, "fresh_public", return_value=self.tool_sha):
            source, content, public_fetch, content_fetch = gate.fresh_sources(
                self.root, profile, content_overlay=(self.selected, self.tool_sha))
        self.assertEqual((source, content), (self.selected, self.selected))
        self.assertEqual(public_fetch["TIP_SHA"], self.tool_sha)
        self.assertEqual(content_fetch["TIP_SHA"], self.selected)
        self.assertEqual(content_fetch["TREE_SHA"], self.git("rev-parse", self.selected + ":GameData"))
        gate.validate_release_tooling_overlay(public_fetch["RELEASE_TOOLING_OVERLAY"], self.selected, self.tool_sha)
        with mock.patch.object(gate, "fresh_public", return_value=self.authority):
            with self.assertRaisesRegex(ValueError, "public master tip outside release tooling"):
                gate.fresh_sources(self.root, profile, content_overlay=(self.selected, self.tool_sha))

    def test_private_authority_read_retries_transient_failures_only(self):
        transient = subprocess.CompletedProcess(["gh"], 1, b"", b"gh: upstream error (HTTP 502)")
        denied = subprocess.CompletedProcess(["gh"], 1, b"", b"gh: forbidden private details (HTTP 403)")
        good = subprocess.CompletedProcess(["gh"], 0, b"exact authorized payload", b"")
        with mock.patch.object(gate.subprocess, "run", side_effect=[transient, good]) as read, \
                mock.patch.object(gate.time, "sleep") as delay:
            self.assertEqual(gate.command(["gh"], retry_private_read=True), b"exact authorized payload")
            self.assertEqual(read.call_count, 2)
            self.assertEqual(read.call_args.kwargs["timeout"], 90)
            delay.assert_called_once_with(1)
        with mock.patch.object(gate.subprocess, "run", return_value=denied) as read, \
                mock.patch.object(gate.time, "sleep") as delay:
            with self.assertRaisesRegex(ValueError, "^command failed$"):
                gate.command(["gh"], retry_private_read=True)
            read.assert_called_once()
            delay.assert_not_called()

    def test_installed_ancestor_projection_requires_the_prior_receipt_and_exact_content_rows(self):
        projection = {"NpcTemplates.json": {"blob": "4" * 40, "size": 12}}
        reconciliation = {"PRIOR_CHECKPOINT": {"PUBLIC_MASTER_SHA": self.base},
                          "SOURCE_SNAPSHOTS": {"PUBLIC_PRODUCT_DATA": {"BASE_SHA": self.base, "BEFORE": projection}}}
        selection = {"INSTALLED_PUBLIC_SHA": self.selected}
        prior = {"RECONCILIATION": {"SHA256": "6" * 64}}
        proof = {"CANONICAL_BASE_PUBLIC_SHA": self.base, "INSTALLED_PUBLIC_SHA": self.selected,
                 "SOURCE_PROJECTION_SHA256": gate.digest(gate.encoded(projection)),
                 "INSTALLED_RECONCILIATION_SHA256": "6" * 64}
        attempt = {"WINDOWS_INSTALLED_PUBLIC_PROJECTION_REUSE": proof}
        gate.validate_installed_public_projection(attempt, selection, reconciliation, prior)
        with self.assertRaisesRegex(ValueError, "equivalent ancestor content projection"):
            gate.validate_installed_public_projection({}, selection, reconciliation, prior)
        projection["NpcTemplates.json"]["size"] = 13
        with self.assertRaisesRegex(ValueError, "equivalent ancestor content projection"):
            gate.validate_installed_public_projection(attempt, selection, reconciliation, prior)

    def test_pull_request_authorization_is_honest_and_passes_only_with_both_merged_identities(self):
        expected = {"PUBLIC_MASTER_SHA": "1" * 40, "CONTENT_DUMP_SHA": "2" * 40,
                    "WINDOWS_GAMEDATA_MANIFEST": "3" * 64, "WINDOWS_RECEIPT_SHA256": "4" * 64}
        message = ("You have full authorization to build, merge, package, and deploy source PR #128 "
                   "and private GameData PR #17. Do not stop for another manual acceptance.")
        evidence = dict(expected, AUTHOR="Mike", ROLE="user", EXPLICIT_ACCEPTANCE=True,
                        MESSAGE_ID="test-authorized-message", RECORDED_UTC="2026-12-06T06:00:00Z",
                        TEXT=message, AUTHORIZATION_MODE=gate.PULL_REQUEST_AUTHORIZATION,
                        SOURCE_PULL_REQUEST=128, CONTENT_PULL_REQUEST=17)
        windows = {"CREATED_UTC": "2026-12-06T07:00:00Z"}
        acceptance = dict(gate.WAIVED_PACKAGE_AUTHORIZATION, WINDOWS_ACCEPTANCE_METHOD=gate.PULL_REQUEST_AUTHORIZATION,
                          ACCEPTED_UTC="2026-12-06T08:00:00Z", AUTHORIZED_PULL_REQUESTS={
                              "SOURCE": {"NUMBER": 128, "MERGE_COMMIT_SHA": "1" * 40,
                                         "MERGED_AT_UTC": "2026-12-06T06:20:00Z"},
                              "CONTENT": {"NUMBER": 17, "MERGE_COMMIT_SHA": "2" * 40,
                                          "MERGED_AT_UTC": "2026-12-06T06:20:00Z"},
                          })
        self.assertTrue(gate.frozen_release_decision(acceptance))
        self.assertFalse(gate.frozen_release_decision(dict(acceptance, WINDOWS_USER_ACCEPTED="YES")))
        gate.validate_release_authorization(acceptance, windows, evidence, expected)
        with self.assertRaisesRegex(ValueError, "both identified pull requests"):
            gate.validate_release_authorization(acceptance, windows, dict(evidence, CONTENT_PULL_REQUEST=18), expected)
        acceptance["AUTHORIZED_PULL_REQUESTS"]["CONTENT"]["MERGE_COMMIT_SHA"] = "8" * 40
        with self.assertRaisesRegex(ValueError, "merged pull request identity"):
            gate.validate_release_authorization(acceptance, windows, evidence, expected)

    def test_missing_dependency_engine_or_changed_shared_inputs_are_rejected(self):
        closure = self.selection["ENGINE_INPUTS"]
        login = closure.pop("loginengine")
        with self.assertRaisesRegex(ValueError, "Complete patch engine dependency closure"):
            self.verify()
        closure["loginengine"] = login
        login["AFTER_INPUTS_SHA256"] = "7" * 64
        login["CHANGED_INPUTS"] = self.selection["SOURCE_CHANGES"]
        with self.assertRaisesRegex(ValueError, "non-Zone patch dependency closure"):
            self.verify()

    def test_scoped_admission_preserves_only_exact_published_historical_catalogs(self):
        path = "Missions/RollBodies.json"
        actual = {path: {"path": path, "size": 3, "sha256": "1" * 64, "blob": "2" * 40}}
        plan = {"SOURCE_SNAPSHOTS": {"PUBLIC_PRODUCT_DATA": {"AFTER": {path: {"size": 3, "blob": "2" * 40}}}}}
        with self.assertRaisesRegex(ValueError, "Canonical runtime admission"):
            gate.validate_runtime_exclusions(self.root, plan, actual, portable=True)
        gate.validate_runtime_exclusions(self.root, plan, actual, portable=True, selected_patch=True)
        actual[path]["blob"] = "3" * 40
        with self.assertRaisesRegex(ValueError, "Canonical runtime admission"):
            gate.validate_runtime_exclusions(self.root, plan, actual, portable=True, selected_patch=True)


@unittest.skipUnless(os.name == "nt", "Real Windows MSBuild regression requires Windows")
class DeveloperMSBuildTests(unittest.TestCase):
    """Compile one harmless temporary class; never build or start an AORebirth engine."""

    @classmethod
    def setUpClass(cls):
        locator = Path(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)")) / "Microsoft Visual Studio/Installer/vswhere.exe"
        if not locator.is_file():
            raise RuntimeError("Windows build-contract regression requires Visual Studio MSBuild and vswhere.exe")
        result = subprocess.run([str(locator), "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild",
                                 "-find", r"MSBuild\**\Bin\MSBuild.exe"],
                                capture_output=True, text=True, check=True, timeout=30)
        candidates = [Path(line.strip()) for line in result.stdout.splitlines() if line.strip()]
        cls.msbuild = next((path for path in candidates if path.is_file()), None)
        if cls.msbuild is None:
            raise RuntimeError("Windows build-contract regression could not locate installed Visual Studio MSBuild")

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="aorebirth-build-contract-")
        self.root = Path(self.temp.name)
        self.addCleanup(self.temp.cleanup)
        for name in ("Directory.Build.targets", "tools/windows_release_contract.py", "tools/windows_release_contract.cmd",
                     "tools/select_python_runtime.cmd"):
            destination = self.root / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / name, destination)
        self.project = self.root / "AORebirth/Server/DeveloperProbe/DeveloperProbe.csproj"
        self.project.parent.mkdir(parents=True)
        self.project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                                '<TargetFramework>net10.0</TargetFramework><OutputType>Library</OutputType>'
                                '<ImplicitUsings>disable</ImplicitUsings><Nullable>disable</Nullable>'
                                '<UseSharedCompilation>false</UseSharedCompilation><NuGetAudit>false</NuGetAudit>'
                                '</PropertyGroup></Project>')
        (self.project.parent / "Probe.cs").write_text("internal static class DeveloperProbe { internal static int Value => 42; }\n")
        (self.root / "NuGet.Config").write_text('<configuration><packageSources><clear /></packageSources></configuration>')
        (self.root / ".gitignore").write_text(".local/\ncanonical/\n**/bin/\n**/obj/\n")
        self.environment = dict(os.environ)
        for name in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE", "AO_REBIRTH_RELEASE_CONFIG"):
            self.environment.pop(name, None)
        self.environment.update(AO_REBIRTH_PYTHON_EXE=sys.executable, MSBUILDDISABLENODEREUSE="1",
                                DOTNET_CLI_USE_MSBUILD_SERVER="0", DOTNET_CLI_TELEMETRY_OPTOUT="1",
                                DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull)

    def msbuild_probe(self, target="Restore;Build", configuration="Debug", properties=(), environment=None):
        command = [str(self.msbuild), str(self.project), "/t:" + target, "/p:Configuration=" + configuration,
                   "/m:1", "/nr:false", "/nologo", "/v:minimal", *properties]
        return subprocess.run(command, cwd=self.root, env={**self.environment, **(environment or {})},
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8",
                              errors="replace", check=False, timeout=120)

    def assert_compiled(self, result, configuration):
        self.assertEqual(result.returncode, 0, result.stdout[-9000:])
        assembly = self.project.parent / "bin" / configuration / "net10.0/DeveloperProbe.dll"
        self.assertTrue(assembly.is_file(), result.stdout[-9000:])
        self.assertEqual(assembly.read_bytes()[:2], b"MZ")

    def test_public_clone_compiles_debug_without_private_profile(self):
        self.assert_compiled(self.msbuild_probe(), "Debug")
        self.assertFalse((self.root / ".local").exists())

    def test_visual_studio_and_ordinary_release_compilation_need_no_profile(self):
        for configuration, properties in (("Debug", ("/p:BuildingInsideVisualStudio=true",)), ("Release", ())):
            with self.subTest(configuration=configuration):
                self.assert_compiled(self.msbuild_probe(configuration=configuration,
                                                       properties=properties), configuration)
        self.assertFalse((self.root / ".local").exists())

    def test_explicit_governed_build_and_windows_publish_still_require_profile(self):
        for target, properties in (("Restore;Build", ("/p:AORebirthGovernedRelease=true",)),
                                   ("Restore;Publish", ("/p:AORebirthGovernedRelease=false",))):
            with self.subTest(target=target):
                result = self.msbuild_probe(target=target, properties=properties)
                self.assertNotEqual(result.returncode, 0, result.stdout[-9000:])
                self.assertIn("WINDOWS_RELEASE_CONTRACT=FAIL", result.stdout)
                self.assertIn("release-contract.json", result.stdout)
        self.assertFalse((self.root / ".local").exists())

    def test_each_active_build_marker_cannot_opt_out_with_false_release_property(self):
        for name in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE"):
            with self.subTest(marker=name):
                result = self.msbuild_probe(properties=("/p:AORebirthGovernedRelease=false",), environment={name: "fixture-invalid"})
                self.assertNotEqual(result.returncode, 0, result.stdout[-9000:])
                self.assertIn("WINDOWS_RELEASE_CONTRACT=FAIL", result.stdout)
        self.assertFalse((self.root / ".local").exists())

    def test_developer_verify_build_token_tolerates_active_build_markers(self):
        for name in ("AO_REBIRTH_BUILD_CHILD", "AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE"):
            with self.subTest(marker=name):
                command = [sys.executable, str(self.root / "tools/windows_release_contract.py"),
                           "verify-build-token", "--repository-root", str(self.root), "--developer-build",
                           "--entrypoint", "NewZoneEngineBuild/build.cmd"]
                result = subprocess.run(command, cwd=self.root, env={**self.environment, name: "fixture-invalid"},
                                        stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding="utf-8",
                                        errors="replace", check=False, timeout=120)
                self.assertEqual(result.returncode, 0, result.stdout[-9000:])
                self.assertIn("WINDOWS_BUILD_SCOPE=DEVELOPER", result.stdout)
                self.assertIn("DEPLOYABLE=NO", result.stdout)
        self.assertFalse((self.root / ".local").exists())

    def test_live_synthetic_governed_capability_still_validates_and_observes_compiler(self):
        def local_git(*arguments):
            return subprocess.run(["git", *arguments], cwd=self.root, env=self.environment,
                                  capture_output=True, text=True, check=True, timeout=30).stdout.strip()
        local_git("init", "--initial-branch=main")
        local_git("add", ".")
        local_git("-c", "user.name=AORebirth Contract Fixture", "-c", "user.email=fixture@example.invalid",
                  "commit", "-m", "Synthetic offline compiler guard fixture")
        public = local_git("rev-parse", "HEAD")
        canonical = self.root / "GameData"
        canonical.mkdir()
        (canonical / "fixture.json").write_bytes(b'{"FIXTURE_ONLY":true}\n')
        state_root = self.root / ".local/state"
        state_root.mkdir(parents=True)
        gate.write_json(self.root / ".local/release-contract.json", {
            "FORMAT_VERSION": 1, "STATE_ROOT": str(state_root)})
        files, directories = gate.content_states(canonical)
        token = "synthetic-test-capability-" + os.urandom(16).hex()
        active = state_root / "active.json"
        gate.write_json(active, {"TOKEN_SHA256": gate.digest(token.encode()), "OWNER_PID": os.getpid(),
                        "PUBLIC_MASTER_SHA": public, "FILE_STATES": files, "DIRECTORY_STATES": directories,
                        "CREATED_UTC": gate.now(), "FIXTURE_ONLY": True})
        before = active.read_bytes()
        result = self.msbuild_probe(properties=("/p:AORebirthGovernedRelease=false",), environment={
            "AO_REBIRTH_BUILD_CHILD": "1", "AO_REBIRTH_BUILD_TOKEN": token, "AO_REBIRTH_BUILD_STATE": str(active)})
        self.assert_compiled(result, "Debug")
        self.assertEqual(active.read_bytes(), before)
        self.assertEqual(gate.collect_build_observations(active)["PRODUCT_HOOKS"], ["DeveloperProbe"])
        self.assertFalse((state_root / "acceptance.json").exists())


class ExporterReuseQualificationTests(unittest.TestCase):
    """Only inert, payload-bound changes may reuse a measured item export."""

    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.request = "d" * 40
        self.paths = "AORebirth/Libraries/Source/AORebirth.Core/GameData/GameDataPaths.cs"
        self.declaration = ('        /// <summary>Hash spawn points that are not loaded (ZoneEngine_New SpawnExclusionCatalog).</summary>\n'
                            '        public const string SpawnExclusionsFileName = "SpawnExclusions.json";\n\n')
        condition = "'$(AORebirthProductEntry)' == 'true' And !('$(DesignTimeBuild)' == 'true')"
        self.clause = ("And ('$(AORebirthGovernedRelease)' == 'true' Or '$(AO_REBIRTH_BUILD_CHILD)' != '' "
                       "Or '$(AO_REBIRTH_BUILD_TOKEN)' != '' Or '$(AO_REBIRTH_BUILD_STATE)' != '') ")
        old_xml = ('<Project><Target Name="RequireGovernedWindowsProductBuild" Condition="' + condition
                   + '"><Exec Command="verify-build-token" /></Target></Project>')
        self.before = {gate.EXPORTER_PROJECT: b"synthetic project", "Tools/RDBDataExtractor/Exporter.cs": b"class Exporter {}",
                       "Directory.Build.targets": old_xml.encode(), self.paths: b"class GameDataPaths {\n}\n"}
        self.after = dict(self.before)
        self.after["Directory.Build.targets"] = old_xml.replace("And !(", self.clause + "And !(").encode()
        self.after[self.paths] = ("class GameDataPaths {\n" + self.declaration + "}\n").encode()

    @staticmethod
    def rows(values):
        return [gate.content_identity(data, path) for path, data in sorted(values.items())]

    def qualify(self):
        def source(root, *args):
            self.assertEqual(args[0], "show")
            sha, path = args[1].split(":", 1)
            return (self.before if sha == PUBLIC else self.after)[path]
        with mock.patch.object(gate, "git", side_effect=source):
            return gate.qualify_exporter_sources(self.root, PUBLIC, self.request, self.rows(self.before), self.rows(self.after))

    def test_accepts_only_the_two_reviewed_inert_changes_and_portable_replay(self):
        value = self.qualify()
        self.assertEqual(value["CURRENT_SOURCE_CLOSURE"], self.rows(self.after))
        self.assertEqual(len(value["INERT_CHANGES"]), 2)
        gate.validate_exporter_source_qualification(self.rows(self.before), value)

    def test_rejects_algorithm_project_package_or_added_source_changes(self):
        for path in ("Tools/RDBDataExtractor/Exporter.cs", gate.EXPORTER_PROJECT):
            with self.subTest(path=path):
                original = self.after[path]
                self.after[path] += b" changed algorithm or package"
                with self.assertRaises(ValueError):
                    self.qualify()
                self.after[path] = original
        self.after["Tools/RDBDataExtractor/Added.cs"] = b"new source"
        with self.assertRaisesRegex(ValueError, "path set"):
            self.qualify()

    def test_rejects_msbuild_command_or_compiler_input_changes(self):
        for transform in (lambda b: b.replace(b"verify-build-token", b"change-inputs"),
                          lambda b: b.replace(b"</Project>", b'<ItemGroup><Compile Include="injected.cs" /></ItemGroup></Project>')):
            with self.subTest(transform=transform):
                value = transform(self.after["Directory.Build.targets"])
                with self.assertRaises(ValueError):
                    gate.inert_exporter_source_change("Directory.Build.targets", self.before["Directory.Build.targets"], value)

    def test_rejects_used_constant_type_reflection_and_changed_shared_code(self):
        path = "Tools/RDBDataExtractor/Exporter.cs"
        for source in (b"GameDataPaths.SpawnExclusionsFileName", b"typeof(GameDataPaths)", b"assembly.GetTypes()"):
            with self.subTest(source=source):
                original = self.before[path]
                self.before[path] = self.after[path] = source
                with self.assertRaisesRegex(ValueError, "referenced|reflection"):
                    self.qualify()
                self.before[path] = self.after[path] = original
        for changed in (self.after[self.paths].replace(b"SpawnExclusions.json", b"items.dat"), self.after[self.paths] + b"new method"):
            with self.assertRaises(ValueError):
                gate.inert_exporter_source_change(self.paths, self.before[self.paths], changed)

    def test_rejects_tampered_or_omitted_portable_qualification(self):
        valid = self.qualify()
        for mutate in (lambda v: v["INERT_CHANGES"].pop(),
                       lambda v: v["INERT_CHANGES"][0].update(AFTER="eA=="),
                       lambda v: v["INERT_CHANGES"][0].update(CLASSIFICATION="ignored"),
                       lambda v: v["CURRENT_SOURCE_CLOSURE"][0].update(sha256="f" * 64)):
            value = copy.deepcopy(valid)
            mutate(value)
            with self.assertRaises(ValueError):
                gate.validate_exporter_source_qualification(self.rows(self.before), value)

    def test_generated_reuse_preserves_original_receipt_and_output_identities(self):
        path, receipt, _ = make_generated_fixture(self.root)
        receipt["EXPORTER_SOURCE_CLOSURE"] = self.rows(self.before)
        gate.write_json(path, receipt)
        raw = path.read_bytes()
        def source(root, *args):
            if args[0] == "check-ignore":
                return b"ignored"
            sha, relative = args[1].split(":", 1)
            return (self.before if sha == PUBLIC else self.after)[relative]
        with mock.patch.object(gate, "git", side_effect=source), \
                mock.patch.object(gate, "exporter_source_closure", side_effect=[self.rows(self.before), self.rows(self.after)]):
            proof, data, observed = gate.generated_items_receipt(self.root, {"CANONICAL_GAMEDATA_ROOT": str(self.root / "canonical")}, path, self.request)
        self.assertEqual(path.read_bytes(), raw)
        self.assertEqual(observed, raw)
        self.assertEqual(proof["PUBLIC_MASTER_SHA"], PUBLIC)
        self.assertEqual(proof["EXPORTER_SOURCE_CLOSURE"], receipt["EXPORTER_SOURCE_CLOSURE"])
        self.assertEqual(proof["OUTPUT"]["sha256"], gate.digest(data))
        self.assertIn("SOURCE_QUALIFICATION", proof["QUALIFIED_REUSE"])
        gate.validate_generated_items_provenance(proof, self.request)

    def test_historical_git_closure_does_not_relax_current_checkout_validation(self):
        self.before[gate.EXPORTER_PROJECT] = self.after[gate.EXPORTER_PROJECT] = b'<Project Sdk="Microsoft.NET.Sdk" />'
        for relative, data in self.after.items():
            target = self.root / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
        def source(root, *args):
            if args[0] == "show":
                sha, relative = args[1].split(":", 1)
                return (self.before if sha == PUBLIC else self.after)[relative]
            if args[0] == "hash-object":
                return gate.blob(self.after[args[-1]]).encode()
            if args[:2] == ("ls-tree", "-r"):
                return "\n".join(sorted(self.before)).encode()
            if args[0] == "ls-tree":
                return args[-1].encode() if args[-1] in self.before else b""
            return b""
        with mock.patch.object(gate, "git", side_effect=source):
            with self.assertRaisesRegex(ValueError, "Current exporter source differs"):
                gate.exporter_source_closure(self.root, PUBLIC)
            self.assertEqual(gate.exporter_source_closure(self.root, PUBLIC, verify_working_tree=False), self.rows(self.before))
            self.assertEqual(gate.exporter_source_closure(self.root, self.request), self.rows(self.after))


if __name__ == "__main__":
    unittest.main()
