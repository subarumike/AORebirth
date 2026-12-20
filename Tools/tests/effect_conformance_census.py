"""Compare the canonical effect catalog with the read-only 024/050 exports.

Run from the audit checkout with its pinned Python. Use a new output directory.
The optional occurrence table is intended for ignored analysis storage.
No client, database, game server, or Ghidra project is opened by this tool.
"""

import argparse
from collections import Counter, defaultdict
import csv
import hashlib
from itertools import groupby
import json
from pathlib import Path
import re
import sys

from requirement_conformance_census import dat, records


ROOT = dat.ROOT
CORE = ROOT / "AORebirth/Server/ZoneEngine_New/Core"
ITEMS = ROOT / "GameData/items.dat"
INPUTS_024 = ("index.jsonl", "definitions.bin", "environment.json", "targets.json")
INPUTS_050 = ("census.json", "semantics.json", "readers.json", "graph.json", "contexts.json")
PASSED = "Implemented with unverified semantics"
PARTIAL = "Partially implemented"
WRONG = "Incorrectly implemented"
IGNORED = "Silently ignored"
MISSING = "Completely unsupported"
DISPLAY = "Client-only presentation"
METADATA = "Action-table metadata"
ACTION_SCOPE = {53028, 53033, 53044, 53182}
COMBAT_SCOPE = {53002, 53068, 53073, 53118, 53121, 53122, 53153, 53185, 53193, 53196, 53230, 53232}
MODIFIER_SCOPE = {53045, 53012, 53026, 53110, 53237, 53139, 53140, 53141}
AUTHORITY = "Unresolved server-authoritative behavior"
UNUSED = "Unused by current content"
GAPS = {PARTIAL, WRONG, IGNORED, MISSING}
NO_ROUTE = {IGNORED, MISSING, AUTHORITY}
ABSENT = {IGNORED, MISSING}

# These are source-review observations about routing. Membership never certifies an
# operand, a successful action, or a match to the original server's authority.
WEAR = set("Modify ScalingModify Skill ModifyPercentage MonsterShape CanFly SetFlag ChangeVariable "
           "CastNano CastNanoIfPossible NpcCastNanoIfPossible CastNanoIfPossibleOnFightTarget "
           "NpcCastNanoIfPossibleOnFightTarget AreaCastNano TeamCastNano PlayfieldNano "
           "ChangeBodyMesh Texture HeadMesh BackMesh Shouldermesh AttractorMesh Mesh "
           "RestrictAction EquipMonsterWeapon ComboNameGen DelayedSpawnNpc SpawnItem AddAction "
           "ResistNanoStrain AddOffProc AddDefProc Hit".split())
BUFF_MARKERS = set("ResistNanoStrain Stun Fear Pacify MindControl RestrictAction ChangeActionRestriction "
                   "ChangeVariable HeadMesh ModifyCurrentPercentage".split())
WEAR_ONLY = set("ChangeBodyMesh Texture HeadMesh BackMesh Shouldermesh AttractorMesh Mesh "
                "EquipMonsterWeapon ComboNameGen AddAction".split())
NPC_ONLY = {"EquipMonsterWeapon", "ComboNameGen", "DelayedSpawnNpc"}
DISPLAY_ONLY = {53003, 53011, 53025, 53030, 53057, 53065, 53075, 53076, 53079, 53204, 53247}
KNOWN_MISSING = {53109, 53137, 53222, 53226, 53229, 53230}
# Bugfix 016 deliberately removed the last OnUse instruction from these five
# crystals. Keep their native ordinals and verify every surviving row as usual.
CRYSTALS = {267799, 267800, 267880, 267892, 267904}
WORLD_EVENTS = {3, 4, 16, 22}
WORLD_ROUTING = {53109, 53137, 53176, 53208, 53209, 53233}
# Direct switch labels omit alternate owners such as wear, state machines, and NPC equipment.
KNOWN_PARTIAL = {53033, 53035, 53038, 53039, 53054, 53063, 53064, 53067,
                 53068, 53082, 53083, 53118, 53121, 53122, 53139, 53140, 53141,
                 53162, 53220, 53232}
CRITICAL_SYSTEMS = {53002, 53016, 53019, 53026, 53033, 53045, 53051, 53063, 53064, 53066,
                    53082, 53083, 53089, 53130, 53137, 53149, 53159, 53162, 53167, 53185,
                    53187, 53220, 53226, 53227, 53229, 53230, 53237}


def read_json(path):
    return json.loads(path.read_bytes())


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), sort_keys=True)


def source_files(evidence):
    exports = evidence / "rebuild/exports"
    game = exports / "original_gameplay_effects"
    opcodes = exports / "original_action_opcode_semantics"
    dat.checked_files(game, INPUTS_024)
    dat.checked_files(opcodes, INPUTS_050)
    return game, opcodes


def runtime_sites(names):
    sites = defaultdict(dict)
    # This lexical index is a review aid. Separate routing rules account for references
    # used only for eligibility, display, payload validation, or alternative consumers.
    for path in sorted(CORE.rglob("*.cs")):
        for lineno, line in enumerate(path.read_text("utf-8-sig").splitlines(), 1):
            for name in re.findall(r"\bFunctionType\.(\w+)", line):
                if name in names:
                    sites[names[name]].setdefault(path.relative_to(CORE).as_posix(), lineno)
    direct_source = (CORE / "Inventory/ItemUseFunctions.cs").read_text("utf-8-sig")
    direct = {names[name] for name in re.findall(r"\bcase FunctionType\.(\w+):", direct_source)}
    return sites, direct


