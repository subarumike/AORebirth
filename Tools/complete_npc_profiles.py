"""Plan donor-derived combat profiles for existing identity-only GameData entries."""

import argparse
import bisect
from collections import defaultdict
from fractions import Fraction
import math
from pathlib import Path
import re

if __package__:
    from .reconstruct_spawn_bindings import output_json, read_json, sha256, valid_monster_data
else:
    from reconstruct_spawn_bindings import output_json, read_json, sha256, valid_monster_data


STAT_ENUM = (
    Path(__file__).resolve().parent.parent
    / "AORebirth/Libraries/Source/AOtomation/AOtomation.Messaging/src/SmokeLounge.AOtomation.Messaging/GameData/CharacterStat.cs"
)
FUNCTION_ENUM = Path(__file__).resolve().parent.parent / "AORebirth/Libraries/Source/AORebirth.Enums/FunctionType.cs"
ARMOR = ("ProjectileAC", "MeleeAC", "EnergyAC", "ChemicalAC", "RadiationAC", "ColdAC", "PoisonAC", "FireAC")
DEFENSE = ("DuckExp", "DodgeRanged", "EvadeClsC", "NanoAC")
ORDINARY_SKILLS = (
    "MartialArts", "_1hBlunt", "_1hEdged", "MeleeEnergy", "Skill2hEdged", "Piercing", "_2hBlunt",
    "SharpObject", "Grenade", "HeavyWeapons", "Bow", "Pistol", "Rifle", "MGSMG", "Shotgun",
    "AssaultRifle", "RangedEnergy", "MeleeInit", "RangedInit", "PhysicalInit", "NanoCInit",
)
LEVEL_STATS = (
    "MaxHealth", "Health", "CurrentNano", "MaxNanoEnergy", "RunSpeed", "MinDamage", "MaxDamage",
    "DamageBonus", "AMS", "DMS", "Strength", "Agility", "Stamina", "Intelligence", "Sense", "Psychic",
) + ARMOR + DEFENSE + ORDINARY_SKILLS
FIXED_STATS = (
    "AggDef", "Aggressiveness", "BreedHostility", "AttackDelay", "RechargeDelay", "AttackDelayCap",
    "RechargeDelayCap", "DefaultAttackType", "CombatRange", "AttackRange", "WeaponRange", "NanoRange",
    "ProximityRangeOutdoors", "ProximityRangeIndoors", "NPCCryForHelpRange", "DamageType",
    "AMSModifier", "DMSModifier",
)
DONOR_STATS = LEVEL_STATS + FIXED_STATS
REQUIRED_STATS = ("MaxHealth", "Health", "MaxNanoEnergy", "CurrentNano", "RunSpeed", "BreedHostility") + ARMOR + DEFENSE
RECEIVER_SCALING = ("MaxHealth", "Health", "RunSpeed", "Scale")
RECEIVER_PROPERTIES = {
    "CharacterFlags", "TemplateId", "HasHeadMesh", "Textures", "Meshes", "TextureOverrides",
    "KnuBotId", "LootTable", "CorpseFullUpdateTemplate",
}
ORDINARY_FEATURES = {"NoMove", "Wander", "Social"}


def enum_values(path):
    return {name: int(value, 0) for name, value in re.findall(
        r"^\s*(\w+)\s*=\s*(0x[0-9A-Fa-f]+|[0-9]+)\b", path.read_text(encoding="utf-8-sig"), re.M,
    )}


def stat_ids():
    """Resolve names from the same enum the runtime uses."""
    ids = {name: str(value) for name, value in enum_values(STAT_ENUM).items()}
    for name in (*DONOR_STATS, *RECEIVER_SCALING, "Level", "MonsterData", "NPCFamily"):
        if name not in ids:
            raise ValueError(f"Unknown CharacterStat name: {name}")
    return ids


def nearest(entries, level):
    return min(entries, key=lambda row: (abs(row["Level"] - level), row["Level"]))


def valid_stat(value):
    return type(value) is int and -(2**31) <= value < 2**31 and value != 1234567890


def stat_points(bands, stat_id):
    return [(band["Level"], band["Stats"][stat_id]) for band in bands if valid_stat(band["Stats"].get(stat_id))]


