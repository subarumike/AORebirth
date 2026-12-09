"""Inventory production fallback placements against retained capture and client evidence."""

import argparse
import collections
import csv
import hashlib
import io
import json
from pathlib import Path
import re
import zipfile

if __package__:
    from . import reconstruct_spawn_bindings as reconstruction
else:
    import reconstruct_spawn_bindings as reconstruction


CAPTURE_FILES = reconstruction.CAPTURE_FILES


def positive_id(value):
    if value is None:
        return None
    digits = str(value)
    return int(digits) if digits.isascii() and digits.isdecimal() and int(digits) > 0 else None


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def wire_playfield(value):
    direct = positive_id(value)
    if direct:
        return direct
    match = re.fullmatch(r"\(Playfield2?:([0-9a-fA-F]+)\)", str(value))
    return int(match[1], 16) if match else None


def capture_contexts(rows, info, dossier, known_realms, registered):
    realms = collections.Counter()
    for row in rows:
        if row.get("Direction") == "IN" and (realm := positive_id(row.get("PlayfieldId"))):
            realms[realm] += 1
    contexts = {}
    conflicts = []
    dossier_realm = wire_playfield(dossier.get("runtimePlayfieldId"))
    dossier_resource = positive_id(dossier.get("resourcePlayfieldId"))
    info_realm = wire_playfield(info.get("runtimePlayfieldId") or info.get("playfieldId") or info.get("playfieldInstance"))
    info_resource = positive_id(info.get("resourcePlayfieldId"))
    session_resource = positive_id(info.get("sessionPlayfieldId"))
    for realm in realms:
        signals = {}
        if realm in known_realms:
            signals["retained_realm_map"] = known_realms[realm]
        if realm in registered:
            signals["direct_wire_resource"] = realm
        if realm == dossier_realm and dossier_resource in registered:
            signals["dossier_resource_and_runtime_pair"] = dossier_resource
        if realm == info_realm and info_resource in registered:
            signals["capture_info_resource_and_runtime_pair"] = info_resource
        if len(realms) == 1 and session_resource in registered:
            signals["session_playfield_metadata_and_single_packet_realm"] = session_resource
        if len(set(signals.values())) > 1:
            conflicts.append({"wire_realm": realm, "conflicting_resource_signals": signals})
        elif signals:
            contexts[realm] = signals
    return realms, contexts, conflicts


def corroborate_session_contexts(sources):
    observed = collections.defaultdict(set)
    for source in sources:
        for realm, signals in source["context_basis"].items():
            observed[realm].update(signals.values())
    for source in sources:
        resource = source["session_resource"]
        unresolved = []
        for realm in source["unscoped_wire_realms"]:
            if resource and observed[realm] == {resource} and not any(
                conflict["wire_realm"] == realm for conflict in source["context_conflicts"]
            ):
                source["context_basis"][realm] = {"same_resource_and_wire_realm_corroborated_in_another_capture": resource}
                source["resource_to_realms"].setdefault(resource, []).append(realm)
            else:
                unresolved.append(realm)
        source["unscoped_wire_realms"] = unresolved


