import copy
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import zipfile

from Tools import reconstruct_spawn_bindings as reconstruction
from Tools import index_spawn_candidates as global_index


def placement(hash_text, x, *, radius=1):
    return {
        "hashText": hash_text, "districtIndex": 4, "position": [x, 40, 20],
        "radius": radius, "minLevel": 3, "maxLevel": 5, "additionalPoints": [],
    }


def point(hash_text, x):
    return {
        "key": f"{hash_text}@{x:.1f},40.0,20.0", "hash": hash_text, "district": 4,
        "anchor_sites": [{"x": x, "y": 40, "z": 20}],
    }


class SpawnReconstructionTests(unittest.TestCase):
    def setUp(self):
        self.spawns = [placement("TEST", 10), placement("TEST", 15)]
        self.points = [point("TEST", 10), point("TEST", 15)]
        self.audit = {"playfield": 123, "placements": self.points, "placement_sha256": "input"}
        self.entry = {"Templates": [{"Name": "Test actor", "Level": 3}]}
        self.proposal = {
            "hash": "TEST", "catalog": "NpcTemplates.json", "entry": self.entry,
            "placements": {p["key"]: {"status": "direct", "evidence": ["witness"]} for p in self.points},
        }

    def stage(self, proposals, uses=None, npc=None):
        return reconstruction.stage_bindings(
            self.audit, proposals, uses or {"TEST": [123]}, npc or {}, {}, self.spawns
        )

    def test_native_geometry_retains_other_hashes_and_level_conflicts(self):
        index = reconstruction.PlacementIndex(
            self.spawns + [placement("COMP", 10.5), placement("ITEM", 10.1)], 8
        )
        hits = index.matches({"position": (10.3, 39.8, 20), "level": 4, "kind": "npc"})
        self.assertEqual({"TEST", "COMP", "ITEM"}, {hit["hash"] for hit in hits if hit["in_radius"]})
        hits = index.matches({"position": (10.1, 39.8, 20), "level": 1, "kind": "static"})
        self.assertTrue(hits)
        self.assertTrue(all(not hit["in_radius"] and not hit["level_fits"] for hit in hits))

    def test_global_requires_complete_same_playfield_support(self):
        output = self.stage([self.proposal])
        self.assertEqual({"TEST": self.entry}, output["catalog_additions"]["NpcTemplates.json"])
        self.assertEqual([], output["placement_updates"])
        self.assertEqual([], output["unresolved"])
        with self.assertRaisesRegex(ValueError, "unreviewed placements"):
            self.stage([self.proposal], {"TEST": [123, 125]})
        with self.assertRaisesRegex(ValueError, "already authored"):
            self.stage([self.proposal], npc={"TEST": self.entry})
        self.spawns.append(placement("TEST", 20))
        with self.assertRaisesRegex(ValueError, "unreviewed placements"):
            self.stage([self.proposal])

    def test_source_index_finds_same_hash_in_another_playfield(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)
            for playfield, entries in [(123, self.spawns), (802, [placement("TEST", 90), placement("OTHR", 92)])]:
                folder = root / str(playfield)
                folder.mkdir()
                (folder / "Spawns.json").write_text(json.dumps({"playfieldId": playfield, "spawns": entries}))
            self.assertEqual({"TEST": [123, 802]}, reconstruction.index_playfield_uses(root, {"TEST"}))

    def test_heterogeneous_and_partial_points_keep_native_hash(self):
        one = copy.deepcopy(self.proposal)
        one["placement_specific"] = True
        one["placements"].pop(self.points[1]["key"])
        output = self.stage([one], {"TEST": [123, 125]})
        self.assertEqual([self.points[1]["key"]], output["unresolved"])
        update, = output["placement_updates"]
        self.assertEqual(("TEST", 0), (update["hash"], update["ordinal"]))
        self.assertEqual({"npcTemplateHash"}, set(update["fields"]))
        alias = update["fields"]["npcTemplateHash"]
        self.assertEqual(self.entry, output["catalog_additions"]["NpcTemplates.json"][alias])
        self.assertEqual("TEST", self.spawns[0]["hashText"])
        self.assertEqual([10, 40, 20], self.spawns[0]["position"])

    def test_duplicate_proposals_cannot_claim_the_same_point(self):
        one = self.proposal | {"placement_specific": True}
        with self.assertRaisesRegex(ValueError, "Overlapping"):
            self.stage([one, one])

    def test_static_override_requires_one_exact_item(self):
        one = self.proposal | {"placement_specific": True, "catalog": "ItemTemplates.json",
                               "entry": {"Templates": [1234]}}
        output = self.stage([one])
        self.assertEqual([{"staticTemplateId": 1234}] * 2, [u["fields"] for u in output["placement_updates"]])
        with self.assertRaisesRegex(ValueError, "one existing template ID"):
            self.stage([one | {"entry": {"Templates": [1234, 1235]}}])

    def test_standalone_shop_adopts_the_existing_owner(self):
        one = copy.deepcopy(self.proposal)
        one.update(catalog="StandaloneShops", placement_specific=True, entry={"Key": "shop", "TemplateId": 1234})
        one["placements"].pop(self.points[1]["key"])
        output = reconstruction.stage_bindings(
            self.audit, [one], {"TEST": [123]}, {}, {}, self.spawns,
            [{"Key": "shop", "Vendor": {"TemplateId": 1234}}]
        )
        self.assertEqual({"standaloneShopKey": "shop"}, output["placement_updates"][0]["fields"])
        self.assertEqual({}, output["catalog_additions"]["ItemTemplates.json"])
        with self.assertRaisesRegex(ValueError, "one exact existing owner"):
            self.stage([one])


