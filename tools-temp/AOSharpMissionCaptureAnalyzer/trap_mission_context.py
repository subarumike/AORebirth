"""Correlate retained retail rolls, accepted assignments and observed dungeon models.

This offline decoder never estimates mission quality from a reward or trap stat,
and never treats a client's visible objects as a generation census.
"""
from __future__ import annotations

import csv
from dataclasses import dataclass
from pathlib import Path
import struct

QUEST_ALTERNATIVE = 0x5C436609
CREATE_QUEST = 0x291F361B
QUEST_FULL_UPDATE = 0x465A4061
QUEST = 56003
MISSION_KEY = 51053
MISSION_TERMINAL = 56001
INSTANCE_PLAYFIELD_MODEL = 51103
SLIDERS = (
    "difficulty", "good_bad", "order_chaos", "open_hidden", "physical_mystical",
    "head_on_stealth", "credits_xp",
)
FRAME_HEADER = 16
BODY_START = 29
ROLL_HEADER = struct.Struct(">B7BIBIIB")
IDENTITY = struct.Struct(">2I")


@dataclass(frozen=True)
class Frame:
    ordinal: int
    actor: tuple[int, int]
    body: bytes
    direction: str
    captured_utc: str


@dataclass(frozen=True)
class QuestFields:
    identity: tuple[int, int]
    # The offered QuestInfo field is named Quality. The accepted update calls
    # its counterpart Unknown14. Echo matching corroborates the recorded value.
    quality: int
    quality_offset: int
    signature: tuple
    keys: tuple[tuple[int, int], ...]


class Reader:
    def __init__(self, raw: bytes, offset: int = 0):
        self.raw = raw
        self.offset = offset

    def take(self, size: int) -> bytes:
        end = self.offset + size
        if size < 0 or end > len(self.raw):
            raise ValueError("field crosses frame boundary")
        data = self.raw[self.offset:end]
        self.offset = end
        return data

    def u32(self) -> int:
        return int.from_bytes(self.take(4), "big")

    def cstring(self) -> bytes:
        return self.take(self.raw.index(0, self.offset) - self.offset + 1)[:-1]

    def string(self) -> bytes:
        return self.take(self.u32()).removesuffix(b"\0")

    def count(self, scaled: bool = True) -> int:
        count = self.u32()
        if scaled:
            if count < 1009 or count % 1009:
                raise ValueError("noncanonical scaled array count")
            count = count // 1009 - 1
        if count > len(self.raw) - self.offset:
            raise ValueError("array count crosses frame boundary")
        return count

    def array(self, size: int, scaled: bool = True) -> bytes:
        return self.take(self.count(scaled) * size)


def _read_quest(reader: Reader, accepted: bool = False) -> QuestFields:
    """Retained version-15 QuestInfo and QuestFullUpdate entry grammars."""
    identity = IDENTITY.unpack(reader.take(8))
    version = reader.u32()
    if identity[0] != QUEST or version != 15:
        raise ValueError("unsupported quest entry identity/version")
    reader.take(12)
    title = reader.cstring()
    description = reader.string()
    terminal = reader.take(8)
    reward_descriptor, cash, _, xp = struct.unpack(">4I", reader.take(16))
    if accepted:
        reader.take(8)
    else:
        reader.array(8)
        reader.array(8)
    rewards = reader.array(16)
    reader.take(16)
    quality_offset = BODY_START + reader.offset
    quality = reader.u32()
    reader.take(24)
    icon = reader.u32()
    reader.take(8)
    reader.array(136)  # QuestActionList / QuestActionInfo
    reader.array(8)
    reader.array(4, scaled=False)
    reader.array(4, scaled=False)
    for _ in range(reader.count(scaled=False)):
        reader.take(8)
        if accepted:
            reader.cstring()
        else:
            reader.string()
    reader.take(4)
    reader.array(8)
    reader.take(24)
    bindings = reader.array(12, scaled=False)
    keys = tuple((kind, instance) for kind, instance, _ in struct.iter_unpack(">3I", bindings)
                 if kind == MISSION_KEY)
    reader.take(4)
    reader.array(8)
    if not accepted:
        reader.take(1)
    signature = (title, description, terminal, reward_descriptor, cash, xp, rewards, quality, icon)
    return QuestFields(identity, quality, quality_offset, signature, keys)