def source_index(roots, known_realms, registered):
    sources, archived_raw, failures = [], [], []
    seen_folders, seen_archives = set(), set()

    def describe(path, member, stream, sidecar, files):
        rows = csv.DictReader(io.TextIOWrapper(stream, encoding="utf-8-sig", newline=""))
        if not {"Direction", "PlayfieldId"} <= set(rows.fieldnames or ()):
            raise ValueError("SCFU projection lacks packet context")
        info = sidecar("capture_info.json")
        dossier = sidecar("enemy-dossier.json")
        provenance = sidecar("projection-provenance.json") or info.get("retail_reconstruction_projection")
        realms, contexts, conflicts = capture_contexts(rows, info, dossier, known_realms, registered)
        groups = collections.defaultdict(list)
        for realm, signals in contexts.items():
            groups[next(iter(signals.values()))].append(realm)
        key = str(path) + ("!" + member if member else "")
        source_id = hashlib.sha256(key.encode("utf-8")).hexdigest()[:16]
        sources.append({
            "id": source_id, "path": str(path), "member_root": member,
            "available_files": sorted(files), "observed_wire_realms": dict(realms),
            "context_basis": contexts, "resource_to_realms": dict(groups), "context_conflicts": conflicts,
            "unscoped_wire_realms": sorted(realms.keys() - contexts.keys()),
            "session_resource": positive_id(info.get("sessionPlayfieldId") or info.get("resourcePlayfieldId")),
            "projection_provenance": provenance or None,
        })

    def directory_sidecar(folder, name):
        path = folder / name
        return reconstruction.read_json(path) if path.is_file() else {}

    for root in roots:
        for file in sorted(root.rglob(CAPTURE_FILES[0])):
            folder = file.resolve().parent
            if folder in seen_folders:
                continue
            seen_folders.add(folder)
            files = {path.name for path in folder.iterdir() if path.is_file()}
            try:
                with file.open("rb") as stream:
                    describe(folder, "", stream, lambda name: directory_sidecar(folder, name), files)
            except (OSError, ValueError, csv.Error) as error:
                failures.append({"path": str(file), "error": str(error)})
        for archive in sorted(root.rglob("*.zip")):
            archive = archive.resolve()
            if archive in seen_archives:
                continue
            seen_archives.add(archive)
            try:
                with zipfile.ZipFile(archive) as zipped:
                    groups = collections.defaultdict(set)
                    for key in zipped.namelist():
                        folder, _, name = key.rpartition("/")
                        if name in {*CAPTURE_FILES, "capture_info.json", "enemy-dossier.json", "projection-provenance.json", "packets.hex.log",
                                    "raw-packets.csv"}:
                            groups[folder].add(name)
                    for folder, files in sorted(groups.items()):
                        prefix = folder + "/" if folder else ""
                        if CAPTURE_FILES[0] not in files:
                            if files & {"packets.hex.log", "raw-packets.csv"}:
                                archived_raw.append({"path": str(archive), "member_root": folder, "files": sorted(files)})
                            continue
                        def sidecar(name):
                            return json.loads(zipped.read(prefix + name)) if name in files else {}
                        try:
                            with zipped.open(prefix + CAPTURE_FILES[0]) as stream:
                                describe(archive, folder, stream, sidecar, files)
                        except (zipfile.BadZipFile, OSError, ValueError, csv.Error, RuntimeError) as error:
                            failures.append({"path": str(archive), "member_root": folder, "error": str(error)})
            except (zipfile.BadZipFile, OSError, ValueError, csv.Error, RuntimeError) as error:
                failures.append({"path": str(archive), "error": str(error)})
        for name in ("packets.hex.log", "raw-packets.csv"):
            for raw in sorted(root.rglob(name)):
                if raw.parent.resolve() not in seen_folders:
                    archived_raw.append({"path": str(raw), "member_root": "", "files": [name]})
    corroborate_session_contexts(sources)
    return {"projections": sources, "raw_without_appearance_projection": archived_raw, "source_read_errors": failures}


def matcher_sources(discovery, playfield):
    for row in discovery["projections"]:
        proven_realms = row["resource_to_realms"].get(playfield)
        if not proven_realms:
            continue
        projections = row["available_files"]
        if len(row["resource_to_realms"]) != 1 or row["unscoped_wire_realms"]:
            projections = [CAPTURE_FILES[0]]
        yield {
            "id": row["id"], "path": row["path"], "member_root": row["member_root"],
            "playfield": playfield, "instance_ids": proven_realms, "allowed_projections": projections,
        }


def registry_rows(path, key, identity):
    return {row[identity]: row for row in reconstruction.read_json(path)[key]} if path else {}


def same_geometry(a, b):
    return len(a) == len(b) == 3 and all(abs(x - y) <= reconstruction.FLOAT_TOLERANCE for x, y in zip(a, b))


def classify(candidates, authored):
    exact = {tuple(row["identity"]) for row in candidates if row["grades"].get("unique_in_radius")}
    if len(exact) > 1:
        return "conflicting_anchor_candidates"
    if exact:
        return "unique_anchor_candidate"
    if candidates:
        return "nearby_or_lifecycle_candidate"
    if authored:
        return "cross_playfield_authored_candidate"
    return "no_correlated_identity"


