"""AOR-CONFORMANCE-002. Read-only replay of the converted requirement corpus.

Run python -B Tools/tests/requirement_conformance_census.py --evidence-root PATH.
Optional --before and --after are comma-separated lists of reviewed operator IDs.
They measure presence in those lists, never gameplay or semantic equivalence.
--operands PATH.csv creates a new detailed inventory outside runtime content.
--contexts adds per-operator context frequencies, typed examples and the ten
most frequent signed pairs. --inventory PATH.csv includes that summary and
writes one record per criterion in program order. Indices start at zero.
--semantic-before and --semantic-after separately count membership in the
caller's evidence-reviewed sets. A complete program has every ID in the set.

Only nonempty programs and their typed owners enter coverage denominators.
Pair hashes use signed numeric sort by (A,B), packed little-endian int32.
The global combinations hash adds the operator after each pair, in slot order.
Role paths record selectors lexically, with no assumption about lookup success.
"""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
import io
import json
import os
from pathlib import Path
import re
import struct
import subprocess
import sys
import threading

import verify_lossless_item_conversion as dat


SLOTS = set(range(146))
BASE = "0d49202f612f7d050245f02ab53820b1a267aaf8"
ENUM = "AORebirth/Libraries/Source/AORebirth.Enums/Operator.cs"
# All signed triples retain the original 12 wire bytes in their original order.
WORD = struct.Struct("<iii")
PAIR = struct.Struct("<ii")


def reviewed(value):
    ids = {int(n) for n in value.split(",") if n.strip()}
    if not ids <= SLOTS:
        raise argparse.ArgumentTypeError("operator ID outside 0..145")
    return ids


def source_info(args, current):
    def git(*command):
        return subprocess.run(["git", *command], cwd=dat.ROOT, check=True, capture_output=True,
                              timeout=15).stdout

    base = git("rev-parse", "--verify", "--end-of-options", args.baseline_ref + "^{commit}").decode().strip()
    old = git("cat-file", "blob", base + ":" + ENUM).decode("utf-8-sig")
    previous = {k: int(v) for k, v in re.findall(r"^\s*(\w+)\s*=\s*(\d+)", old, re.M)}
    file_hash = dat.digest(args.items)
    base_hash = hashlib.sha256(git("cat-file", "blob", base + ":GameData/items.dat")).hexdigest()
    dat.check(base_hash == file_hash, "items.dat differs from the selected post-conversion baseline")
    return dict(baseline=base, items_sha256=file_hash,
                changed_enum_labels={name: [previous.get(name), current.get(name)]
                                     for name in previous.keys() | current.keys()
                                     if previous.get(name) != current.get(name)})


def records(path):
    for packed, count in dat.slices(path):
        stream = dat.msgpack.Unpacker(strict_map_key=False, object_pairs_hook=dat.unique_map)
        stream.feed(packed)
        dat.check(stream.read_array_header() == count, "slice row count")
        for _ in range(count):
            yield stream.unpack()
        dat.check(stream.tell() == len(packed), "unconsumed slice bytes")


def programs(native, row, enums):
    """Join by typed template, group, spell ordinal and action opcode."""
    ident = native["id"]
    mirror = row[14]
    dat.check(row[6] == ident and row[3] == native["ctor"] == mirror[0]
              and (native["type"] == dat.NANO) == (mirror[18] is not None), f"template {ident}")
    actions = [pair for field in native["fields"] if field["field"] == 22 for pair in field["rows"]]
    events = [(f["sub"], f["rows"]) for f in native["fields"] if f["field"] == 2]

    def join(groups, mapped, raw, name):
        # Empty groups survive only in the mirror. Preserve order on both sides.
        dat.check([k for k, _ in groups] == list(raw), f"mirror {name} order {ident}")
        entries = [(dat.number(enums[name], k), v) for k, v in mapped]
        dat.check([k for k, v in groups if v] == [k for k, _ in entries], f"{name} order {ident}")
        return dict(entries)

    def compare(source, raw, converted):
        words = [[dat.signed(a), dat.signed(b), op] for a, b, op in source]
        live = []
        for child, op, a, target, b in converted:
            dat.check(dat.number(enums["Operator"], child) == 0 and dat.number(enums["ItemTarget"], target) == 19,
                      f"unexpected child operator or target {ident}")
            live.append([a, b, dat.number(enums["Operator"], op)])
        dat.check(words == raw == live, f"ordered signed criteria differ {ident}")
        return words

    action_map = join(actions, row[0], mirror[12], "ActionType")
    for action, source in actions:
        words = compare(source, mirror[12][action], action_map.get(action, []))
        if words:
            yield "action", action, 0, 0, words
    effect_map = join(events, row[4], mirror[11], "EventType")
    for event, spells in events:
        pairs = zip(spells, mirror[11][event], effect_map.get(event, []), strict=True)
        for ordinal, (spell, raw, mapped) in enumerate(pairs):
            dat.check(spell["op"] == raw[0] == mapped[2], f"effect opcode {ident}/{event}/{ordinal}")
            dat.check(not spell["special"] and not raw[6], f"new special criteria {ident}")
            words = compare(spell["criteria"], raw[5], mapped[3])
            if words:
                yield "effect", event, ordinal, spell["op"], words