class GlobalCandidateIndexTests(unittest.TestCase):
    def test_typed_wire_resource_pair_is_valid_in_a_mixed_capture(self):
        rows = [{"Direction": "IN", "PlayfieldId": realm} for realm in ("1001", "456")]
        _, contexts, conflicts = global_index.capture_contexts(
            rows, {"resourcePlayfieldId": "123", "playfieldId": "(Playfield2:3E9)"}, {}, {}, {123, 456},
        )
        self.assertEqual({
            1001: {"capture_info_resource_and_runtime_pair": 123},
            456: {"direct_wire_resource": 456},
        }, contexts)
        self.assertEqual([], conflicts)

    def test_realm_corroboration_requires_the_same_explicit_session_resource(self):
        known = {
            "session_resource": 123, "context_basis": {1001: {"direct": 123}},
            "resource_to_realms": {123: [1001]}, "unscoped_wire_realms": [], "context_conflicts": [],
        }
        matched = {
            "session_resource": 123, "context_basis": {}, "resource_to_realms": {},
            "unscoped_wire_realms": [1001, 1002], "context_conflicts": [],
        }
        other = {
            "session_resource": 456, "context_basis": {}, "resource_to_realms": {},
            "unscoped_wire_realms": [1001], "context_conflicts": [],
        }
        global_index.corroborate_session_contexts([known, matched, other])
        self.assertEqual({123: [1001]}, matched["resource_to_realms"])
        self.assertEqual([1002], matched["unscoped_wire_realms"])
        self.assertEqual({}, other["resource_to_realms"])

    def test_mixed_capture_keeps_only_scope_bearing_packets(self):
        rows = [{"Direction": "IN", "PlayfieldId": realm} for realm in ("20001", "20002")]
        realms, contexts, conflicts = global_index.capture_contexts(
            rows, {"sessionPlayfieldId": 123}, {}, {20001: 123}, {123, 456},
        )
        self.assertEqual({20001: 1, 20002: 1}, realms)
        self.assertEqual({20001: {"retained_realm_map": 123}}, contexts)
        self.assertEqual([], conflicts)
        discovery = {"projections": [{
            "id": "fixture", "path": "fixture.zip", "member_root": "",
            "available_files": list(reconstruction.CAPTURE_FILES), "resource_to_realms": {123: [20001]},
            "unscoped_wire_realms": [20002],
        }]}
        source, = global_index.matcher_sources(discovery, 123)
        self.assertEqual(["scfu-appearance.csv"], source["allowed_projections"])
        with reconstruction.projection(source, "enemy-respawns.csv") as rows:
            self.assertIsNone(rows)

    def test_root_level_archive_projection_and_metadata_conflict(self):
        with TemporaryDirectory() as directory:
            root = Path(directory)
            with zipfile.ZipFile(root / "fixture.zip", "w") as archive:
                archive.writestr("scfu-appearance.csv", "Direction,PlayfieldId\nIN,123\n")
                archive.writestr("capture_info.json", '{"sessionPlayfieldId":456}')
                archive.writestr("unprojected/packets.hex.log", "retained")
            inventory = global_index.source_index([root], {}, {123, 456})
            row, = inventory["projections"]
            self.assertEqual({}, row["resource_to_realms"])
            self.assertEqual([123], row["unscoped_wire_realms"])
            self.assertEqual("unprojected", inventory["raw_without_appearance_projection"][0]["member_root"])
            with reconstruction.projection(row, "scfu-appearance.csv") as rows:
                self.assertEqual("123", next(rows)["PlayfieldId"])

    def test_conflicting_local_observations_rank_above_cross_playfield_candidates(self):
        a = {"identity": ["Actor one", 1, 1], "grades": {"unique_in_radius": 2}}
        b = {"identity": ["Actor two", 2, 1], "grades": {"unique_in_radius": 1}}
        self.assertEqual("conflicting_anchor_candidates", global_index.classify([a, b], ["resolver match"]))
        self.assertEqual("unique_anchor_candidate", global_index.classify([a], ["resolver match"]))
        self.assertEqual("cross_playfield_authored_candidate", global_index.classify([], ["resolver match"]))


if __name__ == "__main__":
    unittest.main()