def placement_inventory(runtime, roots, known_realms, source_discovery, official, registry):
    inspected = runtime["playfields"]
    if runtime["failures"] or any(len(f.get("placements", [])) != f["registered_points"] for f in inspected):
        raise ValueError("Supply a complete detailed resolver inventory for every selected playfield")
    eligible = {"fallback", "fallback_disabled", "possible_family_fallback", "identity_only"}
    keyset = {p["spawn_hash"] for field in inspected for p in field["placements"] if p["classification"] in eligible}
    files_by_playfield = {}
    occurrences = collections.defaultdict(list)
    selected_catalogs = {}
    for root in roots:
        for name in ("NpcTemplates.json", "ItemTemplates.json"):
            if (path := root / name).is_file():
                selected_catalogs[name] = path
        for path in sorted((root / "Playfields").glob("*/Spawns.json")):
            if playfield := positive_id(path.parent.name):
                files_by_playfield[playfield] = path
    catalog_matches = {name: {key: row for key, row in reconstruction.read_json(path).items() if key in keyset}
                       for name, path in selected_catalogs.items()}
    resolved_hash_observations = collections.defaultdict(list)
    for field in inspected:
        for point in field["placements"]:
            key = point["spawn_hash"]
            if key in keyset and point["classification"] in {"npc", "static"}:
                resolved_hash_observations[key].append({
                    "playfield": field["playfield"], "point": point["key"], "classification": point["classification"],
                    "resolved_hash": point["effective_hash"], "npcs": point["observed_resolver_branches_at_min_level"],
                    "static_template": point["static_template_id"], "standalone_shop": point.get("standalone_shop_owner"),
                })
    native_sources = {}
    for playfield, path in files_by_playfield.items():
        native = reconstruction.read_json(path)
        hits = [(i, row) for i, row in enumerate(native.get("spawns") or []) if row["hashText"] in keyset]
        if not hits:
            continue
        native_sources[playfield] = {"path": str(path), "sha256": digest(path)}
        for i, row in hits:
            occurrences[row["hashText"]].append({
                "playfield": playfield, "native_ordinal": i, "district": row["districtIndex"],
                "anchor": row["position"], "level_range": [row["minLevel"], row["maxLevel"]],
                "manifest_hash": row["manifestHash"], "authored_npc": row.get("npcTemplateHash"),
                "authored_static": row.get("staticTemplateId"), "authored_shop": row.get("standaloneShopKey"),
            })
    official_rows = collections.defaultdict(list)
    if official:
        for row in reconstruction.read_json(official)["Placements"]:
            key = row["AcgHash"]
            if key in keyset:
                official_rows[row["OfficialResourceInstance"], key, row["DistrictIndex"]].append(row)
    result, coverage = [], {}
    for field in inspected:
        playfield = field["playfield"]
        selected = [p for p in field["placements"] if p["classification"] in eligible]
        native = reconstruction.read_json(files_by_playfield[playfield]) if playfield in files_by_playfield else {"spawns": []}
        scannable, anchored, ordinals = [], {}, collections.Counter()
        for row in selected:
            matches = [entry for entry in occurrences[row["spawn_hash"]]
                       if entry["playfield"] == playfield and entry["district"] == row["district"]
                       and same_geometry(entry["anchor"], row["position"])]
            if len(matches) == 1 and matches[0]["manifest_hash"] == row["manifest_hash"]:
                match, = matches
                anchored[row["key"]] = match
                ordinals[match["native_ordinal"]] += 1
        for row in selected:
            match = anchored.get(row["key"])
            if match and ordinals[match["native_ordinal"]] == 1:
                scannable.append({**row, "hash": row["spawn_hash"], "anchor_sites": [{"position": row["position"]}]})
        sources = list(matcher_sources(source_discovery, playfield))
        measured = reconstruction.gather_evidence(
            {"playfield": playfield, "placements": scannable}, native.get("spawns") or [], sources, 8,
        )
        by_key = {row["point"]["key"]: row["candidates"] for row in measured["placements"]}
        coverage[playfield] = {"bound_native_points": len(scannable), "capture_sources": measured["coverage"]}
        for row in selected:
            key, site = row["spawn_hash"], row["key"]
            captures = by_key.get(site, [])
            same_hash_authored = [x for x in occurrences[key] if x["playfield"] != playfield
                                  and any(x[field] is not None for field in ("authored_npc", "authored_static", "authored_shop"))]
            other_resolved_hashes = [x for x in resolved_hash_observations[key] if x["playfield"] != playfield]
            same_anchor_original = [
                {"record": match["OfficialSpawnRecordId"], "sha256": match["SourceRecordSha256"]}
                for match in official_rows[playfield, key, row["district"]]
                if same_geometry(match["Position"], row["position"])
            ]
            fallback_reason = (
                "no_retained_projection_with_verified_playfield_context" if not sources else
                "no_unique_native_anchor_for_this_runtime_point" if site not in by_key else
                "no_identity_at_eligible_anchor_in_correlated_projections" if not captures else
                "capture_candidates_require_evidence_review"
            )
            identity_only = row["classification"] == "identity_only"
            result.append({
                "playfield": playfield, "point": row, "native_anchor": anchored.get(site),
                "official_anchor_records": same_anchor_original,
                "confidence": ("established_identity" if identity_only
                               else classify(captures, same_hash_authored or other_resolved_hashes)),
                "coverage_status": "identity_established_profile_pending" if identity_only else fallback_reason,
                "captures": captures,
            })
    expected = sum(sum(field["counts"].get(kind, 0) for kind in eligible) for field in inspected)
    if len(result) != expected:
        raise ValueError(f"Inventory lost eligible points: expected {expected}, found {len(result)}")
    identity_only_count = sum(field["counts"].get("identity_only", 0) for field in inspected)
    return {
        "source_identity": {field: runtime[field] for field in ("engine_sha256", "npc_catalog_sha256", "item_catalog_sha256")},
        "registered_playfields_scanned": len(inspected),
        "prior_fallback_count": len(result) - identity_only_count,
        "identity_only_count": identity_only_count,
        "confidence_counts": dict(collections.Counter(entry["confidence"] for entry in result)),
        "native_sources": native_sources, "playfield_capture_coverage": coverage,
        "source_inventory": source_discovery, "known_realm_bindings": known_realms,
        "hash_evidence": {key: {
            "occurrences": occurrences[key], "presentation": registry.get(key),
            "normal_catalog_matches": {name: catalog[key] for name, catalog in catalog_matches.items() if key in catalog},
            "inspected_resolved_occurrences": resolved_hash_observations[key],
        } for key in sorted(keyset)},
        "placements": result,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("resolver", "game-data", "realm-corpus", "output"):
        parser.add_argument("--" + name, type=Path, required=True)
    parser.add_argument("--capture-root", type=Path, action="append", required=True)
    parser.add_argument("--overlay", type=Path)
    parser.add_argument("--official-population", type=Path)
    parser.add_argument("--presentation-registry", type=Path)
    args = parser.parse_args()
    runtime = reconstruction.read_json(args.resolver)
    registered = {n for p in (args.game_data / "Playfields").iterdir() if p.is_dir() and (n := positive_id(p.name))}
    known_realms = {int(k): v for k, v in reconstruction.read_json(args.realm_corpus)["capturedRealmToRuntimeResource"].items()}
    projections = source_index(args.capture_root, known_realms, registered)
    roots = [args.game_data, *([args.overlay] if args.overlay else [])]
    registry = registry_rows(args.presentation_registry, "Mappings", "AcgHash")
    result = placement_inventory(runtime, roots, known_realms, projections, args.official_population, registry)
    result["input_sha256"] = {str(path): digest(path) for path in
                              (args.resolver, args.realm_corpus, args.official_population, args.presentation_registry) if path}
    reconstruction.output_json(args.output, result)
    print(f"SPAWN_CANDIDATES={len(result['placements'])} FIELD_COUNT={result['registered_playfields_scanned']}"
          f" SCOPED_PROJECTIONS={sum(bool(p['resource_to_realms']) for p in projections['projections'])}", flush=True)


if __name__ == "__main__":
    main()
