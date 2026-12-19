"""Fast checks for the offline auditor's route and counting contracts."""

import unittest

import effect_conformance_census as coverage


class EffectConformanceCensusTests(unittest.TestCase):
    def test_handler_label_is_not_evidence_that_an_event_runs(self):
        direct = {53026}
        grade = {53026: "PARTIAL"}
        on_use, _ = coverage.appraisal(53026, "Set", 0, 0, coverage.dat.ITEM, set(), direct, grade, None)
        on_wear, _ = coverage.appraisal(53026, "Set", 14, 0, coverage.dat.ITEM, set(), direct, grade, None)
        self.assertEqual(on_use, coverage.PASSED)
        self.assertEqual(on_wear, coverage.IGNORED)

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
