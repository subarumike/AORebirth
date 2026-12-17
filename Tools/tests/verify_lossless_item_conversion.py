"""Offline AOR-CONFORMANCE-001 comparison. Run with python -B and msgpack.

--evidence-root supplies the read-only evidence checkout. --baseline and
--candidate are items.dat files. Supply --repeat for an independent generation
under the same inputs. Output is one JSON object. No server or DB.
"""
import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path
import re
import struct
import sys
import threading
import zlib

try:
    import msgpack
except ImportError:
    from pip._vendor import msgpack


ROOT = Path(__file__).resolve().parents[2]
BASELINE = "f470fa9d8683f95e6642f0115d0a8641eee1ab92e8d6acac5412e2afe8604ebe"
ITEM, NANO = 1000020, 1040005
OWNERS = {81797, 160646, *range(205407, 205411), *range(209562, 209568), 213967, 213968}
DOOR = 53137


def check(condition, message):
    if not condition:
        raise ValueError(message)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def checked_files(folder, names):
    files = json.loads((folder / "manifest.json").read_bytes())["files"]
    for name in names:
        path = folder / name
        check(path.stat().st_size == files[name]["bytes"] and digest(path) == files[name]["sha256"],
              f"evidence integrity failure {name}")


def inflate(data, limit):
    stream = zlib.decompressobj()
    body = stream.decompress(data, limit + 1)
    check(len(body) <= limit and stream.eof and not stream.unused_data, "invalid zlib stream")
    return body


def originals(folder):
    # The archive uses resource order. items.dat is sorted by unique instance.
    with (folder / "index.jsonl").open("rb") as stream:
        index = list(map(json.loads, stream))
    end = 0
    for _, _, offset, size, plain, *_ in index:
        check(offset == end and 0 < size <= 16 << 20 and 0 < plain <= 16 << 20, "archive bounds")
        end += size
    check(end == (folder / "definitions.bin").stat().st_size, "unindexed bytes")
    previous = -1
    with (folder / "definitions.bin").open("rb") as stream:
        for kind, ident, offset, size, plain, *_ in sorted(index, key=lambda line: line[1]):
            stream.seek(offset)
            body = inflate(stream.read(size), plain)
            check(len(body) == plain, "definition length")
            row = json.loads(body)
            check(kind in (ITEM, NANO) and previous < ident and (kind, ident) == (row["type"], row["id"]),
                  f"duplicate or invalid archive identity {ident}")
            previous = ident
            yield row


def unique_map(pairs):
    result = {}
    for key, value in pairs:
        check(type(key) is int and key not in result, "invalid or duplicate MessagePack map key")
        result[key] = value
    return result


def slices(path):
    with path.open("rb") as stream:
        check(stream.read(17) == b"\x10RDBDataExtractor", "unexpected items.dat label")
        width, total, slices = struct.unpack("<3i", stream.read(12))
        check((width, total, slices) == (10000, 131807, 14), "unexpected items.dat dimensions")
        for n in range(slices):
            size, = struct.unpack("<i", stream.read(4))
            check(0 < size <= 32 << 20, "items.dat slice length")
            packed = stream.read(size)
            check(len(packed) == size, "truncated items.dat")
            yield inflate(packed, 32 << 20), min(width, total - n * width)
        check(not stream.read(1), "trailing items.dat data")


def templates(baseline, candidate, affected):
    # Decode each new record once. Require exact wire bytes outside the approved
    # identities, even for changes that would compare equal after decoding.
    def reader(data):
        decoder = msgpack.Unpacker(strict_map_key=False, object_pairs_hook=unique_map)
        decoder.feed(data)
        return decoder

    for (old, count), (new, _) in zip(slices(baseline), slices(candidate), strict=True):
        stream = reader(new)
        check(stream.read_array_header() == count, "unexpected slice cardinality")
        pos = stream.tell()
        check(old[:pos] == new[:pos], "slice header changed")
        for _ in range(count):
            start = stream.tell()
            row = stream.unpack()
            length = stream.tell() - start
            if row[6] in affected:
                previous = reader(old[pos:])
                original = previous.unpack()
                pos += previous.tell()
                del previous
            else:
                check(old[pos:pos+length] == new[start:start+length], f"wire change {row[6]}")
                pos += length
                original = row
            yield original, row
        check(pos == len(old) and stream.tell() == len(new), "trailing slice data")