def _roll(frame: Frame) -> tuple[tuple[int, int], dict[str, int], tuple[QuestFields, ...]]:
    version, *header = ROLL_HEADER.unpack_from(frame.body)
    terminal = tuple(header[-3:-1])
    if version != 4 or terminal[0] != MISSION_TERMINAL:
        raise ValueError("unsupported roll version or terminal type")
    sliders = dict(zip(SLIDERS, header[:7]))
    reader = Reader(frame.body, ROLL_HEADER.size)
    offers = tuple(_read_quest(reader) for _ in range(header[-1]))
    if reader.offset != len(frame.body) or (frame.direction == "OUT" and offers):
        raise ValueError("unsupported roll extent")
    return terminal, sliders, offers


def _quest_full_update(frame: Frame) -> tuple[QuestFields, ...]:
    reader = Reader(frame.body)
    quests = tuple(_read_quest(reader, accepted=True) for _ in range(reader.count()))
    reader.take(1)  # retained QuestFullUpdate trailer follows the entire array
    if reader.offset != len(frame.body):
        raise ValueError("unsupported journal extent")
    return quests


def _frame(row: dict[str, str], key: int) -> Frame:
    raw = bytes.fromhex(row["RawHex"])
    declared = int.from_bytes(raw[6:8], "big")
    direction = row["Direction"]
    if (len(raw) < BODY_START or raw[FRAME_HEADER:FRAME_HEADER + 4] != key.to_bytes(4, "big")
            or raw[28] > 1 or direction not in {"IN", "OUT"}
            or not (declared == len(raw) or direction == "OUT" and declared == 0)):
        raise ValueError("noncanonical frame")
    return Frame(int(row["GlobalOrdinal"]), IDENTITY.unpack_from(raw, FRAME_HEADER + 4),
                 raw[BODY_START:], direction, row["CapturedUtc"])


def _memory_contexts(folder: Path) -> dict[tuple[int, int], list[dict]]:
    result = {}
    source = folder / "memory-missions.csv"
    if not source.is_file():
        return result
    with source.open(newline="", encoding="utf-8-sig") as stream:
        for row in csv.DictReader(stream):
            if row.get("ContextStatus") != "observed" or row.get("ObservationSource") != "Mission.List":
                continue
            try:
                quest = (int(row["QuestType"]), int(row["QuestInstance"]) & 0xFFFFFFFF)
                expected = (int(row["ObservedQuestPlayfieldType"]), int(row["ObservedQuestPlayfieldInstance"]) & 0xFFFFFFFF)
                model = (int(row["ObservedModelType"]), int(row["ObservedModelInstance"]) & 0xFFFFFFFF)
                field = (int(row["ObservedPlayfieldType"]), int(row["ObservedPlayfieldInstance"]) & 0xFFFFFFFF)
                when = row["CapturedUtc"]
            except (KeyError, TypeError, ValueError):
                continue
            if quest[0] == QUEST and model == expected and model[0] == INSTANCE_PLAYFIELD_MODEL and all(field):
                result.setdefault(quest, []).append({"model": model, "playfield": field, "captured_utc": when})
    return result


def _joined_contexts(entries: list[dict], assigned_utc: str) -> list[dict]:
    by_field = {}
    for entry in entries:
        if entry["captured_utc"] < assigned_utc:
            continue
        key = entry["model"], entry["playfield"]
        stamp = entry["captured_utc"]
        group = by_field.setdefault(key, {
            "model": entry["model"], "playfield": entry["playfield"],
            "first_snapshot_utc": stamp, "last_snapshot_utc": stamp, "snapshots": set(),
        })
        group["first_snapshot_utc"] = min(group["first_snapshot_utc"], stamp)
        group["last_snapshot_utc"] = max(group["last_snapshot_utc"], stamp)
        group["snapshots"].add(stamp)
    return [dict(group, snapshots=len(group["snapshots"])) for group in by_field.values()]


def _telemetry(folder: Path) -> list[dict]:
    source = folder / "mission-rolls.csv"
    if not source.is_file():
        return []
    fields = ("CapturedUtc", "PacketOrdinal", "Phase", "CharacterLevel", "DifficultyPosition",
              "ExpectedMissionQL", "ExpectedMissionQLStatus", "ServerMissionQL", "ServerMissionQLStatus")
    with source.open(newline="", encoding="utf-8-sig") as stream:
        return [{field: row.get(field) for field in fields} for row in csv.DictReader(stream)]