def bindings():
    game = ROOT / "GameData"
    result = defaultdict(set)
    counts = Counter()
    for path in (game / "NpcTemplates.json", *sorted(game.glob("Missions/DungeonContent/NpcCatalog/*/NpcTemplates.json"))):
        for key, entry in read_json(path).items():
            counts["npc_catalog_nodes"] += 1
            for band in entry.get("Templates", []):
                counts["npc_level_bands"] += 1
                for pair in band.get("Equipment", []):
                    dat.check(len(pair) >= 2, f"unexpected equipment row {key}")
                    counts["npc_equipment_rows"] += 1
                    for ident in set(pair[:2]):
                        if ident > 0:
                            role = "npc-equipment" if path.parent == game else "dungeon-npc-equipment"
                            result[ident].add((role, key, band["Level"], band.get("Name", "")))
                if band.get("TemplateId", 0) > 0:
                    result[band["TemplateId"]].add(("npc-base", key, band["Level"], band.get("Name", "")))
    for key, items in read_json(game / "MonsterWeapons.json").items():
        for ident in items:
            result[ident].add(("monster-weapon", key))
            counts["monster_weapon_links"] += 1
    for ident in read_json(game / "NpcPetSummons.json")["CreationItemTemplateIds"]:
        result[ident].add(("npc-pet-creation-item",))
        counts["npc_pet_creation_links"] += 1
    for key, policy in read_json(game / "MonsterCombatRules.json").items():
        for role, section in policy.items():
            entries = section if isinstance(section, list) else [section]
            for index, entry in enumerate(entries):
                if not isinstance(entry, dict):
                    continue
                for field in ("NanoId", "StartupNanoId", "PulseNanoId", "SpawnNanoId"):
                    if entry.get(field, 0) > 0:
                        result[entry[field]].add(("npc-combat-policy", key, role, index, field))
                        counts["npc_ability_policy_links"] += 1
    for line in read_json(game / "Perks.json")["PerkLines"]:
        for rank in line["Perks"]:
            result[rank["ItemId"]].add(("perk-rank", rank["Id"], rank["Tier"], line["Name"]))
            counts["perk_rank_links"] += 1
    for action in read_json(game / "PerkActions.json")["PerkActions"]:
        ident = action.get("ActionId")
        if ident:
            result[ident].add(("perk-action", action["Hash"], action.get("Name", "")))
            counts["perk_action_links"] += 1
        for tier in action.get("Tiers", []):
            for role in ("LowId", "HighId"):
                result[tier[role]].add(("perk-tier", action["Hash"], role, action.get("Name", "")))
                counts["perk_tier_links"] += 1
    research = read_json(game / "Research.json")
    for kind in ("PersonalResearch", "GlobalResearch"):
        for line in research[kind]:
            for rank in line["Tiers"]:
                result[rank["ItemId"]].add((kind, rank["Id"], rank["Tier"], line["Name"]))
                counts["research_rank_links"] += 1
    hashes = read_json(game / "ItemTemplates.json")

    def members(key, ancestors=frozenset()):
        # Enumerate typed item hash candidates only. Selection weights, QL and
        # mission admission remain properties of each actual caller.
        if key in ancestors or key not in hashes:
            return set()
        row = hashes[key]
        result_ids = set(row.get("Templates") or [])
        for child in row.get("Children") or []:
            result_ids.update(members(child, ancestors | {key}))
        return result_ids

    for quest in read_json(game / "Quests.json"):
        for role in ("SpecItem", "WorldItem"):
            key = (quest.get("Objective") or {}).get(role)
            if isinstance(key, str):
                for ident in members(key):
                    result[ident].add(("quest-item-hash-candidate", quest["Hash"], role, key))
                    counts["quest_item_hash_links"] += 1
    return result, counts


CHILD_LAUNCH = {53051, 53066, 53087, 53089, 53206, 53212, 53215, 53216, 53228, 53240, 53242}
PROC_REGISTRATION = {53224, 53227}
PROC_STATS = set(range(539, 543)) | set(range(552, 560))


def combat_role(op, args):
    """Describe the operand shape. Do not promote a route or infer a recipient."""
    if op not in COMBAT_SCOPE:
        return None
    if op in {53193, 53230, 53153}:
        return "open"
    if op not in {53002, 53073, 53185, 53196}:
        return "control"
    if len(args) >= 3 and args[0] in {1, 221}:
        return "maximum-fixed" if args[1] == args[2] else "maximum-open"
    if len(args) < 3 or args[0] not in {27, 132, 214}:
        return "other-stat"
    low, high = map(dat.signed, args[1:3])
    unit = "health" if args[0] == 27 else "nano"
    measure = "relative" if high == 0 and low else "fixed" if high == low else "range"
    return unit + "-" + measure


def child_operands(op, args):
    """Return role, candidate id, explicit percent. A reference is not proof of admission."""
    if op in CHILD_LAUNCH:
        return ("unverified" if op == 53242 else "launch", args[0], args[1] if op == 53089 else None)
    if op in PROC_REGISTRATION:
        return ("defensive" if op == 53224 else "offensive", args[1], args[0])
    if op == 53110 and args[0] in PROC_STATS:
        if 552 <= args[0] <= 555:
            return ("slot child", args[1], None)
        return ("slot chance", None, args[1]) if args[0] >= 556 else ("slot style", None, None)
    if op == 53162:
        return ("strain resistance", None, args[1])
    if op == 53236:
        return ("strain removal", None, None)
    return None


