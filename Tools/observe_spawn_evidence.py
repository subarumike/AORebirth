"""Plan and correlate passive actor observations from finalized AOSharp sessions."""

from __future__ import annotations

import argparse
import collections
import datetime as dt
import faulthandler
import json
import math
from pathlib import Path
import re
import time

if __package__:
    from . import index_spawn_candidates as scope
    from . import reconstruct_spawn_bindings as bindings
else:
    import index_spawn_candidates as scope
    import reconstruct_spawn_bindings as bindings


LIFECYCLE = {
    "APPEARED": "entered_client_visibility",
    "DISAPPEARED": "left_client_visibility",
    "DESPAWN_PACKET": "server_removal_projection",
}
UNSET_STAT = 1234567890
RUNTIME_AREA_PREFIX = "runtime-area:"
APPEARANCE_FIELDS = (
    "AppearanceValue", "Side", "Fatness", "Breed", "Gender", "Race", "HeadMesh",
    "MonsterScale", "VisualFlags", "Meshes", "Textures", "TextureOverrides",
)


def timestamp(value):
    if not isinstance(value, str) or not value:
        return None
    try:
        result = dt.datetime.fromisoformat(value)
    except ValueError:
        return None
    return result if result.tzinfo is not None else None


def numeric(value):
    try:
        return int(value)
    except (TypeError, ValueError):
        return None


def actor_key(value):
    match = re.fullmatch(r"\(?(SimpleChar|50000):(?:0[xX])?([0-9a-fA-F]+)\)?", value or "", re.I)
    return int(match[2], 16) if match else None


def health_fields(row):
    maximum, damage = (numeric(row.get(key)) for key in ("Health", "HealthDamage"))
    maximum = maximum if maximum is not None and 0 < maximum < UNSET_STAT else None
    damage = damage if damage is not None and 0 <= damage < UNSET_STAT else None
    current = maximum - damage if maximum is not None and damage is not None and damage <= maximum else None
    return {"max_health": maximum, "health_damage": damage, "current_health": current}


def build_plan(inventory, playfields, health_levels):
    if not isinstance(inventory.get("placements"), list):
        raise ValueError("Supply the reviewed global reconstruction inventory")
    targets = []
    seen = set()
    for row in inventory["placements"]:
        pf, point = row["playfield"], row["point"]
        review = row.get("arete_review", {})
        if playfields and pf not in playfields:
            continue
        if point["classification"] not in {"fallback", "possible_family_fallback", "identity_only"}:
            continue
        if review.get("resolution") == "staged_and_verified_with_production_actor_lifecycle":
            continue
        key = (pf, point["key"])
        if key in seen:
            raise ValueError(f"Duplicate target: {key}")
        seen.add(key)
        identity = review.get("established_identity") or point.get("identity") or point.get("known_identity")
        known_ids = (identity.get("observed_monster_data") or [identity.get("monster_data")]) if identity else []
        levels = {level for monster_data in known_ids for level in health_levels.get(monster_data, ())}
        targets.append({
            "playfield": pf, "point": point, "native_anchor": row.get("native_anchor"),
            "established_identity": identity,
            "priority": "stat_evidence" if identity else "identity_evidence",
            "health_levels": sorted(levels or []),
        })
    if not targets:
        raise ValueError("The selected scope contains no pending placements")
    targets.sort(key=lambda row: (row["priority"] != "identity_evidence", row["playfield"],
                                  row["point"]["district"], row["point"]["key"]))
    return {
        "schema_version": 1, "activity": "passive_observation_from_authorized_client_capture",
        "native_sources": inventory.get("native_sources", {}),
        "targets": targets,
    }


def metadata(folder):
    try:
        info = bindings.read_json(folder / "capture_info.json")
    except (FileNotFoundError, json.JSONDecodeError):
        return {}
    return info if isinstance(info, dict) else {}