def category(op, metadata):
    if metadata["stack"].startswith("pop"):
        return "logical"
    if "role" in metadata or op in (37, 100):
        return "selector"
    if op in (0, 1, 2, 22, 24, 107, 130, 131, 132, 133):
        return "stat_comparison"
    if not metadata["supported"]:
        return "native_reject"
    if "value" in metadata:
        return "constant"
    return "lookup" if op in (10, 11, 12) else "predicate"


def coverage(ids, operators, program_sets, owner_sets, well_formed):
    def complete(histogram):
        return sum(n for group, n in histogram.items() if group <= ids)

    covered = Counter()
    for op in ids:
        covered[operators[op]["category"]] += operators[op]["rows"]
    return dict(operator_ids=sorted(ids), used_ids=sum(bool(operators[i]["rows"]) for i in ids),
                covered_by_category=covered,
                covered_rows=sum(operators[i]["rows"] for i in ids),
                covered_combinations=sum(operators[i]["combinations"] for i in ids),
                # Full supplied roles except 14, which cannot resolve in +1fba.
                eligible_shapes_after_role_fix=complete(well_formed),
                complete_programs=complete(program_sets), complete_owners=complete(owner_sets),
                missing_programs=program_sets.total() - complete(program_sets),
                missing_owners=owner_sets.total() - complete(owner_sets))


def shape(ops, native_ops):
    """Classify stack shape only. Stop at unresolved or rejecting instructions."""
    depth = 0
    for op in ops:
        effect = native_ops[op]["stack"]
        if effect == "push":
            depth += 1
        elif effect in ("pop1_push", "pop2_push"):
            arity = 1 if effect == "pop1_push" else 2
            if depth < arity:
                return "underflow"
            depth += 1 - arity
        elif effect != "none":
            return effect
    return "residual_and" if depth > 1 else "single" if depth == 1 else "empty"


def output_path(args, destination):
    path = destination.resolve()
    dat.check(path.suffix.lower() == ".csv" and
              not any(path.is_relative_to(root.resolve()) for root in
                      (args.evidence_root, dat.ROOT / "GameData", dat.ROOT / "AORebirth")), "invalid CSV destination")
    return path


def write_pairs(args, combinations, roles):
    path = output_path(args, args.operands)
    with path.open("x", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, lineterminator="\n")
        writer.writerow(("operator_id", "signed_A", "signed_B", "action_rows", "effect_rows",
                         "item_rows", "nano_rows", "programs", "owners", "role_rows"))
        for op in sorted(combinations):
            for (a, b), counts in sorted(combinations[op].items()):
                by_role = "|".join(f"{k}={v}" for k, v in sorted(roles[op, a, b].items()))
                writer.writerow((op, a, b, counts["action"], counts["effect"], counts["item"],
                                 counts["nano"], counts["program"], counts["owner"], by_role))
    return dat.digest(path)