def appraisal(op, name, event, source, kind, roles, direct, grades, state_match):
    if source == 1 and not state_match:
        return MISSING, "No matching canonical state-machine entry row."
    if op in DISPLAY_ONLY:
        return DISPLAY, "Presentation is separately owned. No authoritative mutation credited."
    if op in {53208, 53209} and source == 0 and kind == dat.NANO and event == 0:
        return PARTIAL, "NanoRuntime anchors and recalls a local team. Retail cross-engine and private-instance behavior is unverified."
    if source == 1:
        return PARTIAL, "Canonical state row matched. Initial state and signal policy require caller validation."
    if source == 0 and op == 53028:
        if event == 10:
            return METADATA, "Init pair for the item's action vector. No independent character effect."
        return METADATA, "Action pair outside Init. Retain the descriptor without inferring a new event caller."
    if op == 53182 and source == 0 and kind == dat.NANO and event == 0:
        return PARTIAL, "Active NCU grant. Test selection, client removal and child execution separately."
    if op == 53026 and source == 0:
        if kind == dat.ITEM and event == 14:
            return PARTIAL, "One-shot assignment on actual wear. Template membership alone cannot prove an equipment binding."
        if kind == dat.NANO and event == 28:
            return PARTIAL, "Explicit holder cancellation only. Requires a removable active buff and satisfied row conditions."
    if op in {53045, 53110} and event in {24, 25, 26}:
        return IGNORED, "Registered field execution requires a live owned placement. Tower deployment and radius are unbound."
    if op == 53110 and event in {16, 23}:
        return IGNORED, "No joined enter and end-collision owner with a reversible assignment contract."
    if op == 53044 and source == 0 and event in {7, 14, 28}:
        return PARTIAL, {7: "Committed crafting result only. Other creation paths unverified.",
                         14: "Wearer feedback on equipment transition, not stat rebase.",
                         28: "Owner cancellation feedback only. Sibling periodic effects are independent."}[event]
    if op in KNOWN_MISSING:
        return MISSING, "No matching effect execution route. Alternate authored policies have separate identities."
    if event == 14 and name not in WEAR:
        return IGNORED, "OnWear is filtered by passive, appearance, equipment, proc and NPC-specific readers."
    if event not in {0, 5, 14, 20, 27} | WORLD_EVENTS:
        return IGNORED, "No general production caller for this authored event. Specialized world policies are separate."
    if op == 53033:
        return PARTIAL, "Loaded SkillTime role, conditional admission and lock execution. Retail server timing unverified."
    if name in WEAR_ONLY and event != 14 and not (kind == dat.NANO and name == "HeadMesh"):
        return IGNORED, "No immediate owner for this equipment-only projection."
    if name in NPC_ONLY and event == 14 and not (roles & {"npc-equipment", "dungeon-npc-equipment"}):
        return PARTIAL, "Specialized NPC consumer requires a confirmed equipment binding."
    if name in {"SpawnItem", "DelayedSpawnNpc"} and event in {14, 20}:
        return PARTIAL, "NPC equipment death and nano termination have separate eligibility and ownership."
    if source == 2:
        if event in {0, 3, 4, 16, 22} and (op in direct or name in {"Mesh", "Name"}):
            return PARTIAL, "Placement row requires canonical dynel join and portal or static-event admission."
        return IGNORED, "No matching placement adapter route for this event and opcode."
    if event in WORLD_EVENTS and (op in direct or name in {"Mesh", "Name"}):
        return PARTIAL, "World or item-on-target caller requires owning dynel, criteria and typed dispatch."
    if kind == dat.NANO and name in BUFF_MARKERS and event != 0:
        return IGNORED, "Running-nano marker scan is scoped to its landing list."
    if op in direct or name in WEAR or (kind == dat.NANO and name in BUFF_MARKERS):
        if op in KNOWN_PARTIAL or name in BUFF_MARKERS or name in WEAR_ONLY:
            return PARTIAL, "Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete."
        return PASSED, "Source route traced. Complete original contract and all callers remain unverified."
    if grades[op] == "UNKNOWN":
        return AUTHORITY, "No AORebirth execution route evidenced. Original authoritative behavior is unknown."
    return MISSING, "No matching effect execution route for this descriptor."


def csv_output(stack, folder, name, headings):
    stream = stack.enter_context((folder / name).open("w", encoding="utf-8", newline=""))
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(headings.split("|"))
    return writer


def u32(value):
    return value & 0xffffffff


def binding_groups(links):
    levels = defaultdict(set)
    ordinary = []
    for link in links:
        if link[0] in {"npc-equipment", "dungeon-npc-equipment", "npc-base", "npc-upload-candidate",
                       "dungeon-npc-upload-candidate"}:
            role, key, level, name, *through = link
            levels[role, key, name, tuple(through)].add(level)
        else:
            ordinary.append(link)
    ordinary.extend((role, key, sorted(bands), name, *through) for (role, key, name, through), bands in levels.items())
    return sorted(ordinary, key=compact)


def compare_projection(spell, raw, mapped, enums, formats):
    op = spell["op"]
    dat.check(op == raw[0] == mapped[2] and spell["version"] == raw[2], "opcode/version differs")
    original_criteria = [[dat.signed(a), dat.signed(b), op_id] for a, b, op_id in spell["criteria"]]
    dat.check(original_criteria == raw[5] == [[a, b, dat.number(enums, op_id)] for _, op_id, a, _, b in mapped[3]]
              and spell["special"] == raw[6], "criteria differ")
    common = [u32(raw[3][key]) for key in (3, 4, 32, 35)]
    projected = [u32(mapped[5]), u32(mapped[6]), u32(mapped[4]), common[3]]
    dat.check(projected == [common[0] or 1, *common[1:]], "mapped common fields differ from mirror")
    unsigned = [u32(value) if type(value) is int else value for value in mapped[0]]
    reason = "equal" if unsigned == spell["args"] else dat.projection_reason(spell["args"], unsigned, formats.get(op, ()))
    header = "equal" if spell["kind"] == u32(raw[1]) else "converted"
    return projected, reason, header, unsigned