def finalized(info):
    return info.get("finalized") is True or timestamp(info.get("captureFinalizedUtc")) is not None


def await_sessions(roots, explicit, after, wait_seconds):
    end = time.monotonic() + wait_seconds
    while True:
        found = set(explicit)
        for root in roots:
            for path in root.rglob("capture_info.json"):
                info = metadata(path.parent)
                started = timestamp(info.get("captureStartUtc"))
                if started is not None and started >= after:
                    found.add(path.parent.resolve())
        ready = [(folder, metadata(folder)) for folder in sorted(found)]
        if any(finalized(info) for _, info in ready) or time.monotonic() >= end:
            return ready
        time.sleep(min(2, max(0, end - time.monotonic())))


def load_anchors(plan, game_data, overlay):
    targets = collections.defaultdict(list)
    for row in plan["targets"]:
        targets[row["playfield"]].append(row)
    result = {}
    runtime_areas = {}
    for pf, rows in targets.items():
        relative = Path("Playfields") / str(pf) / "Spawns.json"
        path = overlay / relative if overlay and (overlay / relative).is_file() else game_data / relative
        raw_rows = []
        if path.is_file():
            raw = path.read_bytes()
            expected = plan["native_sources"].get(str(pf), {}).get("sha256")
            if expected and bindings.sha256(raw) != expected:
                raise ValueError(f"Native anchors changed: {path}")
            registered = json.loads(raw)
            if registered.get("playfieldId") not in (0, None, pf):
                raise ValueError(f"Wrong playfield in {path}")
            raw_rows = registered.get("spawns") or []
        native_count = len(raw_rows)
        ordinals = {}
        areas_by_geometry = {}
        for row in rows:
            anchor = row["native_anchor"]
            point = row["point"]
            if not anchor:
                geometry = (point["spawn_hash"], point["district"], tuple(point["position"]),
                            point["radius"], point["min_level"], point["max_level"])
                area = areas_by_geometry.get(geometry)
                if area is None:
                    area = (pf, RUNTIME_AREA_PREFIX + point["key"])
                    areas_by_geometry[geometry] = area
                    radius, minimum, maximum = geometry[-3:]
                    ordinals[len(raw_rows)] = area
                    raw_rows.append({
                        "hashText": point["spawn_hash"], "districtIndex": point["district"],
                        "position": point["position"], "radius": radius,
                        "minLevel": minimum, "maxLevel": maximum,
                    })
                runtime_areas[pf, point["key"]] = area
                continue
            ordinal = anchor["native_ordinal"]
            if not 0 <= ordinal < native_count:
                raise ValueError(f"Missing native ordinal for {point['key']}")
            native = raw_rows[ordinal]
            if (ordinal in ordinals or native["hashText"] != point["spawn_hash"]
                or native["districtIndex"] != point["district"]
                or native.get("manifestHash") != point.get("manifest_hash")
                or not scope.same_geometry(native["position"], point["position"])
                or (native["minLevel"], native["maxLevel"]) != (point["min_level"], point["max_level"])):
                raise ValueError(f"Native anchor does not match the plan: {point['key']}")
            ordinals[ordinal] = (pf, point["key"])
        result[pf] = bindings.PlacementIndex(raw_rows, 8), ordinals
    return result, runtime_areas


def district_basis(key):
    return ("runtime_placement_district" if key[1].startswith(RUNTIME_AREA_PREFIX)
            else "matched_placement_district")


def recorded_packet_hashes(folder, wanted):
    """Verify projections against their original inbound capture sink."""
    found = collections.defaultdict(set)
    with bindings.projection({"path": str(folder)}, "raw-packets.csv") as rows:
        for row in rows or ():
            seq = numeric(row.get("Sequence"))
            if row.get("Direction") != "IN" or seq not in wanted:
                continue
            try:
                packet = bytes.fromhex(row.get("RawHex") or "")
            except ValueError:
                continue
            if packet and numeric(row.get("PacketLength")) == len(packet):
                found[seq].add(bindings.sha256(packet))
    return found


