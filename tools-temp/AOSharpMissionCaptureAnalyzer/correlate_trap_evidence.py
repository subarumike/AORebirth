"""Offline correlation of original mission trap observations and native evidence."""
from __future__ import annotations

from collections import Counter, deque
import csv
import hashlib
import json
from pathlib import Path

from trap_evidence_packets import decode

# This window bounds an offline temporal join. It is not a retail gameplay interval.
CORRELATION_WINDOW_MS = 2000
TRAP = 51008
CONTAINER = 51017
PLAYFIELD = 40016
MAIN_INVENTORY = 104
NANO_PROGRAM = 53019


def contained(path, root):
    resolved = path.resolve(strict=True)
    if not resolved.is_relative_to(root):
        raise ValueError("Capture input resolves outside its source root: " + str(path))
    return resolved


def read_source(path, root, sha, consume):
    path = contained(path, root)
    before = sha(path)
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = consume(csv.DictReader(stream))
    if sha(path) != before:
        raise ValueError("Capture source changed during correlation: " + str(path))
    return rows, {"path": path.relative_to(root).as_posix(), "sha256": before}


def context(row, integer):
    kind = integer(row.get("ObservedPlayfieldType"))
    instance = integer(row.get("ObservedPlayfieldInstance"))
    if row.get("ContextStatus") == "observed" and kind == PLAYFIELD and instance is not None and instance > 0:
        return (kind, instance, integer(row.get("ContextEpoch")))
    return None


def packet_rows(rows, integer, number):
    events = []
    counts = Counter()
    seen = set()
    for record, row in enumerate(rows, 1):
        counts["rows"] += 1
        if not row.get("RawHex"):
            counts["no_raw_bytes"] += 1
            continue
        try:
            wire = bytes.fromhex(row["RawHex"])
            packet = decode(wire, row.get("Direction") == "OUT")
        except ValueError as error:
            counts["malformed"] += 1
            events.append({"kind": "decode_error", "reason": str(error), "ref": {
                "record": record, "ordinal": integer(row.get("GlobalOrdinal")), "direction": row.get("Direction")}})
            continue
        if packet is None:
            continue
        scope = context(row, integer)
        ordinal = integer(row.get("GlobalOrdinal"))
        elapsed = number(row.get("ElapsedMilliseconds"))
        sequence = integer(row.get("Sequence"))
        fingerprint = hashlib.sha256(wire).hexdigest()
        delivery = ("sequence", sequence, row["CapturedUtc"]) if sequence is not None and row.get("CapturedUtc") else ("ordinal", ordinal)
        duplicate = (scope, row.get("Direction"), delivery, fingerprint)
        if duplicate in seen:
            counts["duplicate_records"] += 1
            continue
        if delivery[-1] is not None:
            seen.add(duplicate)
        model = integer(row.get("ObservedModelType")), integer(row.get("ObservedModelInstance"))
        ref = {"record": record, "ordinal": ordinal, "utc": row.get("CapturedUtc"), "elapsed_ms": elapsed,
               "sequence": sequence, "scope": scope, "model": model if scope is not None and all(model) else None,
               "direction": row.get("Direction"), "sha256": fingerprint}
        events.append(packet | {"ref": ref})
        counts[packet["kind"]] += 1
        if packet["kind"] in {"action", "character", "generic"}:
            counts[packet["kind"] + "_" + str(packet["action"])] += 1
    return events, dict(counts)


def known_spawn(observed, event, identity):
    scope = event["ref"]["scope"]
    by_playfield = observed.get((scope, identity), {})
    if scope is not None:
        # Entry FullUpdates can precede the recorder's first observed context.
        # The wire playfield and full object identity still have to match.
        return by_playfield.get(scope[1]) or observed.get((None, identity), {}).get(scope[1])
    if len(by_playfield) == 1:
        return next(iter(by_playfield.values()))
    return None


def within(previous, current):
    left, right = previous["ref"], current["ref"]
    return (left["scope"] == right["scope"] and left["elapsed_ms"] is not None and right["elapsed_ms"] is not None
            and 0 <= right["elapsed_ms"] - left["elapsed_ms"] <= CORRELATION_WINDOW_MS)


def role_sample(rows, requests, integer, number):
    best = {}
    for index, row in enumerate(rows, 1):
        scope = context(row, integer)
        iid = (integer(row.get("IdentityType")), integer(row.get("IdentityInstance")))
        samples = requests.get((scope, iid))
        if scope is None or not samples:
            continue
        stamp = number(row.get("ElapsedMilliseconds"))
        position = tuple(number(row.get("Position" + axis)) for axis in "XYZ")
        if stamp is None:
            continue
        for trigger_record, tick in samples:
            key = (trigger_record, iid)
            offset = stamp - tick
            existing = best.get(key)
            if abs(offset) > CORRELATION_WINDOW_MS or existing is not None and abs(offset) >= abs(existing["offset_ms"]):
                continue
            best[key] = {"memory_record": index, "utc": row.get("CapturedUtc"), "offset_ms": offset,
                         "category": row.get("Category"), "position": position if None not in position else None}
    return best


