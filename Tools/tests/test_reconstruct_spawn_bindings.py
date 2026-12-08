import copy
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from Tools import reconstruct_spawn_bindings as reconstruction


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


if __name__ == "__main__":
    unittest.main()