class Inventory:
    """Count lexical occurrences, including repeated words and unreachable suffixes."""

    def __init__(self, enums, detailed):
        self.names = {lane: {n: label for label, n in enums[name].items()}
                      for lane, name in (("action", "ActionType"), ("effect", "EventType"))}
        self.contexts = defaultdict(Counter)
        self.first = {}
        self.examples = defaultdict(list)
        self.hashes = defaultdict(hashlib.sha256)
        # Delay filesystem output until the complete corpus has passed validation.
        self.buffer = io.StringIO() if detailed else None
        if detailed:
            self.writer = csv.writer(self.buffer, lineterminator="\n")
            self.writer.writerow(("operator_id", "signed_A", "signed_B", "template_type", "template_id",
                                  "lane", "group_id", "group_name", "effect_index", "effect_opcode",
                                  "criterion_index", "role", "pair_occurrences_in_program"))

    def add(self, kind, ident, lane, group, index, opcode, words, subjects):
        label = self.names[lane].get(group, str(group))
        context = f"action:{label}" if lane == "action" else f"event:{label}/{opcode}"
        owner = f"{kind}:{ident}"
        frequency = Counter(map(tuple, words)) if self.buffer is not None else None
        location = struct.pack("<6I", kind, ident, int(lane == "effect"), group, index, opcode)

        for position, ((a, b, op), role) in enumerate(zip(words, subjects, strict=True)):
            self.contexts[op][context] += 1
            self.first.setdefault((op, a, b), owner)
            sample = self.examples[op]
            if len(sample) < 10 and owner not in sample:
                sample.append(owner)
            self.hashes[op].update(location + struct.pack("<Iii", position, a, b))
            if frequency is not None:
                self.writer.writerow((op, a, b, kind, ident, lane, group, label,
                                      index if lane == "effect" else "", opcode or "", position, role,
                                      frequency[a, b, op]))

    def summarize(self, operator, pairs):
        op = operator["operator_id"]
        dat.check(self.contexts[op].total() == operator["rows"], f"context count {op}")
        ranked = sorted(pairs, key=lambda pair: (-(pairs[pair]["item"] + pairs[pair]["nano"]), *pair))
        operator.update(contexts=self.contexts[op], example_ids=self.examples[op],
                        locations_sha256=self.hashes[op].hexdigest(),
                        top_pairs=[dict(a=a, b=b, rows=pairs[a, b]["item"] + pairs[a, b]["nano"],
                                        owners=pairs[a, b]["owner"], example=self.first[op, a, b])
                                   for a, b in ranked[:10]])

    def write(self, args):
        path = output_path(args, args.inventory)
        self.buffer.seek(0)
        with path.open("x", encoding="utf-8", newline="") as stream:
            while chunk := self.buffer.read(1 << 20):
                stream.write(chunk)
        return dat.digest(path)


def check_replay_051(root, expected, native_ops):
    """Rebuild the same ordered stream from the independent 051 locator tables."""
    folder = root / "rebuild/exports/original_requirement_operator_semantics"
    dat.checked_files(folder, ("operators.json", "census.json"))
    registry = json.loads((folder / "operators.json").read_bytes())["registry"]
    slots = {record["id"]: record for record in (registry.values() if isinstance(registry, dict) else registry)}
    dat.check(slots.keys() == SLOTS and all(slots[i]["branch"] == native_ops[i]["branch"] for i in SLOTS),
              "051 dispatch table differs")
    reference = json.loads((folder / "census.json").read_bytes())
    owners = {row[1]: row[3:5] for row in reference["owners"] if row[0] == 0}
    # The converter emits increasing instance IDs and separate action and effect
    # lists. Preserve source order within both lists. Placement rows are separate.
    templates = (row for row in reference["programs"] if row[0] == 0)
    replay = hashlib.sha256()
    for row in sorted(templates, key=lambda record: (owners[record[1]][1], record[4])):
        kind, ident = owners[row[1]]
        lane, ordinal, group, opcode, first, size = row[4:10]
        dat.check(lane in (0, 1), f"unexpected 051 lane {lane}")
        replay.update(struct.pack("<7I", kind, ident, lane, group, ordinal if lane else 0, opcode if lane else 0, size))
        for position, (_, token, index) in enumerate(reference["occurrences"][first:first + size]):
            dat.check(token == position, f"051 token order {ident}")
            a, b, op = reference["signatures"][index][:3]
            replay.update(WORD.pack(dat.signed(a), dat.signed(b), op))
    dat.check(replay.hexdigest() == expected, "051 signed program digest differs")
    return dat.digest(folder / "manifest.json")