def estimate(points, level, *, scale, extrapolate=0):
    """Use the runtime's level interpolation and midpoint-away-from-zero rounding."""
    levels = [point[0] for point in points]
    index = bisect.bisect_left(levels, level)
    if (index < len(points) and levels[index] == level) or len(points) == 1:
        return points[min(index, len(points) - 1)][1], [levels[min(index, len(points) - 1)]], "band"
    edge = levels[0] if index == 0 else levels[-1]
    outside = index in (0, len(points))
    if not scale or (outside and abs(level - edge) > extrapolate):
        band, value = min(points, key=lambda point: (abs(point[0] - level), point[0]))
        return value, [band], "nearest_band"
    upper = max(1, min(index, len(points) - 1))
    lo, left = points[upper - 1]
    hi, right = points[upper]
    result = Fraction(left) + Fraction((right - left) * (level - lo), hi - lo)
    rounded = math.floor(result + Fraction(1, 2)) if result >= 0 else math.ceil(result - Fraction(1, 2))
    return rounded, [lo, hi], "extrapolated" if outside else "interpolated"


def catalog_bands(catalog, key):
    bands = sorted(catalog[key].get("Templates") or (), key=lambda band: band["Level"])
    if not bands or len({b["Level"] for b in bands}) != len(bands):
        raise ValueError(f"Expected distinct, spawnable donor bands for {key}")
    return bands


def find_donors(catalog, name, monster_data, family, level, ids):
    results = []
    for key, entry in catalog.items():
        bands = entry.get("Templates")
        if not bands:
            continue
        selected = nearest(bands, level)
        stats = selected["Stats"]
        same_name = (selected.get("Name") or "").casefold() == name.casefold()
        same_md = stats.get(ids["MonsterData"]) == monster_data
        same_family = stats.get(ids["NPCFamily"]) == family
        if not (same_name or same_md or same_family):
            continue
        lo = min(band["Level"] for band in bands)
        hi = max(band["Level"] for band in bands)
        score = sum(valid_stat(stats.get(ids[stat])) for stat in REQUIRED_STATS)
        results.append({
            "hash": key, "name": selected["Name"], "monster_data": stats.get(ids["MonsterData"]),
            "family": stats.get(ids["NPCFamily"]), "same_name": same_name,
            "same_monster_data": same_md, "same_family": same_family, "level_range": [lo, hi],
            "level_distance": max(lo - level, level - hi, 0), "documented_core_fields": score,
            "equipment": selected.get("Equipment", []),
        })
    return sorted(results, key=lambda row: (
        not row["same_monster_data"], not row["same_family"], not row["same_name"],
        -row["documented_core_fields"], row["level_distance"], row["hash"],
    ))


def equipment_provenance(request, observed, catalog, weapon_catalog, item_audit):
    target, donor, equipment = request["target"], request["donor"], request["approved_equipment"]
    passive_because = request.get("noncombat_reason")
    weapon_hash = request.get("receiver_weapon")
    equipment_donor = request.get("equipment_donor", donor)
    if passive_because:
        flag = enum_values(STAT_ENUM.with_name("CharacterFlags.cs"))["HasBlueName"]
        if (equipment or weapon_hash or request.get("combat_rules") or not passive_because.strip()
            or any((band.get("CharacterFlags", 0) & flag) == 0 for band in observed)):
            raise ValueError(f"Passive status must preserve the established blue-name flags for {target}")
        return {"noncombat_reason": passive_because}
    if not equipment or any(len(pair) != 2 or any(type(item) is not int or item <= 0 for item in pair)
                            for pair in equipment):
        raise ValueError(f"An approved weapon equipper is required for {target}")
    if weapon_hash:
        if not request.get("equipment_reason", "").strip() or "equipment_donor" in request:
            raise ValueError(f"An independently verified receiver weapon for {target} needs provenance")
        weapon_ids = weapon_catalog.get(weapon_hash)
        equip = enum_values(FUNCTION_ENUM)["EquipMonsterWeapon"]
        event = {"event": "OnWear", "id": equip, "args": [weapon_hash]}
        for item in {item for pair in equipment for item in pair}:
            record = item_audit.get(item, {})
            expansion = record.get("expansion", [])
            if (not weapon_ids or [weapon["id"] for weapon in expansion] != weapon_ids
                or record.get("events") != [event]
                or any(effect["event"] != "OnActivate" for weapon in expansion for effect in weapon["events"])):
                raise ValueError(f"Canonical ordinary weapon audit does not cover {item} for {target}")
        return {"receiver_weapon": weapon_hash, "weapon_template_ids": weapon_ids}
    equipment_bands = catalog_bands(catalog, equipment_donor)
    donor_equipment = {tuple(item[:2]) if len(item) > 1 else (item[0], item[0])
                       for band in equipment_bands for item in band.get("Equipment", ()) if item}
    if any(tuple(pair) not in donor_equipment for pair in equipment):
        raise ValueError(f"An approved weapon equipper for {target} does not exist in donor {equipment_donor}")
    if equipment_donor != donor and not request.get("equipment_reason", "").strip():
        raise ValueError(f"A separate equipment donor for {target} needs a reason")
    return {"equipment_donor": equipment_donor}