class Census:
    def __init__(self, game, opcodes, writers):
        self.counts = Counter()
        self.projection = Counter()
        self.normalizations = Counter()
        self.names = {value: name for name, value in dat.labels("FunctionType").items()}
        self.events = dat.labels("EventType")
        self.operators = dat.labels("Operator")
        self.formats = {int(k): v.split(",") for k, v in re.findall(
            r"^(\d+)=(\S+)", (ROOT / "Tools/RDBDataExtractor/FunctionSets.cfg").read_text("utf-8-sig"), re.M)}
        self.evidence = read_json(opcodes / "census.json")
        self.registry = {row["id"]: row for row in read_json(opcodes / "semantics.json")["registry"]}
        self.readers = {row["action"]: row for row in read_json(opcodes / "readers.json")["actions"]}
        self.original_grade = {op: row["status"] for op, row in self.registry.items()}
        self.sites, self.direct = runtime_sites(dat.labels("FunctionType"))
        self.bindings, self.binding_counts = bindings()
        self.index = {(source, ordinal): (kind, ident) for source, ordinal, kind, ident in self.evidence["owners"]}
        # The occurrence index omits templates without effects, including duration-only
        # "Affected by" markers. Resolve against every verified canonical template.
        self.template_types = {}
        self.child_candidates = []
        self.reverse_index = {ident: ordinal for (source, ordinal), (_, ident) in self.index.items() if source == 0}
        self.state_entries = {(machine["Id"], state["Id"], position): spell for machine in
                              read_json(ROOT / "GameData/ObjectStateMachines.json")["Machines"] for state in machine["States"]
                              for position, spell in enumerate(state["EntrySpells"])}
        self.links = defaultdict(list)
        for index, source, ordinal, _, op, operand, kind, ident, terminal, edge in read_json(opcodes / "graph.json")["references"]:
            self.links[index].append([operand, kind, ident, "catalog identity" if terminal is not None else "missing", edge])
            if source == 0 and op == 53019 and terminal is not None:
                crystal = self.index[source, ordinal][1]
                for link in tuple(self.bindings.get(crystal, ())):
                    if link[0] in {"npc-equipment", "dungeon-npc-equipment"}:
                        role = "npc-upload-candidate" if link[0] == "npc-equipment" else "dungeon-npc-upload-candidate"
                        self.bindings[ident].add((role, *link[1:], crystal))
                        self.binding_counts["npc_upload_candidate_links"] += 1
        self.positions = defaultdict(list)
        for index, row in enumerate(self.evidence["occurrences"]):
            self.positions[tuple(row[:3])].append((index, row))
        self.by_opcode = defaultdict(Counter)
        self.opcode_owners = defaultdict(set)
        self.contexts = defaultdict(Counter)
        self.context_owners = defaultdict(set)
        self.programs = Counter()
        self.contents = Counter()
        self.problems = defaultdict(Counter)
        self.content_classes = defaultdict(Counter)
        self.direct_by_source = Counter()
        self.problem_owners = defaultdict(set)
        self.problem_programs = defaultdict(set)
        self.witnesses = {}
        self.apply_on = defaultdict(Counter)
        self.recipient_scopes = Counter()
        (self.owner_rows, self.occurrence_rows, self.differences, self.binding_rows,
         self.recipient_rows, self.travel_rows, self.action_rows, self.modifier_rows, self.child_rows, self.combat_rows) = writers
        self.game = game

    def process(self, entry, category, owner, label, roles, spell, mapped=None, state_match=None):
        index, row = entry
        source, ordinal, child, field, action, op, event, signature, common_sig, group, flags = row
        kind, ident = owner
        dat.check(op == spell["op"], f"opcode mismatch {owner}/{field}/{action}")
        common = spell["common"]
        projected, projection, header, canonical_operands = mapped or (common, "supplemental", "supplemental", None)
        status, reason = appraisal(op, self.names.get(op, ""), event, source, kind, roles, self.direct, self.original_grade, state_match)
        if projected[2] != common[2]:
            if op != 53033:
                status, reason = PARTIAL, "ApplyOn differs from authored value. Native cache-equivalence needs a caller witness."
        if projection == "open":
            status, reason = WRONG, "Positional projection differs outside the known converter rules."
        if status != WRONG and op in {53139, 53140, 53141} and len(spell["args"]) >= 2 and not 0 <= spell["args"][1] <= 31:
            status, reason = PARTIAL, "Native low-five shift at dispatch. No original activation route established for this outlier."
        count, interval, target, target_list = map(dat.signed, common)
        if op in MODIFIER_SCOPE:
            operands = [dat.signed(value) for value in spell["args"]]
            lifecycle = {14: "wear", 20: "termination", 28: "cancellation",
                         24: "friendly", 25: "hostile", 26: "personal"}.get(event, "other")
            if event == 0:
                lifecycle = "nano-use" if kind == dat.NANO else "item-use"
            if source != 0:
                lifecycle = "state" if source == 1 else "placement"
            if event in {24, 25} and operands[0] in {27, 214}:
                lifecycle += "-vital-unresolved"
            self.modifier_rows.writerow((index, source, kind, ident, event, op, dat.signed(projected[2]),
                                         count, interval, compact(operands), len(spell["criteria"]), lifecycle))
        if op in ACTION_SCOPE:
            self.action_rows.writerow((index, source, kind, ident, label, field, action, event, op, target,
                                       projected[2], count, interval, compact(spell["args"]), compact(canonical_operands),
                                       compact(spell["criteria"]), status, reason))
        if op in WORLD_ROUTING:
            self.travel_rows.writerow((index, source, kind, ident, label, ordinal, child, field, action, event, op,
                                       self.names.get(op, ""), target, target_list, compact(spell["args"]),
                                       compact(canonical_operands), compact(spell["criteria"]), status, reason))
        if status == PASSED and target == 14:
            reason = "Fighting recipient binds through the acting character; a missing fighting recipient skips the row."
        runtime_target = dat.signed(projected[2])
        role = combat_role(op, spell["args"])
        if role:
            self.combat_rows.writerow((index, source, kind, ident, label, ordinal, child, field, action, event, op,
                                       target, runtime_target, target_list, count, interval,
                                       compact([dat.signed(word) for word in spell["args"]]), compact(canonical_operands),
                                       compact(spell["criteria"]), role, status))
        binding = child_operands(op, spell["args"])
        if binding:
            role, candidate, percent = binding
            self.child_candidates.append(((index, source, kind, ident, label, field, action, event, op, runtime_target,
                                           count, interval, compact(spell["args"]), compact(canonical_operands),
                                           compact(spell["criteria"]), role), candidate, percent, status))
        self.apply_on[source][runtime_target] += 1
        scopes = []
        name = self.names.get(op, "")
        if runtime_target in {14, 23}:
            scopes.append("remote recipient")
        if event == 4 and name == "DestroyItem":
            scopes.append("item-on-item destruction")
        if source in {1, 2} and runtime_target not in {2, 3, 14, 23}:
            scopes.append("static owner recipient")
        if name in {"CastChance", "AreaCastNano"}:
            scopes.append("nested recipient")
        if scopes:
            self.recipient_scopes.update(scopes)
            self.recipient_rows.writerow((index, source, kind, ident, label, child, field, action, event, op, name,
                                          target, runtime_target, count, interval, target_list, bool(spell["criteria"]),
                                          ";".join(scopes), status))
        timing = "indefinite count" if count == -1 else "negative count" if count < -1 else \
            "count zero" if count == 0 else "repeated" if count > 1 else "delayed once" if interval else "immediate"
        context = (op, source, category, event, kind, target, runtime_target, target_list, timing,
                   bool(spell["criteria"]), status, reason)
        self.contexts[context]["occurrences"] += 1
        self.contexts[context][f"count:{count}"] += 1
        self.contexts[context][f"interval:{interval}"] += 1
        self.context_owners[context].add(owner)
        self.by_opcode[op][status] += 1
        self.opcode_owners[op].add(owner)
        self.counts[f"source:{source}"] += 1
        self.counts[f"category:{category}"] += 1
        self.counts[f"status:{status}"] += 1
        self.counts["authored_negative_interval"] += interval < 0
        self.counts["authored_nondefault_target_list"] += target_list != (9 if source == 0 else -1)
        self.direct_by_source[source] += op in self.direct
        self.projection[projection] += 1
        self.normalizations[header] += 1
        if self.occurrence_rows is not None:
            self.occurrence_rows.writerow((index, source, kind, ident, label, ordinal, child, field, action, event, op,
                                           signature, common_sig, compact(spell["args"]), compact(common),
                                           compact(spell["criteria"]), compact(projected), compact(canonical_operands), projection, status,
                                           flags, compact(self.links.get(index, []))))
        if projection == "open" or projected[2] != common[2]:
            self.differences.writerow((kind, ident, label, event, action, op, projection, compact(common), compact(projected)))
        if status in GAPS or status in {AUTHORITY, DISPLAY}:
            problem = op, status, reason
            self.problems[problem]["occurrences"] += 1
            self.problem_owners[problem].add(owner)
            self.problem_programs[problem].add((source, ordinal, child, field, event))
            self.witnesses.setdefault(problem, (kind, ident, label, event))
        return op, event, status, self.links.get(index, ())

    def save_owner(self, owner, source, label, categories, reviewed, canonical=(), placement=()):
        programs = defaultdict(list)
        dependencies = set()
        for program, (op, event, status, refs) in reviewed:
            programs[program].append((op, status))
            dependencies.update(tuple(ref[:4]) for ref in refs)
        totals = Counter(status for rows in programs.values() for _, status in rows)
        for rows in programs.values():
            states = {status for _, status in rows}
            self.programs["nonempty"] += 1
            candidate = not bool(states & (NO_ROUTE | {DISPLAY, WRONG}))
            self.programs["metadata_only"] += states == {METADATA}
            self.programs["route_candidate"] += candidate and states != {METADATA}
            self.programs["mixed_metadata_candidate"] += candidate and METADATA in states and len(states) > 1
            self.programs["gap"] += bool(states & GAPS)
            self.programs["absent_route"] += bool(states & ABSENT)
            self.programs["authority_unresolved"] += AUTHORITY in states
        if not totals:
            return
        self.contents["nonempty"] += 1
        self.contents["gap"] += bool(totals.keys() & GAPS)
        self.contents["absent_route"] += bool(totals.keys() & ABSENT)
        self.contents["authority_unresolved"] += AUTHORITY in totals
        self.contents["pure_presentation"] += set(totals) == {DISPLAY}
        for category in categories:
            self.content_classes[category]["nonempty"] += 1
            self.content_classes[category]["gap"] += bool(totals.keys() & GAPS)
            self.content_classes[category]["absent_route"] += bool(totals.keys() & ABSENT)
        if not totals.keys() & (GAPS | {AUTHORITY, DISPLAY, METADATA}):
            return
        effects = Counter(op for rows in programs.values() for op, _ in rows)
        gap_effects = Counter(op for rows in programs.values() for op, status in rows if status in GAPS)
        grouped = binding_groups(canonical)
        for binding in grouped:
            self.binding_rows.writerow((*owner, binding[0], compact(binding[1:])))
        self.owner_rows.writerow((source, *owner, label, ";".join(sorted(categories)), len(programs), totals.total(),
                                  sum(n for status, n in totals.items() if status in GAPS), compact(totals),
                                  compact(effects), compact(gap_effects), compact(sorted(dependencies)),
                                  len(grouped), compact(placement)))

    def templates(self):
        for native, template in zip(dat.originals(self.game), records(ITEMS), strict=True):
            kind, ident = owner = native["type"], native["id"]
            self.template_types[ident] = kind
            label = template[13]
            mirror = template[14]
            dat.check(template[6] == ident and (mirror[18] is not None) == (kind == dat.NANO), f"identity {owner}")
            self.counts["nano_templates" if kind == dat.NANO else "item_templates"] += 1
            authored = {i: field for i, field in enumerate(native["fields"]) if field["field"] == 2}
            runtime = {dat.number(self.events, event): rows for event, rows in template[4]}
            dat.check(list(mirror[11]) == [field["sub"] for field in authored.values()], f"mirror events {owner}")
            dat.check(list(runtime) == [field["sub"] for field in authored.values() if field["rows"]], f"runtime events {owner}")
            owns = set(self.bindings.get(ident, ()))
            roles = {link[0] for link in owns}
            reviewed = []
            categories = set(roles)
            if kind == dat.NANO:
                categories.add("nano-template")
                stats = template[12]
                # Store authored cells and the separate six-slot requirement view.
                keys = (75, 546, 547, 548, 549, 550)
                authored_lines = tuple(stats.get(key) for key in keys)
                requirement_lines = (stats.get(75, ident), *(stats.get(key, 0) for key in keys[1:]))
                owns.add(("nano-line-cells", authored_lines, requirement_lines))
                self.binding_counts["nano_line_definitions"] += 1
            else:
                categories.add("item-template")
                if template[1] and template[2]:
                    categories.add("attack-defense-weights")
            if ident in self.reverse_index:
                ord_ = self.reverse_index[ident]
                entries = self.positions.pop((0, ord_, -1))
                for field_idx, members in groupby(entries, key=lambda pair: pair[1][3]):
                    field = authored[field_idx]
                    event = field["sub"]
                    original = field["rows"]
                    if kind == dat.ITEM and ident in CRYSTALS and event == 0:
                        members = list(members)
                        dat.check([s["op"] for s in original] == [53063, 53130, 53033]
                                  and original[-1]["args"] == [3, 160, 300] and not original[-1]["criteria"]
                                  and original[-1]["common"] == [1, 0, 2, 9]
                                  and len(members) == 3 and members[-1][1][5] == 53033,
                                  f"unexpected crystal exception {owner}")
                        self.counts["intentional_lock_removals"] += 1
                        members, original = members[:-1], original[:-1]
                    for entry, spell, raw, mapped in zip(members, original, mirror[11][event], runtime[event], strict=True):
                        row = entry[1]
                        dat.check(row[6] == event, f"event mismatch {owner}")
                        category = self.evidence["categories"][row[9]]
                        categories.add(category)
                        projected = compare_projection(spell, raw, mapped, self.operators, self.formats)
                        if spell["op"] == 53028:
                            original_pair = [u32(raw[3][k]) for k in (55, 0, 39)]
                            dat.check(original_pair == spell["args"] and projected[3] == original_pair[:2],
                                      f"AddSkill mirror {owner}")
                        if spell["op"] == 53033:
                            dat.check(projected[0][2] == (3 if template[12].get(371) else 2),
                                      f"SkillTime recipient {owner}")
                        reviewed.append((field_idx, self.process(entry, category, owner, label, roles, spell, projected)))
            dat.check(len(reviewed) == sum(map(len, runtime.values())), f"unpaired effects {owner}")
            self.save_owner(owner, 0, label, categories, reviewed, owns)

    def environment(self):
        for ordinal, resource in enumerate(read_json(self.game / "environment.json")):
            kind, ident = owner = resource["type"], resource["id"]
            if kind not in (1000015, 1000026):
                continue
            source = 1 if kind == 1000015 else 2
            reviewed, placement = [], []
            for child, entry in enumerate(resource["data"]):
                rows = self.positions.pop((source, ordinal, child), ())
                if rows:
                    placement.append((child, entry["id"]) if source == 1 else
                                     (child, entry["pf"], entry["identity"], entry["template"]))
                for item in rows:
                    row = item[1]
                    field, pos = row[3:5]
                    event = row[6]
                    if source == 1:
                        spell = entry["spells"][pos]
                        canonical = self.state_entries.get((ident, entry["id"], pos))
                        state_match = canonical is not None and canonical["FunctionType"] == spell["op"]
                        self.counts["canonical_state_entry_matches"] += state_match
                        if state_match:
                            canonical_common = [u32(canonical[k]) for k in ("TickCount", "TickInterval", "Target", "Metadata35")]
                            self.counts["canonical_state_common_matches"] += canonical_common == spell["common"]
                    else:
                        spell = entry["fields"][field]["rows"][pos]
                        state_match = None
                        dat.check(entry["fields"][field]["sub"] == event, f"placement event {owner}")
                    reviewed.append(((child, field), self.process(item, "other", owner, "", set(), spell, state_match=state_match)))
            self.save_owner(owner, source, "", {"state" if source == 1 else "placement"}, reviewed, placement=placement)

    def children(self):
        for fields, candidate, percent, status in self.child_candidates:
            kind = self.template_types.get(candidate)
            resolution = "" if candidate is None else "nano" if kind == dat.NANO else (
                "non-nano" if kind is not None else "absent")
            self.child_rows.writerow((*fields, candidate, resolution, percent, status))

    def matrices(self, opcode_rows, context_rows):
        for key, counts in sorted(self.contexts.items()):
            context_rows.writerow((*key, len(self.context_owners[key]), counts["occurrences"],
                                   compact({k: v for k, v in counts.items() if k != "occurrences"})))
        native_impact = {row["action"]: row for row in self.evidence["impact"]}
        for op in sorted(self.registry.keys() | self.by_opcode.keys() | self.direct):
            entry = self.registry.get(op, {})
            reader = self.readers.get(op, {})
            status = self.by_opcode[op]
            native = native_impact.get(op, {})
            arguments = [[x["key"], x["storage"], x["interpolated"], x["semantics"]["grade"],
                          x["semantics"]["signedness"], x["semantics"]["role"]] for x in entry.get("descriptorArguments", [])]
            original_name = "/".join(name for name, _ in entry.get("names", []))
            opcode_rows.writerow((op, self.names.get(op, ""), original_name, status.total(), len(self.opcode_owners[op]),
                                  op in self.direct, "; ".join(sorted(status)) or UNUSED, compact(status), entry.get("status"),
                                  entry.get("registered"), entry.get("registration"), entry.get("ordinaryAdmission"),
                                  reader.get("dispatchBranch"), reader.get("firstCallTarget"), entry.get("localImplementation"),
                                  compact(arguments), compact(entry.get("interpolation")), compact(entry.get("gaps", [])),
                                  native.get("operandSignatures", ""), compact(self.sites.get(op, {}))))

    def summary(self):
        priority = []
        incomplete_weight = {WRONG: 3, MISSING: 2, IGNORED: 2, PARTIAL: 1, AUTHORITY: 0, DISPLAY: 0}
        for (op, status, reason), total in self.problems.items():
            key = (op, status, reason)
            native = self.original_grade[op]
            owners = len(self.problem_owners[key])
            score = (3 if op in CRITICAL_SYSTEMS else 1) + incomplete_weight[status] + len(str(owners)) - 1
            score += {"PROVEN": 2, "PARTIAL": 1, "UNKNOWN": 0}[native]
            priority.append(dict(opcode=op, name=self.names.get(op, ""), status=status, gap=reason,
                                 occurrences=total["occurrences"], owners=owners,
                                 programs=len(self.problem_programs[key]), witness=self.witnesses[key],
                                 native_grade=native, shared_system=op in CRITICAL_SYSTEMS, score=score))
        priority.sort(key=lambda row: (-row["score"], -row["owners"], -row["occurrences"], row["opcode"], row["gap"]))
        direct_rows = sum(self.by_opcode[op].total() for op in self.direct)
        dat.check(not self.positions, "unreconciled occurrence locators")
        dat.check(self.counts["intentional_lock_removals"] == len(CRYSTALS)
                  and self.counts["source:0"] + len(CRYSTALS) == self.evidence["counts"]["templateOccurrences"],
                  "template count differs")
        dat.check(self.counts["source:1"] + self.counts["source:2"] == self.evidence["counts"]["auxiliaryOccurrences"],
                  "supplemental count differs")
        dat.check(self.programs["nonempty"] == self.evidence["counts"]["nonemptyActionLists"], "program count differs")
        return dict(counts=self.counts, canonical_links=self.binding_counts, positional_projection=self.projection,
                    header_projection=self.normalizations, contexts=len(self.contexts), content=self.contents,
                    content_by_overlapping_binding_or_category=self.content_classes, direct_by_source=self.direct_by_source,
                    programs=self.programs, direct_used_opcodes=len(self.direct & self.by_opcode.keys()),
                    direct_rows=direct_rows, used_opcodes=sum(bool(c) for c in self.by_opcode.values()),
                    document_opcode_rows=len(self.registry.keys() | self.by_opcode.keys() | self.direct),
                    native=self.evidence["counts"], native_dependency_candidates=sum(map(len, self.links.values())),
                    runtime_apply_on=self.apply_on, recipient_scopes=self.recipient_scopes,
                    top50=priority[:50])


