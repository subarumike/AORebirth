"""Fast checks for the offline auditor's route and counting contracts."""

import unittest

import effect_conformance_census as coverage


class EffectConformanceCensusTests(unittest.TestCase):
    def test_combat_scope_distinguishes_ranges_percentages_and_unresolved_controls(self):
        self.assertEqual(12, len(coverage.COMBAT_SCOPE))
        self.assertEqual("health-relative", coverage.combat_role(53185, [27, 0xfffffff5, 0, 0, 200]))
        self.assertEqual("nano-fixed", coverage.combat_role(53002, [214, 50, 50, 0]))
        self.assertEqual("health-range", coverage.combat_role(53073, [27, -40, -141, 93, 3]))
        self.assertEqual("open", coverage.combat_role(53230, []))
        self.assertEqual("control", coverage.combat_role(53121, []))
        self.assertIsNone(coverage.combat_role(53051, [1]))

    def test_child_reference_is_independent_of_chance_or_line(self):
        self.assertEqual(("launch", 123, 25), coverage.child_operands(53089, [123, 25]))
        self.assertEqual(("defensive", 100, 267590), coverage.child_operands(53224, [267590, 100]))
        self.assertEqual(("slot child", 123, None), coverage.child_operands(53110, [553, 123]))
        self.assertEqual(("strain resistance", None, 50), coverage.child_operands(53162, [147, 50]))
        self.assertIsNone(coverage.child_operands(53110, [27, 100]))

    def test_pairs_are_neither_executable_nor_route_gaps(self):
        for event in (10, 0, 14):
            status, _ = coverage.appraisal(53028, "AddSkill", event, 0, coverage.dat.ITEM, set(), set(), {}, None)
            self.assertEqual(coverage.METADATA, status)
            self.assertNotIn(status, coverage.GAPS)

    def test_special_and_feedback_routes_need_their_owner(self):
        for kind, expected in ((coverage.dat.ITEM, coverage.IGNORED), (coverage.dat.NANO, coverage.PARTIAL)):
            status, _ = coverage.appraisal(53182, "AddAction", 0, 0, kind, set(), set(), {}, None)
            self.assertEqual(expected, status)
        for event in (7, 14, 28):
            status, _ = coverage.appraisal(53044, "SystemText", event, 0, coverage.dat.NANO if event == 28
                                           else coverage.dat.ITEM, set(), {53044}, {}, None)
            self.assertEqual(coverage.PARTIAL, status)

    def test_handler_label_is_not_evidence_that_an_event_runs(self):
        direct = {53026}
        grade = {53026: "PARTIAL"}
        on_use, _ = coverage.appraisal(53026, "Set", 0, 0, coverage.dat.ITEM, set(), direct, grade, None)
        on_wear, _ = coverage.appraisal(53026, "Set", 14, 0, coverage.dat.ITEM, set(), direct, grade, None)
        self.assertEqual(on_use, coverage.PASSED)
        self.assertEqual(on_wear, coverage.PARTIAL)
        on_cancel, _ = coverage.appraisal(53026, "Set", 28, 0, coverage.dat.NANO, set(), direct, grade, None)
        self.assertEqual(on_cancel, coverage.PARTIAL)
        on_init, _ = coverage.appraisal(53026, "Set", 10, 0, coverage.dat.ITEM, set(), direct, grade, None)
        self.assertEqual(on_init, coverage.IGNORED)

    def test_controlled_field_evaluations_do_not_count_as_live_tower_deployment(self):
        for event in (24, 25, 26):
            status, reason = coverage.appraisal(53045, "Modify", event, 0, coverage.dat.ITEM, set(), set(), {}, None)
            self.assertEqual(coverage.IGNORED, status)
            self.assertIn("placement", reason)
        for event in (16, 23):
            status, _ = coverage.appraisal(53110, "ChangeVariable", event, 0, coverage.dat.ITEM, set(), set(), {}, None)
            self.assertEqual(coverage.IGNORED, status)

    def test_missing_state_and_known_state_are_separately_classified(self):
        for match, classification in ((False, coverage.MISSING), (True, coverage.PARTIAL)):
            with self.subTest(match=match):
                status, _ = coverage.appraisal(53044, "SystemText", -1, 1, 1000015, set(), {53044},
                                               {53044: "PARTIAL"}, match)
                self.assertEqual(status, classification)

    def test_band_grouping_preserves_source_item_and_noncontiguous_levels(self):
        raw = [("npc-upload-candidate", "ABCD", 12, "Witness", 42),
               ("npc-upload-candidate", "ABCD", 10, "Witness", 42),
               ("npc-upload-candidate", "ABCD", 10, "Witness", 43), ("monster-weapon", "ABCD")]
        self.assertEqual(coverage.binding_groups(raw), [
            ("monster-weapon", "ABCD"), ("npc-upload-candidate", "ABCD", [10, 12], "Witness", 42),
            ("npc-upload-candidate", "ABCD", [10], "Witness", 43)])


if __name__ == "__main__":
    unittest.main()