def read_mission_context(folder: Path) -> dict:
    """Return exact typed joins and explicit unsupported or ambiguous cases."""
    telemetry = _telemetry(folder)
    contexts = _memory_contexts(folder)
    accepted = []
    malformed = {}
    raw = folder / "raw-packets.csv"
    if not raw.is_file():
        return {"telemetry": telemetry, "accepted_offers": accepted, "unsupported_wire_frames": malformed}

    pending = {}
    offered = {}
    active = {}
    assignments = []
    attempts = {}
    with raw.open(newline="", encoding="utf-8-sig") as stream:
        for row in csv.DictReader(stream):
            value = row.get("N3TypeValue")
            if value not in {str(QUEST_ALTERNATIVE), str(CREATE_QUEST), str(QUEST_FULL_UPDATE)}:
                continue
            key = int(value)
            try:
                frame = _frame(row, key)
                if key == QUEST_ALTERNATIVE:
                    terminal, sliders, offers = _roll(frame)
                    roll_key = (frame.actor, terminal)
                    if frame.direction == "OUT":
                        pending.setdefault(roll_key, []).append((frame.ordinal, sliders))
                        continue
                    requests = pending.pop(roll_key, [])
                    for quest in offers:
                        source = (frame, quest, terminal, requests)
                        offered.setdefault((frame.actor, quest.identity), {}).setdefault(frame.body, source)
                elif key == CREATE_QUEST and frame.direction == "OUT":
                    offered_identity = IDENTITY.unpack(frame.body)
                    if offered_identity[0] != QUEST:
                        continue
                    actor_offer = (frame.actor, offered_identity)
                    if actor_offer in attempts:
                        attempts[actor_offer]["accept_request_ordinals"].append(frame.ordinal)
                        continue
                    matches = offered.get(actor_offer, {})
                    evidence = {"offer": offered_identity, "accept_ordinal": frame.ordinal,
                                "accept_utc": frame.captured_utc, "accept_request_ordinals": [frame.ordinal]}
                    attempts[actor_offer] = evidence
                    if len(matches) != 1:
                        evidence["status"] = "offer_not_observed" if not matches else "ambiguous_offer"
                        accepted.append(evidence)
                        active.pop(frame.actor, None)
                        continue
                    response, quest, terminal, requests = next(iter(matches.values()))
                    evidence.update(status="exact_accept_to_offer", offer_ordinal=response.ordinal,
                                    offer_utc=response.captured_utc, terminal=terminal,
                                    wire_quest_info_quality=quest.quality, quality_offset=quest.quality_offset,
                                    roll_status=("exact_actor_terminal" if len(requests) == 1
                                                 else "missing_request" if not requests else "ambiguous_requests"))
                    if len(requests) == 1:
                        evidence["roll_request_ordinal"], evidence["sliders"] = requests[0]
                    accepted.append(evidence)
                    assignment = (quest, evidence, {})
                    assignments.append(assignment)
                    active[frame.actor] = assignment
                elif key == QUEST_FULL_UPDATE and frame.direction == "IN":
                    quests = _quest_full_update(frame)
                    if frame.actor in active:
                        offer, _, candidates = active[frame.actor]
                        for quest in quests:
                            if quest.signature == offer.signature:
                                candidates.setdefault(quest.identity, (frame, quest))
            except (KeyError, TypeError, ValueError, struct.error):
                key_hex = f"{key:08x}"
                malformed[key_hex] = malformed.get(key_hex, 0) + 1

    # Preserve each acceptance even when the chosen actor later rolls again.
    for _, evidence, candidates in assignments:
        if len(candidates) != 1:
            evidence["journal_status"] = "ambiguous_echo" if candidates else "echo_not_observed"
            continue
        frame, quest = next(iter(candidates.values()))
        evidence.update(journal_status="exact_quest_signature_echo", accepted_quest=quest.identity,
                        journal_ordinal=frame.ordinal, journal_utc=frame.captured_utc,
                        mission_keys=quest.keys)
        evidence["dungeon_models"] = _joined_contexts(contexts.get(quest.identity, []), frame.captured_utc)
    return {"telemetry": telemetry, "accepted_offers": accepted, "unsupported_wire_frames": malformed}