def correlate_session(events):
    states = {}
    state_changes = []
    recent = deque()
    last_activation = {}
    activations = []
    interactions = []
    durations = []
    requested_samples = {}
    for event in events:
        kind = event["kind"]
        ref = event["ref"]
        if kind in {"chest", "trap", "mine"}:
            by_playfield = states.setdefault((ref["scope"], event["identity"]), {})
            before = by_playfield.get(event["playfield"])
            if before is None or any(event[field] != before[field] for field in ("parent", "flags", "stats")):
                state_changes.append(event)
                by_playfield[event["playfield"]] = event
        if kind == "decode_error":
            continue
        now = ref["elapsed_ms"]
        if now is not None:
            while recent and recent[0]["ref"]["elapsed_ms"] < now - CORRELATION_WINDOW_MS:
                recent.popleft()

        if kind in {"generic", "action", "character", "disarmed"}:
            if kind == "generic":
                target = event["targets"][-1] if event["targets"] else None
            elif kind == "character":
                target = event["target"] if event["action"] == 190 else None
            else:
                target = event["identity"]
            attached = known_spawn(states, event, target)
            if target is not None and (attached is not None or target[0] in (TRAP, CONTAINER)):
                entry = {"packet": event, "spawn": attached["ref"] if attached is not None else None}
                if kind == "generic" and event["action"] == 5 and len(event["targets"]) == 2:
                    source = event["targets"][0]
                    actor = event["user"]
                    entry["tool_candidates"] = [
                        {"ref": earlier["ref"], "slots": slots}
                        for earlier in recent
                        if earlier["kind"] == "inventory" and earlier["identity"] == actor and within(earlier, event)
                        and (slots := [slot for slot in earlier["tool_slots"]
                            if source == slot["identity"] or source == (MAIN_INVENTORY, slot["slot"])
                            and earlier["owner"] == (0, 0)])
                    ]
                if kind == "action" and event["action"] in (0x65, 0x73):
                    entry["matching_requests"] = [earlier["ref"] for earlier in recent
                        if earlier["kind"] == "generic" and earlier["action"] == 5
                        and earlier["targets"][-1:] == [event["identity"]]
                        and earlier["user"] == event["target"] and within(earlier, event)]
                interactions.append(entry)

        if kind == "action" and event["action"] == 109 and event["identity"][0] == TRAP:
            spawn = known_spawn(states, event, event["identity"])
            if spawn is not None:
                trap, actor = event["identity"], event["target"]
                previous = last_activation.get((ref["scope"], trap), 0)
                effects = [earlier for earlier in recent if earlier["kind"] in ("cast", "damage")
                           and earlier["source"] == trap and within(earlier, event)
                           and earlier["ref"]["record"] > previous
                           and (earlier["kind"] == "damage" or earlier["target"] == actor)]
                uses = [earlier for earlier in recent if earlier["kind"] == "generic"
                        and earlier["user"] == actor and earlier["targets"][-1:] == [spawn["parent"]]
                        and within(earlier, event) and earlier["ref"]["record"] > previous]
                evidence = {"trigger": event, "spawn": spawn, "parent_spawn": known_spawn(states, event, spawn["parent"]),
                            "context_match": ("unique_playfield_for_session_identity" if ref["scope"] is None
                                else "wire_playfield_and_full_identity" if spawn["ref"]["scope"] is None
                                else "recorded_playfield_epoch"),
                            "interactions": uses, "effects_before": effects, "nano_durations": []}
                activations.append(evidence)
                last_activation[(ref["scope"], trap)] = ref["record"]
                if ref["scope"] is not None and now is not None:
                    recipients = {actor, spawn["parent"]}
                    recipients.update(effect["identity"] for effect in effects if effect["kind"] == "damage")
                    for identity in recipients - {(0, 0)}:
                        requested_samples.setdefault((ref["scope"], identity), []).append((ref["record"], now))

        if kind == "character" and event["action"] == 98:
            durations.append(event)
        if now is not None and kind in {"generic", "damage", "cast", "inventory"}:
            recent.append(event)

    for activation in activations:
        trigger = activation["trigger"]
        nanos = {(NANO_PROGRAM, packet["nano"]) for packet in activation["effects_before"] if packet["kind"] == "cast"}
        activation["nano_durations"] = [packet for packet in durations if packet["identity"] == trigger["target"]
            and packet["target"] in nanos and packet["parameter1"] == trigger["identity"][1]
            and packet["ref"]["record"] > trigger["ref"]["record"] and within(trigger, packet)]
    return state_changes, interactions, activations, requested_samples