def same(a, b):
    # Plain Python equality would also accept a boolean or float for an int.
    if type(a) is not type(b):
        return False
    if isinstance(a, list):
        return len(a) == len(b) and all(same(x, y) for x, y in zip(a, b))
    if isinstance(a, dict):
        return a.keys() == b.keys() and all(same(v, b[k]) for k, v in a.items())
    if isinstance(a, float):
        return struct.pack("<d", a) == struct.pack("<d", b)
    return a == b


def labels(name):
    path = ROOT / "AORebirth/Libraries/Source/AORebirth.Enums" / (name + ".cs")
    return {k: int(v) for k, v in re.findall(r"^\s*(\w+)\s*=\s*(\d+)", path.read_text("utf-8-sig"), re.M)}


def number(table, value):
    return table[value] if value in table else int(value)


def signed(value):
    return value if value < (1 << 31) else value - (1 << 32)


def restored_spell(spell):
    """Independent expected DatFunction and DatSpell for the recovered formats."""
    op = spell["op"]
    values = list(map(signed, spell["args"]))
    keys = {53045: (0, 39), 53039: (57, 56, 58)}[op]
    check(not spell["criteria"] and not spell["special"] and spell["version"] == 4,
          "unexpected recovered spell format")
    stats = dict(zip((3, 4, 32, 35), map(signed, spell["common"]), strict=True))
    stats.update(zip(keys, values, strict=True))
    # TextureSpellFormat preserves SeeSkin and both defaults in the mirror.
    # The existing positional consumer reads only texture and body part.
    if op == 53039:
        stats.update({66: 0, 67: 0})
    mirror = [op, spell["kind"], spell["version"], stats, [""] * 5, [], [], None]
    function = [values[:2], True, op, [], stats[32], stats[3] or 1, spell["common"][1]]
    return function, mirror


def expected_delta(old, groups, events, doors, names, changes):
    """Apply only authorized deltas to the in-memory baseline for strict equality."""
    ident, mirror = old[6], old[14]
    if ident in OWNERS:
        check(not old[0] and not mirror[12] and len(groups) == 1, f"baseline actions {ident}")
        action, program = groups[0]
        check(program and not mirror[15] and mirror[19], f"missing raw source {ident}")
        words = [[signed(a), signed(b), op] for a, b, op in program]
        old[0].append([names["ActionType"][action],
                       [["EqualTo", names["Operator"][op], a, "Self", b] for a, b, op in words]])
        mirror[12][action] = words
        changes["action_groups"] += 1
        changes["action_criteria"] += len(words)
        for event, spells in events:
            if event in mirror[11]:
                continue  # 160646 already has OnUse. It must remain identical.
            functions, raw = zip(*(restored_spell(spell) for spell in spells))
            old[4].append([names["EventType"][event], list(functions)])
            mirror[11][event] = list(raw)
            changes["event_groups"] += 1
            changes["spells"] += len(spells)
    if ident in doors:
        found = 0
        for event, spells in events:
            for index, spell in enumerate(spells):
                if spell["op"] != DOOR:
                    continue
                value = mirror[11][event][index][3][39]
                functions = dict(old[4])[names["EventType"][event]]
                check(spell["args"] == [value] == [doors[ident]] and functions[index][0] == [],
                      f"door operand provenance {ident}")
                functions[index][0] = [value]
                found += 1
        check(found == 1, f"door occurrence count {ident}")
        changes["door_operands"] += found


def supplement(folder, catalog):
    counts = {"state": Counter(), "placement": Counter()}
    for record in json.loads((folder / "environment.json").read_bytes()):
        if record["type"] == 1000015:
            counts["state"].update(s["op"] for entry in record["data"] for s in entry["spells"])
        elif record["type"] == 1000026:
            counts["placement"].update(s["op"] for entry in record["data"]
                                       for f in entry["fields"] if f["field"] == 2 for s in f["rows"])
        else:
            check(record["type"] == 1000036, "unclassified environment record")
    totals = {key: counter.total() for key, counter in counts.items()}
    combined = counts["state"] + counts["placement"]
    check(totals == {"state": 23, "placement": 3944} and
          all(not combined[op] for op in (53039, 53045, DOOR)), "supplement scope")
    check(combined == Counter({int(k): v["auxiliary"] for k, v in catalog.items()}), "supplement opcodes")
    return dict(totals, outside_items_dat=combined.total(), door_opcodes=combined[DOOR])