def census(args):
    folder = args.evidence_root / "rebuild/exports/original_gameplay_effects"
    dat.checked_files(folder, ("index.jsonl", "definitions.bin", "criteria.json"))
    criteria = json.loads((folder / "criteria.json").read_bytes())
    native_ops = {int(k): v for k, v in criteria["operators"].items()}
    dat.check(native_ops.keys() == SLOTS, "expected all 146 switch slots")
    enums = {name: dat.labels(name) for name in ("Operator", "ItemTarget", "EventType", "ActionType")}
    inventory = Inventory(enums, bool(args.inventory)) if args.contexts or args.inventory else None
    source = source_info(args, enums["Operator"])
    source["evidence_sha256"] = dat.digest(folder / "manifest.json")
    totals, restored = Counter(), {}
    programs_by_op, owners_by_op = Counter(), Counter()
    op_rows, op_owners = defaultdict(Counter), defaultdict(Counter)
    combinations = defaultdict(lambda: defaultdict(Counter))
    roles, role_rows, role_paths = defaultdict(Counter), defaultdict(Counter), Counter()
    program_sets, owner_sets, well_formed = Counter(), Counter(), Counter()
    expressions, op_sequences, shapes = set(), set(), Counter()
    ordered = hashlib.sha256()
    for native, row in zip(dat.originals(folder), records(args.items), strict=True):
        kind, ident = native["type"], native["id"]
        domain = "item" if kind == dat.ITEM else "nano"
        totals[domain + "_templates"] += 1
        owner_ops, owner_pairs = set(), set()
        for lane, group, index, opcode, words in programs(native, row, enums):
            totals[lane + "_programs"] += 1
            totals[lane + "_rows"] += len(words)
            totals[domain + "_rows"] += len(words)
            encoded = b"".join(WORD.pack(*word) for word in words)
            ordered.update(struct.pack("<7I", kind, ident, int(lane == "effect"), group, index, opcode, len(words)))
            ordered.update(encoded)
            expressions.add(encoded)
            ops = [op for _, _, op in words]
            dat.check(set(ops) <= SLOTS, f"unknown operator {ident}")
            op_sequences.add(bytes(ops))
            form = shape(ops, native_ops)
            shapes[form] += 1
            unique = frozenset(ops)
            program_sets[unique] += 1
            if 110 not in unique and form in ("empty", "single", "residual_and"):
                well_formed[unique] += 1
            programs_by_op.update(unique)
            owner_ops.update(unique)
            if ident in dat.OWNERS and lane == "action":
                dat.check(ident not in restored, f"unexpected second restored action {ident}")
                restored[ident] = dict(action=group, signed_words=words)

            # Static selector scope on the full unfiltered path. No claim that
            # selection succeeds or that any later instruction executes.
            role = "initial"
            path, seen, subjects = [], set(), []
            for a, b, op in words:
                info = native_ops[op]
                if "role" in info or op in (37, 100):
                    role = ("context10" if op == 100 else f"dynamic_{b}" if op == 37 else f"role_{info['role']}")
                    path.append(role)
                if inventory:
                    subjects.append(role)
                op_rows[op].update((lane, domain))
                role_rows[op][role] += 1
                roles[op, a, b][role] += 1
                counts = combinations[op][a, b]
                counts.update((lane, domain))
                if (op, a, b) not in seen:
                    counts["program"] += 1
                    seen.add((op, a, b))
                if (op, a, b) not in owner_pairs:
                    counts["owner"] += 1
                    owner_pairs.add((op, a, b))
            if inventory:
                inventory.add(kind, ident, lane, group, index, opcode, words, subjects)
            role_paths[">".join(path) or "initial"] += 1
        if owner_ops:
            totals[domain + "_owners"] += 1
            owner_sets[frozenset(owner_ops)] += 1
            owners_by_op.update(owner_ops)
            for op in owner_ops:
                op_owners[op][domain] += 1

    operators = []
    categories = Counter()
    all_pairs = hashlib.sha256()
    for op in sorted(SLOTS):
        info, counts = native_ops[op], op_rows[op]
        pairs = combinations[op]
        signature = hashlib.sha256()
        for a, b in sorted(pairs):
            signature.update(PAIR.pack(a, b))
            all_pairs.update(WORD.pack(a, b, op))
        family = category(op, info)
        rows = counts["action"] + counts["effect"]
        categories[family] += rows
        operators.append(dict(operator_id=op, category=family, native_operands=info["operands"],
                              rows=rows, action_rows=counts["action"], effect_rows=counts["effect"],
                              item_rows=counts["item"], nano_rows=counts["nano"],
                              programs=programs_by_op[op], owners=owners_by_op[op],
                              items=op_owners[op]["item"], nanos=op_owners[op]["nano"],
                              combinations=len(pairs), sha256=signature.hexdigest(), roles=role_rows[op],
                              role_combinations=sum(len(roles[op, a, b]) for a, b in pairs)))
        if inventory and rows:
            inventory.summarize(operators[-1], pairs)
    totals.update(templates=totals["item_templates"] + totals["nano_templates"], rows=categories.total(),
                  used_ids=len({op for op, _, _ in roles}), combinations=len(roles),
                  role_combinations=sum(map(len, roles.values())), programs=program_sets.total(),
                  owners=owner_sets.total(), distinct_programs=len(expressions), distinct_sequences=len(op_sequences))
    dat.check(totals["item_templates"] == 120842 and totals["nano_templates"] == 10965
              and totals["item_rows"] == 521581 and totals["nano_rows"] == 44661
              and totals["action_rows"] == 461258 and totals["effect_rows"] == 104984
              and totals["programs"] == 131445 and totals["used_ids"] == 69, "template census changed")
    dat.check(restored.keys() == dat.OWNERS and sum(len(v["signed_words"]) for v in restored.values()) == 18,
              "restored action coverage")
    result = dict(result="PASS", source=source, totals=totals, operators=operators, category_rows=categories,
                  program_role_paths=role_paths, stack_shapes=shapes, restored=restored, program_sha256=ordered.hexdigest(),
                  combinations_sha256=all_pairs.hexdigest())
    if inventory:
        dat.check(totals["combinations"] == 23602 and len(inventory.first) == 23602,
                  "signed operand inventory changed")
    if args.replay_051:
        source["manifest_051_sha256"] = check_replay_051(args.evidence_root, result["program_sha256"], native_ops)
    for stage in ("before", "after", "semantic_before", "semantic_after"):
        ids = getattr(args, stage)
        if ids is not None:
            result[stage] = coverage(ids, operators, program_sets, owner_sets, well_formed)
            if inventory or stage.startswith("semantic"):
                stage_result = result[stage]
                stage_result.update(missing_rows=totals["rows"] - stage_result["covered_rows"],
                                    missing_combinations=totals["combinations"] - stage_result["covered_combinations"],
                                    missing_ids=sorted(op for op in op_rows if op not in ids and op_rows[op]))
    if args.operands:
        result["operands_csv_sha256"] = write_pairs(args, combinations, roles)
    if args.inventory:
        result["inventory_csv_sha256"] = inventory.write(args)
    return result


def expired():
    print('{"result":"FAIL","error":"census exceeded 240 seconds"}', flush=True)
    os._exit(124)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--evidence-root", type=Path, required=True)
    parser.add_argument("--items", type=Path, default=dat.ROOT / "GameData/items.dat")
    parser.add_argument("--baseline-ref", default=BASE)
    parser.add_argument("--before", type=reviewed)
    parser.add_argument("--after", type=reviewed)
    parser.add_argument("--semantic-before", type=reviewed)
    parser.add_argument("--semantic-after", type=reviewed)
    parser.add_argument("--contexts", action="store_true")
    parser.add_argument("--replay-051", action="store_true", help="verify 051 switch slots and typed token order")
    parser.add_argument("--inventory", type=Path)
    parser.add_argument("--operands", type=Path)
    options = parser.parse_args()
    timer = threading.Timer(240, expired)
    timer.daemon = True
    timer.start()
    try:
        report = census(options)
    except Exception as error:
        report = dict(result="FAIL", error=f"{type(error).__name__} {error}")
    finally:
        timer.cancel()
    print(json.dumps(report, sort_keys=True, separators=(",", ":")))
    sys.exit(0 if report["result"] == "PASS" else 1)