def apartment_placements(evidence, output):
    exports = evidence / "rebuild/exports"
    folder = exports / "original_cities_housing"
    dat.checked_files(folder, ("housing.json",))
    source = "original_collision_physics/indoor_placements.jsonl"
    manifest = read_json(folder / "manifest.json")
    dat.check(dat.digest(exports / source) == manifest["dependencies"][source], "036 apartment placement source changed")
    housing = read_json(folder / "housing.json")
    doors = {row[0]: (row[1], row[2], row[4], row[5]) for row in housing["doorKeys"]}
    placements = {row[0]: row[1:4] for row in housing["placements"] if row[3] in doors}
    counts = Counter()
    with (exports / source).open(encoding="utf-8") as stream:
        for index, line in enumerate(stream):
            if index not in placements:
                continue
            resource, ordinal, template = placements[index]
            original = json.loads(line)
            dat.check((original["pf"], original["ordinal"], original["template"][1]) ==
                      (resource, ordinal, template), f"036 apartment placement mismatch at {index}")
            card, mask, destination, _ = doors[template]
            output.writerow((template, card, mask, destination, resource, ordinal, *original["identity"],
                             compact(original["position"]), compact(original["quaternion_wxyz"])))
            counts[template] += 1
    dat.check(counts == {template: row[3] for template, row in doors.items()}, "036 apartment placement count differs")