def scan_session(folder, info, anchors, known_realms, registered, observations):
    report = {"path": str(folder), "finalized": finalized(info), "matched_rows": 0}
    if not report["finalized"]:
        report["state"] = "awaiting_capture_finalization"
        return report
    source = {"path": str(folder), "id": str(folder)}
    report["client_snapshot_rows"] = scan_client_snapshots(
        source, scope.positive_id(info.get("sessionPlayfieldId") or info.get("resourcePlayfieldId")),
        anchors, observations,
    )
    with bindings.projection(source, "scfu-appearance.csv") as rows:
        if rows is None:
            report["state"] = "appearance_projection_missing"
            report["raw_capture_available"] = (folder / "raw-packets.csv").is_file()
            return report
        realms, contexts, conflicts = scope.capture_contexts(rows, info, {}, known_realms, registered)
    realm_to_pf = {realm: next(iter(signals.values())) for realm, signals in contexts.items()}
    report["resource_contexts"] = contexts
    report["conflicting_contexts"] = conflicts
    if not set(realm_to_pf.values()).intersection(anchors):
        report["state"] = "target_playfield_context_unavailable"
        return report
    report["state"] = "observations_evaluated"
    actors = collections.defaultdict(set)
    matches_by_actor = collections.defaultdict(list)
    wanted = set()
    with bindings.projection(source, "scfu-appearance.csv") as rows:
        for row in rows:
            realm = numeric(row.get("PlayfieldId"))
            pf, actor = realm_to_pf.get(realm), actor_key(row.get("Identity"))
            if actor is None:
                continue
            try:
                observation = bindings.npc_observation(source, row)
            except (KeyError, ValueError):
                report["invalid_actor_rows"] = report.get("invalid_actor_rows", 0) + 1
                continue
            if observation is None or not 0 < observation["identity"][1] < UNSET_STAT:
                continue
            actors[actor].add((realm, tuple(observation["identity"]), observation["level"]))
            if pf not in anchors:
                continue
            index, target_ordinals = anchors[pf]
            hits = index.matches(observation)
            exact = [hit for hit in hits if hit["in_radius"] and hit["level_fits"]]
            for hit in hits:
                key = target_ordinals.get(hit["ordinal"])
                if not key:
                    continue
                seq = observation["sequence"]
                basis = district_basis(key)
                match = "unique_compatible_anchor" if exact == [hit] else "nearby_or_ambiguous_anchor"
                if basis == "runtime_placement_district":
                    match = "runtime_area_candidate"
                record = {
                    "source": str(folder), "wire_realm": realm, "actor_instance": actor,
                    "name": observation["identity"][0], "monster_data": observation["identity"][1],
                    "family": observation["identity"][2], "level": observation["level"],
                    "position": observation["position"], "district": hit["district"],
                    "district_basis": basis, "observed_utc": observation["observed_utc"],
                    "sequence": seq, "packet_sha256": observation["packet_sha256"],
                    "packet_hash_scope": observation["packet_hash_scope"],
                    "appearance": {name: row[name] for name in APPEARANCE_FIELDS if row.get(name) not in ("", None)},
                    "health": health_fields(row),
                    "match": match,
                    "horizontal_meters": hit["horizontal"], "vertical_meters": hit["vertical"],
                    "competing_native_ordinals": [x["ordinal"] for x in exact if x != hit],
                    "lifecycle": [],
                }
                wanted.add(seq)
                matches_by_actor[actor].append((key, record))
    resources = set(realm_to_pf.values())
    static = []
    if len(resources) == 1 and realms.keys() == realm_to_pf.keys():
        resource, = resources
        index, target_ordinals = anchors[resource]
        with bindings.projection(source, "enemy-stat-updates.csv") as rows:
            for row in bindings.static_observations(rows or ()):
                for hit in index.matches(row):
                    key = target_ordinals.get(hit["ordinal"])
                    if key:
                        wanted.add(row["sequence"])
                        static.append((key, row, hit))
    visibility = []
    with bindings.projection(source, "visibility-observations.csv") as rows:
        for row in rows or ():
            actor = actor_key(row.get("Identity"))
            kind = LIFECYCLE.get(row.get("Observation"))
            if actor not in matches_by_actor or not kind or len(actors[actor]) != 1:
                continue
            realm, _, _ = next(iter(actors[actor]))
            pf = realm_to_pf[realm]
            if numeric(row.get("PlayfieldId")) not in {pf, realm}:
                continue
            seq = numeric(row.get("Sequence"))
            if kind == "server_removal_projection" and row.get("Direction") == "IN":
                wanted.add(seq)
            visibility.append((actor, kind, seq, row))
    raw = recorded_packet_hashes(folder, wanted)
    for key, item, hit in static:
        hashes = raw.get(item["sequence"], ())
        observations[key].append({
            "source": str(folder), "kind": "static_item_projection", "actor_identity": item["actor"],
            "item_template": item["identity"][0], "position": item["position"], "level": item["level"],
            "district": hit["district"], "district_basis": district_basis(key),
            "observed_utc": item["observed_utc"], "sequence": item["sequence"],
            "raw_sink_packet_sha256": next(iter(hashes)) if len(hashes) == 1 else None,
            "projected_stats": item["fields"]["Stats"], "match": "static_projection_candidate",
            "verified_against_raw_sink": False, "appearance": {}, "lifecycle": [],
            "horizontal_meters": hit["horizontal"], "vertical_meters": hit["vertical"],
        })
    report["static_candidate_rows"] = len(static)
    for records in matches_by_actor.values():
        for key, record in records:
            record["verified_against_raw_sink"] = (
                record["packet_hash_scope"] == "packet" and raw.get(record["sequence"]) == {record["packet_sha256"]}
            )
            observations[key].append(record)
            report["matched_rows"] += 1
    linked = {}
    for actor, records in matches_by_actor.items():
        exact = [(key, record) for key, record in records
                 if record["match"] == "unique_compatible_anchor" and record["verified_against_raw_sink"]]
        if len({key for key, _ in exact}) == 1:
            linked[actor] = min((record for _, record in exact), key=lambda record: record["sequence"])
    for actor, kind, seq, row in visibility:
        if actor not in linked:
            continue
        packet_hash = None
        if kind == "server_removal_projection":
            hashes = raw.get(seq, ())
            if row.get("Direction") == "IN" and len(hashes) == 1:
                packet_hash, = hashes
        linked[actor]["lifecycle"].append({
            "event": kind, "observed_utc": row.get("CapturedUtc"), "sequence": seq,
            "position": bindings.position(row, "Entity"), "raw_sink_packet_sha256": packet_hash,
            "source": row.get("EvidenceSource"), "provenance": "visibility-observations.csv",
        })
    return report


