"""Offline Task 007 routing inventory. Optional --inventory writes CSV to stdout.

Run with python -B Tools/tests/modifier_conformance_census.py --evidence-root PATH.
The route describes the input to inspect. It does not assert server execution.
No capture, client, database or running engine is required.
"""
import argparse
from collections import Counter, defaultdict
import csv
import hashlib
import json
from pathlib import Path
import sys

from requirement_conformance_census import dat, records


MODIFIERS = {53045, 53012, 53175, 53184, 53237, 53110}
CONTEXT = MODIFIERS | {53026}


def route(event, nano, op):
    if op not in CONTEXT:
        return "other action"
    if event == 14:
        return "owner on wear"
    if event == 0:
        return "running or immediate" if nano else "action"
    if event == 20:
        return "end"
    if event == 28:
        return "display unresolved"
    return "event-specific"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--evidence-root", type=Path, required=True)
    parser.add_argument("--inventory", action="store_true")
    args = parser.parse_args()
    origin = args.evidence_root / "rebuild/exports/original_action_opcode_semantics/census.json"
    native = json.loads(origin.read_bytes())
    owners = {ordinal: instance for source, ordinal, _, instance in native["owners"] if not source}
    index = {}
    supplemental = Counter()
    if args.inventory:
        sys.stdout.reconfigure(encoding="utf-8")
        writer = csv.writer(sys.stdout, lineterminator="\n")
        writer.writerow(("source", "owner", "name", "event", "index", "opcode", "category",
                         "target_list", "apply_on", "count", "interval", "arguments", "criteria",
                         "conditional_list", "route"))
    for source, ordinal, child, field, pos, op, event, _, _, category, _ in native["occurrences"]:
        if source:
            supplemental[op] += 1
            if args.inventory:
                writer.writerow((source, f"{ordinal}/{child}/{field}", "", event, pos, op, "other",
                                 "", "", "", "", "", "", "", "environment"))
            continue
        key = owners[ordinal], event, pos
        dat.check(key not in index, f"duplicate occurrence {key}")
        index[key] = op, native["categories"][category]

    events = dat.labels("EventType")
    counts, routes, target_lists, conditions = Counter(), Counter(), Counter(), Counter()
    identities = defaultdict(set)
    digest = hashlib.sha256()
    templates = 0
    for template in records(dat.ROOT / "GameData/items.dat"):
        templates += 1
        owner, name, mirror = template[6], template[13], template[14]
        for group, rows in template[4]:
            event = dat.number(events, group)
            conditional = any(row[3] for row in rows)
            for pos, (mapped, raw) in enumerate(zip(rows, mirror[11][event], strict=True)):
                values, _, op, criteria, target, count, interval = mapped
                key = owner, event, pos
                native_op, category = index.pop(key)
                stats = raw[3]
                dat.check(op == native_op == raw[0], f"opcode mismatch {key}")
                dat.check((count, interval, target) == (stats[3] or 1, stats[4] & 0xffffffff, stats[32]),
                          f"common fields mismatch {key}")
                metadata = stats[35]
                reason = route(event, mirror[18] is not None, op)
                counts[op] += 1
                routes[reason] += 1
                target_lists[metadata] += 1
                if op in CONTEXT:
                    identities[op].add(owner)
                    if criteria:
                        conditions[op] += 1
                digest.update(json.dumps([owner, event, pos, op, category, metadata, target, count, interval,
                                          len(criteria), conditional, reason], separators=(",", ":")).encode())
                if args.inventory:
                    writer.writerow((0, owner, name, group, pos, op, category, metadata, target, count, interval,
                                     json.dumps(values), json.dumps(criteria), conditional, reason))

    dat.check(not index, "unpaired source rows")
    dat.check((templates, counts.total(), supplemental.total()) == (131807, 425868, 3967), "corpus changed")
    dat.check(not MODIFIERS.intersection(supplemental), "new environment modifier needs review")
    print(json.dumps(dict(templates=templates, rows=counts.total(), opcodes=len(counts), routes=routes,
                          target_lists=target_lists, supplemental=supplemental.total(),
                          modifiers={op: [counts[op], len(ids), conditions[op]] for op, ids in identities.items()},
                          route_sha256=digest.hexdigest()), sort_keys=True), file=sys.stderr)


if __name__ == "__main__":
    main()