def mission_at(missions, spawn, ref):
    utc = ref["utc"]
    if not utc:
        return None
    evidence = []
    for accepted in missions["accepted_offers"]:
        for placement in accepted.get("dungeon_models", []):
            if tuple(placement["playfield"]) != (PLAYFIELD, spawn["playfield"]):
                continue
            model = ref.get("model")
            scope = ref.get("scope")
            if model is not None:
                matches = (scope is not None and scope[:2] == tuple(placement["playfield"])
                           and model == tuple(placement["model"]) and accepted["journal_utc"] <= utc)
                bridge = "recorded_dungeon_model_and_playfield"
            else:
                matches = placement["first_snapshot_utc"] <= utc <= placement["last_snapshot_utc"]
                bridge = "exact_wire_playfield_within_observed_dungeon_interval"
            if matches:
                evidence.append({"accepted_quest": accepted["accepted_quest"], "offer": accepted["offer"],
                                 "quality": accepted["wire_quest_info_quality"], "sliders": accepted.get("sliders"),
                                 "dungeon": placement, "bridge": bridge})
    return evidence[0] if len(evidence) == 1 else None


def native_rows(paths, sha):
    result = []
    for path in paths:
        path = Path(path).resolve(strict=True)
        before = sha(path)
        source = json.loads(path.read_text(encoding="utf-8-sig"))
        rows = source.get("MechanicsMatrix", source.get("transitions"))
        if not isinstance(rows, list) or not all(isinstance(row, dict) for row in rows):
            raise ValueError("Expected a retained native mechanics/transition export: " + str(path))
        if sha(path) != before:
            raise ValueError("Native export changed during correlation: " + str(path))
        result.append({"path": str(path), "sha256": before, "claims": rows})
    return result


def read_trap_evidence(captures, work, native, *, sha, integer, number, dump):
    from trap_mission_context import read_mission_context

    root = Path(captures).resolve(strict=True)
    work = Path(work).resolve()
    output = work / "trap-evidence.json"
    if work.is_relative_to(root) or any(Path(path).resolve() == output for path in native):
        raise ValueError("Derived evidence requires a separate output directory")
    paths = sorted(root.rglob("raw-packets.csv"))
    if not paths:
        raise ValueError("No completed packet recordings found")
    sessions = []
    totals = Counter()
    native_evidence = native_rows(native, sha)
    for path in paths:
        folder = path.parent
        (events, counts), raw = read_source(path, root, sha, lambda rows: packet_rows(rows, integer, number))
        changes, interactions, activations, requests = correlate_session(events)
        sources = [raw]
        memory = folder / "memory-dynels.csv"
        if memory.is_file() and requests:
            samples, source = read_source(memory, root, sha, lambda rows: role_sample(rows, requests, integer, number))
            sources.append(source)
            for activation in activations:
                record = activation["trigger"]["ref"]["record"]
                activation["memory_samples"] = [{"identity": iid, **fields}
                    for (reference, iid), fields in samples.items() if reference == record]
        sources_to_check = [contained(folder / name, root) for name in ("mission-rolls.csv", "memory-missions.csv")
                            if (folder / name).is_file()]
        auxiliary = {source: sha(source) for source in sources_to_check}
        missions = read_mission_context(folder)
        for source, before in auxiliary.items():
            if sha(source) != before:
                raise ValueError("Mission context changed during correlation: " + str(source))
            sources.append({"path": source.relative_to(root).as_posix(), "sha256": before})
        if sha(path) != raw["sha256"]:
            raise ValueError("Capture changed before evidence publication: " + str(path))
        for observation in changes:
            observation["mission"] = mission_at(missions, observation, observation["ref"])
        for activation in activations:
            activation["mission"] = mission_at(missions, activation["spawn"], activation["trigger"]["ref"])
        joined = {"exact_triggers": len(activations), "distinct_spawn_states": len(changes),
                  "accepted_offers": sum(offer.get("status") == "exact_accept_to_offer" for offer in missions["accepted_offers"]),
                  "mission_scoped_states": sum(state["mission"] is not None for state in changes),
                  "mission_scoped_triggers": sum(activation["mission"] is not None for activation in activations)}
        totals.update(counts)
        totals.update(joined)
        sessions.append({"session": folder.relative_to(root).as_posix(), "sources": sources,
                         "counts": counts | joined, "states": changes, "interactions": interactions,
                         "activations": activations, "mission_context": missions,
                         "decode_errors": [event["ref"] | {"reason": event["reason"]}
                                           for event in events if event["kind"] == "decode_error"]})
    summary = {"sessions": len(sessions), "counts": dict(totals), "native_exports": len(native_evidence)}
    dump(output, {"schema": "aorebirth-offline-trap-evidence/1", "original_root": str(root),
                 "summary": summary, "native_evidence": native_evidence, "sessions": sessions})
    return summary