def scan_client_snapshots(source, pf, anchors, observations):
    """Retain the capture-start viewport even when an actor sends no fresh SCFU."""
    if pf not in anchors:
        return 0
    index, target_ordinals = anchors[pf]
    count = 0
    candidates = collections.defaultdict(list)
    with bindings.projection(source, "world-snapshot.csv") as rows:
        for row in rows or ():
            if (row.get("Kind") != "NPC" or row.get("EvidenceSource") != "AOSharpSimpleChar"
                or numeric(row.get("PlayfieldId")) != pf or not row.get("Name")):
                continue
            actor, level = actor_key(row.get("Identity")), numeric(row.get("Level"))
            md = numeric(row.get("MonsterData"))
            at = bindings.position(row)
            if actor is None or level is None or md is None or not 0 < md < UNSET_STAT or not at:
                continue
            for hit in index.matches({"kind": "npc", "position": at, "level": level}):
                key = target_ordinals.get(hit["ordinal"])
                if key:
                    count += 1
                    health = numeric(row.get("Health"))
                    record = {
                        "source": source["path"], "actor_instance": actor, "name": row["Name"],
                        "monster_data": md, "level": level, "position": at, "district": hit["district"],
                        "district_basis": district_basis(key), "observed_utc": row.get("EvidenceUtc"),
                        "match": "client_snapshot_candidate", "verified_against_raw_sink": False,
                        "appearance": {}, "lifecycle": [],
                        "health": {"runtime_health_query": health if health is not None and 0 <= health < UNSET_STAT
                                   else None},
                        "horizontal_meters": hit["horizontal"], "vertical_meters": hit["vertical"],
                    }
                    observations[key].append(record)
                    candidates[viewport_key(row)].append(record)
    if candidates:
        add_viewport_health(source, candidates)
    return count


