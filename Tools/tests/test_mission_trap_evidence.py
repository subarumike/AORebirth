"""Tests for the offline trap correlation joins. Fixture packets are synthetic wire controls."""
from pathlib import Path
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools-temp" / "AOSharpMissionCaptureAnalyzer"))

from correlate_trap_evidence import correlate_session, mission_at, packet_rows, read_trap_evidence
from recover_chest_loot import dump, integer, number, sha
from trap_evidence_packets import decode


TRAP = (51008, 25)
CHEST = (51017, 50)
ACTOR = (50000, 100)
SECOND = (50000, 200)
FIELD = (40016, 123000, 1)


def frame(key, identity, payload, outbound_zero=False):
    raw = bytearray(16)
    raw[2:4] = b"\x00\x0a"
    raw.extend(struct.pack(">IiiB", key, *identity, 0))
    raw.extend(payload)
    if not outbound_zero:
        struct.pack_into(">H", raw, 6, len(raw))
    return bytes(raw)


def event(kind, record, scope=FIELD, **fields):
    return {"kind": kind, "ref": {"ordinal": record, "record": record, "elapsed_ms": record * 10,
                                  "utc": None, "scope": scope, "direction": "IN"}, **fields}


def placed_trap(record, *, scope=FIELD, flags=2, playfield=FIELD[1]):
    return event("trap", record, scope, identity=TRAP, parent=CHEST, playfield=playfield, flags=flags, stats={})


class TrapEvidenceTests(unittest.TestCase):
    def test_full_update_and_empty_disarmed_extent(self):
        # Parented common FullUpdate, one unsigned stat, and the original 25-byte trap tail.
        prefix = struct.pack(">4i10x3i", 11, *CHEST, FIELD[1], 2018, 0, 12345)
        payload = prefix + struct.pack(">2i", 0, 2) + bytes(20) + bytes((2,))
        trap = decode(frame(0x59313928, TRAP, payload), False)
        self.assertEqual((trap["identity"], trap["parent"], trap["playfield"]), (TRAP, CHEST, FIELD[1]))
        self.assertEqual(trap["stats"], {0: 12345})
        self.assertEqual(trap["flags"], 2)
        self.assertEqual(decode(frame(0x2A253F5F, TRAP, b""), False)["kind"], "disarmed")
        with self.assertRaises(ValueError):
            decode(frame(0x2A253F5F, TRAP, b"\x00"), False)

    def test_captured_generic_request_size_exception_and_exact_targets(self):
        payload = struct.pack(">4i2i4i", 0, 0, 5, 0, *ACTOR, 104, 31, *TRAP)
        raw = frame(0x52526858, ACTOR, payload, outbound_zero=True)
        packet = decode(raw, True)
        self.assertEqual(packet["targets"], [(104, 31), TRAP])
        self.assertTrue(packet["outgoing_zero_size"])
        with self.assertRaises(ValueError):
            decode(raw, False)

    def test_repeated_delivery_and_world_scope(self):
        raw = frame(0x2049527C, TRAP, struct.pack(">4i", 1, 109, *ACTOR)).hex()
        first = {"RawHex": raw, "Direction": "IN", "GlobalOrdinal": "6", "Sequence": "8",
                 "CapturedUtc": "2026-10-01T00:00:00Z", "ElapsedMilliseconds": "60",
                 "ContextStatus": "observed", "ObservedPlayfieldType": str(FIELD[0]),
                 "ObservedPlayfieldInstance": str(FIELD[1]), "ContextEpoch": "1"}
        events, counts = packet_rows([first, first | {"GlobalOrdinal": "7"}, first | {"ContextEpoch": "2"}], integer, number)
        self.assertEqual(counts["duplicate_records"], 1)
        self.assertEqual(counts["action_109"], 2)
        self.assertNotEqual(events[0]["ref"]["scope"], events[1]["ref"]["scope"])

    def test_correlates_effects_only_for_exact_source_actor_world_and_window(self):
        other_scope = (FIELD[0], FIELD[1], 2)
        events = [placed_trap(1), placed_trap(2), placed_trap(3, flags=0),
                  event("damage", 4, other_scope, source=TRAP, identity=ACTOR),
                  event("damage", 5, source=TRAP, identity=SECOND),
                  event("cast", 6, source=TRAP, target=SECOND, nano=99),
                  event("cast", 7, source=TRAP, target=ACTOR, nano=99),
                  event("action", 8, identity=TRAP, target=ACTOR, action=109),
                  event("character", 9, identity=ACTOR, target=(53019, 99), parameter1=TRAP[1], action=98)]
        changes, _, active, samples = correlate_session(events)
        self.assertEqual([item["flags"] for item in changes], [2, 0])
        self.assertEqual([item["ref"]["record"] for item in active[0]["effects_before"]], [5, 7])
        self.assertEqual(active[0]["nano_durations"], [events[-1]])
        self.assertIn((FIELD, SECOND), samples)
        self.assertNotIn((other_scope, ACTOR), samples)

    def test_entry_update_without_recorder_context_uses_exact_wire_playfield(self):
        trigger = event("action", 3, identity=TRAP, target=ACTOR, action=109)
        known = placed_trap(1, scope=None)
        wrong = placed_trap(2, scope=None, playfield=FIELD[1] + 1)
        self.assertEqual(correlate_session([wrong, trigger])[2], [])
        activation, = correlate_session([known, wrong, trigger])[2]
        self.assertEqual(activation["spawn"], known)
        self.assertEqual(activation["context_match"], "wire_playfield_and_full_identity")

    def test_ambiguous_historical_identity_is_not_joined_across_playfields(self):
        events = [placed_trap(1, scope=None), placed_trap(2, scope=None, playfield=FIELD[1] + 1),
                  event("action", 3, None, identity=TRAP, target=ACTOR, action=109)]
        self.assertEqual(correlate_session(events)[2], [])

    def test_mission_context_requires_unique_exact_playfield_and_observed_interval(self):
        dungeon = {"playfield": FIELD[:2], "first_snapshot_utc": "2026-10-01T00:02:00Z",
                   "last_snapshot_utc": "2026-10-01T00:03:00Z"}
        accepted = {"accepted_quest": (56003, 2), "offer": (56003, 1),
                    "wire_quest_info_quality": 25, "dungeon_models": [dungeon]}
        scope = {"accepted_offers": [accepted]}
        spawn = placed_trap(1)
        self.assertIsNone(mission_at(scope, spawn, {"utc": "2026-10-01T00:01:59Z"}))
        stamp = {"utc": "2026-10-01T00:02:59Z"}
        self.assertEqual(mission_at(scope, spawn, stamp)["quality"], 25)
        self.assertIsNone(mission_at({"accepted_offers": [accepted, accepted]}, spawn, stamp))

    def test_rejects_outputs_inside_capture_sources(self):
        with tempfile.TemporaryDirectory() as directory:
            capture = Path(directory)
            with self.assertRaisesRegex(ValueError, "separate output"):
                read_trap_evidence(capture, capture / "derived", [], sha=sha, integer=integer, number=number, dump=dump)


if __name__ == "__main__":
    unittest.main()