def projection_reason(args, actual, tokens):
    """Identify only transformations that reproduce every positional value."""
    result, at, reasons = [], 0, set()
    for token in tokens:
        n, kind = int(token[:-1]), token[-1]
        if kind == "x":
            at += n // 4
            if n >= 4:
                reasons.add("configured_skip")
            continue
        for value in args[at:at+n]:
            if kind == "h" and isinstance(value, int):
                value = value.to_bytes(4, "big").decode("latin1")
                reasons.add("hash_tag")
            if kind == "s" and isinstance(value, str) and value.endswith("\0"):
                value = value.rstrip("\0")
                reasons.add("trimmed_string")
            result.append(value)
        at += n
    result.extend(args[at:])
    return "+".join(sorted(reasons)) if reasons and result == actual else "open"


def verify(args):
    check(digest(args.baseline) == BASELINE, "baseline SHA-256 does not match the audited input")
    if args.repeat:
        check(not args.candidate.samefile(args.repeat) and digest(args.repeat) == digest(args.candidate),
              "independent conversion differs or is the same file")
    exports = args.evidence_root / "rebuild/exports"
    folder, housing = exports / "original_gameplay_effects", exports / "original_cities_housing"
    checked_files(folder, ("index.jsonl", "definitions.bin", "actions.json", "environment.json", "compatibility.json"))
    checked_files(housing, ("housing.json",))
    archive = json.loads((folder / "compatibility.json").read_bytes())["archive"]
    catalog = json.loads((folder / "actions.json").read_bytes())["opcodes"]
    doors = {row[0]: row[4] for row in json.loads((housing / "housing.json").read_bytes())["doorKeys"]}
    check(len(doors) == 6 and OWNERS.isdisjoint(doors), "door owner set")
    config = (ROOT / "Tools/RDBDataExtractor/FunctionSets.cfg").read_text("utf-8-sig")
    formats = {int(k): v.split(",") for k, v in re.findall(r"^(\d+)=(\S+)", config, re.M)}
    enums = {name: labels(name) for name in ("ActionType", "EventType", "Operator")}
    names = {name: {v: k for k, v in table.items()} for name, table in enums.items()}
    counts, changes, opcodes = Counter(), Counter(), Counter()
    differences, representations, projections = Counter(), Counter(), Counter()
    retained_stats, retained_targets = [], []
    changed = []

    def requirements(program):
        return [[a, b, number(enums["Operator"], op)] for _, op, a, _, b in program]

    rows = templates(args.baseline, args.candidate, OWNERS.union(doors))
    for native, (old, new) in zip(originals(folder), rows, strict=True):
        ident = native["id"]
        mirror = new[14]
        check(old[6] == new[6] == ident and new[3] == mirror[0] == native["ctor"]
              and (mirror[18] is not None) == (native["type"] == NANO), f"identity {ident}")
        counts["items" if native["type"] == ITEM else "nanos"] += 1
        fields = native["fields"]
        groups = [pair for f in fields if f["field"] == 22 for pair in f["rows"]]
        events = [(f["sub"], f["rows"]) for f in fields if f["field"] == 2]
        if ident in OWNERS or ident in doors:
            check(not same(old, new), f"no correction {ident}")
            changed.append(ident)
            expected_delta(old, groups, events, doors, names, changes)
            check(same(old, new), f"unexpected data change or missing recovery {ident}")

        # Compare source and both representations, including empty-group policy.
        raw_groups = [(key, [[signed(a), signed(b), op] for a, b, op in words]) for key, words in groups]
        check(raw_groups == list(mirror[12].items()), f"mirror actions {ident}")
        check([(k, v) for k, v in raw_groups if v] ==
              [(number(enums["ActionType"], k), requirements(v)) for k, v in new[0]], f"actions {ident}")
        counts["action_criteria"] += sum(len(v) for k, v in groups)
        representations["empty_action_groups"] += sum(not v for k, v in groups)
        representations["empty_event_groups"] += sum(not v for k, v in events)
        check([k for k, v in events] == list(mirror[11]), f"mirror event order {ident}")
        runtime = [(number(enums["EventType"], k), v) for k, v in new[4]]
        check([k for k, v in events if v] == [k for k, v in runtime], f"event order {ident}")
        lookup = dict(runtime)
        for event, spells in events:
            counts["event_groups"] += 1
            for spell, raw, mapped in zip(spells, mirror[11][event], lookup.get(event, []), strict=True):
                op = spell["op"]
                opcodes[op] += 1
                check(op == raw[0] == mapped[2] and spell["version"] == raw[2], f"opcode/version {ident}")
                if spell["kind"] != raw[1] & 0xffffffff:
                    check(spell["kind"] == 0 and raw[1] == ident, f"header {ident}")
                    representations["zero_kind_to_instance"] += 1
                criteria = [[signed(a), signed(b), op_id] for a, b, op_id in spell["criteria"]]
                check(criteria == raw[5] == requirements(mapped[3]) and spell["special"] == raw[6],
                      f"spell criteria {ident}")
                counts["spell_criteria"] += len(criteria)
                check([s for s in spell["args"] if isinstance(s, str) and s] == [s for s in raw[4] if s],
                      f"mirror strings {ident}")
                common = spell["common"]
                observed = [raw[3][k] & 0xffffffff for k in (3, 4, 32, 35)]
                ticks = [mapped[k] & 0xffffffff for k in (5, 6, 4)]
                differences["common"] += common != observed
                differences["runtime_tick_target"] += [common[0] or 1, *common[1:3]] != ticks
                if common != observed:
                    check(op == 53033 and common[:2] == observed[:2] and common[3] == observed[3]
                          and observed[:3] == ticks, f"unclassified common fields {ident}")
                    retained_targets.append((ident, common[2], observed[2]))
                values = [v & 0xffffffff if type(v) is int else v for v in mapped[0]]
                if op == DOOR:
                    check(ident in doors and values == spell["args"] == [raw[3][39]], f"door {ident}")
                if spell["args"] != values:
                    reason = projection_reason(spell["args"], values, formats.get(op, ()))
                    check(reason != "open", f"unclassified projection {ident} opcode {op}")
                    projections[reason] += 1

        # These are retained comparisons with 024, outside the corrected fields.
        differences["name"] += native["name"] != new[13]
        differences["description"] += native["description"] != mirror[1]
        projected = {}
        for sub, slot in ((24, 4), (43, 5), (23, 3)):
            pairs = [[signed(k), signed(v)] for f in fields if f["field"] == 15 and f["sub"] == sub
                     for k, v in f["rows"]]
            differences[f"stat{sub}_pairs"] += pairs != mirror[slot]
            projected.update(pairs)
        differences["runtime_stats"] += projected != new[12]
        if projected != new[12]:
            retained_stats.append(ident)
        counts["incomplete_reads"] += not mirror[15]
        counts["unread_bytes"] += mirror[17]

    check(set(changed) == OWNERS.union(doors), "unexpected changed owners")
    check(changes == dict(action_groups=14, action_criteria=18, event_groups=15, spells=33, door_operands=6),
          "recovery counts")
    check(opcodes == Counter({int(k): v["count"] for k, v in catalog.items()}), "opcode totals")
    check(counts["items"] == 120842 and counts["nanos"] == 10965 and opcodes.total() == 425868
          and counts["action_criteria"] == 461258 and counts["spell_criteria"] == 104984, "source census")
    for key, total in differences.items():
        check(total == archive["unequal"].get(key, 0), f"retained difference count {key}={total}")
    check(projections.total() == archive["unequal"]["runtime_positional"] - 6 + 2,
          "positional differences must remove six doors and add two recovered texture projections")
    return dict(result="PASS", baseline_sha256=BASELINE, candidate_sha256=digest(args.candidate),
                repeat_compared=args.repeat is not None,
                evidence_manifest_sha256=digest(folder / "manifest.json"), counts=dict(counts, spells=opcodes.total()),
                changed_ids=changed, unchanged_templates=counts["items"] + counts["nanos"] - len(changed),
                restored=changes, supplemental=supplement(folder, catalog), representation=representations,
                positional_differences=projections, retained_target_changes=retained_targets,
                retained_stat_ids=retained_stats,
                unchanged_out_of_scope_differences=differences)


def timeout():
    print('{"result":"FAIL","error":"comparison exceeded 240 seconds"}', flush=True)
    os._exit(124)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("--evidence-root", "--baseline", "--candidate"):
        parser.add_argument(option, type=Path, required=True)
    parser.add_argument("--repeat", type=Path)
    options = parser.parse_args()
    timer = threading.Timer(240, timeout)
    timer.daemon = True
    timer.start()
    try:
        report = verify(options)
    except Exception as error:
        report = dict(result="FAIL", error=f"{type(error).__name__} {error}")
    finally:
        timer.cancel()
    print(json.dumps(report, sort_keys=True, separators=(",", ":")))
    sys.exit(0 if report["result"] == "PASS" else 1)
