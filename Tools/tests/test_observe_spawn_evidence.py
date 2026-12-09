import collections
import csv
import tempfile
import unittest
from pathlib import Path

from Tools import index_spawn_candidates
from Tools import observe_spawn_evidence as observer
from Tools import reconstruct_spawn_bindings as bindings


def project_csv(path, rows):
    fields = list(dict.fromkeys(key for row in rows for key in row))
    with path.open("x", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


class ObserveSpawnEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.workspace = tempfile.TemporaryDirectory()
        self.addCleanup(self.workspace.cleanup)
        self.folder = Path(self.workspace.name)
        self.native = {
            "hashText": "ABCD", "districtIndex": 2, "position": [10, 20, 30],
            "radius": 1, "minLevel": 10, "maxLevel": 13, "manifestHash": 123456,
        }
        self.anchor = {6553: (bindings.PlacementIndex([self.native], 8), {0: (6553, "ABCD@10,20,30")})}
        self.info = {"finalized": True, "sessionPlayfieldId": 6553}
        self.scfu = {
            "Direction": "IN", "CharacterInfoType": "NPCInfo", "DecodeStatus": "decoded_complete",
            "DecodeFullyConsumed": "true", "Owner": "", "Name": "Observed NPC", "PlayfieldId": 45555,
            "PositionX": 10, "PositionY": 20, "PositionZ": 30, "Level": 10, "MonsterData": 1234,
            "Identity": "(SimpleChar:00AB)", "NpcFamily": 2, "Sequence": 1,
            "CapturedUtc": "2026-11-28T18:00:00+00:00", "Health": 96, "HealthDamage": 7,
            "RawPacketHex": "abcd", "HeadMesh": 42, "AppearanceValue": 1416,
        }

    def scan(self, info=None):
        observations = collections.defaultdict(list)
        report = observer.scan_session(self.folder, self.info if info is None else info, self.anchor, {}, {6553}, observations)
        return report, observations[6553, "ABCD@10,20,30"]

    def test_raw_verified_appearance_health_and_lifecycle(self):
        project_csv(self.folder / "scfu-appearance.csv", [self.scfu])
        project_csv(self.folder / "raw-packets.csv", [
            {"Sequence": 1, "Direction": "IN", "PacketLength": 2, "RawHex": "abcd"},
            {"Sequence": 2, "Direction": "IN", "PacketLength": 2, "RawHex": "1111"},
        ])
        project_csv(self.folder / "visibility-observations.csv", [
            {"Observation": "APPEARED", "Identity": "(SimpleChar:AB)", "PlayfieldId": 6553},
            {"Observation": "DESPAWN_PACKET", "Identity": "(SimpleChar:AB)", "PlayfieldId": 6553,
             "Sequence": 2, "Direction": "IN"},
        ])
        report, observations = self.scan()
        self.assertEqual(1, report["matched_rows"])
        entry, = observations
        self.assertEqual([10, 20, 30], list(entry["position"]))
        self.assertEqual(2, entry["district"])
        self.assertEqual("42", entry["appearance"]["HeadMesh"])
        self.assertEqual({"max_health": 96, "health_damage": 7, "current_health": 89}, entry["health"])
        self.assertTrue(entry["verified_against_raw_sink"])
        self.assertEqual("entered_client_visibility", entry["lifecycle"][0]["event"])
        removal = entry["lifecycle"][1]
        self.assertEqual("server_removal_projection", removal["event"])
        self.assertEqual(bindings.sha256(bytes.fromhex("1111")), removal["raw_sink_packet_sha256"])

    def test_unverified_projection_and_sentinel_do_not_fill_health(self):
        row = self.scfu | {"Health": observer.UNSET_STAT}
        project_csv(self.folder / "scfu-appearance.csv", [row])
        project_csv(self.folder / "raw-packets.csv", [
            {"Sequence": 1, "Direction": "IN", "PacketLength": 2, "RawHex": "aabb"},
        ])
        _, observations = self.scan()
        entry, = observations
        self.assertFalse(entry["verified_against_raw_sink"])
        self.assertIsNone(entry["health"]["max_health"])
        self.assertIsNone(entry["health"]["current_health"])

    def test_finalized_viewport_sample_is_separate_from_wire_evidence(self):
        stamp = self.scfu["CapturedUtc"]
        project_csv(self.folder / "world-snapshot.csv", [self.scfu | {
            "Kind": "NPC", "EvidenceSource": "AOSharpSimpleChar", "PlayfieldId": 6553,
            "Phase": "capture-start", "EvidenceUtc": stamp,
        }])
        health = self.scfu | {
            "PlayfieldId": 6553, "Phase": "capture-start", "StatId": 1, "Value": 104,
            "Presence": "runtime-query", "Provenance": "AOSharpSimpleChar.GetStat",
        }
        project_csv(self.folder / "enemy-stat-snapshots.csv", [
            health, health | {"CapturedUtc": "2026-11-28T18:00:01+00:00", "Value": 112},
            health | {"Presence": "transmitted", "Value": 105},
        ])
        report, observations = self.scan()
        self.assertEqual("appearance_projection_missing", report["state"])
        self.assertEqual(1, report["client_snapshot_rows"])
        row, = observations
        self.assertEqual("client_snapshot_candidate", row["match"])
        self.assertEqual({
            "runtime_health_query": 96,
            "runtime_stat_observations": [{
                "stat_id": 1, "value": 104, "presence": "runtime-query",
                "provenance": "AOSharpSimpleChar.GetStat", "source": "enemy-stat-snapshots.csv",
            }],
        }, row["health"])
        self.assertFalse(row["verified_against_raw_sink"])
        report, observations = self.scan({"finalized": False})
        self.assertEqual("awaiting_capture_finalization", report["state"])
        self.assertEqual([], observations)

    def test_static_candidate_links_to_raw_sequence_without_becoming_an_npc_identity(self):
        project_csv(self.folder / "scfu-appearance.csv", [self.scfu | {"PositionX": 100}])
        project_csv(self.folder / "enemy-stat-updates.csv", [
            {"IdentityRole": "Terminal", "MessageType": "SimpleItemFullUpdate", "Direction": "IN",
             "StatId": stat, "Value": value, "PositionX": 10, "PositionY": 20, "PositionZ": 30,
             "Sequence": 3, "Identity": "(Terminal:89)", "CapturedUtc": self.scfu["CapturedUtc"]}
            for stat, value in [(23, 222), (701, 10), (702, 222), (703, 222)]
        ])
        project_csv(self.folder / "raw-packets.csv", [
            {"Sequence": 3, "Direction": "IN", "PacketLength": 2, "RawHex": "2222"},
        ])
        report, observations = self.scan()
        self.assertEqual(1, report["static_candidate_rows"])
        item, = observations
        self.assertEqual(222, item["item_template"])
        self.assertEqual(bindings.sha256(bytes.fromhex("2222")), item["raw_sink_packet_sha256"])
        self.assertFalse(item["verified_against_raw_sink"])

    def test_planning_reports_identity_and_health_priorities_separately(self):
        common = {"playfield": 6553, "point": {"classification": "fallback", "district": 2}}
        value = observer.build_plan({"placements": [
            common | {"point": common["point"] | {"key": "a"}},
            common | {"point": common["point"] | {"key": "b"}, "arete_review": {
                "established_identity": {"name": "Observed NPC", "monster_data": 1234},
            }},
            common | {"point": common["point"] | {"key": "c"},
                      "arete_review": {"resolution": "staged_and_verified_with_production_actor_lifecycle"}},
        ]}, {6553}, {1234: {10}})
        self.assertEqual(["identity_evidence", "stat_evidence"], [r["priority"] for r in value["targets"]])
        self.assertEqual([10], value["targets"][1]["health_levels"])

    def test_current_resolver_inventory_keeps_established_identity_in_collection(self):
        key = "ABCD@10,20,30"
        native_path = self.folder / "Playfields" / "6553" / "Spawns.json"
        bindings.output_json(native_path, {"playfieldId": 6553, "spawns": [self.native]})
        runtime = {
            "engine_sha256": "fixture", "npc_catalog_sha256": "fixture", "item_catalog_sha256": "fixture",
            "failures": [], "playfields": [{
                "playfield": 6553, "registered_points": 1, "counts": {"identity_only": 1},
                "placements": [{
                    "key": key, "spawn_hash": "ABCD", "district": 2, "position": [10, 20, 30],
                    "manifest_hash": 123456, "classification": "identity_only",
                    "identity": {"name": "Observed NPC", "monster_data": 1234},
                }],
            }],
        }
        index = index_spawn_candidates.placement_inventory(runtime, [self.folder], {}, {"projections": []}, None, {})
        self.assertEqual(0, index["prior_fallback_count"])
        self.assertEqual(1, index["identity_only_count"])
        target, = observer.build_plan(index, {6553}, {1234: {10}})["targets"]
        self.assertEqual((key, "stat_evidence", [10]), (target["point"]["key"], target["priority"], target["health_levels"]))
        self.assertEqual(0, target["native_anchor"]["native_ordinal"])

    def test_runtime_only_placements_collect_one_area_without_identity_promotion(self):
        point = {
            "key": "ABCD@10,20,30", "spawn_hash": "ABCD", "district": 2, "position": [10, 20, 30],
            "radius": 1, "min_level": 10, "max_level": 13, "classification": "fallback",
        }
        plan = observer.build_plan({"placements": [
            {"playfield": 6553, "point": point, "native_anchor": None},
            {"playfield": 6553, "point": point | {"key": point["key"] + "#2"}, "native_anchor": None},
        ]}, {6553}, {})
        anchors, runtime_areas = observer.load_anchors(plan, self.folder, None)
        project_csv(self.folder / "scfu-appearance.csv", [self.scfu])
        project_csv(self.folder / "raw-packets.csv", [
            {"Sequence": 1, "Direction": "IN", "PacketLength": 2, "RawHex": "abcd"},
        ])
        observations = collections.defaultdict(list)
        session = observer.scan_session(self.folder, self.info, anchors, {}, {6553}, observations)
        report = observer.summarize(plan, [session], observations, runtime_areas)
        self.assertEqual(0, report["targets_with_raw_verified_anchor_observations"])
        self.assertEqual(["unresolved", "unresolved"], [target["identity_status"] for target in report["targets"]])
        area, = report["runtime_area_observations"]
        self.assertTrue(all(target["runtime_area"] == area["area"] for target in report["targets"]))
        observation, = area["observations"]
        self.assertEqual("runtime_area_candidate", observation["match"])
        self.assertTrue(observation["verified_against_raw_sink"])

    def test_pending_group_retains_new_variant_witness_without_conflicting_with_its_name(self):
        site = "ABCD@10,20,30"
        group = {"name": "Observed NPC", "monster_data": None, "observed_monster_data": [234, 345]}
        point = {"key": site, "classification": "identity_only", "district": 2, "identity": group}
        plan = observer.build_plan({"placements": [
            {"playfield": 6553, "point": point, "native_anchor": {}},
        ]}, {6553}, {234: {10}, 345: {12}})
        project_csv(self.folder / "scfu-appearance.csv", [self.scfu])
        project_csv(self.folder / "raw-packets.csv", [
            {"Sequence": 1, "Direction": "IN", "PacketLength": 2, "RawHex": "abcd"},
        ])
        observations = collections.defaultdict(list)
        session = observer.scan_session(self.folder, self.info, self.anchor, {}, {6553}, observations)
        report = observer.summarize(plan, [session], observations, {})
        target, = report["targets"]
        self.assertEqual([10, 12], target["health_levels"])
        self.assertEqual([("Observed NPC", 1234)], target["candidate_identities"])
        self.assertFalse(target["conflicts_with_established_identity"])
        self.assertEqual({10: [96]}, target["max_health_observations_by_level"])


if __name__ == "__main__":
    unittest.main()