def build_leaf(request, pending, catalog, ids, weapon_catalog, item_audit):
    target, donor = request["target"], request["donor"]
    if not request["archetype"].strip() or not request["donor_reason"].strip():
        raise ValueError(f"{target} needs a reviewed combat archetype and donor rationale")
    lo, hi = request["levels"]
    observed = sorted(request["observed_bands"], key=lambda band: band["Level"])
    if (not 1 <= lo <= hi or not observed or len({band["Level"] for band in observed}) != len(observed)
        or any(not lo <= band["Level"] <= hi for band in observed)):
        raise ValueError(f"Invalid level coverage for {target}")
    actor_name = pending["Name"]
    monster_data = observed[0]["Stats"][ids["MonsterData"]]
    family = observed[0]["Stats"][ids["NPCFamily"]]
    eligible = pending.get("ObservedMonsterData", [pending.get("MonsterData")])
    if (not valid_monster_data(monster_data) or monster_data not in eligible or type(family) is not int or family < 0
        or any(band["Name"] != actor_name or band["Stats"][ids["MonsterData"]] != monster_data
               or band["Stats"][ids["NPCFamily"]] != family for band in observed)):
        raise ValueError(f"Captured identity differs from the reviewed pending record for {target}")
    authored_donor = catalog_bands(catalog, donor)
    choices = find_donors(catalog, actor_name, monster_data, family, (lo + hi) // 2, ids)
    equipment_source = equipment_provenance(request, observed, catalog, weapon_catalog, item_audit)
    rules = request.get("combat_rules", {})
    if (rules.keys() - {"Features", "Hates"} or set(rules.get("Features", ())) - ORDINARY_FEATURES
        or any(type(family_id) is not int or family_id < 0 for family_id in rules.get("Hates", ()))):
        raise ValueError(f"Special encounter rules cannot be inherited for {target}")

    overrides = request.get("stat_donors", {})
    if overrides.keys() - set(DONOR_STATS):
        raise ValueError(f"Unsupported stat donor override for {target}")
    donor_values = {name: stat_points(catalog_bands(catalog, overrides[name]) if name in overrides else authored_donor, ids[name])
                    for name in DONOR_STATS}
    scaling_fields = tuple(dict.fromkeys(LEVEL_STATS + RECEIVER_SCALING))
    seen_values = {name: stat_points(observed, ids[name]) for name in scaling_fields}
    exact = {band["Level"]: band for band in observed}
    band_data, provenance = [], {}
    for level in range(lo, hi + 1):
        sample = nearest(observed, level)
        stats = {id_: value for id_, value in exact.get(level, sample)["Stats"].items() if valid_stat(value)}
        inherited = {}
        for name, points in donor_values.items():
            if points and ids[name] not in stats:
                inherited[name] = estimate(points, level, scale=name in LEVEL_STATS, extrapolate=request.get("extrapolate_levels", 0))
                stats[ids[name]] = inherited[name][0]
        # At an unobserved level receiver-specific life and movement override donor values.
        adjustments = {}
        for name, points in seen_values.items():
            if level in exact or not points:
                continue
            value, source_levels, mode = estimate(points, level, scale=True)
            if name in RECEIVER_SCALING and (mode == "nearest_band" or len(points) == 1):
                donor_points = donor_values.get(name, ())
                if donor_points and name != "Scale":
                    nearby_level = source_levels[0]
                    use_ratio = estimate(donor_points, nearby_level, scale=True, extrapolate=request.get("extrapolate_levels", 0))[0]
                    at_target = estimate(donor_points, level, scale=True, extrapolate=request.get("extrapolate_levels", 0))[0]
                    if use_ratio > 0 and at_target > 0 and value > 0:
                        value = max(1, (2 * value * at_target + use_ratio) // (2 * use_ratio))
                        mode = "receiver_anchored_donor_ratio"
            stats[ids[name]] = value
            adjustments[name] = {"value": value, "receiver_levels": source_levels, "method": mode}
        stats[ids["Level"]] = level
        if (any(ids[name] not in stats for name in REQUIRED_STATS) or stats[ids["MaxHealth"]] <= 0
            or min(stats[ids[name]] for name in ARMOR + DEFENSE) < 0):
            raise ValueError(f"Insufficient donor health, nano, armor, defenses, movement or aggression for {target} at level {level}")

        band_data.append({
            "Name": actor_name, "Level": level, "Stats": stats, "Equipment": request["approved_equipment"],
            **{key: sample[key] for key in RECEIVER_PROPERTIES if key in sample},
        })
        provenance[str(level)] = {
            "receiver_band": sample["Level"],
            "inherited_stats": {name: {"value": value, "donor": overrides.get(name, donor), "bands": source_levels, "method": mode}
                                for name, (value, source_levels, mode) in inherited.items() if name not in adjustments},
            "receiver_level_adjustments": adjustments,
        }
    return {"Templates": band_data}, {
        "name": actor_name, "monster_data": monster_data, "family": family, "archetype": request["archetype"],
        "donor": donor, "donor_reason": request["donor_reason"], "candidate_count": len(choices),
        "catalog_entries_searched": len(catalog),
        "selected_identity_match": next((row for row in choices if row["hash"] == donor), None),
        **equipment_source, "equipment_reason": request.get("equipment_reason"),
        "equipment": request["approved_equipment"], "combat_rules": rules, "levels": provenance, "notes": request.get("note"),
    }


def complete(catalog, rules, requests, ids, weapon_catalog=None, item_audit=None):
    grouped = defaultdict(list)
    for request in requests:
        grouped[request["target"]].append(request)
    if not grouped:
        raise ValueError("No reviewed donor requests supplied")
    edits, behavior, provenance = {}, {}, {}
    for target, profiles in grouped.items():
        pending = catalog[target].get("IdentityOnly")
        if pending is None or len(catalog[target]) != 1:
            raise ValueError(f"{target} is not a pending identity")
        verified_ids = pending.get("ObservedMonsterData", [pending.get("MonsterData")])
        supported = []
        for request in profiles:
            entry, evidence = build_leaf(request, pending, catalog, ids, weapon_catalog or {}, item_audit or {})
            leaf = target if len(profiles) == 1 else f"{target}_{evidence['monster_data']}"
            if leaf != target and (leaf in catalog or leaf in edits):
                raise ValueError(f"Competing donor branch {leaf}")
            if evidence["combat_rules"] and leaf in rules:
                raise ValueError(f"Existing complete behavior rules cannot be replaced for {leaf}")
            edits[leaf] = entry
            if evidence["combat_rules"]:
                behavior[leaf] = evidence["combat_rules"]
            provenance[leaf] = {"pending_alias": target, "prior_identity": pending, **evidence}
            supported.append(evidence["monster_data"])
        if sorted(supported) != sorted(verified_ids):
            raise ValueError(f"All distinct observed variants of {target} need one completed leaf")
        if len(profiles) > 1:
            edits[target] = {"Children": [f"{target}_{variant}" for variant in supported]}
            provenance[target] = {
                "children": edits[target]["Children"],
                "selection": "One entry for each observed variant uses the existing equal-choice resolver. Retail weights are unknown.",
            }
    return {"npc_templates": edits, "combat_rules": behavior, "provenance": provenance}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    operations = parser.add_subparsers(dest="operation", required=True)
    search = operations.add_parser("find", help="Rank existing donors across the complete catalog")
    search.add_argument("--name", required=True)
    for option in ("monster-data", "family", "level"):
        search.add_argument("--" + option, type=int, required=True)
    author = operations.add_parser("complete", help="Stage reviewed NPC and behavior additions with provenance")
    for option in ("rules", "requests"):
        author.add_argument("--" + option, type=Path, required=True)
    for option in ("weapon-catalog", "item-audit"):
        author.add_argument("--" + option, type=Path)
    for operation in (search, author):
        operation.add_argument("--npc", type=Path, required=True)
        operation.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    catalog = read_json(args.npc)
    ids = stat_ids()
    if args.operation == "find":
        report = {"entries_searched": len(catalog),
                  "candidates": find_donors(catalog, args.name, args.monster_data, args.family, args.level, ids)}
    else:
        weapons = read_json(args.weapon_catalog) if args.weapon_catalog else {}
        audit = {row["id"]: row for row in read_json(args.item_audit)} if args.item_audit else {}
        report = complete(catalog, read_json(args.rules), read_json(args.requests), ids, weapons, audit)
        report["source_sha256"] = {path.name: sha256(path.read_bytes()) for path in
                                   (args.npc, args.rules, args.requests, args.weapon_catalog, args.item_audit) if path}
    output_json(args.output, report)


if __name__ == "__main__":
    main()