def main():
    from contextlib import ExitStack

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--evidence-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--occurrences", action="store_true", help="also write ordered raw operands and references")
    args = parser.parse_args()
    game, opcodes = source_files(args.evidence_root)
    folder = args.output.resolve()
    for protected in (args.evidence_root.resolve(), ROOT / "GameData", ROOT / "GameData.Packed"):
        dat.check(not folder.is_relative_to(protected), f"output must remain outside {protected.name}")
    folder.mkdir(parents=True, exist_ok=False)
    with ExitStack() as stack:
        def output(filename, columns):
            return csv_output(stack, folder, filename, columns)

        owners = output("AFFECTED_CONTENT.csv", "source|type|id|name|category_or_binding|effect_programs|occurrences|"
                        "known_gap_occurrences|classifications|opcode_counts|gap_opcode_counts|native_reference_candidates|"
                        "canonical_inbound_binding_records|environment_children")
        inbound = output("EFFECT_CONTENT_BINDINGS.csv", "type|id|canonical_binding|role_specific_fields")
        affected = output("EFFECT_CONVERSION_DIFFERENCES.csv", "type|id|name|event|ordinal|opcode|projection_rule|"
                          "original_common|canonical_common")
        occurrence = output("EFFECT_OCCURRENCES.csv", "native_ordinal|source|type|id|name|owner_ordinal|child|field|"
                            "action|event|opcode|operand_signature|common_signature|raw_operands|raw_common|"
                            "criteria|canonical_common|canonical_operands_unsigned|projection|classification|native_flags|"
                            "native_reference_candidates") if args.occurrences else None
        recipient = output("EFFECT_RECIPIENT_SCOPE.csv", "native_ordinal|source|type|id|name|child|field|action|event|"
                           "opcode|opcode_name|original_apply_on|canonical_apply_on|count|interval|original_target_list|"
                           "conditional|scope|classification")
        travel = output("EFFECT_WORLD_TRAVEL_SCOPE.csv", "native_ordinal|source|type|id|name|owner_ordinal|child|field|"
                        "action|event|opcode|opcode_name|original_apply_on|original_target_list|original_operands|"
                        "canonical_operands_unsigned|criteria|classification|route_assessment")
        actions = output("EFFECT_ACTION_SCOPE.csv", "native_ordinal|source|type|id|name|field|action|event|opcode|"
                         "original_apply_on|canonical_apply_on|count|interval|original_operands|"
                         "dat_positional_operands_unsigned|criteria|classification|route_assessment")
        modifiers = output("EFFECT_MODIFIER_SCOPE.csv", "native_ordinal|source|type|id|event|opcode|apply_on|count|"
                           "interval|signed_words|criteria_count|lifecycle")
        children = output("EFFECT_CHILD_SCOPE.csv", "native_ordinal|source|type|id|name|field|action|event|opcode|"
                          "canonical_apply_on|count|interval|original_operands|dat_positional_operands_unsigned|"
                          "criteria|role|child_nano|resolution|percent|classification")
        combat = output("EFFECT_COMBAT_SCOPE.csv", "native_ordinal|source|type|id|name|owner_ordinal|child|field|"
                        "action|event|opcode|apply_on|canonical_apply_on|target_list|count|interval|signed_words|"
                        "dat_positional_operands_unsigned|criteria|role|classification")
        census = Census(game, opcodes, (owners, occurrence, affected, inbound, recipient, travel,
                                        actions, modifiers, children, combat))
        census.templates()
        census.environment()
        census.children()
        apartments = output("EFFECT_APARTMENT_PLACEMENTS.csv", "template|card|ownership_mask|destination_resource|"
                            "source_resource|placement_ordinal|identity_type|identity_instance|position|rotation_wxyz")
        apartment_placements(args.evidence_root, apartments)
        opcode = output("EFFECT_OPCODE_MATRIX.csv", "opcode|aorebirth_name|native_name|occurrences|typed_owners|"
                        "direct_item_dispatch|classes|occurrences_by_class|native_grade|descriptor_registered|registration|"
                        "native_admission|native_dispatch_branch|native_first_call|native_local_implementation|"
                        "native_operands_key_storage_interpolated_grade_signedness_role|native_interpolation|"
                        "native_gaps|native_unique_operand_signatures|server_reference_sites_relative_to_ZoneEngine_Core")
        context = output("EFFECT_CONTEXT_MATRIX.csv", "opcode|source|category|event|owner_type|original_apply_on|"
                         "canonical_apply_on|original_target_list|schedule|conditional|classification|route_assessment|"
                         "typed_owners|occurrences|raw_execution_count_and_interval_histograms")
        census.matrices(opcode, context)
        summary = census.summary()
        summary.update(items_sha256=dat.digest(ITEMS), manifest_024=dat.digest(game / "manifest.json"),
                       manifest_050=dat.digest(opcodes / "manifest.json"))
        (folder / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2, sort_keys=True) + "\n", encoding="utf-8", newline="\n")
    print(compact({key: value for key, value in summary.items() if key != "top50"}))


if __name__ == "__main__":
    main()
