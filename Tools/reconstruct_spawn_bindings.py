"""Correlate retained retail projections with production hash-spawn placements.

The evidence operation emits candidates, including conflicts, and never edits
GameData. The author operation takes placement-level evidence decisions and
stages additive catalog changes for review by the existing content workflow.
"""

from __future__ import annotations

import argparse
import collections
import contextlib
import csv
import hashlib
import io
import json
import math
from pathlib import Path
import zipfile


NPC_FIELDS = (
    "Name", "MonsterData", "NpcFamily", "Level", "CharacterFlags", "AccountFlags",
    "AppearanceValue", "Side", "Fatness", "Breed", "Gender", "Race", "HeadMesh",
    "MonsterScale", "Expansions", "RunSpeedBase", "Health", "HealthDamage",
    "NpcLosHeight", "VisualFlags", "Meshes", "Textures", "TextureOverrides",
    "ScfuUnknown1Hex", "FightingTarget", "Waypoints", "ActiveNanos", "Owner",
)
CAPTURE_FILES = ("scfu-appearance.csv", "enemy-stat-updates.csv", "enemy-respawns.csv", "enemy-state.csv")
CHUNK_WIDTH = 8
FLOAT_TOLERANCE = 0.001


def read_json(path: Path):
    return json.loads(path.read_bytes())


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def output_json(path: Path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("x", encoding="utf-8", newline="\n") as stream:
        json.dump(value, stream, ensure_ascii=False, indent=2, allow_nan=False)
        stream.write("\n")


def number(value, default=None):
    return int(value) if value not in ("", None) else default


def position(row, prefix="Position"):
    values = [row.get(prefix + axis) for axis in "XYZ"]
    if any(value in ("", None) for value in values):
        return None
    result = tuple(float(value) for value in values)
    return result if all(map(math.isfinite, result)) else None


@contextlib.contextmanager
def projection(source: dict, filename: str):
    if "allowed_projections" in source and filename not in source["allowed_projections"]:
        yield None
        return
    path = Path(source["path"])
    if path.is_dir():
        member = path / filename
        if member.is_file():
            with member.open(encoding="utf-8-sig", newline="") as stream:
                yield csv.DictReader(stream)
        else:
            yield None
        return
    if not path.is_file():
        raise FileNotFoundError(path)
    root = source["member_root"].strip("/")
    member = f"{root}/{filename}" if root else filename
    with zipfile.ZipFile(path) as archive:
        if member not in archive.namelist():
            yield None
            return
        with archive.open(member) as raw, io.TextIOWrapper(raw, encoding="utf-8-sig", newline="") as stream:
            yield csv.DictReader(stream)


def npc_observation(source: dict, row: dict):
    if (row.get("Direction"), row.get("CharacterInfoType"), row.get("DecodeStatus")) != (
        "IN", "NPCInfo", "decoded_complete"
    ) or row.get("DecodeFullyConsumed", "").lower() != "true":
        return None
    if row.get("Owner") or not row.get("Name"):
        return None
    if source.get("instance_ids") and number(row.get("PlayfieldId")) not in source["instance_ids"]:
        return None
    at = position(row)
    if at is None or not row.get("MonsterData") or number(row.get("Level"), 0) < 1:
        return None
    fields = {key: row[key] for key in NPC_FIELDS if row.get(key) not in ("", None)}
    packet_hex = row.get("RawPacketHex") or row.get("RawBodyHex")
    return {
        "kind": "npc",
        "identity": [fields["Name"], number(fields["MonsterData"]), number(fields.get("NpcFamily"))],
        "level": number(fields["Level"]),
        "actor": row["Identity"], "sequence": number(row["Sequence"]), "observed_utc": row["CapturedUtc"],
        "packet_sha256": sha256(bytes.fromhex(packet_hex)) if packet_hex else None,
        "packet_hash_scope": "packet" if row.get("RawPacketHex") else "body",
        "position": at, "heading": [float(row.get("Heading" + axis) or 0) for axis in "XYZW"],
        "fields": fields,
    }


def static_observations(rows):
    packets = {}
    for row in rows:
        if (row.get("IdentityRole") != "Terminal" or row.get("MessageType") != "SimpleItemFullUpdate"
            or not row.get("Direction", "").startswith("IN") or row.get("StatId") not in {"0", "23", "701", "702", "703", "412"}):
            continue
        at = position(row)
        if at is None:
            continue
        key = row["Sequence"], row["Identity"], row["CapturedUtc"], at
        packets.setdefault(key, {})[row["StatId"]] = number(row.get("Value"))
    for (sequence, actor, time, at), stats in packets.items():
        template = stats.get("702")
        if not template or template != stats.get("703") or stats.get("23") != template:
            continue
        yield {
            "kind": "static", "identity": [template], "level": stats.get("701"),
            "actor": actor, "sequence": number(sequence), "observed_utc": time, "position": at,
            "fields": {"Stats": stats},
        }


def anchors(native_spawns: list[dict]):
    for ordinal, row in enumerate(native_spawns):
        for site in [row, *(row.get("additionalPoints") or ())]:
            x, y, z = site["position"]
            yield {
                "ordinal": ordinal, "hash": row["hashText"], "district": row["districtIndex"],
                "position": (x, y, z), "radius": site.get("radius", row["radius"]),
                "levels": (row["minLevel"], row["maxLevel"]),
            }


class PlacementIndex:
    def __init__(self, native_spawns, distance):
        self.distance = distance
        self.buckets = collections.defaultdict(list)
        self.max_radius = 0.0
        for site in anchors(native_spawns):
            x, _, z = site["position"]
            self.buckets[math.floor(x / CHUNK_WIDTH), math.floor(z / CHUNK_WIDTH)].append(site)
            self.max_radius = max(site["radius"], self.max_radius)

    def matches(self, observation):
        x, y, z = observation["position"]
        reach = max(self.distance, self.max_radius) + FLOAT_TOLERANCE
        first_x, last_x = math.floor((x - reach) / CHUNK_WIDTH), math.floor((x + reach) / CHUNK_WIDTH)
        first_z, last_z = math.floor((z - reach) / CHUNK_WIDTH), math.floor((z + reach) / CHUNK_WIDTH)
        sites = {}
        for bx in range(first_x, last_x + 1):
            for bz in range(first_z, last_z + 1):
                for site in self.buckets.get((bx, bz), ()):
                    sx, sy, sz = site["position"]
                    horizontal, vertical = math.hypot(x - sx, z - sz), abs(y - sy)
                    if horizontal > max(self.distance, site["radius"]) + FLOAT_TOLERANCE or vertical > 5:
                        continue
                    minimum, maximum = site["levels"]
                    level = observation["level"]
                    level_fits = level is not None and minimum <= level <= maximum
                    vertical_tolerance = 0.05 if observation["kind"] == "static" else 1.5
                    in_radius = horizontal <= site["radius"] + FLOAT_TOLERANCE and vertical <= vertical_tolerance
                    hit = {
                        "ordinal": site["ordinal"], "hash": site["hash"], "district": site["district"],
                        "horizontal": horizontal, "vertical": vertical, "level_fits": level_fits, "in_radius": in_radius,
                    }
                    old = sites.get(site["ordinal"])
                    if old is None or (not in_radius, horizontal, vertical) < (
                        not old["in_radius"], old["horizontal"], old["vertical"]
                    ):
                        sites[site["ordinal"]] = hit
        return sorted(sites.values(), key=lambda hit: (
            not hit["in_radius"], not hit["level_fits"], hit["horizontal"], hit["vertical"], hit["ordinal"]
        ))


def placement_ordinals(audit, spawns):
    lookup = collections.defaultdict(list)
    for ordinal, row in enumerate(spawns):
        lookup[row["hashText"], row["districtIndex"]].append((ordinal, row))
    entries = {}
    for point in audit["placements"]:
        x, y, z = anchor_position(point["anchor_sites"][0])
        matches = [
            ordinal for ordinal, row in lookup[point["hash"], point["district"]]
            if all(abs(a - b) <= FLOAT_TOLERANCE for a, b in zip((x, y, z), row["position"]))
        ]
        if len(matches) != 1 or matches[0] in entries:
            raise ValueError(f"Cannot uniquely bind audited anchor {point['key']} to its native row")
        entries[matches[0]] = point
    return entries


def anchor_position(site):
    if "position" in site:
        return site["position"]
    return [site[key] for key in ("x", "y", "z")]


def measured_audit(report, native, raw):
    if "placement_sha256" in report:
        if sha256(raw) != report["placement_sha256"]:
            raise ValueError("The runtime inventory was measured against a different placement file")
        return report
    matching = [row for row in report["playfields"] if row["playfield"] == native["playfieldId"]]
    if len(matching) != 1 or len(matching[0].get("placements", [])) != matching[0]["registered_points"]:
        raise ValueError("Supply a detailed runtime inspection for this playfield")
    audit = {
        "playfield": native["playfieldId"], "placement_sha256": sha256(raw), "placements": [],
    }
    for point in matching[0]["placements"]:
        if point["classification"] not in {"fallback", "possible_family_fallback"}:
            continue
        audit["placements"].append({
            **point, "hash": point["spawn_hash"], "anchor_sites": [{"position": point["position"]}],
        })
    rows = placement_ordinals(audit, native["spawns"])
    for ordinal, point in rows.items():
        row = native["spawns"][ordinal]
        if (point["manifest_hash"], point["min_level"], point["max_level"], point["radius"],
            point["chance_percent"], point["respawn_seconds"]) != (
            row["manifestHash"], row["minLevel"], row["maxLevel"], row["radius"],
            row["respawnChance"], max(0, row["respawnTime"])
        ):
            raise ValueError(f"The inspected native attributes changed for {point['key']}")
    return audit


def gather_evidence(audit, spawns, source_manifest, near_distance):
    points = placement_ordinals(audit, spawns)
    index = PlacementIndex(spawns, near_distance)
    candidates = collections.defaultdict(dict)
    coverage = []
    for source in source_manifest:
        if source["playfield"] != audit["playfield"]:
            continue
        stats = {"source": source, "available": [], "observations": collections.Counter()}
        coverage.append(stats)
        profiles = collections.defaultdict(dict)

        def add(observation):
            stats["observations"][observation["kind"]] += 1
            matches = index.matches(observation)
            direct = [hit["ordinal"] for hit in matches if hit["in_radius"] and hit["level_fits"]]
            for hit in matches:
                ordinal = hit["ordinal"]
                if ordinal not in points:
                    continue
                if observation["kind"] in {"client_survey", "respawn"}:
                    grade = observation["kind"]
                elif direct == [ordinal]:
                    grade = "unique_in_radius"
                elif hit["in_radius"]:
                    grade = "overlap_or_level_conflict"
                else:
                    grade = "nearby"
                cohort = observation["kind"], tuple(observation["identity"])
                group = candidates[ordinal].setdefault(cohort, {
                    "kind": cohort[0], "identity": cohort[1], "observations": 0,
                    "evidence": {}, "grades": collections.Counter(),
                })
                group["observations"] += 1
                group["grades"][grade] += 1
                key = source["id"], grade, observation["level"], observation["actor"]
                record = {"source": source["id"], "grade": grade, **hit, **observation}
                old = group["evidence"].get(key)
                if old is None or (record["horizontal"], record["vertical"]) < (old["horizontal"], old["vertical"]):
                    group["evidence"][key] = record

        with projection(source, CAPTURE_FILES[0]) as rows:
            if rows is not None:
                stats["available"].append(CAPTURE_FILES[0])
                for row in rows:
                    observation = npc_observation(source, row)
                    if observation is not None:
                        signature = tuple(observation["identity"]), observation["level"]
                        profiles[observation["actor"]].setdefault(signature, observation)
                        add(observation)
        with projection(source, CAPTURE_FILES[1]) as rows:
            if rows is not None:
                stats["available"].append(CAPTURE_FILES[1])
                for observation in static_observations(rows):
                    add(observation)
        with projection(source, CAPTURE_FILES[2]) as rows:
            if rows is not None:
                stats["available"].append(CAPTURE_FILES[2])
                for row in rows:
                    at = position(row, "Respawn")
                    if not row.get("RespawnIdentity") or at is None or not row.get("MonsterData"):
                        continue
                    add({
                        "kind": "respawn", "identity": [
                            row["Name"], number(row["MonsterData"]), number(row.get("NpcFamily"))
                        ], "level": None, "actor": row["RespawnIdentity"], "sequence": None,
                        "observed_utc": row.get("RespawnUtc"), "position": at,
                        "fields": {key: row.get(key) for key in (
                            "DeathIdentity", "DeathUtc", "CorpseGoneUtc", "ElapsedAfterDeathSeconds",
                            "RespawnAfterCorpseGoneSeconds", "Status", "CandidateCount",
                        )},
                    })
        with projection(source, CAPTURE_FILES[3]) as rows:
            if rows is not None:
                stats["available"].append(CAPTURE_FILES[3])
                for row in rows:
                    profiles_at_actor = profiles.get(row.get("entityId"), {})
                    if len(profiles_at_actor) != 1 or row.get("sequence") != "0":
                        continue
                    exact, = profiles_at_actor.values()
                    at = position({"Position" + axis: row.get(axis.lower()) for axis in "XYZ"})
                    if at is None:
                        continue
                    add({
                        **exact, "kind": "client_survey", "position": at, "sequence": None,
                        "observed_utc": row.get("timestamp"), "scfu_sequence": exact["sequence"],
                    })

    result = []
    for ordinal, point in points.items():
        groups = list(candidates[ordinal].values())
        for group in groups:
            ordered = sorted(group["evidence"].values(), key=lambda hit: (
                not hit["in_radius"], not hit["level_fits"], hit["horizontal"], hit["vertical"],
                hit["source"], hit["sequence"] if hit["sequence"] is not None else -1
            ))
            group["supporting_actors"] = len({(hit["source"], hit["actor"]) for hit in ordered})
            # Retain the nearest witness for each capture, grade and level, and counts over the complete input.
            witnesses = {}
            for hit in ordered:
                witnesses.setdefault((hit["source"], hit["grade"], hit["level"]), hit)
            group["evidence"] = list(witnesses.values())
        groups.sort(key=lambda group: (
            -group["grades"]["unique_in_radius"], min(hit["horizontal"] for hit in group["evidence"]),
            group["kind"], repr(group["identity"])
        ))
        result.append({"point": point, "native_ordinal": ordinal, "candidates": groups})
    return {"playfield": audit["playfield"], "coverage": coverage, "placements": result}


def index_playfield_uses(playfields_root, hashes):
    if not playfields_root.is_dir():
        raise ValueError(f"Playfield directory does not exist: {playfields_root}")
    uses = collections.defaultdict(set)
    for source in sorted(playfields_root.glob("*/Spawns.json")):
        if not source.parent.name.isascii() or not source.parent.name.isdecimal():
            continue
        playfield = int(source.parent.name)
        native = read_json(source)
        if native.get("playfieldId") not in (None, 0, playfield):
            raise ValueError(f"Playfield placement catalog identity is invalid: {source}")
        for placement in native["spawns"]:
            key = placement["hashText"]
            if key in hashes:
                uses[key].add(playfield)
    return {key: sorted(fields) for key, fields in uses.items()}


def valid_monster_data(value):
    return type(value) is int and 0 < value <= 2147483647 and value != 1234567890


def stage_bindings(audit, decisions, uses, npc, items, spawns, standalone_shops=None):
    ordinals = {point["key"]: ordinal for ordinal, point in placement_ordinals(audit, spawns).items()}
    points = collections.defaultdict(set)
    for row in audit["placements"]:
        points[row["hash"]].add(row["key"])
    native_counts = collections.Counter(row["hashText"] for row in spawns)
    delta = {"NpcTemplates.json": {}, "ItemTemplates.json": {}}
    existing = set(npc) | set(items)
    assignments = {}
    updated = []
    shop_keys = {shop["Key"]: shop["Vendor"]["TemplateId"] for shop in (standalone_shops or ())}
    adopted_shops = set()
    for binding in decisions:
        key, route = binding["hash"], binding["catalog"]
        if ((route not in delta and route != "StandaloneShops")
            or (key in existing and not binding.get("placement_specific", False))
            or any(key in rows for rows in delta.values())):
            raise ValueError(f"Unsupported, duplicate or already authored binding: {key}")
        witnesses = binding["placements"]
        if (key not in points or not witnesses or not set(witnesses) <= points[key] or
            any(point in assignments for point in witnesses) or
            any(witness["status"] not in {"direct", "inferred"} or not witness["evidence"] for witness in witnesses.values())):
            raise ValueError(f"Overlapping or incomplete placement-level evidence: {key}")
        entry = binding["entry"]
        if route == "StandaloneShops":
            shop = entry["Key"]
            if (not binding.get("placement_specific", False) or len(witnesses) != 1 or shop in adopted_shops
                or shop_keys.get(shop) != entry["TemplateId"]):
                raise ValueError(f"Standalone shop adoption requires one exact existing owner: {key}")
            adopted_shops.add(shop)
        elif "IdentityOnly" in entry:
            identity = entry["IdentityOnly"]
            dimensions = ("Appearance", "Stats", "Behavior", "Loot")
            if (route != "NpcTemplates.json" or set(entry) != {"IdentityOnly"} or not isinstance(identity, dict)
                or not isinstance(identity.get("Name"), str) or not identity["Name"].strip()
                or not isinstance(identity.get("Provenance"), str) or not identity["Provenance"].strip()
                or any(identity.get(dimension) not in ("Unknown", "Partial", "Complete") for dimension in dimensions)):
                raise ValueError(f"Invalid identity-only NPC definition for {key}")
            single = identity.get("MonsterData")
            variants = identity.get("ObservedMonsterData")
            has_valid_single = "ObservedMonsterData" not in identity and valid_monster_data(single)
            has_valid_variants = (
                single is None and isinstance(variants, list) and len(variants) >= 2
                and all(map(valid_monster_data, variants)) and len(set(variants)) == len(variants)
            )
            if not (has_valid_single or has_valid_variants):
                raise ValueError(f"Invalid MonsterData evidence for {key}")
        elif not entry.get("Templates") and not entry.get("Children"):
            raise ValueError(f"Missing catalog leaf or family for {key}")
        if not binding.get("placement_specific", False):
            if (set(witnesses) != points[key] or len(witnesses) != native_counts[key]
                or set(uses.get(key, [])) != {audit["playfield"]}):
                raise ValueError(f"Global binding has unreviewed placements: {key}")
            delta[route][key] = entry
        else:
            if route == "NpcTemplates.json":
                fingerprint = sha256(json.dumps(entry, sort_keys=True, ensure_ascii=False).encode())[:16]
                alias = f"PF{audit['playfield']}_{key}_{fingerprint}"
                if alias in existing or (alias in delta[route] and delta[route][alias] != entry):
                    raise ValueError(f"Placement NPC alias collides with existing content: {alias}")
                delta[route][alias] = entry
                fields = {"npcTemplateHash": alias}
            elif route == "StandaloneShops":
                fields = {"standaloneShopKey": entry["Key"]}
            else:
                ids = entry.get("Templates", [])
                if len(ids) != 1 or type(ids[0]) is not int or ids[0] <= 0:
                    raise ValueError(f"A placement item binding requires one existing template ID: {key}")
                fields = {"staticTemplateId": ids[0]}
            for point in witnesses:
                ordinal = ordinals[point]
                if any(spawns[ordinal].get(field) for field in ("npcTemplateHash", "staticTemplateId", "standaloneShopKey")):
                    raise ValueError(f"Placement already has an explicit binding: {point}")
                updated.append({"ordinal": ordinal, "point": point, "hash": key, "fields": fields})
        for point, witness in witnesses.items():
            assignments[point] = {"hash": key, "identity": binding.get("identity"), **witness}
    return {
        "playfield": audit["playfield"], "placement_sha256": audit["placement_sha256"],
        "catalog_additions": delta, "placement_updates": sorted(updated, key=lambda row: row["ordinal"]),
        "assignments": assignments,
        "unresolved": sorted(set(ordinals) - assignments.keys()),
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="operation", required=True)
    match = subs.add_parser("match", help="Inventory exact, overlapping and nearby capture candidates")
    match.add_argument("--audit", required=True, type=Path)
    match.add_argument("--spawns", required=True, type=Path)
    match.add_argument("--captures", required=True, type=Path)
    match.add_argument("--near-distance", type=float, default=8)
    match.add_argument("--output", required=True, type=Path)
    author = subs.add_parser("stage", help="Stage reviewed complete-hash additions without editing GameData")
    for name in ("audit", "decisions", "npc", "items", "spawns", "output"):
        author.add_argument("--" + name, required=True, type=Path)
    scope = author.add_mutually_exclusive_group(required=True)
    scope.add_argument("--playfields-root", type=Path, help="Canonical GameData Playfields directory")
    scope.add_argument("--uses", type=Path, help="Precomputed original hash-to-playfield index")
    author.add_argument("--playfield-npcs", type=Path)
    args = parser.parse_args(argv)
    if args.operation == "match":
        raw = args.spawns.read_bytes()
        native = json.loads(raw)
        audit = measured_audit(read_json(args.audit), native, raw)
        if not math.isfinite(args.near_distance) or args.near_distance < 0:
            raise ValueError("Near distance must be finite and nonnegative")
        value = gather_evidence(audit, native["spawns"], read_json(args.captures), args.near_distance)
    else:
        raw = args.spawns.read_bytes()
        native = json.loads(raw)
        audit = measured_audit(read_json(args.audit), native, raw)
        shops = read_json(args.playfield_npcs).get("StandaloneShops", []) if args.playfield_npcs else []
        uses = (read_json(args.uses) if args.uses else
                index_playfield_uses(args.playfields_root, {row["hash"] for row in audit["placements"]}))
        value = stage_bindings(audit, read_json(args.decisions), uses, read_json(args.npc), read_json(args.items),
                               native["spawns"], shops)
    output_json(args.output, value)


if __name__ == "__main__":
    main()
