import unittest

from Tools.complete_npc_profiles import FUNCTION_ENUM, REQUIRED_STATS, STAT_ENUM, complete, enum_values, estimate, stat_ids


class DonorProfileTests(unittest.TestCase):
    def setUp(self):
        self.ids = stat_ids()
        full = {self.ids[stat]: 20 for stat in REQUIRED_STATS}
        identity = {self.ids["MonsterData"]: 42, self.ids["NPCFamily"]: 18}
        self.donor = [
            {"Name": "Donor", "Level": level, "Stats": full | identity | {self.ids["MaxHealth"]: hp},
             "Equipment": [[123, 124], [700, 700]], "LootTable": [{"Hash": "SPECIAL"}], "KnuBotId": 9}
            for level, hp in [(10, 100), (12, 200)]
        ]
        self.catalog = {"DONOR": {"Templates": self.donor},
                        "PENDING": {"IdentityOnly": {"Name": "Observed", "MonsterData": 42}}}
        self.request = {
            "target": "PENDING", "archetype": "ordinary melee", "levels": [10, 12], "donor": "DONOR",
            "donor_reason": "Exact MonsterData and family", "approved_equipment": [[123, 124]],
            "observed_bands": [{
                "Name": "Observed", "Level": 11, "Stats": identity | {
                    self.ids["MaxHealth"]: 300, self.ids["Health"]: 300, self.ids["Scale"]: 95,
                }, "CharacterFlags": 123, "Textures": {"0": 341},
            }],
        }

    def test_keeps_receiver_appearance_and_life_and_selects_only_reviewed_equipment(self):
        report = complete(self.catalog, {}, [self.request], self.ids)
        low, middle, high = report["npc_templates"]["PENDING"]["Templates"]
        self.assertEqual([200, 300, 400], [row["Stats"][self.ids["MaxHealth"]] for row in (low, middle, high)])
        for band in (low, middle, high):
            self.assertEqual("Observed", band["Name"])
            self.assertEqual(95, band["Stats"][self.ids["Scale"]])
            self.assertEqual(123, band["CharacterFlags"])
            self.assertEqual({"0": 341}, band["Textures"])
            self.assertEqual(20, band["Stats"][self.ids["MeleeAC"]])
            self.assertEqual([[123, 124]], band["Equipment"])
            self.assertNotIn("KnuBotId", band)
            self.assertNotIn("LootTable", band)
        self.assertEqual("receiver_anchored_donor_ratio",
                         report["provenance"]["PENDING"]["levels"]["10"]["receiver_level_adjustments"]["MaxHealth"]["method"])
        self.assertEqual("Donor", self.catalog["DONOR"]["Templates"][0]["Name"])

    def test_pending_family_keeps_distinct_variants_and_does_not_rewrite_donors(self):
        self.catalog["PENDING"]["IdentityOnly"] = {"Name": "Observed", "ObservedMonsterData": [42, 43]}
        other = self.request | {"observed_bands": [
            self.request["observed_bands"][0] | {"Stats": self.request["observed_bands"][0]["Stats"] | {self.ids["MonsterData"]: 43}},
        ]}
        report = complete(self.catalog, {}, [self.request, other], self.ids)
        self.assertEqual({"Children": ["PENDING_42", "PENDING_43"]}, report["npc_templates"]["PENDING"])
        self.assertNotIn("DONOR", report["npc_templates"])
        with self.assertRaisesRegex(ValueError, "distinct observed variants"):
            complete(self.catalog, {}, [self.request], self.ids)

    def test_explicit_extrapolation_and_unapproved_special_rules(self):
        self.assertEqual((5, [17], "nearest_band"), estimate([(17, 5), (19, 8)], 15, scale=True))
        self.assertEqual((2, [17, 19], "extrapolated"), estimate([(17, 5), (19, 8)], 15, scale=True, extrapolate=2))
        with self.assertRaisesRegex(ValueError, "Special encounter rules"):
            complete(self.catalog, {}, [self.request | {"combat_rules": {"Pets": {}}}], self.ids)
        with self.assertRaisesRegex(ValueError, "does not exist"):
            complete(self.catalog, {}, [self.request | {"approved_equipment": [[9, 9]]}], self.ids)

    def test_existing_blue_name_and_wire_proven_weapon_have_distinct_approval_paths(self):
        passive = self.request | {
            "approved_equipment": [], "noncombat_reason": "Captured blue-name flag", "observed_bands": [
                self.request["observed_bands"][0]
                | {"CharacterFlags": enum_values(STAT_ENUM.with_name("CharacterFlags.cs"))["HasBlueName"]},
            ],
        }
        report = complete(self.catalog, {}, [passive], self.ids)
        self.assertEqual([], report["npc_templates"]["PENDING"]["Templates"][0]["Equipment"])
        self.assertIn("noncombat_reason", report["provenance"]["PENDING"])
        verified = self.request | {
            "approved_equipment": [[9, 9]], "receiver_weapon": "WIRE", "equipment_reason": "Same actor's ordinary attack",
        }
        audit = {9: {
            "events": [{"event": "OnWear", "id": enum_values(FUNCTION_ENUM)["EquipMonsterWeapon"], "args": ["WIRE"]}],
            "expansion": [{"id": 90, "events": []}, {"id": 91, "events": []}],
        }}
        report = complete(self.catalog, {}, [verified], self.ids, {"WIRE": [90, 91]}, audit)
        self.assertEqual([90, 91], report["provenance"]["PENDING"]["weapon_template_ids"])
        with self.assertRaisesRegex(ValueError, "audit does not cover"):
            complete(self.catalog, {}, [verified], self.ids, {"WIRE": [90, 92]}, audit)