def viewport_key(row):
    return (row.get("CapturedUtc"), row.get("Phase"), actor_key(row.get("Identity")),
            row.get("Name"), numeric(row.get("PlayfieldId")), bindings.position(row))


def add_viewport_health(source, candidates):
    with bindings.projection(source, "enemy-stat-snapshots.csv") as rows:
        for row in rows or ():
            stat, value = numeric(row.get("StatId")), numeric(row.get("Value"))
            presence = row.get("Presence")
            if (stat not in (1, 27) or presence not in ("runtime-entry", "runtime-query")
                or value is None or not 0 <= value < UNSET_STAT or row.get("Error")):
                continue
            try:
                matches = candidates.get(viewport_key(row), ())
            except ValueError:
                continue
            for record in matches:
                record["health"].setdefault("runtime_stat_observations", []).append({
                    "stat_id": stat, "value": value, "presence": presence,
                    "provenance": row.get("Provenance"), "source": "enemy-stat-snapshots.csv",
                })


def summarize(plan, reports, observations, runtime_areas):
    targets = []
    for row in plan["targets"]:
        pf, point = row["playfield"], row["point"]
        samples = observations[pf, point["key"]]
        area = runtime_areas.get((pf, point["key"]))
        verified = [x for x in samples if x["verified_against_raw_sink"] and x["match"] == "unique_compatible_anchor"]
        candidate_ids = sorted({(x["name"], x["monster_data"]) for x in verified})
        known = row["established_identity"]
        def matches_identity(name, monster_data):
            return not known or (name == known["name"] and
                                 (bool(known.get("observed_monster_data")) or monster_data == known["monster_data"]))

        compatible = [x for x in verified if matches_identity(x["name"], x["monster_data"])]
        values = collections.defaultdict(set)
        for sample in compatible:
            if sample["health"]["max_health"] is not None:
                values[sample["level"]].add(sample["health"]["max_health"])
        targets.append({
            **row, "candidate_identities": candidate_ids,
            "anchor_status": "native_anchor_linked" if row["native_anchor"] else "native_anchor_unverified",
            "runtime_area": area[1] if area else None,
            "static_template_candidates": sorted({x["item_template"] for x in samples if "item_template" in x}),
            "identity_status": "established" if known else "candidate_present" if candidate_ids else "unresolved",
            "conflicts_with_established_identity": any(not matches_identity(*pair) for pair in candidate_ids),
            "appearance_status": "appearance_fields_observed" if any(x["appearance"] for x in compatible) else "unverified",
            "max_health_observations_by_level": {level: sorted(pool) for level, pool in sorted(values.items())},
            "requested_health_levels_unverified": sorted(set(row["health_levels"]) - {
                level for level, pool in values.items() if len(pool) == 1
            }),
            "behavior_status": "unverified",
            "loot_status": "unverified",
            "observations": samples,
        })
    state = "reports_ready" if any(x["state"] == "observations_evaluated" or x.get("client_snapshot_rows") for x in reports) else (
        "target_playfield_context_unavailable" if any(x["finalized"] for x in reports) else "finalized_capture_unavailable"
    )
    return {
        "state": state,
        "session_reports": reports,
        "targets_with_raw_verified_anchor_observations": sum(bool(row["candidate_identities"]) for row in targets),
        "runtime_area_observations": [{
            "playfield": pf, "area": area, "observations": observations[pf, area],
        } for pf, area in sorted(set(runtime_areas.values()))],
        "targets": targets,
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="operation", required=True)
    plan = sub.add_parser("plan", help="Select pending native spawn targets")
    for name in ("inventory", "output"):
        plan.add_argument("--" + name, type=Path, required=True)
    plan.add_argument("--playfield", type=int, action="append")
    plan.add_argument("--health-level", metavar="MONSTERDATA=LEVEL", action="append", default=[])
    collect = sub.add_parser("collect", help="Observe finalized capture sessions and correlate target anchors")
    for name in ("plan", "game-data", "output"):
        collect.add_argument("--" + name, type=Path, required=True)
    for name in ("overlay", "realm-corpus"):
        collect.add_argument("--" + name, type=Path)
    collect.add_argument("--session", type=Path, action="append", default=[])
    collect.add_argument("--capture-root", type=Path, action="append", default=[])
    collect.add_argument("--after", metavar="UTC")
    collect.add_argument("--wait-seconds", type=float, default=0)
    collect.add_argument("--processing-timeout-seconds", type=float, default=300)
    args = parser.parse_args(argv)
    if args.operation == "plan":
        levels = collections.defaultdict(set)
        for text in args.health_level:
            match = re.fullmatch(r"([1-9]\d*)=([1-9]\d*)", text)
            if not match:
                parser.error("Use MONSTERDATA=LEVEL for a requested health observation")
            levels[int(match[1])].add(int(match[2]))
        value = build_plan(bindings.read_json(args.inventory), set(args.playfield or ()), levels)
    else:
        after = timestamp(args.after)
        if not (args.session or args.capture_root) or (args.capture_root and after is None):
            parser.error("Provide an explicit --session or --capture-root with an --after timestamp including its UTC offset")
        if not math.isfinite(args.wait_seconds) or args.wait_seconds < 0:
            parser.error("--wait-seconds must be finite and nonnegative")
        watchdog = args.wait_seconds + args.processing_timeout_seconds
        if not math.isfinite(watchdog) or not args.processing_timeout_seconds > 0:
            parser.error("--processing-timeout-seconds must be finite and positive")
        print(f"COLLECT_WATCHDOG_SECONDS={watchdog:g}", flush=True)
        faulthandler.dump_traceback_later(watchdog, exit=True)
        for folder in args.session + args.capture_root:
            if not folder.is_dir():
                parser.error(f"Capture directory is missing: {folder}")
        work = bindings.read_json(args.plan)
        registered = {int(path.name) for path in (args.game_data / "Playfields").iterdir()
                      if path.is_dir() and scope.positive_id(path.name)}
        known = {int(k): v for k, v in bindings.read_json(args.realm_corpus)["capturedRealmToRuntimeResource"].items()
                 if v in registered} if args.realm_corpus else {}
        anchors, runtime_areas = load_anchors(work, args.game_data, args.overlay)
        samples = collections.defaultdict(list)
        sessions = await_sessions(args.capture_root, [x.resolve() for x in args.session], after, args.wait_seconds)
        reports = [scan_session(folder, info, anchors, known, registered, samples) for folder, info in sessions]
        value = summarize(work, reports, samples, runtime_areas)
    bindings.output_json(args.output, value)
    print(f"{args.operation.upper()}_TARGETS={len(value['targets'])} STATE={value.get('state', 'planned')}", flush=True)


if __name__ == "__main__":
    main()
