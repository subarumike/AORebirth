"""Fail-closed Windows release intake, canonical reconciliation and human acceptance.

Private role bindings belong in the ignored local profile, never in this file.
The existing build wrapper owns compilation; this module never builds an engine.
"""
from __future__ import annotations

import argparse
import base64
import ctypes
import hashlib
import importlib.util
import json
import ntpath
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import struct
import subprocess
import sys
import tempfile
import time
from datetime import datetime, timezone
import uuid
import xml.etree.ElementTree as ET

PUBLIC_REPOSITORY = "subarumike/AORebirth"
TUPLE = ("PUBLIC_MASTER_SHA", "CONTENT_DUMP_SHA", "WINDOWS_GAMEDATA_MANIFEST")
PULL_REQUEST_AUTHORIZATION = "APPROVED_PULL_REQUEST_RELEASE"
WAIVED_PACKAGE_AUTHORIZATION = {
    "WINDOWS_USER_ACCEPTED": "NO", "WINDOWS_APPROVAL_WAIVED": True, "CLIENT_VERIFIED": "NO",
    "AUTHORIZED_BY": "Mike", "AUTHORIZATION_SCOPE": "WINDOWS_LINUX_SOURCE_BUILD_PACKAGE_ONLY",
    "DEPLOYMENT_AUTHORIZED": False,
}
OUTPUTS = (
    "AORebirth/Built/Debug/ChatEngine.exe", "AORebirth/Built/Debug/ChatEngine.dll",
    "AORebirth/Built/Debug/LoginEngine.exe", "AORebirth/Built/Debug/LoginEngine.dll",
    "AORebirth/Built/Debug/WorldEngine/WorldEngine.exe", "AORebirth/Built/Debug/WorldEngine/WorldEngine.dll",
    "AORebirth/Built/Debug/ZoneEngine_New/ZoneEngine_New.exe", "AORebirth/Built/Debug/ZoneEngine_New/ZoneEngine_New.dll",
)
PRODUCT_PATHS = ("AORebirth/Server", "AORebirth/Libraries", "AORebirth/Config", "WindowsBuildNet10",
                 "NewZoneEngineBuild", "Tools/DatabaseMigrationTool", "Directory.Build.targets", "tools/windows_release_contract.py",
                 "tools/windows_release_contract.cmd", "Tools/runtime_catalog_contract.py", "Tools/PorkForAor/src/GameData.php",
                 "tools/build_aorebirth_debug.cmd", "start-engines.cmd", "start-engines.ps1",
                 "Tools/canonical_gamedata.py", "GameData.Packed")
CONFIG_OVERRIDES = {"AORebirth/Config/Config.xml", "AORebirth/Config/ChatEngine.Config.xml"}
PATCH_TOOL = "tools/windows_release_contract.py"
PATCH_RELEASE_TOOLING = {PATCH_TOOL, "Tools/tests/test_windows_release_contract.py"}
PATCH_ENTRYPOINT = "AORebirth/Server/ZoneEngine_New/ZoneEngine_New.csproj"
PATCH_ENGINE_PRODUCTS = {"ChatEngine", "ChatEngine.WinNet10", "LoginEngine", "LoginEngine.WinNet10", "WorldEngine"}
PATCH_REUSED_ENGINES = ["chatengine", "loginengine", "worldengine"]
PUBLIC_CONTENT_PREFIX = "GameData/"
PATCH_FORBIDDEN_SOURCE = ("aorebirth/gamedata/", "gamedata.packed/",
                          "aorebirth/libraries/source/aorebirth.database/migrations/",
                          "aorebirth/libraries/source/aorebirth.database/sqltables/",
                          "aorebirth/libraries/source/aorebirth.database.schema/", "tools/databasemigrationtool/")
PATCH_OUTPUTS = tuple(path for path in OUTPUTS if "/ZoneEngine_New/" in path)
DATA_ONLY_BUILD_METHOD = "VERIFIED_DATA_ONLY_BINARY_REUSE"
DATA_ONLY_VALIDATION_PATHS = frozenset({
    ".github/workflows/runtime-data-architecture.yml",
    "AGENTS.md", "AI_START_HERE.md", "README.md",
    "Tools/tests/test_patch_mode_governance.py", "Tools/tests/test_windows_release_contract.py",
    "Tools/validate_local.cmd", "Tools/validate_local.py", PATCH_TOOL,
})
PRIVATE_CHEST_CATALOGS = {"Loot/MissionChestRKAllowlist.json", "Loot/MissionChestSeasonalExclusions.json", "Loot/MissionChestSpecialExclusions.json"}
INDEPENDENT_PRIVATE_CATALOGS = {"QuestRewards.json", "ObjectStateMachines.json"}
STEALTH_MULTIPLIERS = "SpecialAttackMultipliers.json"
STEALTH_MULTIPLIER_RESTORATION = {
    "AUTHORITY": "PUBLIC_PRODUCT_DATA",
    "PATH": STEALTH_MULTIPLIERS,
    "SOURCE_CONTRACT": "REQUIRED_ZONEENGINE_RUNTIME_CATALOG",
}
# Named catalog loaders and GameDataPaths; no extension-only root admission.
RUNTIME_ROOT_CATALOGS = frozenset("""AbilityCosts.json AlienXp.json Breed.json ChatChannels.json ComboNames.json
DungeonDoorStyles.json DungeonEntrances.json DungeonGeneration.json DynelCollision.json Faction.json GoverningForms.json
ItemBehavior.json items.dat ItemTemplates.json MonsterCombatRules.json MonsterData.json NpcPetSummons.json
MonsterWeapons.json nanos.dat NewCharacter.json NpcTemplates.json ObjectStateMachines.json PerkActions.json
Perks.json PetReplies.json PetTypes.json Profession.json Progression.json PvpLegacyTitles.json QuestInteractions.json Quests.json QuestRewards.json Research.json Respawn.json
Sex.json ShadowlandsTravel.json Side.json SkillCosts.json SkillTrickle.json SpawnExclusions.json StartPackages.json TeleportRoutes.json Text.json Tradeskills.json VendingMachines.json
WaterExits.json Xp.json""".split()) | {STEALTH_MULTIPLIERS}
RUNTIME_MISSION_FILES = frozenset("""Locations.json Text.json RollPolicy.json RollMixes.json
MissionOffers.json Keys.json RewardObservations.json RareLoot.json RareLootChancePercent.json
Source/MissionLevels.csv Source/MissionLevelRules.json Destinations/MissionDestinations.json
Destinations/MissionEntrancePlacements.json""".split())
RETIRED_MISSION_PACKET_CATALOGS = frozenset(("Missions/RollBodies.json", "Missions/RollTemplate.json"))
RUNTIME_PLAYFIELD_FILES = frozenset("""metadata.json Districts.json Rooms.json Spawns.json
Collision.dat Surfaces.dat Dynels.dat Walls.dat Doors.dat Destinations.dat Water.dat Navmesh.dat
GNDA.png DCGA.png""".split())
NON_RUNTIME_DIRECTORIES = frozenset(""".git .local cache caches tmp temp temporary bin obj build
build-verify logs reports screenshots backups research exports""".split())
MISSING = object()
_verified_merge_proofs = set()
EXPORTER_PROJECT = "Tools/RDBDataExtractor/RDBDataExtractor.csproj"
EXPORTER_OUTPUT = "Tools/RDBDataExtractor/bin/Release/net10.0"
EXPORTER_BUILD_ARGS = ["build", EXPORTER_PROJECT, "-c", "Release", "--no-incremental", "--nologo", "/m:1", "/nr:false"]
EXPORTER_SKIP_ARGS = ["--overwrite", "--skip-playfields", "--skip-monster-data", "--skip-dynel-collision", "--skip-text"]


class ContentConflict(ValueError):
    def __init__(self, pointer, hashes):
        super().__init__("Unresolved private-content conflict at " + (pointer or "/"))
        self.pointer, self.hashes = pointer, hashes


def now():
    return datetime.now(timezone.utc).isoformat()


def timestamp(value):
    if not isinstance(value, str):
        raise ValueError("Measured UTC timestamp required")
    result = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if result.tzinfo is None:
        raise ValueError("Timestamp must identify its timezone")
    return result.astimezone(timezone.utc)


def encoded(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def blob(data):
    return hashlib.sha1(f"blob {len(data)}\0".encode() + data).hexdigest()


def pairs(items):
    result = {}
    for key, value in items:
        if key in result:
            raise ValueError("Duplicate JSON key")
        result[key] = value
    return result


def read_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"), object_pairs_hook=pairs)


def write_json(path, value, exclusive=False):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("xb" if exclusive else "wb") as stream:
        stream.write(encoded(value))


def release_catalog_contract():
    # Portable consumers may load this file by path without the tools directory on sys.path.
    path = Path(__file__).resolve().parents[1] / "Tools/runtime_catalog_contract.py"
    if not path.is_file():
        raise ValueError("Current source is missing the runtime catalog validator")
    spec = importlib.util.spec_from_file_location("runtime_catalog_contract", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def source_declares_runtime_catalog_validation(public_sha):
    # A retained release can predate this guard and may be read outside its source checkout.
    source_root = Path(__file__).resolve().parents[1]
    try:
        probe = subprocess.run(["git", "--no-replace-objects", "cat-file", "-e", public_sha + ":Tools/runtime_catalog_contract.py"],
                               cwd=source_root, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
    except FileNotFoundError:
        return False
    return probe.returncode == 0


def catalog_manifest_validation(required, rows, reconciliation):
    installed = {row["path"]: row for row in rows}
    available = {path for snapshot in reconciliation["SOURCE_SNAPSHOTS"].values() for path in snapshot["AFTER"]}
    missing_files = sorted(set(required) - installed.keys())
    missing_authority = sorted(set(required) - available)
    if missing_files or missing_authority:
        raise ValueError("Required runtime catalogs are incomplete: missing from canonical manifest="
                         + (", ".join(missing_files) or "none") + "; missing from current authority="
                         + (", ".join(missing_authority) or "none"))
    return [installed[path] for path in required]


def relative(value):
    if not isinstance(value, str) or "\\" in value or ":" in value:
        raise ValueError("Evidence path must be portable and relative")
    path = PurePosixPath(value)
    if not value or path.is_absolute() or any(x in ("", ".", "..") for x in value.split("/")):
        raise ValueError("Evidence path traversal rejected")
    return path


def runtime_content_path(value):
    """Positive current loader paths; an unknown path is denied, not proven unused."""
    parts = relative(value).parts
    if (any(part.casefold() in NON_RUNTIME_DIRECTORIES for part in parts[:-1])
            or parts[-1].casefold().endswith((".tmp", ".bak", ".log", ".md"))):
        return False
    if value in RUNTIME_ROOT_CATALOGS or value in PRIVATE_CHEST_CATALOGS or value == "Teams/LevelEligibility.json":
        return True
    if parts[0] == "Missions":
        if parts[1:2] == ("DungeonContent",):
            if parts[2:] == ("Current.json",):
                return True
            if parts[2:3] == ("NpcCatalog",):
                return (len(parts) == 5 and re.fullmatch(r"[0-9a-f]{64}", parts[3]) is not None
                        and parts[4] in {"NpcTemplates.json", "MonsterCombatRules.json"})
            if len(parts) < 4 or not re.fullmatch(r"[0-9a-f]{64}", parts[2]):
                return False
            if len(parts) == 4:
                return parts[3] in {"DungeonGeneration.json", "DungeonDoorStyles.json",
                                    "DungeonEntrances.json", "DynelCollision.json", "NpcCatalog.json"}
            return (len(parts) == 6 and parts[3] == "Playfields" and re.fullmatch(r"[1-9][0-9]*", parts[4])
                    and parts[5] in {"metadata.json", "Rooms.json", "Districts.json", "Surfaces.dat", "DCGA.png", "GNDA.png"})
        return "/".join(parts[1:]) in RUNTIME_MISSION_FILES
    if parts[0] in ("Knubot", "NpcScripts"):
        return len(parts) >= 2 and parts[-1].endswith(".json")
    if len(parts) == 3 and re.fullmatch(r"[1-9][0-9]*", parts[1]):
        if parts[0] == "Playfields":
            return parts[2] in RUNTIME_PLAYFIELD_FILES
        if parts[0] == "PlayfieldContent":
            return parts[2] in {"Npcs.json", "CharacterAppearance.json", "ExitProxyDoors.json"}
    return False


def checked(root, value, exists=True):
    root = Path(root).resolve(strict=True)
    path = root.joinpath(*relative(value).parts)
    current = root
    for part in relative(value).parts:
        current = current / part
        if current.is_symlink() or getattr(current, "is_junction", lambda: False)():
            raise ValueError("Evidence symlink/junction rejected")
    resolved = path.resolve(strict=exists)
    if not resolved.is_relative_to(root):
        raise ValueError("Evidence escaped its bundle")
    return resolved


def descriptor(bundle, path):
    path = Path(path)
    return {"PATH": path.relative_to(bundle).as_posix(), "SHA256": digest(path.read_bytes())}


def load_descriptor(bundle, item):
    if not isinstance(item, dict) or set(item) != {"PATH", "SHA256"}:
        raise ValueError("Hash-bound descriptor required")
    path = checked(bundle, item["PATH"])
    if not path.is_file() or digest(path.read_bytes()) != item["SHA256"]:
        raise ValueError("Evidence digest mismatch")
    return path


def command(args, cwd=None, role="command", *, retry_private_read=False):
    if not retry_private_read:
        result = subprocess.run(args, cwd=cwd, capture_output=True, check=False)
        if result.returncode:
            # Git/GitHub diagnostics can contain private URLs or credentials.
            raise ValueError(role + " failed")
        return result.stdout
    transient = (rb"http (?:429|5[0-9]{2})\b|unexpected eof|connection reset|connection refused|i/o timeout|"
                 rb"tls handshake timeout|context deadline exceeded|temporary failure|stream error")
    for attempt in range(3):
        try:
            result = subprocess.run(args, cwd=cwd, capture_output=True, check=False, timeout=90)
        except subprocess.TimeoutExpired:
            pass
        else:
            if not result.returncode:
                return result.stdout
            if not re.search(transient, result.stderr, re.IGNORECASE):
                raise ValueError(role + " failed")
        if attempt < 2:
            time.sleep(attempt + 1)
    raise ValueError(role + " failed after three transient read attempts")


def git(root, *args):
    return command(["git", "-C", str(root), *args], role="Git operation")


def file_state(path):
    info = path.stat(follow_symlinks=False)
    return [info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns, info.st_ctime_ns]


def content_states(root):
    root = Path(root)
    if root.is_symlink() or getattr(root, "is_junction", lambda: False)() or not root.is_dir():
        raise ValueError("Canonical GameData must be one real directory")
    files, directories = {}, {"": file_state(root)}
    for directory, dirs, names in os.walk(root, followlinks=False):
        for name in dirs:
            child = Path(directory) / name
            if child.is_symlink() or getattr(child, "is_junction", lambda: False)():
                raise ValueError("Canonical GameData directory link rejected")
            directories[child.relative_to(root).as_posix()] = file_state(child)
        for name in names:
            path = Path(directory) / name
            if not stat.S_ISREG(path.lstat().st_mode):
                raise ValueError("Canonical GameData special file rejected")
            files[path.relative_to(root).as_posix()] = file_state(path)
    return files, directories


def inventory(root):
    root = Path(root)
    before_files, before_dirs = content_states(root)
    rows, states = [], {}
    for rel, before in sorted(before_files.items()):
        path = root / rel
        if file_state(path) != before:
            raise ValueError("Canonical GameData changed before measurement")
        sha, git_blob = hashlib.sha256(), hashlib.sha1(f"blob {before[2]}\0".encode())
        with path.open("rb") as stream:
            first = True
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                if first and block.startswith(b"version https://git-lfs.github.com/spec/v1"):
                    raise ValueError("LFS pointer is not canonical content")
                first = False
                sha.update(block)
                git_blob.update(block)
        if file_state(path) != before:
            raise ValueError("Canonical GameData changed during measurement")
        rows.append({"path": rel, "size": before[2], "sha256": sha.hexdigest(), "blob": git_blob.hexdigest()})
        states[rel] = before
    after_files, after_dirs = content_states(root)
    if (after_files, after_dirs) != (before_files, before_dirs):
        files = sorted(path for path in before_files.keys() | after_files.keys()
                       if before_files.get(path) != after_files.get(path))
        directories = sorted(path for path in before_dirs.keys() | after_dirs.keys()
                             if before_dirs.get(path) != after_dirs.get(path))
        raise ValueError("Canonical path set/directory state changed during measurement at " + str(root)
                         + "; files=" + repr(files[:8]) + "; directories=" + repr(directories[:8]))
    return sorted(rows, key=lambda row: row["path"]), states


def validate_manifest(rows):
    if not isinstance(rows, list) or not rows:
        raise ValueError("Complete canonical manifest required")
    names = []
    for row in rows:
        if set(row) != {"path", "size", "sha256", "blob"}:
            raise ValueError("Canonical manifest row schema differs")
        relative(row["path"])
        if (type(row["size"]) is not int or row["size"] < 0
                or not re.fullmatch("[0-9a-f]{64}", row["sha256"])
                or not re.fullmatch("[0-9a-f]{40}", row["blob"])):
            raise ValueError("Invalid canonical manifest identity")
        names.append(row["path"])
    if names != sorted(set(names)):
        raise ValueError("Canonical manifest duplicate or unordered paths")
    return digest(encoded(rows))


def profile_for(root, selected=None):
    root = Path(root).resolve(strict=True)
    selected = selected or os.environ.get("AO_REBIRTH_RELEASE_CONFIG") or root / ".local/release-contract.json"
    selected = Path(selected).resolve(strict=True)
    if not selected.is_relative_to(root) or git(root, "check-ignore", "--", str(selected)).strip() == b"":
        raise ValueError("Private role profile must be Git-ignored inside the product checkout")
    profile = read_json(selected)
    if profile.get("FORMAT_VERSION") != 1 or not profile.get("STATE_ROOT"):
        raise ValueError("Operational profile is incomplete")
    canonical = root / "GameData"
    if canonical.resolve() != canonical or Path(profile.get("CANONICAL_GAMEDATA_ROOT", canonical)).resolve() != canonical:
        raise ValueError("The product checkout owns canonical GameData")
    profile["CANONICAL_GAMEDATA_ROOT"] = str(canonical)
    state = Path(profile["STATE_ROOT"]).resolve()
    if not state.is_relative_to(root) or git(root, "check-ignore", "--", str(state / "probe.json")).strip() == b"":
        raise ValueError("Release state must remain Git-ignored")
    profile["STATE_ROOT"] = str(state)
    return profile


def patch_hash(value, length):
    return isinstance(value, str) and re.fullmatch(rf"[0-9a-f]{{{length}}}", value) is not None


def public_ancestor(root, selected, authority):
    if not patch_hash(selected, 40) or not patch_hash(authority, 40):
        raise ValueError("Patch source and public authority must be exact commit SHAs")
    try:
        git(root, "--no-replace-objects", "merge-base", "--is-ancestor", selected, authority)
    except ValueError as error:
        raise ValueError("Patch source is outside freshly fetched public master history") from error


def source_exact(root, public_sha, overrides=(), patch_tool_sha=None):
    if git(root, "rev-parse", "HEAD").decode().strip() != public_sha:
        raise ValueError("LOCAL_WINDOWS_SOURCE_SHA differs from PUBLIC_MASTER_SHA")
    if set(overrides) - CONFIG_OVERRIDES:
        raise ValueError("Operational configuration allowlist cannot permit product drift")
    paths = () if patch_tool_sha else PRODUCT_PATHS
    changed = git(root, "diff", "--name-only", public_sha, "--", *paths).decode().splitlines()
    untracked = git(root, "ls-files", "--others", "--exclude-standard", "--", *paths).decode().splitlines()
    if patch_tool_sha:
        exact_tool = git(root, "--no-replace-objects", "show", patch_tool_sha + ":" + PATCH_TOOL)
        if checked(root, PATCH_TOOL).read_bytes() != exact_tool:
            raise ValueError("Windows patch tooling differs from its approved public commit")
        overrides = (*overrides, PATCH_TOOL)
    if any(path not in overrides for path in changed) or untracked:
        raise ValueError("Local Windows runtime/build source differs from public master")


def fresh_public(root, profile):
    remote = profile.get("PUBLIC_PRODUCT_REMOTE", "origin")
    url = git(root, "remote", "get-url", remote).decode().strip().removesuffix(".git")
    if url not in ("https://github.com/" + PUBLIC_REPOSITORY, "git@github.com:" + PUBLIC_REPOSITORY):
        raise ValueError("Public product remote is not the configured product authority")
    git(root, "fetch", "--no-tags", remote, "+refs/heads/master:refs/remotes/" + remote + "/master")
    return git(root, "rev-parse", "refs/remotes/" + remote + "/master^{commit}").decode().strip()


def patch_source_projections(changes):
    """Identify admitted public content within the complete measured Git delta."""
    projections = {}
    seen = set()
    for row in changes:
        path = relative(row["PATH"]).as_posix()
        if path.casefold() == PUBLIC_CONTENT_PREFIX[:-1].casefold():
            raise ValueError("Patch includes an unauthorized public GameData path")
        if not path.casefold().startswith(PUBLIC_CONTENT_PREFIX.casefold()):
            continue
        name = path.removeprefix(PUBLIC_CONTENT_PREFIX)
        if not path.startswith(PUBLIC_CONTENT_PREFIX) or not runtime_content_path(name) or name.casefold() in seen:
            raise ValueError("Patch includes an unauthorized or duplicate public GameData path")
        for entry in (row["BEFORE"], row["AFTER"]):
            if entry is not None and (not isinstance(entry, list) or len(entry) != 3
                    or entry[0] not in ("100644", "100755") or entry[1] != "blob" or not patch_hash(entry[2], 40)):
                raise ValueError("Public GameData projection requires regular Git blobs")
        before, after = (entry[2] if entry is not None else None for entry in (row["BEFORE"], row["AFTER"]))
        if before == after:
            raise ValueError("Public GameData projection requires a Git blob change")
        projections[name] = (before, after)
        seen.add(name.casefold())
    return projections


def validate_patch_source_projections(selection, reconciliation):
    projections = patch_source_projections(selection["SOURCE_CHANGES"])
    snapshot = reconciliation["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"]
    before, after = snapshot["BEFORE"], snapshot["AFTER"]
    measured = {path: (before.get(path, {}).get("blob"), after.get(path, {}).get("blob"))
                for path in before.keys() | after.keys() if before.get(path) != after.get(path)}
    if projections != measured:
        raise ValueError("Complete public GameData projection delta differs from reconciled authority snapshots")


def read_patch_selection(path, expected, *, schema=False):
    raw = Path(path).read_bytes()
    if not patch_hash(expected, 64) or digest(raw) != expected:
        raise ValueError("Approved patch selection SHA-256 differs")
    value = json.loads(raw, object_pairs_hook=pairs)
    if not isinstance(value, dict) or raw != encoded(value) + b"\n":
        raise ValueError("Canonical private planner selection required")
    hashes = {"INSTALLED_BASELINE_SHA256": 64, "INSTALLED_PUBLIC_SHA": 40, "INSTALLED_LINUX_SHA": 40,
              "INSTALLED_CONTENT_DUMP_SHA": 40, "INSTALLED_GAMEDATA_MANIFEST": 64,
              "TARGET_PUBLIC_SHA": 40, "TARGET_PUBLIC_TREE": 40, "TARGET_LINUX_SHA": 40,
              "TARGET_CONTENT_DUMP_SHA": 40, "TARGET_GAMEDATA_MANIFEST": 64}
    patch_class = value.get("PATCH_CLASS")
    if schema:
        if (value.get("FORMAT_VERSION") != 1 or patch_class != "SCHEMA_PATCH"
                or any(not patch_hash(value.get(key), length) for key, length in hashes.items())
                or value.get("EXISTING_BUILDER_SCOPE") != "DATABASE_MIGRATION"
                or value.get("SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED") is not True
                or value["TARGET_PUBLIC_SHA"] != value["TARGET_CONTENT_DUMP_SHA"]
                or value["INSTALLED_PUBLIC_SHA"] == value["TARGET_PUBLIC_SHA"]):
            raise ValueError("A governed migration selection with recovery required is mandatory")
    elif (value.get("FORMAT_VERSION") != 1 or patch_class not in ("RUNTIME_PATCH", "RUNTIME_CONTENT_PATCH")
            or any(not patch_hash(value.get(key), length) for key, length in hashes.items())
            or value.get("EXISTING_BUILDER_SCOPE") != "ZONE_ONLY"
            or value.get("IMPACTED_ENGINES") != ["zoneengine"] or value.get("REUSED_ENGINES") != PATCH_REUSED_ENGINES
            or value.get("REQUIRED_MIGRATIONS") != [] or value.get("SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED") is not False):
        raise ValueError("Approved patch must be ZoneEngine-only with unchanged schema")
    same_dump = value["INSTALLED_CONTENT_DUMP_SHA"] == value["TARGET_CONTENT_DUMP_SHA"]
    same_manifest = value["INSTALLED_GAMEDATA_MANIFEST"] == value["TARGET_GAMEDATA_MANIFEST"]
    # A new public source revision can leave its runtime projection unchanged.
    # Intake verifies that projection against the accepted baseline.
    if patch_class == "RUNTIME_PATCH" and not same_manifest:
        raise ValueError("An ancestor-eligible runtime patch requires unchanged GameData")
    if patch_class == "RUNTIME_CONTENT_PATCH" and (same_dump or same_manifest):
        raise ValueError("A runtime and content patch requires both a changed public revision and verified GameData")
    selected = value.get("SELECTED_PUBLIC_COMMITS")
    if (not isinstance(selected, list) or not selected or any(not patch_hash(item, 40) for item in selected)
            or len(set(selected)) != len(selected)):
        raise ValueError("Exact ordered patch source commits required")
    closure = value.get("ENGINE_INPUTS", {})
    if not isinstance(closure, dict) or set(closure) != {"zoneengine", *PATCH_REUSED_ENGINES}:
        raise ValueError("Complete patch engine dependency closure required")
    for name, row in closure.items():
        if (not isinstance(row, dict) or set(row) != {"BEFORE_INPUTS_SHA256", "AFTER_INPUTS_SHA256", "CHANGED_INPUTS"}
                or not patch_hash(row["BEFORE_INPUTS_SHA256"], 64) or not patch_hash(row["AFTER_INPUTS_SHA256"], 64)
                or not isinstance(row["CHANGED_INPUTS"], list) or (not schema and bool(row["CHANGED_INPUTS"]) != (name == "zoneengine"))
                or (row["BEFORE_INPUTS_SHA256"] != row["AFTER_INPUTS_SHA256"]) != bool(row["CHANGED_INPUTS"])):
            raise ValueError("Incomplete or non-Zone patch dependency closure")
    changes = value.get("SOURCE_CHANGES")
    if (not isinstance(changes, list) or not changes or any(
            not isinstance(row, dict) or set(row) != {"PATH", "BEFORE", "AFTER"}
            or str(relative(row["PATH"])).casefold().startswith(PATCH_FORBIDDEN_SOURCE[:2] if schema else PATCH_FORBIDDEN_SOURCE)
            for row in changes)):
        raise ValueError("Patch includes unauthorized GameData or schema source changes")
    if schema:
        impacted = sorted(name for name in closure if closure[name].get("CHANGED_INPUTS"))
        if (value.get("IMPACTED_ENGINES") != impacted
                or value.get("REUSED_ENGINES") != sorted(set(closure) - set(impacted))):
            raise ValueError("Migration dependency closure differs from the engine split")
        directory = "AORebirth/Libraries/Source/AORebirth.Database/Migrations/"
        migrations = [row for row in changes if row["PATH"].casefold().startswith(directory.casefold())]
        if (not migrations or migrations != value.get("REQUIRED_MIGRATIONS")
                or len({row["PATH"] for row in migrations}) != len(migrations)
                or any(not re.fullmatch(re.escape(directory) + r"[0-9]{8}_[a-z0-9_]+\.sql", row["PATH"])
                       or row["BEFORE"] is not None or not isinstance(row["AFTER"], list)
                       or len(row["AFTER"]) != 3 or row["AFTER"][:2] != ["100644", "blob"]
                       or not patch_hash(row["AFTER"][2], 40) for row in migrations)):
            raise ValueError("Selection requires exactly the new regular migration blobs")
    if not schema and patch_class != "RUNTIME_CONTENT_PATCH" and any(
            row["PATH"].casefold().startswith(PUBLIC_CONTENT_PREFIX.casefold()) for row in changes):
        raise ValueError("Patch includes unauthorized GameData or schema source changes for its classification")
    patch_source_projections(changes)
    return value


def select_automated_migration(root, path, expected, receipt):
    """Bind a planner selection to actual feature evidence without permitting Zone-only reuse."""
    selection = read_patch_selection(path, expected, schema=True)
    source = selection["TARGET_PUBLIC_SHA"]
    validation = read_json(receipt)
    if (validation.get("VALIDATION_RESULT") != "PASS" or validation.get("EXIT_CODE") != 0
            or validation.get("BUILD_PURPOSE") != "FEATURE_VALIDATION"
            or validation.get("FEATURE_SOURCE", {}).get("HEAD") != source
            or validation.get("SELECTED_GAMEDATA_MANIFEST") != selection["TARGET_GAMEDATA_MANIFEST"]):
        raise ValueError("Migration selection differs from measured Windows validation")
    base = selection["INSTALLED_PUBLIC_SHA"]
    public_ancestor(root, base, source)
    authority = git(root, "--no-replace-objects", "rev-parse", "refs/remotes/origin/master^{commit}").decode().strip()
    public_ancestor(root, source, authority)
    if git(root, "--no-replace-objects", "rev-parse", source + "^{tree}").decode().strip() != selection["TARGET_PUBLIC_TREE"]:
        raise ValueError("Migration source tree differs")
    records = git(root, "--no-replace-objects", "diff", "--raw", "--no-abbrev", "--no-renames", "-z",
                  base, source, "--").decode().split("\0")[:-1]
    changes = []
    for details, filename in zip(records[::2], records[1::2], strict=True):
        left, right, old, new, status = details[1:].split()
        if status not in ("A", "M", "D") or {left, right} - {"000000", "100644", "100755"}:
            raise ValueError("Unsupported migration source operation")
        changes.append(dict(PATH=filename, BEFORE=None if status == "A" else [left, "blob", old],
                            AFTER=None if status == "D" else [right, "blob", new]))
    if changes != selection["SOURCE_CHANGES"]:
        raise ValueError("Complete migration source delta differs")
    return selection


def private_patch_tip(checkout, ref):
    if not isinstance(ref, str) or not ref or (ref.startswith("refs/") and not ref.startswith("refs/heads/")):
        raise ValueError("Private patch authority requires an exact branch ref")
    if not ref.startswith("refs/heads/"):
        ref = "refs/heads/" + ref
    git(checkout, "check-ref-format", ref)
    tracking = "refs/remotes/origin/" + ref.removeprefix("refs/heads/")
    git(checkout, "fetch", "--no-tags", "origin", "+" + ref + ":" + tracking)
    return git(checkout, "--no-replace-objects", "rev-parse", tracking + "^{commit}").decode().strip()


def verify_patch_planner(profile, path, expected, selection, authority):
    source = Path(profile["PRIVATE_PATCH_SOURCE_ROOT"]).resolve(strict=True)
    operations = Path(profile["PRIVATE_PATCH_OPERATIONS_ROOT"]).resolve(strict=True)
    operations_sha = profile["PRIVATE_PATCH_OPERATIONS_SHA"]
    repository = profile["PRIVATE_PATCH_REPOSITORY"]
    if (not patch_hash(operations_sha, 40) or not isinstance(repository, str)
            or not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository)):
        raise ValueError("Private patch planner authority binding is invalid")
    for checkout in (source, operations):
        remote = git(checkout, "remote", "get-url", "origin").decode().strip().removesuffix(".git")
        if remote not in ("https://github.com/" + repository, "git@github.com:" + repository):
            raise ValueError("Private patch planner checkout authority differs")
    source_head = git(source, "--no-replace-objects", "rev-parse", "HEAD").decode().strip()
    source_tip = private_patch_tip(source, profile["PRIVATE_PATCH_SOURCE_REF"])
    operations_tip = private_patch_tip(operations, profile["PRIVATE_PATCH_OPERATIONS_REF"])
    if git(source, "--no-replace-objects", "rev-parse", source_head + "^{tree}").decode().strip() != git(
            source, "--no-replace-objects", "rev-parse", source_tip + "^{tree}").decode().strip():
        raise ValueError("Private installed-source verifier checkout differs from its authoritative branch")
    try:
        git(operations, "--no-replace-objects", "merge-base", "--is-ancestor", operations_sha, operations_tip)
    except ValueError as error:
        raise ValueError("Private patch planner commit is outside its authoritative operations branch") from error
    planner_path = "Tools/patch_scope.py"
    planner = checked(operations, planner_path)
    if (planner.read_bytes() != git(operations, "--no-replace-objects", "show", operations_sha + ":" + planner_path)
            or git(source, "diff", "--name-only", "HEAD", "--", "LinuxBuild").strip()
            or git(source, "ls-files", "--others", "--exclude-standard", "--", "LinuxBuild").strip()):
        raise ValueError("Private patch verifier or installed source evidence changed")
    git(source, "fetch", "--no-tags", "https://github.com/" + PUBLIC_REPOSITORY + ".git",
        "+refs/heads/master:refs/remotes/public/master")
    current = git(source, "rev-parse", "refs/remotes/public/master^{commit}").decode().strip()
    public_ancestor(source, authority, current)
    report = {
        "PUBLIC_MASTER_SHA": selection["TARGET_PUBLIC_SHA"], "LINUX_SOURCE_SHA": selection["TARGET_LINUX_SHA"],
        "CONTENT_DUMP_SHA": selection["TARGET_CONTENT_DUMP_SHA"], "PRIVATE_GAMEDATA_MANIFEST": selection["TARGET_GAMEDATA_MANIFEST"],
        "INSTALLED_BASELINE": {"SHA256": selection["INSTALLED_BASELINE_SHA256"]},
        "PATCH_SCOPE": {"MODE": "ZONE_ONLY", "CHANGED_ENGINES": ["zoneengine"], "REUSED_ENGINES": PATCH_REUSED_ENGINES},
    }
    with tempfile.TemporaryDirectory(prefix="aorebirth-windows-patch-") as temporary:
        report_path = Path(temporary) / "release-inputs.json"
        write_json(report_path, report, exclusive=True)
        result = subprocess.run([sys.executable, "-I", "-B", str(planner), "verify", "--repository-root", str(source),
                                 "--selection", str(Path(path).resolve()), "--selection-sha256", expected,
                                 "--release-report", str(report_path)], capture_output=True, check=False, timeout=180,
                                env=dict(os.environ, GIT_NO_REPLACE_OBJECTS="1", GIT_TERMINAL_PROMPT="0"))
    if result.returncode != 0 or json.loads(result.stdout).get("PATCH_SELECTION_SHA256") != expected:
        raise ValueError("Private planner did not independently reproduce the approved patch selection")


def release_tooling_overlay(root, selected, authority):
    public_ancestor(root, selected, authority)
    records = git(root, "--no-replace-objects", "diff", "--raw", "--no-abbrev", "--no-renames",
                  "--ignore-submodules=none", "-z", selected, authority, "--").decode().split("\0")[:-1]
    if not records or len(records) % 2:
        raise ValueError("Freshly fetched public master tip has no verifiable release-tooling delta")
    changed = []
    for details, path in zip(records[::2], records[1::2]):
        raw = re.fullmatch(r":100644 100644 ([\da-f]{40}) ([\da-f]{40}) M", details, re.ASCII)
        if path not in PATCH_RELEASE_TOOLING or raw is None or raw[1] == raw[2]:
            raise ValueError("Selected source must equal the freshly fetched public master tip outside release tooling")
        changed.append({"PATH": path, "BEFORE_BLOB": raw[1], "AFTER_BLOB": raw[2]})
    return {"SELECTED_PUBLIC_SHA": selected, "AUTHORITY_PUBLIC_SHA": authority,
            "CHANGES": sorted(changed, key=lambda row: row["PATH"])}


def validate_release_tooling_overlay(proof, selected, authority):
    if (not isinstance(proof, dict) or set(proof) != {"SELECTED_PUBLIC_SHA", "AUTHORITY_PUBLIC_SHA", "CHANGES"}
            or not patch_hash(selected, 40) or not patch_hash(authority, 40) or selected == authority
            or proof["SELECTED_PUBLIC_SHA"] != selected or proof["AUTHORITY_PUBLIC_SHA"] != authority):
        raise ValueError("Fresh public release-tooling overlay identities differ")
    rows = proof["CHANGES"]
    if not isinstance(rows, list) or not rows:
        raise ValueError("Expected a measured release-tooling path delta")
    paths = []
    for row in rows:
        if (not isinstance(row, dict) or set(row) != {"PATH", "BEFORE_BLOB", "AFTER_BLOB"}
                or row["PATH"] not in PATCH_RELEASE_TOOLING
                or any(not patch_hash(row[key], 40) for key in ("BEFORE_BLOB", "AFTER_BLOB"))
                or row["BEFORE_BLOB"] == row["AFTER_BLOB"]):
            raise ValueError("Release-tooling overlay includes unauthorized or invalid paths")
        paths.append(row["PATH"])
    if paths != sorted(set(paths)):
        raise ValueError("Release-tooling overlay is not an exact ordered path delta")


def verify_patch_source(root, profile, authority, selection_path, selection_sha, tool_sha):
    selection = read_patch_selection(selection_path, selection_sha)
    public_sha = selection["TARGET_PUBLIC_SHA"]
    for commit in (public_sha, selection["INSTALLED_PUBLIC_SHA"], *selection["SELECTED_PUBLIC_COMMITS"], tool_sha):
        public_ancestor(root, commit, authority)
    if selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH" and public_sha != authority:
        release_tooling_overlay(root, public_sha, authority)
        if git(root, "--no-replace-objects", "rev-parse", tool_sha + ":" + PATCH_TOOL) != git(
                root, "--no-replace-objects", "rev-parse", authority + ":" + PATCH_TOOL):
            raise ValueError("Approved scoped wrapper differs from the current release-tooling overlay")
    if git(root, "--no-replace-objects", "rev-parse", public_sha + "^{tree}").decode().strip() != selection["TARGET_PUBLIC_TREE"]:
        raise ValueError("Selected public tree differs from the approved patch selection")
    source_exact(root, public_sha, profile.get("LOCAL_CONFIG_OVERRIDES", ()), tool_sha)
    verify_patch_planner(profile, selection_path, selection_sha, selection, authority)
    return selection


def runtime_patch():
    path = Path(__file__).resolve().parents[1] / "Tools/scoped_runtime_patch.py"
    spec = importlib.util.spec_from_file_location("scoped_runtime_patch", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def release_api():
    # Some receipt readers load this file directly without registering a module.
    return argparse.Namespace(**globals())


def fresh_sources(root, profile, patch=None, *, content_overlay=None, runtime_tool=None):
    authority = fresh_public(root, profile)
    public_fetch = {"ROLE": "PUBLIC_PRODUCT", "METHOD": "GIT_FETCH", "RESULT": "SUCCESS",
                    "TIP_SHA": authority, "FETCHED_AT_UTC": now()}
    if runtime_tool:
        if patch or content_overlay:
            raise ValueError("Runtime tool selection cannot stack conflicting selectors")
        public_sha = authority
        runtime_patch().verify_tools(release_api(), root, authority, runtime_tool)
    elif content_overlay is not None:
        public_sha, tooling_sha = content_overlay
        if public_sha == authority:
            raise ValueError("Current-tip content reconciliation does not need a selected tooling overlay")
        public_fetch["SELECTED_SHA"] = public_sha
        public_fetch["RELEASE_TOOLING_OVERLAY"] = release_tooling_overlay(root, public_sha, authority)
        public_ancestor(root, tooling_sha, authority)
        if git(root, "--no-replace-objects", "rev-parse", tooling_sha + ":" + PATCH_TOOL) != git(
                root, "--no-replace-objects", "rev-parse", authority + ":" + PATCH_TOOL):
            raise ValueError("Approved reconciliation wrapper differs from the current release-tooling overlay")
        source_exact(root, public_sha, profile.get("LOCAL_CONFIG_OVERRIDES", ()), tooling_sha)
    elif patch is None:
        public_sha = authority
        source_exact(root, public_sha, profile.get("LOCAL_CONFIG_OVERRIDES", ()))
    else:
        selection = verify_patch_source(root, profile, authority, *patch)
        public_sha = selection["TARGET_PUBLIC_SHA"]
        public_fetch["SELECTED_SHA"] = public_sha
        if selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH" and public_sha != authority:
            public_fetch["RELEASE_TOOLING_OVERLAY"] = release_tooling_overlay(root, public_sha, authority)
    if patch is not None and public_sha != selection["TARGET_CONTENT_DUMP_SHA"]:
        raise ValueError("Code and GameData must use the same approved revision")
    # Retain the receipt field names for historical readers. No second fetch.
    tree = git(root, "--no-replace-objects", "rev-parse", public_sha + ":GameData").decode().strip()
    if not patch_hash(tree, 40):
        raise ValueError("Selected public GameData tree is missing")
    content_fetch = {"ROLE": "PUBLIC_PRODUCT_DATA", "METHOD": "GIT_TREE", "RESULT": "SUCCESS",
                     "TIP_SHA": public_sha, "TREE_SHA": tree, "FETCHED_AT_UTC": now()}
    return public_sha, public_sha, public_fetch, content_fetch


def repository_files(root, sha, directory):
    records = git(root, "--no-replace-objects", "ls-tree", "-rlz", sha, "--", directory + "/")
    result = {}
    for record in records.split(b"\0"):
        if not record:
            continue
        meta, path = record.decode().split("\t", 1)
        mode, kind, identity, size = meta.split()
        if (mode, kind) != ("100644", "blob") or not path.startswith(directory + "/"):
            raise ValueError("Unexpected game content object " + path)
        name = path[len(directory) + 1:]
        relative(name)
        result[name] = {"blob": identity, "size": int(size)}
    if not result:
        raise ValueError("Empty product data tree " + directory)
    return result


def prepare_repository_gamedata(root):
    """Restore missing meshes using the owning checkout's non-overwriting reader."""
    tool = checked(Path(root), "Tools/canonical_gamedata.py")
    spec = importlib.util.spec_from_file_location("canonical_gamedata", tool)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    module.run(Path(root), "prepare")


def verify_repository_gamedata(root, sha, rows):
    """Bind every materialized file, including restored meshes, to one Git revision."""
    manifest = validate_manifest(rows)
    actual = {row["path"]: row for row in rows}
    expected = repository_files(root, sha, "GameData")
    packed = repository_files(root, sha, "GameData.Packed")
    index_bytes = checked(Path(root), "GameData.Packed/index.json").read_bytes()
    if blob(index_bytes) != packed.pop("index.json")["blob"]:
        raise ValueError("Packed mesh index differs from the selected public commit")
    index = json.loads(index_bytes, object_pairs_hook=pairs)
    # The reviewed historical tradeskill archive from 632175068 contains the
    # predecessor recipe set. Verify it independently and never deploy it.
    archive = packed.pop("Tradeskills.zip", None)
    if archive is not None:
        historical = checked(root, "GameData.Packed/Tradeskills.zip").read_bytes()
        if (digest(historical) != "fca1b205ebb9f5ed9a17079c32cda805257535fc341f7659d8f1fdd4963bd72c"
                or archive != {"blob": blob(historical), "size": len(historical)}):
            raise ValueError("Unreviewed packed tradeskill archive")
    if not index or {zone + ".xz" for zone in index} != packed.keys():
        raise ValueError("Missing or extra packed mesh")
    for zone, row in index.items():
        if not re.fullmatch("[0-9]+", zone):
            raise ValueError("Invalid playfield ID")
        path = "Playfields/" + zone + "/Navmesh.dat"
        if path in expected or (row["size"], row["sha256"]) != (
                actual.get(path, {}).get("size"), actual.get(path, {}).get("sha256")):
            raise ValueError("Mesh does not match the committed index: " + path)
        packed_path = checked(Path(root), "GameData.Packed/" + zone + ".xz")
        payload = packed_path.read_bytes()
        if (digest(payload) != row["packed"] or blob(payload) != packed[zone + ".xz"]["blob"]):
            raise ValueError("Packed mesh does not match the committed index: " + path)
        actual.pop(path)
    if (any(not runtime_content_path(name) for name in expected)
            or expected != {p: {"blob": r["blob"], "size": r["size"]} for p, r in actual.items()}):
        raise ValueError("GameData differs from the admitted public commit")
    return manifest


def tree_files(root, profile, authority, sha):
    if authority == "PRIVATE_CONTENT_UPSTREAM":
        # The v1 reconciliation schema requires this empty historical slot.
        return {}
    if authority != "PUBLIC_PRODUCT_DATA":
        raise ValueError("Unknown gameplay authority")
    return repository_files(root, sha, "GameData")


def source_blob(root, profile, authority, identity):
    if authority != "PUBLIC_PRODUCT_DATA":
        raise ValueError("Only the selected product tree can supply content")
    data = git(root, "--no-replace-objects", "cat-file", "blob", identity)
    if data.startswith(b"version https://git-lfs.github.com/spec/v1") or blob(data) != identity:
        raise ValueError("Upstream blob is unavailable, changed or an LFS pointer")
    return data


def value_hash(value):
    return "MISSING" if value is MISSING else digest(encoded(value))


def merge_value(base, incoming, private, resolutions, pointer="", *, recorded=MISSING):
    """Three-way merge; independently owned keys survive and conflicts fail closed."""
    private_hash, base_hash = value_hash(private), value_hash(base)
    resolution = resolutions.get(pointer)
    if isinstance(resolution, dict) and "RETAIN_UNCHANGED" in resolution:
        expected = {"BASE": base_hash, "UPSTREAM": value_hash(incoming), "PRIVATE": private_hash}
        # An opt-in whole-file retention is separate from historical conflict
        # resolutions, whose uncontested behavior must replay unchanged.
        if (pointer or private is MISSING or resolution["RETAIN_UNCHANGED"] is not True
                or resolution.get("ACTION") != "PRESERVE_PRIVATE" or not resolution.get("APPROVAL")
                or resolution.get("INPUT_HASHES") != expected):
            raise ContentConflict(pointer, expected)
        return private
    if private_hash == base_hash:
        return incoming
    incoming_hash = value_hash(incoming)
    if incoming_hash == base_hash or incoming_hash == private_hash:
        return private
    expected = {"BASE": base_hash, "UPSTREAM": incoming_hash, "PRIVATE": private_hash}
    if pointer in resolutions:
        resolution = resolutions[pointer]
        if (not isinstance(resolution, dict) or resolution.get("INPUT_HASHES") != expected
                or not resolution.get("APPROVAL") or resolution.get("ACTION") not in ("PRESERVE_PRIVATE", "RESOLVED_VALUE")):
            raise ContentConflict(pointer, expected)
        if resolution["ACTION"] == "PRESERVE_PRIVATE":
            return private
        approved = resolution["VALUE"]
        if recorded is not MISSING and value_hash(recorded) == value_hash(approved):
            return recorded
        # The receipt recursively sorts keys. Materialize the approved value in that same order.
        return json.loads(encoded(approved), object_pairs_hook=pairs)
    if isinstance(base, dict) and isinstance(private, dict) and (isinstance(incoming, dict) or incoming is MISSING):
        incoming_missing = incoming is MISSING
        incoming = {} if incoming is MISSING else incoming
        result = {}
        for key in dict.fromkeys([*private, *incoming, *base]):
            child = pointer + "/" + key.replace("~", "~0").replace("/", "~1")
            recorded_child = recorded.get(key, MISSING) if isinstance(recorded, dict) else MISSING
            value = merge_value(base.get(key, MISSING), incoming.get(key, MISSING), private.get(key, MISSING),
                                resolutions, child, recorded=recorded_child)
            if value is not MISSING:
                result[key] = value
        return MISSING if incoming_missing and not result else result
    if base is MISSING and isinstance(incoming, dict) and isinstance(private, dict):
        return merge_value({}, incoming, private, resolutions, pointer, recorded=recorded)
    raise ContentConflict(pointer, expected)


def merge_bytes(base, incoming, private, resolutions, *, recorded_resolution_order=None):
    root_resolution = resolutions.get("")
    retention = isinstance(root_resolution, dict) and "RETAIN_UNCHANGED" in root_resolution
    if not retention:
        if private == base:
            return incoming
        if incoming == base or incoming == private:
            return private
    def parse(value):
        return MISSING if value is None else json.loads(value.decode("utf-8-sig"), object_pairs_hook=pairs)
    base_value, incoming_value, private_value = parse(base), parse(incoming), parse(private)
    result = merge_value(base_value, incoming_value, private_value, resolutions,
                         recorded=parse(recorded_resolution_order))
    if result is MISSING:
        return None
    result_hash = value_hash(result)
    for raw, value in ((private, private_value), (incoming, incoming_value)):
        if raw is not None and value_hash(value) == result_hash:
            return raw
    return (json.dumps(result, ensure_ascii=False, indent=2) + "\n").encode()


def verify_merge_bytes(base, incoming, private, resolutions, result, *, historical_checkpoint=False):
    # Reuse only a deterministic merge proof inside this process. All payload
    # descriptors, source bindings, manifests and admission checks still run.
    # Strong identities include every input, approval, result and replay mode;
    # no catalog bytes, decoded objects or persisted trust decisions are cached.
    key = None
    root_resolution = resolutions.get("")
    retention = isinstance(root_resolution, dict) and "RETAIN_UNCHANGED" in root_resolution
    if retention or (private != base and incoming != base and incoming != private):
        key = (*[None if data is None else digest(data) for data in (base, incoming, private, result)],
               digest(encoded(resolutions)), historical_checkpoint)
        if key in _verified_merge_proofs:
            return
    valid = merge_bytes(base, incoming, private, resolutions) == result
    if not valid and historical_checkpoint and result is not None and any(
            isinstance(resolution, dict) and resolution.get("ACTION") == "RESOLVED_VALUE"
            for resolution in resolutions.values()):
        # The old writer lost approved key order in the receipt. Only a matching resolved
        # value can recover that order from the hash-bound payload. The complete replay must
        # still reproduce the original bytes, including data outside those approved values.
        valid = merge_bytes(base, incoming, private, resolutions, recorded_resolution_order=result) == result
    if not valid:
        raise ValueError("Content result is not the guarded three-way reconciliation")
    if key is not None:
        if len(_verified_merge_proofs) >= 256:
            _verified_merge_proofs.clear()
        _verified_merge_proofs.add(key)


def changes(before, after):
    return [(path, "A" if path not in before else "D" if path not in after else "M")
            for path in sorted(before.keys() | after.keys()) if before.get(path) != after.get(path)]


def stash(bundle, name, data):
    if data is None:
        return None
    path = bundle / name
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return descriptor(bundle, path)


def load_optional(bundle, item):
    return None if item is None else load_descriptor(bundle, item).read_bytes()


def exporter_source_closure(root, public_sha, verify_working_tree=True):
    """The existing exporter project, its static links and tracked MSBuild inputs."""
    project = ET.fromstring(git(root, "show", public_sha + ":" + EXPORTER_PROJECT))
    if project.findall(".//ProjectReference") or project.findall(".//Import"):
        raise ValueError("Exporter source closure needs review after project/import changes")
    paths = set(git(root, "ls-tree", "-r", "--name-only", public_sha, "--", "Tools/RDBDataExtractor").decode().splitlines())
    for node in project.findall(".//Compile"):
        value = node.attrib.get("Include", "").replace("\\", "/")
        if not value or any(char in value for char in "*$?"):
            raise ValueError("Exporter source closure requires static compile links")
        path = (Path(root) / PurePosixPath(EXPORTER_PROJECT).parent / value).resolve(strict=True)
        if not path.is_relative_to(Path(root).resolve()):
            raise ValueError("Exporter source link escaped public product checkout")
        paths.add(path.relative_to(Path(root).resolve()).as_posix())
    for directory in ("", "Tools", "Tools/RDBDataExtractor"):
        for name in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "NuGet.Config", "nuget.config", "global.json"):
            candidate = (directory + "/" if directory else "") + name
            if git(root, "ls-tree", "--name-only", public_sha, "--", candidate).strip():
                paths.add(candidate)
    rows = []
    for path in sorted(paths):
        data = git(root, "show", public_sha + ":" + path)
        checked(root, path)
        if verify_working_tree and git(root, "hash-object", "--path=" + path, path).decode().strip() != blob(data):
            raise ValueError("Current exporter source differs from exact public master")
        rows.append(content_identity(data, path))
    untracked = git(root, "ls-files", "--others", "--exclude-standard", "--", "Tools/RDBDataExtractor").strip()
    if untracked:
        raise ValueError("Untracked exporter source is not authoritative")
    return rows


def inert_exporter_source_change(path, before, after):
    """Recognize only the reviewed guard opt-in and unused spawn-path declaration."""
    if path == "Directory.Build.targets":
        original, current = ET.fromstring(before), ET.fromstring(after)
        old = original.find("./Target[@Name='RequireGovernedWindowsProductBuild']")
        new = current.find("./Target[@Name='RequireGovernedWindowsProductBuild']")
        normalize = lambda value: " ".join(value.split())
        clause = ("And ('$(AORebirthGovernedRelease)' == 'true' Or '$(AO_REBIRTH_BUILD_CHILD)' != '' "
                  "Or '$(AO_REBIRTH_BUILD_TOKEN)' != '' Or '$(AO_REBIRTH_BUILD_STATE)' != '') ")
        if (old is None or new is None or "'$(AORebirthProductEntry)' == 'true'" not in old.get("Condition", "")
                or normalize(new.get("Condition", "")).count(clause) != 1
                or normalize(new.get("Condition", "")).replace(clause, "", 1) != normalize(old.get("Condition", ""))):
            raise ValueError("Exporter reuse cannot ignore changed MSBuild behavior")
        new.set("Condition", old.get("Condition"))
        for tree in (original, current):
            for node in tree.iter():
                if node.text is not None and not node.text.strip():
                    node.text = None
                if node.tail is not None and not node.tail.strip():
                    node.tail = None
        if ET.tostring(original) != ET.tostring(current):
            raise ValueError("Exporter reuse cannot ignore other MSBuild changes")
        return "PRODUCT_COMPILATION_GUARD_OPT_IN_ONLY"
    if path == "AORebirth/Libraries/Source/AORebirth.Core/GameData/GameDataPaths.cs":
        declaration = ('        /// <summary>Hash spawn points that are not loaded (ZoneEngine_New SpawnExclusionCatalog).</summary>\n'
                       '        public const string SpawnExclusionsFileName = "SpawnExclusions.json";\n\n')
        old, new = before.decode("utf-8"), after.decode("utf-8")
        if new.count(declaration) != 1 or "SpawnExclusionsFileName" in old or new.replace(declaration, "", 1) != old:
            raise ValueError("Exporter reuse cannot ignore changed shared code")
        return "UNUSED_SPAWN_PATH_CONSTANT_ONLY"
    raise ValueError("Exporter functional source or dependency changed: " + path)


def validate_exporter_source_qualification(original, qualification):
    if not isinstance(qualification, dict) or set(qualification) != {"CURRENT_SOURCE_CLOSURE", "INERT_CHANGES"}:
        raise ValueError("Exporter source qualification schema differs")
    current = qualification["CURRENT_SOURCE_CLOSURE"]
    validate_manifest(current)
    old, new = ({row["path"]: row for row in rows} for rows in (original, current))
    if set(old) != set(new):
        raise ValueError("Exporter source path set changed")
    changed = {path for path in old if old[path] != new[path]}
    records = qualification["INERT_CHANGES"]
    if not changed or not isinstance(records, list) or [row.get("PATH") for row in records] != sorted(changed):
        raise ValueError("Exporter source qualification omits or duplicates a change")
    for record in records:
        if set(record) != {"PATH", "BEFORE", "AFTER", "CLASSIFICATION"}:
            raise ValueError("Exporter inert change schema differs")
        path = record["PATH"]
        before, after = (base64.b64decode(record[key], validate=True) for key in ("BEFORE", "AFTER"))
        if content_identity(before, path) != old[path] or content_identity(after, path) != new[path]:
            raise ValueError("Exporter qualification source identity differs")
        if inert_exporter_source_change(path, before, after) != record["CLASSIFICATION"]:
            raise ValueError("Exporter inert change classification differs")


def qualify_exporter_sources(root, original_sha, current_sha, original, current):
    old, new = ({row["path"]: row for row in rows} for rows in (original, current))
    if set(old) != set(new):
        raise ValueError("Exporter source path set changed")
    changed = sorted(path for path in old if old[path] != new[path])
    if not changed:
        return None
    records = []
    for path in changed:
        before, after = (git(root, "show", sha + ":" + path) for sha in (original_sha, current_sha))
        classification = inert_exporter_source_change(path, before, after)
        if classification == "UNUSED_SPAWN_PATH_CONSTANT_ONLY":
            for other in new:
                if other != path:
                    source = git(root, "show", current_sha + ":" + other).decode("utf-8")
                    if (re.search(r"\bSpawnExclusionsFileName\b", source)
                            or re.search(r"\bGameDataPaths\b(?!\s*\.)", source)
                            or re.search(r"\bGet(?:Exported)?Types\s*\(", source)):
                        raise ValueError("New spawn constant is referenced or shared type reflection requires review")
        records.append({"PATH": path, "BEFORE": base64.b64encode(before).decode("ascii"),
                        "AFTER": base64.b64encode(after).decode("ascii"), "CLASSIFICATION": classification})
    value = {"CURRENT_SOURCE_CLOSURE": current, "INERT_CHANGES": records}
    validate_exporter_source_qualification(original, value)
    return value


def validate_generated_items_provenance(proof, public_sha):
    required = {"FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC", "EXPORTER_SOURCE_CLOSURE", "TOOL_BUILD",
                "RDB_INPUTS", "EXPORT", "OUTPUT", "VALIDATION", "LOCAL_RECEIPT_SHA256"}
    if (not isinstance(proof, dict) or not required <= set(proof) or set(proof) - required - {"QUALIFIED_REUSE"}
            or len(encoded(proof)) > 262144 or proof["FORMAT_VERSION"] != 1
            or not isinstance(proof["PUBLIC_MASTER_SHA"], str) or not re.fullmatch("[0-9a-f]{40}", proof["PUBLIC_MASTER_SHA"])
            or not re.fullmatch("[0-9a-f]{64}", proof["LOCAL_RECEIPT_SHA256"])):
        raise ValueError("Current exact-source generated items provenance required")
    reuse = proof.get("QUALIFIED_REUSE")
    original = {key: value for key, value in proof.items() if key != "QUALIFIED_REUSE"}
    if proof["PUBLIC_MASTER_SHA"] != public_sha:
        fields = {"REQUESTING_PUBLIC_MASTER_SHA", "EXPORTER_SOURCE_CLOSURE_SHA256", "ORIGINAL_PROVENANCE_SHA256"}
        if (not isinstance(reuse, dict) or not fields <= set(reuse) or set(reuse) - fields - {"SOURCE_QUALIFICATION"}
                or reuse["REQUESTING_PUBLIC_MASTER_SHA"] != public_sha
                or reuse["EXPORTER_SOURCE_CLOSURE_SHA256"] != digest(encoded(proof["EXPORTER_SOURCE_CLOSURE"]))
                or reuse["ORIGINAL_PROVENANCE_SHA256"] != digest(encoded(original))):
            raise ValueError("Generated items reuse lacks its requesting source and unchanged original provenance")
        if "SOURCE_QUALIFICATION" in reuse:
            validate_exporter_source_qualification(proof["EXPORTER_SOURCE_CLOSURE"], reuse["SOURCE_QUALIFICATION"])
    elif reuse is not None:
        raise ValueError("Generated items reuse must identify a different requesting source")
    source, build, inputs, export, output, validation = (proof[key] for key in
        ("EXPORTER_SOURCE_CLOSURE", "TOOL_BUILD", "RDB_INPUTS", "EXPORT", "OUTPUT", "VALIDATION"))
    validate_manifest(source)
    if EXPORTER_PROJECT not in {row["path"] for row in source}:
        raise ValueError("Exporter project/source closure is missing")
    if (set(build) != {"COMMAND", "STARTED_UTC", "FINISHED_UTC", "EXIT_CODE", "BINARIES"}
            or build["COMMAND"] != ["dotnet", *EXPORTER_BUILD_ARGS] or type(build["EXIT_CODE"]) is not int or build["EXIT_CODE"] != 0
            or set(export) != {"COMMAND", "STARTED_UTC", "FINISHED_UTC", "EXIT_CODE", "OUTPUT_ABSENT_BEFORE"}
            or export["COMMAND"] != [EXPORTER_OUTPUT + "/RDBDataExtractor.exe", "extract", "--ao-path", "<AO_CLIENT_ROOT>",
                "--gamedata-dir", "<STAGED_GAMEDATA_ROOT>", *EXPORTER_SKIP_ARGS]
            or type(export["EXIT_CODE"]) is not int or export["EXIT_CODE"] != 0 or export["OUTPUT_ABSENT_BEFORE"] is not True
            or not timestamp(build["STARTED_UTC"]) <= timestamp(build["FINISHED_UTC"]) <= timestamp(export["STARTED_UTC"])
                <= timestamp(export["FINISHED_UTC"]) <= timestamp(proof["CREATED_UTC"])):
        raise ValueError("Fresh successful current exporter build/extraction is required")
    validate_manifest(build["BINARIES"])
    binaries = {row["path"]: row for row in build["BINARIES"]}
    required_outputs = {EXPORTER_OUTPUT + "/" + name for name in ("RDBDataExtractor.exe", "RDBDataExtractor.dll", "AODB.dll",
                        "MsgPack.dll", "RDBDataExtractor.deps.json", "RDBDataExtractor.runtimeconfig.json", "FunctionSets.cfg")}
    if not required_outputs <= set(binaries) or any(not path.startswith(EXPORTER_OUTPUT + "/") for path in binaries):
        raise ValueError("Complete measured exporter outputs/dependencies required")
    if set(inputs) != {"INDEX", "SHARDS"} or not isinstance(inputs["SHARDS"], list):
        raise ValueError("Complete measured RDB index/shards required")
    names = []
    for index, row in enumerate([inputs["INDEX"], *inputs["SHARDS"]]):
        fields = {"path", "size", "BEFORE_STATE", "AFTER_STATE"} | ({"sha256"} if index == 0 else set())
        if (set(row) != fields or type(row["size"]) is not int or row["size"] <= 0
                or not isinstance(row["BEFORE_STATE"], list) or len(row["BEFORE_STATE"]) != 5
                or any(type(value) is not int for value in row["BEFORE_STATE"])
                or row["BEFORE_STATE"] != row["AFTER_STATE"] or row["BEFORE_STATE"][2] != row["size"]
                or (index == 0 and (row["path"] != "ResourceDatabase.idx" or not re.fullmatch("[0-9a-f]{64}", row["sha256"])))):
            raise ValueError("RDB input changed or lacks its measured identity")
        names.append(row["path"])
    expected_shards = ["ResourceDatabase.dat", *("ResourceDatabase.dat." + str(number).zfill(3) for number in range(1, len(names) - 1))]
    if len(names) < 2 or names[1:] != expected_shards:
        raise ValueError("Complete contiguous RDB shard set required")
    if set(output) != {"path", "size", "sha256", "blob"} or output["path"] != "items.dat" or output["size"] <= 0:
        raise ValueError("Generated output must be the one protected items.dat")
    validate_manifest([output])
    count, distinct = validation.get("DECODED_POPULATION"), validation.get("DISTINCT_IDS")
    validation_fields = {"CURRENT_ITEMS_DAT_READER", "ITEM_TEMPLATE_CATALOG", "EXPORTER_ASSEMBLY_SHA256", "ITEMS_DAT_SHA256", "ITEMS_DAT_SIZE",
        "HEADER", "SOURCE_POPULATION", "DECODED_POPULATION", "DISTINCT_IDS", "NAMED_TEMPLATES", "UNNAMED_IDS", "BOSS_MODIFIER_COUNT",
        "BOSS_MODIFIERS", "CURRENT_FIELDS", "AURA_OF_REVIVAL_212161"}
    if (set(validation) != validation_fields or validation.get("CURRENT_ITEMS_DAT_READER") != "PASS" or validation.get("ITEM_TEMPLATE_CATALOG") != "DEFERRED_TO_REAL_WINDOWS_STARTUP"
            or validation.get("ITEMS_DAT_SHA256") != output["sha256"] or validation.get("ITEMS_DAT_SIZE") != output["size"]
            or validation.get("EXPORTER_ASSEMBLY_SHA256") != binaries[EXPORTER_OUTPUT + "/RDBDataExtractor.dll"]["sha256"]
            or type(count) is not int or count <= 0 or type(distinct) is not int or not 0 < distinct <= count
            or validation.get("SOURCE_POPULATION", {}).get("expected") != count
            or set(validation["SOURCE_POPULATION"]) != {"itemRecords", "nanoRecords", "expected"}
            or validation["SOURCE_POPULATION"]["itemRecords"] + validation["SOURCE_POPULATION"]["nanoRecords"] != count
            or validation.get("HEADER", {}).get("templateCount") != count
            or validation.get("HEADER", {}).get("version") != "RDBDataExtractor"
            or type(validation.get("NAMED_TEMPLATES")) is not int or validation["NAMED_TEMPLATES"] <= 0
            or not isinstance(validation.get("UNNAMED_IDS"), list) or validation["NAMED_TEMPLATES"] + len(validation["UNNAMED_IDS"]) != count
            or type(validation.get("BOSS_MODIFIER_COUNT")) is not int or validation["BOSS_MODIFIER_COUNT"] <= 0
            or len(validation.get("BOSS_MODIFIERS", [])) != validation["BOSS_MODIFIER_COUNT"]
            or any(set(row) != {"id", "name"} or type(row["id"]) is not int or not row.get("name", "").lower().startswith("boss modifier item")
                   for row in validation["BOSS_MODIFIERS"])):
        raise ValueError("Current reader population/names/boss/generated output proof differs")
    fields = validation.get("CURRENT_FIELDS", {})
    if (set(fields) != {"fullRdb", "stats", "attack", "defend", "eventsOrActions", "shops", "shopLines", "rawFallback", "nanoFields",
            "positiveAmmoType", "positiveMaxEnergy", "positiveMultipleCount", "negativeOneTickFunctions", "periodicFunctions"}
            or fields.get("fullRdb") != count or any(type(value) is not int or value < 0 for value in fields.values())
            or any(set(row) != {"eventType", "functionType", "tickCount", "tickInterval"} for row in validation.get("AURA_OF_REVIVAL_212161", []))
            or not any(row.get("tickCount") == -1 and row.get("tickInterval", 0) > 0 for row in validation.get("AURA_OF_REVIVAL_212161", []))):
        raise ValueError("Current exporter/recent runtime fields were not validated")
    header = validation["HEADER"]
    if (set(header) != {"version", "packCount", "templateCount", "slices", "sliceStates"}
            or type(header["packCount"]) is not int or header["packCount"] <= 0
            or type(header["slices"]) is not int or header["slices"] <= 0 or len(header["sliceStates"]) != header["slices"]
            or any(set(row) != {"index", "compressedBytes", "uncompressedBytes"} or row["index"] != index
                   or row["compressedBytes"] <= 0 or row["uncompressedBytes"] <= 0 for index, row in enumerate(header["sliceStates"]))):
        raise ValueError("Current reader/header slice metadata differs")
    return output


def generated_items_receipt(root, profile, receipt_path, public_sha, *, source_root=None):
    root = Path(root).resolve(strict=True)
    path = Path(receipt_path)
    path = checked(root, path.relative_to(root).as_posix() if path.is_absolute() else path.as_posix())
    if git(root, "check-ignore", "--", str(path)).strip() == b"":
        raise ValueError("Generated items receipt must remain ignored/local")
    raw = path.read_bytes()
    receipt = read_json(path)
    fields = {"FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC", "EXPORTER_SOURCE_CLOSURE", "TOOL_BUILD", "RDB_INPUTS", "EXPORT", "OUTPUT", "VALIDATION"}
    if set(receipt) != fields:
        raise ValueError("Generated items receipt schema differs")
    staged_value = receipt["OUTPUT"]["STAGED_PATH"]
    staged_path = Path(staged_value)
    staged = checked(root, staged_path.relative_to(root).as_posix() if staged_path.is_absolute() else staged_path.as_posix())
    if (staged.name != "items.dat" or staged.is_relative_to(Path(profile["CANONICAL_GAMEDATA_ROOT"]).resolve())
            or git(root, "check-ignore", "--", str(staged)).strip() == b""):
        raise ValueError("Generated output must be a new ignored stage outside canonical GameData")
    before = file_state(staged)
    data = staged.read_bytes()
    if before != file_state(staged) or receipt["OUTPUT"] != {"STAGED_PATH": staged_value, **content_identity(data)}:
        raise ValueError("Staged generated items changed or has a different identity")
    proof = json.loads(encoded(receipt))
    proof["LOCAL_RECEIPT_SHA256"] = digest(raw)
    proof["OUTPUT"] = content_identity(data, "items.dat")
    inputs = proof["RDB_INPUTS"]
    database_root = Path(inputs.pop("ROOT")).resolve(strict=True)
    if [part.lower() for part in database_root.parts[-3:]] != ["cd_image", "data", "db"]:
        raise ValueError("Current exporter RDB root must be the installed client's cd_image/data/db")
    client_root = database_root.parents[2]
    input_names = {path.name for path in database_root.iterdir() if path.name == "ResourceDatabase.dat" or re.fullmatch(r"ResourceDatabase\.dat\.[0-9]{3}", path.name)}
    if input_names != {row["path"] for row in inputs["SHARDS"]}:
        raise ValueError("Current RDB shard path set differs from generation")
    for index, row in enumerate([inputs["INDEX"], *inputs["SHARDS"]]):
        source = checked(database_root, row["path"])
        if file_state(source) != row["AFTER_STATE"] or (index == 0 and digest(source.read_bytes()) != row["sha256"]):
            raise ValueError("Current RDB input changed since extraction")
    build_command = proof["TOOL_BUILD"]["COMMAND"]
    if not build_command or ntpath.basename(build_command[0]).lower() not in ("dotnet", "dotnet.exe"):
        raise ValueError("Current exporter build command differs")
    proof["TOOL_BUILD"]["COMMAND"] = ["dotnet", *build_command[1:]]
    export_command = proof["EXPORT"]["COMMAND"]
    actual_command = [str(root / EXPORTER_OUTPUT / "RDBDataExtractor.exe"), "extract", "--ao-path", str(client_root),
                      "--gamedata-dir", str(staged.parent), *EXPORTER_SKIP_ARGS]
    if len(export_command) != len(actual_command) or any(ntpath.normcase(ntpath.normpath(actual)) != ntpath.normcase(ntpath.normpath(expected))
            for actual, expected in zip(export_command, actual_command)):
        raise ValueError("Generated items extraction must use the existing items-only exporter command")
    proof["EXPORT"]["COMMAND"] = [EXPORTER_OUTPUT + "/RDBDataExtractor.exe", "extract", "--ao-path", "<AO_CLIENT_ROOT>",
                                 "--gamedata-dir", "<STAGED_GAMEDATA_ROOT>", *EXPORTER_SKIP_ARGS]
    validate_generated_items_provenance(proof, proof["PUBLIC_MASTER_SHA"])
    source_root = source_root or root
    original = exporter_source_closure(source_root, proof["PUBLIC_MASTER_SHA"], verify_working_tree=False)
    current = exporter_source_closure(source_root, public_sha)
    if proof["EXPORTER_SOURCE_CLOSURE"] != original:
        raise ValueError("Exporter source closure differs from original generation")
    qualification = qualify_exporter_sources(root, proof["PUBLIC_MASTER_SHA"], public_sha, original, current)
    output_rows, _ = inventory(checked(root, EXPORTER_OUTPUT))
    output_rows = [{**row, "path": EXPORTER_OUTPUT + "/" + row["path"]} for row in output_rows]
    if output_rows != proof["TOOL_BUILD"]["BINARIES"]:
        raise ValueError("Current exporter binaries/dependencies differ from measured generation")
    if proof["PUBLIC_MASTER_SHA"] != public_sha:
        proof["QUALIFIED_REUSE"] = {"REQUESTING_PUBLIC_MASTER_SHA": public_sha,
            "EXPORTER_SOURCE_CLOSURE_SHA256": digest(encoded(proof["EXPORTER_SOURCE_CLOSURE"])),
            "ORIGINAL_PROVENANCE_SHA256": digest(encoded(proof))}
        if qualification is not None:
            proof["QUALIFIED_REUSE"]["SOURCE_QUALIFICATION"] = qualification
    validate_generated_items_provenance(proof, public_sha)
    return proof, data, raw


def surface_cells(data):
    """Read the existing signed little-endian layout without tolerating trailing bytes."""
    if not isinstance(data, bytes) or len(data) < 4:
        raise ValueError("Surfaces.dat header is missing")
    count, = struct.unpack_from("<i", data)
    if count < 0 or count > (len(data) - 4) // 8:
        raise ValueError("Surfaces.dat entry count exceeds its byte bounds")
    offset, cells = 4, {}
    for _ in range(count):
        if len(data) - offset < 8:
            raise ValueError("Surfaces.dat entry header is truncated")
        cell, size = struct.unpack_from("<ii", data, offset)
        offset += 8
        if cell < 0 or cell in cells or size < 0 or size > len(data) - offset:
            raise ValueError("Surfaces.dat cell identity/length is invalid or duplicate")
        cells[cell] = data[offset:offset + size]
        offset += size
    if offset != len(data):
        raise ValueError("Surfaces.dat has trailing bytes")
    return cells


def surface_cell_index(cells):
    return [{"CELL_ID": cell, "size": len(payload), "sha256": digest(payload)}
            for cell, payload in sorted(cells.items())]


def validate_surface_cell_index(rows):
    if not isinstance(rows, list):
        raise ValueError("Measured Surfaces.dat cell index required")
    for row in rows:
        if (not isinstance(row, dict) or set(row) != {"CELL_ID", "size", "sha256"}
                or type(row["CELL_ID"]) is not int or not 0 <= row["CELL_ID"] <= 2147483647
                or type(row["size"]) is not int or not 0 <= row["size"] <= 2147483647
                or not re.fullmatch("[0-9a-f]{64}", row["sha256"])):
            raise ValueError("Measured Surfaces.dat cell identity differs")
    if [row["CELL_ID"] for row in rows] != sorted({row["CELL_ID"] for row in rows}):
        raise ValueError("Surfaces.dat cell index is duplicate or unordered")
    return {row["CELL_ID"]: row for row in rows}


def validate_generated_surfaces_provenance(proof, items, public_sha):
    fields = {"FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC", "GENERATED_ITEMS_PROVENANCE_SHA256",
              "LOCAL_RECEIPT_SHA256", "EXPORTS"}
    if (not isinstance(proof, dict) or set(proof) != fields or proof["FORMAT_VERSION"] != 1
            or not items or proof["PUBLIC_MASTER_SHA"] != items["PUBLIC_MASTER_SHA"]
            or proof["GENERATED_ITEMS_PROVENANCE_SHA256"] != digest(encoded(items))
            or not re.fullmatch("[0-9a-f]{64}", proof["LOCAL_RECEIPT_SHA256"])
            or not isinstance(proof["EXPORTS"], list) or not proof["EXPORTS"] or len(proof["EXPORTS"]) > 65535):
        raise ValueError("Current measured surfaces must bind the same fresh items exporter/input provenance")
    validate_generated_items_provenance(items, public_sha)
    if timestamp(items["CREATED_UTC"]) > timestamp(proof["CREATED_UTC"]):
        raise ValueError("Surfaces receipt predates its measured exporter/input proof")
    assembly = next(row["sha256"] for row in items["TOOL_BUILD"]["BINARIES"]
                    if row["path"] == EXPORTER_OUTPUT + "/RDBDataExtractor.dll")
    seen = set()
    for row in proof["EXPORTS"]:
        if set(row) != {"PATH", "SOURCE_RECORD", "EXPORT", "OUTPUT", "VALIDATION", "CELLS"}:
            raise ValueError("Bounded generated surfaces export schema differs")
        match = re.fullmatch(r"Playfields/([1-9][0-9]*)/Surfaces\.dat", row["PATH"])
        if not match or int(match[1]) > 65535 or row["PATH"] in seen:
            raise ValueError("Generated surfaces must identify unique decimal playfield paths")
        seen.add(row["PATH"])
        source, output, export, validation = (row[key] for key in ("SOURCE_RECORD", "OUTPUT", "EXPORT", "VALIDATION"))
        if (set(source) != {"TYPE", "ID", "size", "sha256"} or source["TYPE"] != 1000013
                or type(source["ID"]) is not int or source["ID"] != int(match[1]) << 16
                or type(source["size"]) is not int or source["size"] <= 0
                or not re.fullmatch("[0-9a-f]{64}", source["sha256"])):
            raise ValueError("SurfaceResource body identity differs from its exact playfield record")
        validate_manifest([output])
        cells = validate_surface_cell_index(row["CELLS"])
        if (output["path"] != row["PATH"] or 0 not in cells or cells[0]["size"] != source["size"]
                or cells[0]["sha256"] != source["sha256"]
                or output["size"] != 4 + sum(8 + cell["size"] for cell in cells.values())):
            raise ValueError("Generated surface cell zero differs from the measured header-stripped RDB body")
        expected_command = [EXPORTER_OUTPUT + "/RDBDataExtractor.exe", "extract", "--ao-path", "<AO_CLIENT_ROOT>",
            "--gamedata-dir", "<STAGED_GAMEDATA_ROOT>", "--output-dir", "<STAGED_GAMEDATA_ROOT>/Playfields",
            "--tilemap-id", match[1], "--overwrite", "--skip-items-dat", "--skip-monster-data", "--skip-dynel-collision", "--skip-text"]
        if (set(export) != {"COMMAND", "EXIT_CODE", "STARTED_UTC", "FINISHED_UTC"}
                or export["COMMAND"] != expected_command or type(export["EXIT_CODE"]) is not int or export["EXIT_CODE"] != 0
                or not timestamp(items["TOOL_BUILD"]["FINISHED_UTC"]) <= timestamp(export["STARTED_UTC"])
                    <= timestamp(export["FINISHED_UTC"]) <= timestamp(proof["CREATED_UTC"])):
            raise ValueError("Successful measured current playfield-only exporter invocation required")
        expected_validation = dict(CURRENT_PLAYFIELD_SURFACES_READER="PASS", READER_ASSEMBLY_SHA256=assembly,
            ENTRY_COUNT=len(cells), CELL0_COUNT=1, CELL0_SIZE=source["size"], CELL0_SHA256=source["sha256"],
            NONZERO_CELL_COUNT=len(cells) - 1, STRICT_LAYOUT_EOF=True, CANONICAL_NONZERO_CELLS_PRESERVED=True)
        if (validation != expected_validation
                or any(type(validation.get(key)) is not int for key in ("ENTRY_COUNT", "CELL0_COUNT", "CELL0_SIZE", "NONZERO_CELL_COUNT"))
                or validation.get("STRICT_LAYOUT_EOF") is not True or validation.get("CANONICAL_NONZERO_CELLS_PRESERVED") is not True):
            raise ValueError("Actual compiled surfaces reader/source-body/preservation measurements differ")
    return {row["PATH"]: row for row in proof["EXPORTS"]}


def generated_surfaces_receipt(root, profile, receipt_path, public_sha, items):
    root = Path(root).resolve(strict=True)
    path = Path(receipt_path)
    path = checked(root, path.relative_to(root).as_posix() if path.is_absolute() else path.as_posix())
    if git(root, "check-ignore", "--", str(path)).strip() == b"":
        raise ValueError("Generated surfaces receipt must remain ignored/local")
    raw, receipt = path.read_bytes(), read_json(path)
    if set(receipt) != {"FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC", "GENERATED_ITEMS_RECEIPT", "EXPORTS"}:
        raise ValueError("Generated surfaces local receipt schema differs")
    measured_items, _, _ = generated_items_receipt(root, profile, receipt["GENERATED_ITEMS_RECEIPT"], public_sha)
    if measured_items != items:
        raise ValueError("Surface export differs from the intake's actual exporter/source/RDB-input proof")
    item_path = Path(receipt["GENERATED_ITEMS_RECEIPT"])
    item_path = checked(root, item_path.relative_to(root).as_posix() if item_path.is_absolute() else item_path.as_posix())
    client_root = Path(read_json(item_path)["RDB_INPUTS"]["ROOT"]).resolve(strict=True).parents[2]
    proof = {key: receipt[key] for key in ("FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC")}
    proof.update(GENERATED_ITEMS_PROVENANCE_SHA256=digest(encoded(items)), LOCAL_RECEIPT_SHA256=digest(raw), EXPORTS=[])
    outputs = {}
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"]).resolve(strict=True)
    for row in receipt["EXPORTS"]:
        if set(row) != {"PATH", "STAGED_PATH", "SOURCE_RECORD", "EXPORT", "OUTPUT", "VALIDATION"}:
            raise ValueError("Generated surfaces staged export schema differs")
        match = re.fullmatch(r"Playfields/([1-9][0-9]*)/Surfaces\.dat", row["PATH"])
        if not match or row["PATH"] in outputs:
            raise ValueError("Only unique playfield Surfaces.dat outputs may be adopted")
        staged = Path(row["STAGED_PATH"])
        staged = checked(root, staged.relative_to(root).as_posix() if staged.is_absolute() else staged.as_posix())
        if (staged.is_relative_to(canonical) or git(root, "check-ignore", "--", str(staged)).strip() == b""
                or staged.parts[-3:] != ("Playfields", match[1], "Surfaces.dat")):
            raise ValueError("Surface output must be a rooted ignored stage outside canonical data")
        before = file_state(staged)
        data = staged.read_bytes()
        if file_state(staged) != before or row["OUTPUT"] != content_identity(data):
            raise ValueError("Staged surfaces changed or differ from the measured export")
        stage_root = staged.parents[2]
        expected_command = [str(root / EXPORTER_OUTPUT / "RDBDataExtractor.exe"), "extract", "--ao-path", str(client_root),
            "--gamedata-dir", str(stage_root), "--output-dir", str(stage_root / "Playfields"), "--tilemap-id", match[1],
            "--overwrite", "--skip-items-dat", "--skip-monster-data", "--skip-dynel-collision", "--skip-text"]
        actual = row["EXPORT"]["COMMAND"]
        if len(actual) != len(expected_command) or any(ntpath.normcase(ntpath.normpath(a)) != ntpath.normcase(ntpath.normpath(b))
                                                     for a, b in zip(actual, expected_command)):
            raise ValueError("Surface command differs from the existing per-playfield exporter")
        normalized = [EXPORTER_OUTPUT + "/RDBDataExtractor.exe", "extract", "--ao-path", "<AO_CLIENT_ROOT>",
            "--gamedata-dir", "<STAGED_GAMEDATA_ROOT>", "--output-dir", "<STAGED_GAMEDATA_ROOT>/Playfields", *actual[8:]]
        proof["EXPORTS"].append({key: row[key] for key in ("PATH", "SOURCE_RECORD", "VALIDATION")} | {
            "OUTPUT": content_identity(data, row["PATH"]), "EXPORT": {**row["EXPORT"], "COMMAND": normalized},
            "CELLS": surface_cell_index(surface_cells(data))})
        outputs[row["PATH"]] = data
    proof["EXPORTS"].sort(key=lambda row: row["PATH"])
    validate_generated_surfaces_provenance(proof, items, public_sha)
    return proof, outputs, raw


def validate_generated_surfaces_adoptions(bundle, value, actual, portable=False):
    proof, adoptions = value.get("GENERATED_SURFACES_PROVENANCE"), value.get("GENERATED_SURFACES_ADOPTIONS", [])
    if not proof:
        if adoptions or value.get("GENERATED_SURFACES_LOCAL_RECEIPT"):
            raise ValueError("Surface adoption lacks measured generation provenance")
        return
    outputs = validate_generated_surfaces_provenance(proof, value.get("GENERATED_ITEMS_PROVENANCE"), value["PUBLIC_MASTER_SHA"])
    if not portable:
        receipt = value.get("GENERATED_SURFACES_LOCAL_RECEIPT")
        if not receipt or digest(load_descriptor(bundle, receipt).read_bytes()) != proof["LOCAL_RECEIPT_SHA256"]:
            raise ValueError("Local surface replay lost its original measured receipt")
    seen = set()
    for row in adoptions:
        if set(row) != {"PATH", "CANONICAL_BEFORE", "CANONICAL_AFTER", "BEFORE_CELLS"}:
            raise ValueError("Surface before/after adoption schema differs")
        path = row["PATH"]
        if path not in outputs or path in seen:
            raise ValueError("Unexpected or duplicate surface adoption")
        seen.add(path)
        before = row["CANONICAL_BEFORE"] if portable else content_identity(load_optional(bundle, row["CANONICAL_BEFORE"]), path)
        after = row["CANONICAL_AFTER"] if portable else content_identity(load_optional(bundle, row["CANONICAL_AFTER"]), path)
        before_cells = validate_surface_cell_index(row["BEFORE_CELLS"])
        after_cells = validate_surface_cell_index(outputs[path]["CELLS"])
        if (before != actual.get(path) or after != outputs[path]["OUTPUT"] or before == after
                or 0 in before_cells or {cell: item for cell, item in after_cells.items() if cell != 0} != before_cells
                or before is None and bool(before_cells)
                or before is not None and before["size"] != 4 + sum(8 + cell["size"] for cell in before_cells.values())):
            raise ValueError("Surface adoption must add only missing cell zero while preserving every private cell")
        if not portable:
            old_bytes, new_bytes = load_optional(bundle, row["CANONICAL_BEFORE"]), load_optional(bundle, row["CANONICAL_AFTER"])
            old_cells = surface_cells(old_bytes) if old_bytes is not None else {}
            new_cells = surface_cells(new_bytes)
            if (surface_cell_index(old_cells) != row["BEFORE_CELLS"] or surface_cell_index(new_cells) != outputs[path]["CELLS"]
                    or any(new_cells.get(cell) != payload for cell, payload in old_cells.items())):
                raise ValueError("Surface adoption changed a private cell's actual payload")
        actual[path] = after
    if any(actual.get(path) != row["OUTPUT"] for path, row in outputs.items()):
        raise ValueError("Canonical surfaces differ from their measured generated outputs")


def required_catalogs(value, *, allow_source_contract=False):
    if not isinstance(value, list):
        raise ValueError("Explicit required-current catalog mapping required")
    seen = set()
    for row in value:
        if allow_source_contract and row == STEALTH_MULTIPLIER_RESTORATION:
            if STEALTH_MULTIPLIERS in seen:
                raise ValueError("Required-current catalog mapping is invalid/duplicate")
            seen.add(STEALTH_MULTIPLIERS)
            continue
        fields = {"AUTHORITY", "PATH", "APPROVAL"}
        if (not isinstance(row, dict) or not fields <= set(row) or set(row) - fields - {"ENTRIES"}
                or row["AUTHORITY"] not in ("PUBLIC_PRODUCT_DATA", "PRIVATE_CONTENT_UPSTREAM")
                or not isinstance(row["PATH"], str) or not isinstance(row["APPROVAL"], str)
                or not row["APPROVAL"].strip() or row["PATH"] in seen):
            raise ValueError("Required-current catalog mapping is invalid/duplicate")
        relative(row["PATH"])
        if "ENTRIES" in row:
            entries = row["ENTRIES"]
            if (row["AUTHORITY"] != "PUBLIC_PRODUCT_DATA" or row["PATH"] != "ItemTemplates.json"
                    or not isinstance(entries, list) or not entries
                    or any(not isinstance(key, str) or not re.fullmatch("[A-Za-z0-9]+", key) for key in entries)
                    or len(set(entries)) != len(entries)):
                raise ValueError("Selective restoration requires explicit unique public ItemTemplates keys")
        seen.add(row["PATH"])
    return value


def restore_catalog_entries(incoming, private, entries):
    source = json.loads(incoming.decode("utf-8-sig"), object_pairs_hook=pairs)
    before = {} if private is None else json.loads(private.decode("utf-8-sig"), object_pairs_hook=pairs)
    if not isinstance(source, dict) or not isinstance(before, dict) or any(key not in source for key in entries):
        raise ValueError("Required ItemTemplates entries lack a current source or object catalog")
    restored = [key for key in entries if key not in before]
    after = {**before, **{key: source[key] for key in restored}}
    proof = {"VALUES": {key: {"SOURCE_SHA256": value_hash(source[key]),
                             "BEFORE_SHA256": value_hash(before.get(key, MISSING)),
                             "AFTER_SHA256": value_hash(after[key])} for key in entries},
             "BEFORE_ENTRY_COUNT": len(before), "AFTER_ENTRY_COUNT": len(after),
             "PRESERVED_BEFORE_SHA256": value_hash(before),
             "PRESERVED_AFTER_SHA256": value_hash({key: item for key, item in after.items() if key not in restored})}
    result = private if not restored else (json.dumps(after, ensure_ascii=False, indent=2) + "\n").encode()
    return result, proof


def validate_catalog_entry_proof(proof, entries, before, after):
    fields = {"VALUES", "BEFORE_ENTRY_COUNT", "AFTER_ENTRY_COUNT", "PRESERVED_BEFORE_SHA256", "PRESERVED_AFTER_SHA256"}
    if (not isinstance(proof, dict) or set(proof) != fields or not isinstance(proof["VALUES"], dict)
            or set(proof["VALUES"]) != set(entries)
            or any(type(proof[key]) is not int or proof[key] < 0 for key in ("BEFORE_ENTRY_COUNT", "AFTER_ENTRY_COUNT"))
            or any(not isinstance(proof[key], str) or not re.fullmatch("[0-9a-f]{64}", proof[key])
                   for key in ("PRESERVED_BEFORE_SHA256", "PRESERVED_AFTER_SHA256"))
            or proof["PRESERVED_BEFORE_SHA256"] != proof["PRESERVED_AFTER_SHA256"]):
        raise ValueError("Selective catalog preservation measurement differs")
    restored = 0
    for item in proof["VALUES"].values():
        if (not isinstance(item, dict) or set(item) != {"SOURCE_SHA256", "BEFORE_SHA256", "AFTER_SHA256"}
                or any(not isinstance(item[key], str) or not re.fullmatch("[0-9a-f]{64}", item[key])
                       for key in ("SOURCE_SHA256", "AFTER_SHA256"))
                or (item["BEFORE_SHA256"] != "MISSING" and (not isinstance(item["BEFORE_SHA256"], str)
                    or not re.fullmatch("[0-9a-f]{64}", item["BEFORE_SHA256"])))):
            raise ValueError("Selective catalog entry identities differ")
        missing = item["BEFORE_SHA256"] == "MISSING"
        restored += missing
        if item["AFTER_SHA256"] != item["SOURCE_SHA256" if missing else "BEFORE_SHA256"]:
            raise ValueError("Selective catalog restoration replaces a present private entry")
    if (proof["BEFORE_ENTRY_COUNT"] < len(entries) - restored
            or proof["AFTER_ENTRY_COUNT"] != proof["BEFORE_ENTRY_COUNT"] + restored
            or (before is None and (proof["BEFORE_ENTRY_COUNT"] != 0 or restored != len(entries)
                or proof["PRESERVED_BEFORE_SHA256"] != value_hash({})))
            or (after == before) != (restored == 0)):
        raise ValueError("Selective catalog entry counts or unchanged identities differ")


def is_private_spawn_catalog(path):
    return bool(re.fullmatch(r"Playfields/[1-9][0-9]*/Spawns\.json", path))


def validate_private_catalog_paths(rows):
    if not isinstance(rows, list) or any(not isinstance(row, dict) or not isinstance(row.get("PATH"), str) for row in rows):
        raise ValueError("Private catalog adoption mappings are invalid")
    paths = {row["PATH"] for row in rows}
    if (len(paths) != len(rows) or any(path not in PRIVATE_CHEST_CATALOGS | INDEPENDENT_PRIVATE_CATALOGS
                                     and not is_private_spawn_catalog(path) for path in paths)
            or paths & PRIVATE_CHEST_CATALOGS not in (set(), PRIVATE_CHEST_CATALOGS)):
        raise ValueError("Private catalog adoption requires complete chest policies or independent QuestRewards.json/ObjectStateMachines.json/playfield Spawns.json")


def validate_spawn_catalog_adoption(path, existing, content):
    # Check the loader envelope and add-only preservation; the existing runtime loader
    # remains authoritative for the meaning of individual placement fields.
    def envelope(value):
        if isinstance(value, dict):
            if len({key.casefold() for key in value}) != len(value):
                raise ValueError("Spawn adoption fields cannot differ only by case")
            for item in value.values():
                envelope(item)
        elif isinstance(value, list):
            for item in value:
                envelope(item)

    def preserved(before, after):
        if isinstance(before, dict):
            return isinstance(after, dict) and all(key in after and preserved(item, after[key])
                                                   for key, item in before.items())
        if isinstance(before, list):
            return (isinstance(after, list) and len(before) == len(after)
                    and all(preserved(old, new) for old, new in zip(before, after)))
        return type(before) is type(after) and value_hash(before) == value_hash(after)

    for value in (existing, content):
        envelope(value)
        fields = {key.casefold(): item for key, item in value.items()} if isinstance(value, dict) else {}
        if (type(fields.get("schemaversion")) is not int or fields["schemaversion"] != 1
                or type(fields.get("playfieldid", 0)) is not int
                or fields.get("playfieldid", 0) not in (0, int(PurePosixPath(path).parts[1]))
                or not isinstance(fields.get("spawns"), list) or not fields["spawns"]
                or any(not isinstance(row, dict) or not row for row in fields["spawns"])):
            raise ValueError("Spawn adoption requires existing and approved nonempty schema-1 playfield spawns")
    if not preserved(existing, content):
        raise ValueError("Spawn adoption may only add dictionary fields; every existing field and ordered list must be preserved")


def validate_object_state_machine_adoption(content):
    # Validate the adoption envelope and explicit policy classifications. The existing runtime
    # loader remains authoritative for entry-spell semantics during governed startup.
    def fields(value, allowed):
        if not isinstance(value, dict) or any(not isinstance(key, str) for key in value):
            raise ValueError("Object state-machine rows must be objects")
        result = {key.casefold(): item for key, item in value.items()}
        if len(result) != len(value) or set(result) - set(allowed.split()):
            raise ValueError("Object state-machine fields are unknown or duplicated")
        return result

    def integer(value):
        return type(value) is int and -(2 ** 31) <= value < 2 ** 31

    def classification(value):
        return isinstance(value, str) and bool(value.strip())

    catalog = fields(content, "schemaversion machines signalpolicies")
    if (type(catalog.get("schemaversion")) is not int or catalog["schemaversion"] != 1
            or not isinstance(catalog.get("machines"), list) or not catalog["machines"]
            or not isinstance(catalog.get("signalpolicies"), list)):
        raise ValueError("Private object state machines require schema 1 and nonempty machines")
    machine_ids = set()
    for raw in catalog["machines"]:
        machine = fields(raw, "id initialstate initialstatecompatibility serializequeuedsignals states")
        identity, initial = machine.get("id"), machine.get("initialstate", 0)
        if (not integer(identity) or identity <= 0 or identity in machine_ids or not integer(initial)
                or not classification(machine.get("initialstatecompatibility"))
                or type(machine.get("serializequeuedsignals", False)) is not bool
                or not isinstance(machine.get("states"), list) or not machine["states"]):
            raise ValueError("Private object state machines require unique ids, nonempty states and explicit initial-state classification")
        machine_ids.add(identity)
        state_ids, targets = set(), []
        for raw_state in machine["states"]:
            state = fields(raw_state, "id entryspells signaltimers transitions")
            state_id = state.get("id", 0)
            if (not integer(state_id) or state_id < 0 or state_id in state_ids
                    or any(not isinstance(state.get(key), list) for key in ("entryspells", "signaltimers", "transitions"))):
                raise ValueError("Private object states require unique nonnegative ids and action/transition lists")
            state_ids.add(state_id)
            for raw_transition in state["transitions"]:
                transition = fields(raw_transition, "targetstate criteria")
                target = transition.get("targetstate", 0)
                if not integer(target) or not isinstance(transition.get("criteria"), list):
                    raise ValueError("Private object transitions require a state id and criteria list")
                targets.append(target)
        if initial not in state_ids or any(target not in state_ids for target in targets):
            raise ValueError("Private object state-machine initial/transition state is missing")
    masks = set()
    for raw in catalog["signalpolicies"]:
        policy = fields(raw, "signalmask dooroperations useenabled compatibility")
        mask, operations, enabled = policy.get("signalmask"), policy.get("dooroperations"), policy.get("useenabled")
        if (not integer(mask) or mask == 0 or mask in masks or not isinstance(operations, list)
                or any(not isinstance(operation, str) or operation.casefold() not in ("unlock", "open", "close", "lock") for operation in operations)
                or (enabled is not None and type(enabled) is not bool) or (not operations and enabled is None)
                or not classification(policy.get("compatibility"))):
            raise ValueError("Private object signal policies require unique masks, valid operations and explicit compatibility classification")
        masks.add(mask)


def validate_private_catalog_adoptions(bundle, value, actual, portable=False):
    rows = value.get("PRIVATE_CATALOG_ADOPTIONS", [])
    validate_private_catalog_paths(rows)
    seen = set()
    for row in rows:
        if set(row) != {"PATH", "SHA256", "APPROVAL", "APPROVAL_INSTRUCTION", "CANONICAL_BEFORE", "CANONICAL_AFTER"}:
            raise ValueError("Private catalog adoption schema differs")
        path, approval = row["PATH"], row["APPROVAL"]
        spawn_catalog = is_private_spawn_catalog(path)
        if (path in seen or path in value["PROTECTED_GENERATED_FILES"] or not re.fullmatch("[0-9a-f]{64}", row["SHA256"])
                or not isinstance(approval, dict) or set(approval) != {"BY", "INSTRUCTION_SHA256", "TEXT"}
                or approval["BY"] != "Mike" or not re.fullmatch("[0-9a-f]{64}", approval["INSTRUCTION_SHA256"])
                or not isinstance(approval["TEXT"], str) or not 0 < len(approval["TEXT"]) <= 4096
                or (path if spawn_catalog else PurePosixPath(path).name) not in approval["TEXT"]):
            raise ValueError("Private catalog adoption lacks exact hash-bound user approval")
        seen.add(path)
        instruction = row["APPROVAL_INSTRUCTION"] if portable else content_identity(load_optional(bundle, row["APPROVAL_INSTRUCTION"]))
        if instruction is None or set(instruction) != {"size", "sha256", "blob"}:
            raise ValueError("Private catalog approval instruction identity is missing")
        validate_manifest([{"path": "approval.txt", **instruction}])
        if instruction["sha256"] != approval["INSTRUCTION_SHA256"] or instruction["size"] <= 0:
            raise ValueError("Private catalog approval instruction hash differs")
        if not portable and approval["TEXT"].replace("\r\n", "\n") not in load_optional(bundle, row["APPROVAL_INSTRUCTION"]).decode("utf-8-sig").replace("\r\n", "\n"):
            raise ValueError("Private catalog approval is not the actual user instruction")
        before = row["CANONICAL_BEFORE"] if portable else content_identity(load_optional(bundle, row["CANONICAL_BEFORE"]), path)
        after = row["CANONICAL_AFTER"] if portable else content_identity(load_optional(bundle, row["CANONICAL_AFTER"]), path)
        if before != actual.get(path) or after is None:
            raise ValueError("Private catalog adoption does not bind its complete before/after state")
        validate_manifest([after])
        if after["path"] != path or after["sha256"] != row["SHA256"] or after["size"] <= 0:
            raise ValueError("Private catalog result differs from approved staged bytes")
        if spawn_catalog and before is None:
            raise ValueError("Spawn field adoption requires an existing private spawn catalog")
        if before is not None and before != after and not spawn_catalog:
            source = value["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"]["AFTER"].get(path)
            if source != {key: before[key] for key in ("size", "blob")}:
                raise ValueError("Private catalog adoption would overwrite unexplained private content")
            if not portable:
                placeholder = read_json(load_descriptor(bundle, row["CANONICAL_BEFORE"]))
                if path != "QuestRewards.json" and (not isinstance(placeholder, dict) or placeholder.get("Entries") != []):
                    raise ValueError("Only an empty public placeholder may be replaced by private adoption")
        if not portable:
            content = read_json(load_descriptor(bundle, row["CANONICAL_AFTER"]))
            if path == "ObjectStateMachines.json":
                validate_object_state_machine_adoption(content)
            elif spawn_catalog:
                validate_spawn_catalog_adoption(path, read_json(load_descriptor(bundle, row["CANONICAL_BEFORE"])), content)
            elif path == "QuestRewards.json":
                if (not isinstance(content, dict) or not content
                        or any(not isinstance(table, dict) or not isinstance(table.get("Entries"), list)
                               or not table["Entries"] for table in content.values())):
                    raise ValueError("Private quest rewards must contain nonempty reward tables")
                if before is not None:
                    existing = read_json(load_descriptor(bundle, row["CANONICAL_BEFORE"]))
                    if (not isinstance(existing, dict)
                            or any(value_hash(content.get(key, MISSING)) != value_hash(table)
                                   for key, table in existing.items())):
                        raise ValueError("Private quest reward adoption must preserve every existing reward table")
            elif not isinstance(content, dict) or not isinstance(content.get("Entries"), list) or not content["Entries"]:
                raise ValueError("Private policy adoption cannot install an empty public placeholder")
        actual[path] = after


def validate_runtime_exclusions(bundle, value, actual, portable=False, *, historical_checkpoint=False, selected_patch=False):
    def admitted(path):
        if runtime_content_path(path):
            return True
        if (not selected_patch and (portable or not historical_checkpoint)) or path not in RETIRED_MISSION_PACKET_CATALOGS:
            return False
        # A linked prior checkpoint can contain the exact files its public source still supplied.
        published = value["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"]["AFTER"].get(path)
        row = actual.get(path)
        return row is not None and published == {"blob": row["blob"], "size": row["size"]}

    # Older receipts predate general runtime admission, but the retired catalogs still need source proof.
    if "RUNTIME_EXCLUSIONS" not in value:
        if any(not admitted(path) for path in RETIRED_MISSION_PACKET_CATALOGS.intersection(actual)):
            raise ValueError("Canonical runtime admission is incomplete")
        return
    rows = value["RUNTIME_EXCLUSIONS"]
    if not isinstance(rows, list):
        raise ValueError("Runtime exclusions must be a complete ordered list")
    before = {row["path"]: row for row in read_json(load_descriptor(bundle, value["BEFORE_MANIFEST"]))}
    seen = []
    for row in rows:
        if not isinstance(row, dict) or set(row) != {"PATH", "CANONICAL_BEFORE", "EXCLUDED_CONTENT", "REASON"}:
            raise ValueError("Runtime exclusion schema differs")
        path = row["PATH"]
        relative(path)
        # An applied checkpoint records its own exclusion; current admission still applies
        # to every new plan and its portable summary.
        if (admitted(path) and not historical_checkpoint) or path in seen or row["REASON"] != "DENIED_ADMISSION":
            raise ValueError("Runtime exclusion does not identify a denied path")
        seen.append(path)
        identities = {}
        for field in ("CANONICAL_BEFORE", "EXCLUDED_CONTENT"):
            identity = row[field] if portable else content_identity(load_optional(bundle, row[field]), path)
            if identity is not None:
                validate_manifest([identity])
                if identity["path"] != path:
                    raise ValueError("Runtime exclusion identity names another path")
            identities[field] = identity
        if (identities["CANONICAL_BEFORE"] != before.get(path)
                or identities["EXCLUDED_CONTENT"] is None
                or identities["EXCLUDED_CONTENT"] != actual.get(path)):
            raise ValueError("Runtime exclusion does not preserve complete before/projected identities")
        actual.pop(path)
    if seen != sorted(seen) or any(not admitted(path) for path in actual):
        raise ValueError("Canonical runtime admission is incomplete")


def validate_supplemental_content(bundle, value, actual, portable=False, *, historical_checkpoint=False, selected_patch=False):
    """Replay restorations, private policies, generated items and runtime exclusions."""
    catalogs = required_catalogs(value.get("REQUIRED_CURRENT_CATALOGS", []), allow_source_contract=True)
    expected, seen = {}, set()
    for mapping in catalogs:
        path = mapping["PATH"]
        source = value["SOURCE_SNAPSHOTS"][mapping["AUTHORITY"]]["AFTER"].get(path)
        if source is None or path in value["PROTECTED_GENERATED_FILES"]:
            raise ValueError("Required catalog has no current source identity or is protected")
        if "ENTRIES" in mapping or path not in actual:
            expected[path] = mapping
    for restoration in value.get("CATALOG_RESTORATIONS", []):
        if not isinstance(restoration, dict) or not isinstance(restoration.get("PATH"), str):
            raise ValueError("Required-current catalog restoration schema differs")
        path = restoration["PATH"]
        mapping = expected.get(path)
        if mapping is None or path in seen:
            raise ValueError("Catalog restoration is unapproved or duplicated")
        fields = set(mapping) | {"CANONICAL_BEFORE", "CANONICAL_AFTER"}
        if "ENTRIES" in mapping:
            fields |= {"UPSTREAM_CURRENT", "ENTRY_PROOF"}
        if set(restoration) != fields or {key: restoration[key] for key in mapping} != mapping:
            raise ValueError("Catalog restoration is unapproved or would overwrite existing content")
        seen.add(path)
        before_data = None if portable else load_optional(bundle, restoration["CANONICAL_BEFORE"])
        after_data = None if portable else load_optional(bundle, restoration["CANONICAL_AFTER"])
        before = restoration["CANONICAL_BEFORE"] if portable else content_identity(before_data, path)
        result = restoration["CANONICAL_AFTER"] if portable else content_identity(after_data, path)
        if result is None:
            raise ValueError("Required-current catalog restoration is empty")
        validate_manifest([result])
        source = value["SOURCE_SNAPSHOTS"][restoration["AUTHORITY"]]["AFTER"][path]
        if result["path"] != path or before != actual.get(path):
            raise ValueError("Catalog restoration does not bind the current canonical identity")
        if "ENTRIES" in mapping:
            source_data = None if portable else load_optional(bundle, restoration["UPSTREAM_CURRENT"])
            identity = restoration["UPSTREAM_CURRENT"] if portable else content_identity(source_data)
            if (not isinstance(identity, dict) or set(identity) != {"size", "sha256", "blob"}
                    or {key: identity[key] for key in ("size", "blob")} != source):
                raise ValueError("Selective catalog entries differ from the current source snapshot")
            validate_manifest([{"path": path, **identity}])
            if not portable:
                replayed, proof = restore_catalog_entries(source_data, before_data, mapping["ENTRIES"])
                if replayed != after_data or proof != restoration["ENTRY_PROOF"]:
                    raise ValueError("Selective catalog result is not the measured add-only replay")
            validate_catalog_entry_proof(restoration["ENTRY_PROOF"], mapping["ENTRIES"], before, result)
        elif before is not None or {key: result[key] for key in ("size", "blob")} != source:
            raise ValueError("Catalog restoration differs from exact current source bytes")
        actual[path] = result
    if seen != set(expected):
        raise ValueError("Required-current catalog restorations are incomplete")
    validate_private_catalog_adoptions(bundle, value, actual, portable)
    validate_generated_surfaces_adoptions(bundle, value, actual, portable)
    proof, adoption = value.get("GENERATED_ITEMS_PROVENANCE"), value.get("GENERATED_ITEMS_ADOPTION")
    if not proof:
        if adoption or value.get("GENERATED_ITEMS_LOCAL_RECEIPT"):
            raise ValueError("Generated adoption lacks measured provenance")
        validate_runtime_exclusions(bundle, value, actual, portable, historical_checkpoint=historical_checkpoint,
                                    selected_patch=selected_patch)
        return
    output = validate_generated_items_provenance(proof, value["PUBLIC_MASTER_SHA"])
    if "items.dat" not in value["PROTECTED_GENERATED_FILES"]:
        raise ValueError("Generated adoption must retain protected items.dat ownership")
    if not portable:
        local_receipt = value.get("GENERATED_ITEMS_LOCAL_RECEIPT")
        if local_receipt:
            path = load_descriptor(bundle, local_receipt)
            raw = read_json(path)
            if (digest(path.read_bytes()) != proof["LOCAL_RECEIPT_SHA256"]
                    or any(raw.get(key) != proof[key] for key in ("FORMAT_VERSION", "PUBLIC_MASTER_SHA", "CREATED_UTC", "EXPORTER_SOURCE_CLOSURE", "VALIDATION"))
                    or {key: raw["OUTPUT"][key] for key in ("size", "sha256", "blob")} != {key: output[key] for key in ("size", "sha256", "blob")}):
                raise ValueError("Local generated receipt/projection identity differs")
        else:
            prior = value.get("PRIOR_LOCAL_RECONCILIATION")
            inherited = (read_json(load_descriptor(bundle, value["SCOPED_DATA_ONLY"]["BASELINE_RECONCILIATION"]))
                         if "SCOPED_DATA_ONLY" in value else
                         read_json(load_descriptor(Path(prior["STATE_ROOT"]), prior["RECONCILIATION"])) if prior else {})
            if inherited.get("GENERATED_ITEMS_PROVENANCE") != proof:
                raise ValueError("Generated provenance lacks the validated applied local receipt")
    if adoption:
        if set(adoption) != {"CANONICAL_BEFORE", "CANONICAL_AFTER"}:
            raise ValueError("Generated items adoption schema differs")
        before = adoption["CANONICAL_BEFORE"] if portable else content_identity(load_optional(bundle, adoption["CANONICAL_BEFORE"]), "items.dat")
        after = adoption["CANONICAL_AFTER"] if portable else content_identity(load_optional(bundle, adoption["CANONICAL_AFTER"]), "items.dat")
        if before != actual.get("items.dat") or after != output:
            raise ValueError("Generated items adoption does not bind complete before/after identities")
        actual["items.dat"] = after
    if actual.get("items.dat") != output:
        raise ValueError("Canonical items.dat differs from current generated provenance")
    validate_runtime_exclusions(bundle, value, actual, portable, historical_checkpoint=historical_checkpoint,
                                selected_patch=selected_patch)


def ignored_content_evidence(root, selected):
    path = Path(selected)
    path = checked(root, path.relative_to(root).as_posix() if path.is_absolute() else path.as_posix())
    if not path.is_file() or not git(root, "check-ignore", "--", str(path)).strip():
        raise ValueError("Already-present content evidence must remain ignored in the owning checkout")
    return path


def plan_already_present_content(root, bundle, request, checkpoint_rows, measured_rows):
    request = read_json(ignored_content_evidence(root, request))
    if (set(request) != {"FORMAT_VERSION", "APPROVAL", "FILES"} or request["FORMAT_VERSION"] != 1
            or not isinstance(request["FILES"], list) or not request["FILES"]):
        raise ValueError("Already-present content approval schema differs")
    approval = request["APPROVAL"]
    if set(approval) != {"BY", "INSTRUCTION_SHA256", "INSTRUCTION_PATH", "TEXT"}:
        raise ValueError("Already-present content needs the actual hash-bound owner instruction")
    checkpoint = {row["path"]: row for row in checkpoint_rows}
    files = []
    for item in request["FILES"]:
        if set(item) != {"PATH", "SHA256"} or item["PATH"] not in checkpoint:
            raise ValueError("Already-present content must modify an existing applied checkpoint path")
        files.append({**item, "CHECKPOINT_ROW": checkpoint[item["PATH"]]})
    measured = {row["path"]: row for row in measured_rows}
    expected = sorted((row["PATH"], "M") for row in files)
    if (changes(checkpoint, measured) != expected
            or any(measured[row["PATH"]]["sha256"] != row["SHA256"] for row in files)):
        raise ValueError("Canonical GameData changed outside the owner-approved checkpoint transitions")
    return {"APPROVAL": {key: approval[key] for key in ("BY", "INSTRUCTION_SHA256", "TEXT")},
            "APPROVAL_INSTRUCTION": stash(bundle, "already-present-content/instruction.txt",
                ignored_content_evidence(root, approval["INSTRUCTION_PATH"]).read_bytes()),
            "FILES": sorted(files, key=lambda row: row["PATH"])}


def verify_already_present_checkpoint(bundle, value, before, after, prior_manifest, *, portable=False, selected_patch=False):
    proof = value.get("ALREADY_PRESENT_CONTENT")
    if "ALREADY_PRESENT_CONTENT" not in value:
        if prior_manifest is not None and prior_manifest != value["CANONICAL_BEFORE_MANIFEST"]:
            raise ValueError("Approved reconciliation history does not bind the canonical baseline")
        return
    if (selected_patch or not prior_manifest or not isinstance(proof, dict)
            or set(proof) != {"APPROVAL", "APPROVAL_INSTRUCTION", "FILES"}
            or not isinstance(proof["FILES"], list) or not proof["FILES"]):
        raise ValueError("Already-present content requires an applied checkpoint and explicit owner proof")
    approval = proof["APPROVAL"]
    if (not isinstance(approval, dict) or set(approval) != {"BY", "INSTRUCTION_SHA256", "TEXT"}
            or approval["BY"] != "Mike" or not patch_hash(approval["INSTRUCTION_SHA256"], 64)
            or not isinstance(approval["TEXT"], str) or not 0 < len(approval["TEXT"]) <= 4096):
        raise ValueError("Already-present content lacks exact owner approval")
    raw = None if portable else load_optional(bundle, proof["APPROVAL_INSTRUCTION"])
    instruction = proof["APPROVAL_INSTRUCTION"] if portable else content_identity(raw)
    if not isinstance(instruction, dict) or set(instruction) != {"size", "sha256", "blob"}:
        raise ValueError("Already-present content approval instruction is missing")
    validate_manifest([{"path": "instruction.txt", **instruction}])
    if (instruction["sha256"] != approval["INSTRUCTION_SHA256"] or not instruction["size"]
            or (raw is not None and approval["TEXT"].replace("\r\n", "\n") not in
                raw.decode("utf-8-sig").replace("\r\n", "\n"))):
        raise ValueError("Already-present content approval instruction differs")

    checkpoint = {row["path"]: row for row in before}
    current = {row["path"]: row for row in after}
    seen = []
    for row in proof["FILES"]:
        if set(row) != {"PATH", "SHA256", "CHECKPOINT_ROW"}:
            raise ValueError("Already-present content file proof differs")
        path, original = row["PATH"], row["CHECKPOINT_ROW"]
        existing = checkpoint.get(path)
        validate_manifest([original])
        if (not runtime_content_path(path) or path in value["PROTECTED_GENERATED_FILES"] or path in seen
                or not existing or original["path"] != path or original == existing or not existing["size"]
                or existing["sha256"] != row["SHA256"]
                or path not in approval["TEXT"] or row["SHA256"] not in approval["TEXT"]
                or current.get(path) != existing):
            raise ValueError("Already-present content must preserve exact approved measured bytes")
        transitions = [change for change in value["CHANGES"] if change["PATH"] == path]
        if len(transitions) != 1 or (transitions[0]["AUTHORITY"], transitions[0]["STATUS"]) not in (
                ("PRIVATE_CONTENT_UPSTREAM", "A"), ("PRIVATE_CONTENT_UPSTREAM", "M")):
            raise ValueError("Already-present content requires its exact current private authority transition")
        incoming = transitions[0]["UPSTREAM_AFTER"]
        identity = incoming if portable else content_identity(load_optional(bundle, incoming))
        if identity != {key: existing[key] for key in ("size", "sha256", "blob")}:
            raise ValueError("Already-present content differs from the authenticated private bytes")
        checkpoint[path] = original
        seen.append(path)
    if seen != sorted(seen) or validate_manifest(sorted(checkpoint.values(), key=lambda row: row["path"])) != prior_manifest:
        raise ValueError("Canonical GameData changed outside the owner-approved checkpoint transitions")


def reconcile_plan(root, profile, bundle, public_sha, dump_sha, baseline, before_rows, resolutions=None,
                   generated_receipt=None, surfaces_receipt=None, *, already_present=None, source_root=None):
    resolutions = resolutions or {}
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"]).resolve(strict=True)
    prior, prior_link = None, None
    if baseline.get("APPLIED_RECONCILIATION_BUNDLE"):
        state_root = Path(profile["STATE_ROOT"]).resolve()
        previous = Path(baseline["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
        if not previous.is_relative_to(state_root):
            raise ValueError("Prior reconciliation escaped local release state")
        prior_file = previous / "reconciliation.json"
        prior_bytes = prior_file.read_bytes()
        prior_hash = digest(prior_bytes)
        if prior_hash != baseline["APPLIED_RECONCILIATION_SHA256"]:
            raise ValueError("Prior applied reconciliation was changed")
        prior = json.loads(prior_bytes.decode("utf-8-sig"), object_pairs_hook=pairs)
        validate_reconciliation(previous, prior, historical_checkpoint=True)
        if any(prior[key] != baseline[key] for key in TUPLE):
            raise ValueError("Canonical baseline differs from its applied reconciliation")
        prior_link = {"STATE_ROOT": str(state_root), "RECONCILIATION": {
            "PATH": prior_file.relative_to(state_root).as_posix(), "SHA256": prior_hash}}
    adoption_proof = None
    if already_present is not None:
        if prior is None:
            raise ValueError("Already-present content requires an applied canonical checkpoint")
        checkpoint_rows = read_json(load_descriptor(previous, prior["CANONICAL_MANIFEST"]))
        adoption_proof = plan_already_present_content(root, bundle, already_present, checkpoint_rows, before_rows)
    snapshots, records, projected = {}, [], {}
    for authority, base_sha, target_sha in (
            ("PRIVATE_CONTENT_UPSTREAM", baseline["CONTENT_DUMP_SHA"], dump_sha),
            ("PUBLIC_PRODUCT_DATA", baseline["PUBLIC_MASTER_SHA"], public_sha)):
        old = (prior["SOURCE_SNAPSHOTS"][authority]["AFTER"] if prior is not None and "SCOPED_DATA_ONLY" in prior
               else tree_files(root, profile, authority, base_sha))
        if (authority == "PRIVATE_CONTENT_UPSTREAM" and prior is not None
                and old != prior["SOURCE_SNAPSHOTS"][authority]["AFTER"]):
            raise ValueError("Configured private content baseline projection differs from the applied checkpoint")
        new = tree_files(root, profile, authority, target_sha)
        snapshots[authority] = {"BASE_SHA": base_sha, "CURRENT_SHA": target_sha, "BEFORE": old, "AFTER": new}
        for path, action in changes(old, new):
            target = checked(canonical, path, exists=False)
            private = projected[path] if path in projected else target.read_bytes() if target.is_file() else None
            base = source_blob(root, profile, authority, old[path]["blob"]) if path in old else None
            incoming = source_blob(root, profile, authority, new[path]["blob"]) if path in new else None
            resolved = resolutions.get(authority + ":" + path, {})
            try:
                result = merge_bytes(base, incoming, private, resolved)
            except ContentConflict as conflict:
                write_json(bundle / "conflict.json", {"AUTHORITY": authority, "PATH": path,
                           "POINTER": conflict.pointer, "INPUT_HASHES": conflict.hashes,
                           "UPSTREAM_BEFORE": stash(bundle, "conflict/upstream-before", base),
                           "UPSTREAM_AFTER": stash(bundle, "conflict/upstream-after", incoming),
                           "CANONICAL_BEFORE": stash(bundle, "conflict/canonical-before", private)})
                raise
            if path in profile.get("PROTECTED_GENERATED_FILES", ()) and result != private:
                raise ValueError("Required independently generated content would be overwritten")
            prefix = "reconciliation-payload/" + str(len(records)) + "/"
            records.append({"AUTHORITY": authority, "PATH": path, "STATUS": action,
                            "UPSTREAM_BEFORE": stash(bundle, prefix + "upstream-before", base),
                            "UPSTREAM_AFTER": stash(bundle, prefix + "upstream-after", incoming),
                            "CANONICAL_BEFORE": stash(bundle, prefix + "canonical-before", private),
                            "CANONICAL_AFTER": stash(bundle, prefix + "canonical-after", result),
                            "RESOLUTIONS": resolved})
            projected[path] = result
    catalogs = list(required_catalogs(profile.get("REQUIRED_CURRENT_CATALOGS", [])))
    if (STEALTH_MULTIPLIERS in snapshots["PUBLIC_PRODUCT_DATA"]["AFTER"]
            and all(mapping["PATH"] != STEALTH_MULTIPLIERS for mapping in catalogs)):
        # Repair an already missing shipped dependency even without a public source delta.
        catalogs.append(STEALTH_MULTIPLIER_RESTORATION)
    restorations = []
    for mapping in catalogs:
        authority, path = mapping["AUTHORITY"], mapping["PATH"]
        current_source = snapshots[authority]["AFTER"].get(path)
        if current_source is None or path in profile.get("PROTECTED_GENERATED_FILES", ()):
            raise ValueError("Required catalog is not present in its current authority or is generated")
        target = checked(canonical, path, exists=False)
        private = projected[path] if path in projected else target.read_bytes() if target.is_file() else None
        if "ENTRIES" in mapping:
            incoming = source_blob(root, profile, authority, current_source["blob"])
            result, proof = restore_catalog_entries(incoming, private, mapping["ENTRIES"])
            prefix = "catalog-restorations/" + str(len(restorations)) + "/"
            before = stash(bundle, prefix + "canonical-before", private)
            restorations.append({**mapping, "CANONICAL_BEFORE": before,
                "CANONICAL_AFTER": before if result == private else stash(bundle, prefix + "canonical-after", result),
                "UPSTREAM_CURRENT": stash(bundle, prefix + "upstream-current", incoming), "ENTRY_PROOF": proof})
            if result != private:
                projected[path] = result
            continue
        if private is not None:
            continue
        incoming = source_blob(root, profile, authority, current_source["blob"])
        restorations.append({**mapping, "CANONICAL_BEFORE": None,
            "CANONICAL_AFTER": stash(bundle, "catalog-restorations/" + str(len(restorations)), incoming)})
        projected[path] = incoming
    private_adoptions = []
    mappings = profile.get("PRIVATE_CATALOG_ADOPTIONS", [])
    validate_private_catalog_paths(mappings)
    for mapping in sorted(mappings, key=lambda row: row["PATH"]):
        if set(mapping) != {"PATH", "STAGED_PATH", "SHA256", "APPROVAL"}:
            raise ValueError("Private policy profile mapping schema differs")
        path, approval = mapping["PATH"], mapping["APPROVAL"]
        if not isinstance(approval, dict) or set(approval) != {"BY", "INSTRUCTION_PATH", "INSTRUCTION_SHA256", "TEXT"}:
            raise ValueError("Private policy mapping requires the actual hash-bound user instruction")
        inputs = []
        for selected in (mapping["STAGED_PATH"], approval["INSTRUCTION_PATH"]):
            selected = Path(selected)
            source = checked(root, selected.relative_to(root).as_posix() if selected.is_absolute() else selected.as_posix())
            if git(root, "check-ignore", "--", str(source)).strip() == b"":
                raise ValueError("Private policy inputs and approval must stay ignored in the owning checkout")
            inputs.append(source.read_bytes())
        data, instruction = inputs
        if digest(data) != mapping["SHA256"] or digest(instruction) != approval["INSTRUCTION_SHA256"]:
            raise ValueError("Staged private policy or actual instruction hash changed")
        target = checked(canonical, path, exists=False)
        private = projected[path] if path in projected else target.read_bytes() if target.is_file() else None
        prefix = "private-catalog-adoptions/" + str(len(private_adoptions)) + "/"
        private_adoptions.append({"PATH": path, "SHA256": mapping["SHA256"],
            "APPROVAL": {key: approval[key] for key in ("BY", "INSTRUCTION_SHA256", "TEXT")},
            "APPROVAL_INSTRUCTION": stash(bundle, prefix + "instruction", instruction),
            "CANONICAL_BEFORE": stash(bundle, prefix + "before", private),
            "CANONICAL_AFTER": stash(bundle, prefix + "after", data)})
        if data != private:
            projected[path] = data
    generated, adoption, local_receipt = None, None, None
    if surfaces_receipt and not generated_receipt:
        surface_path = Path(surfaces_receipt)
        surface_path = checked(root, surface_path.relative_to(root).as_posix() if surface_path.is_absolute() else surface_path.as_posix())
        if git(root, "check-ignore", "--", str(surface_path)).strip() == b"":
            raise ValueError("Surface intake requires an ignored measured local receipt")
        generated_receipt = read_json(surface_path)["GENERATED_ITEMS_RECEIPT"]
    if generated_receipt:
        if "items.dat" not in profile.get("PROTECTED_GENERATED_FILES", ()):
            raise ValueError("Generated items adoption requires the existing protected items.dat binding")
        generated, data, raw = generated_items_receipt(root, profile, generated_receipt, public_sha, source_root=source_root)
        local_receipt = stash(bundle, "generated-items-local-receipt.json", raw)
        target = checked(canonical, "items.dat", exists=False)
        private = projected["items.dat"] if "items.dat" in projected else target.read_bytes() if target.is_file() else None
        if data != private:
            adoption = {"CANONICAL_BEFORE": stash(bundle, "generated-items-adoption/before", private),
                        "CANONICAL_AFTER": stash(bundle, "generated-items-adoption/after", data)}
            projected["items.dat"] = data
    elif baseline.get("APPLIED_RECONCILIATION_BUNDLE"):
        previous = Path(baseline["APPLIED_RECONCILIATION_BUNDLE"])
        prior_file = previous / "reconciliation.json"
        if (not previous.resolve().is_relative_to(Path(profile["STATE_ROOT"]).resolve())
                or digest(prior_file.read_bytes()) != baseline["APPLIED_RECONCILIATION_SHA256"]):
            raise ValueError("Prior generated items provenance was changed")
        # The same hash-bound parent was fully replayed at the start of this plan.
        # Keep that verified value; the final plan validation rechecks its history.
        candidate = prior.get("GENERATED_ITEMS_PROVENANCE")
        if candidate:
            receipt_bundle, receipt_value = previous, prior
            while not receipt_value.get("GENERATED_ITEMS_LOCAL_RECEIPT"):
                checkpoint = receipt_value.get("PRIOR_LOCAL_RECONCILIATION")
                if not checkpoint:
                    raise ValueError("Generated items reuse lacks its original measured local receipt")
                checkpoint_path = load_descriptor(Path(checkpoint["STATE_ROOT"]), checkpoint["RECONCILIATION"])
                receipt_bundle, receipt_value = checkpoint_path.parent, read_json(checkpoint_path)
            path = load_descriptor(receipt_bundle, receipt_value["GENERATED_ITEMS_LOCAL_RECEIPT"])
            generated, _, raw = generated_items_receipt(root, profile, path, public_sha, source_root=source_root)
            if ({key: item for key, item in generated.items() if key != "QUALIFIED_REUSE"}
                    != {key: item for key, item in candidate.items() if key != "QUALIFIED_REUSE"}):
                raise ValueError("Generated items reuse differs from the validated original provenance")
            local_receipt = stash(bundle, "generated-items-local-receipt.json", raw)
    surface_proof, surface_adoptions, surface_local_receipt = None, [], None
    if surfaces_receipt:
        surface_proof, outputs, raw = generated_surfaces_receipt(root, profile, surfaces_receipt, public_sha, generated)
        surface_local_receipt = stash(bundle, "generated-surfaces-local-receipt.json", raw)
        for path, data in sorted(outputs.items()):
            target = checked(canonical, path, exists=False)
            private = projected[path] if path in projected else target.read_bytes() if target.is_file() else None
            if private == data:
                continue
            before_cells = surface_cells(private) if private is not None else {}
            after_cells = surface_cells(data)
            if 0 in before_cells or {cell: payload for cell, payload in after_cells.items() if cell != 0} != before_cells:
                raise ValueError("Generated surfaces may only add missing cell zero; every private cell must remain verbatim")
            prefix = "generated-surfaces-adoptions/" + str(len(surface_adoptions)) + "/"
            surface_adoptions.append({"PATH": path, "CANONICAL_BEFORE": stash(bundle, prefix + "before", private),
                "CANONICAL_AFTER": stash(bundle, prefix + "after", data), "BEFORE_CELLS": surface_cell_index(before_cells)})
            projected[path] = data
    if profile.get("REQUIRE_GENERATED_ITEMS") is True and not generated:
        raise ValueError("This release requires current generated items.dat or verified unchanged exporter/input/output reuse")
    expected = {row["path"]: row for row in before_rows}
    for path, data in projected.items():
        if data is None:
            expected.pop(path, None)
        else:
            expected[path] = {"path": path, "size": len(data), "sha256": digest(data), "blob": blob(data)}
    exclusions = []
    for path in sorted(expected):
        if runtime_content_path(path):
            continue
        target = checked(canonical, path, exists=False)
        private = target.read_bytes() if target.is_file() else None
        excluded = projected[path] if path in projected else private
        if excluded is None:
            raise ValueError("Denied runtime path lacks its projected preserved content")
        prefix = "runtime-exclusions/" + str(len(exclusions)) + "/"
        original = stash(bundle, prefix + "canonical-before", private)
        archive = original if excluded == private else stash(bundle, prefix + "excluded-content", excluded)
        exclusions.append({"PATH": path, "CANONICAL_BEFORE": original,
                           "EXCLUDED_CONTENT": archive, "REASON": "DENIED_ADMISSION"})
        projected[path] = None
    for exclusion in exclusions:
        expected.pop(exclusion["PATH"])
    if any(not runtime_content_path(path) for path in expected):
        raise ValueError("Target manifest contains a path without positive runtime admission")
    after_rows = sorted(expected.values(), key=lambda row: row["path"])
    plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": public_sha, "CONTENT_DUMP_SHA": dump_sha,
            "CANONICAL_BEFORE_MANIFEST": digest(encoded(before_rows)),
            "WINDOWS_GAMEDATA_MANIFEST": digest(encoded(after_rows)), "SOURCE_SNAPSHOTS": snapshots,
            "CHANGES": records, "PROTECTED_GENERATED_FILES": profile.get("PROTECTED_GENERATED_FILES", []),
            "RUNTIME_EXCLUSIONS": exclusions,
            "BEFORE_MANIFEST": descriptor(bundle, bundle / "before-manifest.json")}
    if catalogs:
        plan.update(REQUIRED_CURRENT_CATALOGS=catalogs, CATALOG_RESTORATIONS=restorations)
    if private_adoptions:
        plan["PRIVATE_CATALOG_ADOPTIONS"] = private_adoptions
    if generated:
        plan["GENERATED_ITEMS_PROVENANCE"] = generated
        if local_receipt:
            plan["GENERATED_ITEMS_LOCAL_RECEIPT"] = local_receipt
        if adoption:
            plan["GENERATED_ITEMS_ADOPTION"] = adoption
    if surface_proof:
        plan.update(GENERATED_SURFACES_PROVENANCE=surface_proof, GENERATED_SURFACES_ADOPTIONS=surface_adoptions,
                    GENERATED_SURFACES_LOCAL_RECEIPT=surface_local_receipt)
    if prior_link:
        plan["PRIOR_LOCAL_RECONCILIATION"] = prior_link
    if adoption_proof:
        plan["ALREADY_PRESENT_CONTENT"] = adoption_proof
    write_json(bundle / "manifest.json", after_rows)
    plan["CANONICAL_MANIFEST"] = descriptor(bundle, bundle / "manifest.json")
    write_json(bundle / "reconciliation.json", plan)
    return plan, projected


def validate_reconciliation(bundle, reconciliation, *, historical_checkpoint=False, selected_patch=False):
    if "SCOPED_DATA_ONLY" in reconciliation:
        validate_scoped_data_only(bundle, reconciliation)
        return validate_reconciliation_checkpoint(bundle, reconciliation, None)
    # Walk links without retaining recursive verifier frames while large catalogs
    # are decoded. Every checkpoint and payload is still replayed oldest first.
    chain, seen = [], set()
    while True:
        bundle = Path(bundle).resolve(strict=True)
        if bundle in seen:
            raise ValueError("Local replay history repeats a reconciliation bundle")
        seen.add(bundle)
        chain.append((bundle, reconciliation, historical_checkpoint))
        prior_local = reconciliation.get("PRIOR_LOCAL_RECONCILIATION")
        if not prior_local:
            break
        state_root = Path(prior_local["STATE_ROOT"]).resolve(strict=True)
        if not bundle.is_relative_to(state_root):
            raise ValueError("Local replay history escaped ignored release state")
        prior_path = load_descriptor(state_root, prior_local["RECONCILIATION"])
        bundle, reconciliation = prior_path.parent, read_json(prior_path)
        historical_checkpoint = True
    prior, after = None, None
    for checkpoint, value, historical in reversed(chain):
        if "SCOPED_DATA_ONLY" in value:
            validate_scoped_data_only(checkpoint, value)
        after = validate_reconciliation_checkpoint(checkpoint, value, prior,
            historical_checkpoint=historical, selected_patch=selected_patch if checkpoint == chain[0][0] else False)
        prior = value
    return after


def validate_reconciliation_checkpoint(bundle, reconciliation, prior, *, historical_checkpoint=False, selected_patch=False):
    before = read_json(load_descriptor(bundle, reconciliation["BEFORE_MANIFEST"]))
    after = read_json(load_descriptor(bundle, reconciliation["CANONICAL_MANIFEST"]))
    if validate_manifest(before) != reconciliation["CANONICAL_BEFORE_MANIFEST"]:
        raise ValueError("Reconciliation base manifest differs")
    prior_manifest = None
    if prior is not None:
        prior_manifest = prior["WINDOWS_GAMEDATA_MANIFEST"]
        snapshots = reconciliation["SOURCE_SNAPSHOTS"]
        if (snapshots["PRIVATE_CONTENT_UPSTREAM"]["BASE_SHA"] != prior["CONTENT_DUMP_SHA"]
                or snapshots["PUBLIC_PRODUCT_DATA"]["BASE_SHA"] != prior["PUBLIC_MASTER_SHA"]):
            raise ValueError("Reconciliation history skips an upstream transition")
    expected_changes = set()
    for authority, snapshot in reconciliation["SOURCE_SNAPSHOTS"].items():
        if authority not in ("PRIVATE_CONTENT_UPSTREAM", "PUBLIC_PRODUCT_DATA"):
            raise ValueError("Unknown content authority")
        expected_changes |= {(authority, path, action) for path, action in changes(snapshot["BEFORE"], snapshot["AFTER"])}
    if set(reconciliation["SOURCE_SNAPSHOTS"]) != {"PRIVATE_CONTENT_UPSTREAM", "PUBLIC_PRODUCT_DATA"}:
        raise ValueError("Both private upstream and public resource transitions must be accounted for")
    if (reconciliation["SOURCE_SNAPSHOTS"]["PRIVATE_CONTENT_UPSTREAM"]["CURRENT_SHA"] != reconciliation["CONTENT_DUMP_SHA"]
            or reconciliation["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"]["CURRENT_SHA"] != reconciliation["PUBLIC_MASTER_SHA"]):
        raise ValueError("Reconciliation snapshots do not bind the frozen source/dump tuple")
    actual_changes, actual = set(), {row["path"]: row for row in before}
    previous_results = {}
    for change in reconciliation["CHANGES"]:
        authority, path, action = change["AUTHORITY"], change["PATH"], change["STATUS"]
        key = authority, path, action
        if key in actual_changes:
            raise ValueError("Duplicate content transition")
        actual_changes.add(key)
        snapshot = reconciliation["SOURCE_SNAPSHOTS"][authority]
        base = load_optional(bundle, change["UPSTREAM_BEFORE"])
        incoming = load_optional(bundle, change["UPSTREAM_AFTER"])
        private = load_optional(bundle, change["CANONICAL_BEFORE"])
        result = load_optional(bundle, change["CANONICAL_AFTER"])
        for rows, data in ((snapshot["BEFORE"], base), (snapshot["AFTER"], incoming)):
            if (data is None) != (path not in rows) or (data is not None and
                    (blob(data) != rows[path]["blob"] or len(data) != rows[path]["size"])):
                raise ValueError("Upstream payload does not match freshly fetched blob states")
        old = actual.get(path)
        if ((private is None) != (old is None) or (private is not None and
                (digest(private) != old["sha256"] or blob(private) != old["blob"] or len(private) != old["size"]))):
            raise ValueError("Canonical before-payload differs from the complete manifest")
        verify_merge_bytes(base, incoming, private, change["RESOLUTIONS"], result,
                           historical_checkpoint=historical_checkpoint)
        if path in reconciliation["PROTECTED_GENERATED_FILES"] and private != result:
            raise ValueError("Required generated/private content was overwritten")
        if result is None:
            actual.pop(path, None)
        else:
            actual[path] = {"path": path, "size": len(result), "sha256": digest(result), "blob": blob(result)}
        previous_results[path] = result
    if actual_changes != expected_changes:
        raise ValueError("Approved upstream additions/modifications/removals are incomplete")
    validate_supplemental_content(bundle, reconciliation, actual, historical_checkpoint=historical_checkpoint,
                                  selected_patch=selected_patch)
    if sorted(actual.values(), key=lambda row: row["path"]) != after:
        raise ValueError("Canonical manifest loses or changes unrelated private content")
    if validate_manifest(after) != reconciliation["WINDOWS_GAMEDATA_MANIFEST"]:
        raise ValueError("Canonical result digest differs")
    verify_already_present_checkpoint(bundle, reconciliation, before, after, prior_manifest, selected_patch=selected_patch)
    return after


def unchanged_patch_content(root, profile, bundle, public_sha, dump_sha, prior, rows):
    previous = prior["reconciliation"]
    if rows != prior["manifest"]:
        raise ValueError("Measured patch GameData differs from the prior accepted complete manifest")
    snapshots = {}
    for authority, key, current in (("PUBLIC_PRODUCT_DATA", "PUBLIC_MASTER_SHA", public_sha),
                                    ("PRIVATE_CONTENT_UPSTREAM", "CONTENT_DUMP_SHA", dump_sha)):
        old = previous["SOURCE_SNAPSHOTS"][authority]["AFTER"]
        new = tree_files(root, profile, authority, current)
        if old != new:
            raise ValueError("ZoneEngine-only patch would require GameData reconciliation")
        snapshots[authority] = {"BASE_SHA": previous[key], "CURRENT_SHA": current, "BEFORE": old, "AFTER": new}
    write_json(bundle / "manifest.json", rows)
    manifest = validate_manifest(rows)
    plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": public_sha, "CONTENT_DUMP_SHA": dump_sha,
            "CANONICAL_BEFORE_MANIFEST": manifest, "WINDOWS_GAMEDATA_MANIFEST": manifest,
            "SOURCE_SNAPSHOTS": snapshots, "CHANGES": [], "RUNTIME_EXCLUSIONS": [],
            "PROTECTED_GENERATED_FILES": previous["PROTECTED_GENERATED_FILES"],
            "BEFORE_MANIFEST": descriptor(bundle, bundle / "before-manifest.json"),
            "CANONICAL_MANIFEST": descriptor(bundle, bundle / "manifest.json")}
    accepted_items = previous.get("GENERATED_ITEMS_PROVENANCE")
    if accepted_items:
        prior_bundle = prior["descriptors"]["bundle"]
        prior_raw = checked(prior_bundle, "reconciliation.json")
        if digest(prior_raw.read_bytes()) != previous["LOCAL_REPLAY_SHA256"]:
            raise ValueError("Prior measured content replay differs from its accepted hash")
        raw = read_json(prior_raw)
        if raw.get("GENERATED_ITEMS_PROVENANCE") != accepted_items:
            raise ValueError("Prior generated provenance differs from its accepted replay")
        items = {key: value for key, value in accepted_items.items() if key != "QUALIFIED_REUSE"}
        original_sha = items["PUBLIC_MASTER_SHA"]
        original = exporter_source_closure(root, original_sha, verify_working_tree=False)
        current = exporter_source_closure(root, public_sha)
        if original != items["EXPORTER_SOURCE_CLOSURE"]:
            raise ValueError("Accepted generated items do not bind the original public exporter")
        qualification = qualify_exporter_sources(root, original_sha, public_sha, original, current)
        if public_sha != original_sha:
            items["QUALIFIED_REUSE"] = {"REQUESTING_PUBLIC_MASTER_SHA": public_sha,
                "EXPORTER_SOURCE_CLOSURE_SHA256": digest(encoded(original)), "ORIGINAL_PROVENANCE_SHA256": digest(encoded(items))}
            if qualification:
                items["QUALIFIED_REUSE"]["SOURCE_QUALIFICATION"] = qualification
        plan["GENERATED_ITEMS_PROVENANCE"] = items
        receipt = load_descriptor(prior_bundle, raw["GENERATED_ITEMS_LOCAL_RECEIPT"])
        plan["GENERATED_ITEMS_LOCAL_RECEIPT"] = stash(bundle, "generated-items-local-receipt.json", receipt.read_bytes())
        if previous.get("GENERATED_SURFACES_PROVENANCE"):
            surfaces = dict(previous["GENERATED_SURFACES_PROVENANCE"], GENERATED_ITEMS_PROVENANCE_SHA256=digest(encoded(items)))
            receipt = load_descriptor(prior_bundle, raw["GENERATED_SURFACES_LOCAL_RECEIPT"])
            plan["GENERATED_SURFACES_PROVENANCE"] = surfaces
            plan["GENERATED_SURFACES_LOCAL_RECEIPT"] = stash(bundle, "generated-surfaces-local-receipt.json", receipt.read_bytes())
    write_json(bundle / "reconciliation.json", plan, exclusive=True)
    return plan


def reconciled_patch_content(root, profile, bundle, selection, prior, rows):
    """Replay the exact public blob delta from the installed Windows receipt."""
    installed, target = selection["INSTALLED_PUBLIC_SHA"], selection["TARGET_PUBLIC_SHA"]
    if (prior["acceptance"]["PUBLIC_MASTER_SHA"] != installed
            or prior["acceptance"]["CONTENT_DUMP_SHA"] != installed
            or selection["INSTALLED_CONTENT_DUMP_SHA"] != installed
            or selection["TARGET_CONTENT_DUMP_SHA"] != target):
        raise ValueError("Combined patches require an installed single-revision baseline")
    snapshots = {}
    for role in ("PUBLIC_PRODUCT_DATA", "PRIVATE_CONTENT_UPSTREAM"):
        before = tree_files(root, profile, role, installed)
        if before != prior["reconciliation"]["SOURCE_SNAPSHOTS"][role]["AFTER"]:
            raise ValueError("Installed receipt differs from the selected baseline")
        snapshots[role] = {"BASE_SHA": installed, "CURRENT_SHA": target, "BEFORE": before,
                           "AFTER": tree_files(root, profile, role, target)}
    plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": target, "CONTENT_DUMP_SHA": target,
            "CANONICAL_BEFORE_MANIFEST": selection["INSTALLED_GAMEDATA_MANIFEST"],
            "WINDOWS_GAMEDATA_MANIFEST": selection["TARGET_GAMEDATA_MANIFEST"],
            "SOURCE_SNAPSHOTS": snapshots, "CHANGES": [], "RUNTIME_EXCLUSIONS": [],
            "PROTECTED_GENERATED_FILES": [],
            "BEFORE_MANIFEST": stash(bundle, "before-manifest.json", encoded(prior["manifest"]) + b"\n"),
            "CANONICAL_MANIFEST": stash(bundle, "manifest.json", encoded(rows) + b"\n")}
    validate_patch_source_projections(selection, plan)
    authority = "PUBLIC_PRODUCT_DATA"
    old, new = (snapshots[authority][key] for key in ("BEFORE", "AFTER"))
    for i, (path, status) in enumerate(changes(old, new)):
        previous, current = (
            stash(bundle, f"changes/{i}/{label}", source_blob(root, profile, authority, state[path]["blob"]))
            if path in state else None for label, state in (("before", old), ("after", new)))
        plan["CHANGES"].append({"AUTHORITY": authority, "PATH": path, "STATUS": status, "RESOLUTIONS": {},
                                "UPSTREAM_BEFORE": previous, "CANONICAL_BEFORE": previous,
                                "UPSTREAM_AFTER": current, "CANONICAL_AFTER": current})
    write_json(bundle / "reconciliation.json", plan, exclusive=True)
    summary = summarize_reconciliation(bundle, plan)
    summary["PRIOR_CHECKPOINT"] = {key: prior["reconciliation"][key] for key in (*TUPLE, "LOCAL_REPLAY_SHA256")}
    validate_reconciliation_summary(bundle, summary)
    write_json(bundle / "reconciliation-summary.json", summary, exclusive=True)
    return summary, None


def canonical_content_source_worktree(root, selected):
    source = Path(selected)
    source = checked(root, source.relative_to(root).as_posix() if source.is_absolute() else source.as_posix())
    if (source == root or Path(__file__).resolve() != checked(source, PATCH_TOOL)
            or Path(git(source, "rev-parse", "--show-toplevel").decode().strip()).resolve() != source
            or git(source, "rev-parse", "--path-format=absolute", "--git-common-dir").strip() !=
                git(root, "rev-parse", "--path-format=absolute", "--git-common-dir").strip()
            or not git(root, "check-ignore", "--", str(source)).strip()
            or git(source, "status", "--porcelain=v1").strip()):
        raise ValueError("Content-only source selection requires the exact running tool in a clean, local linked worktree")
    return source


def intake(root, profile, resolutions=None, generated_receipt=None, surfaces_receipt=None, patch=None, reused_context=None,
           *, already_present=None, source_root=None, content_overlay=None):
    if patch is not None and (already_present is not None or source_root is not None):
        raise ValueError("Already-present content and alternate source views are unavailable in selected-patch intake")
    attempt_id, started = uuid.uuid4().hex, now()
    if content_overlay is not None:
        public_sha, dump_sha, public_fetch, dump_fetch = fresh_sources(root, profile, content_overlay=content_overlay)
    elif patch is None:
        public_sha, dump_sha, public_fetch, dump_fetch = fresh_sources(source_root or root, profile)
    else:
        public_sha, dump_sha, public_fetch, dump_fetch = fresh_sources(root, profile, patch)
    public_fetch["ATTEMPT_ID"] = dump_fetch["ATTEMPT_ID"] = attempt_id
    state_root = Path(profile["STATE_ROOT"])
    state_root.mkdir(parents=True, exist_ok=True)
    selection = read_patch_selection(patch[0], patch[1]) if patch is not None else None
    combined = selection is not None and selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH"
    if public_sha != dump_sha or any((resolutions, generated_receipt, surfaces_receipt, already_present)):
        raise ValueError("Review and commit generated content before release intake")
    if Path(profile["CANONICAL_GAMEDATA_ROOT"]) == Path(source_root or root) / "GameData":
        prepare_repository_gamedata(source_root or root)
    rows, states = inventory(profile["CANONICAL_GAMEDATA_ROOT"])
    manifest = verify_repository_gamedata(source_root or root, public_sha, rows)
    if patch is None:
        # The checkout is the selected snapshot. Installed deltas are measured
        # independently by the release planner against the accepted baseline.
        baseline = {"PUBLIC_MASTER_SHA": public_sha, "CONTENT_DUMP_SHA": public_sha,
                    "WINDOWS_GAMEDATA_MANIFEST": manifest}
        # Historical adoption settings apply to old receipt replay only.
        # No generated or private files may enter a new build outside its Git tree.
    else:
        if reused_context is None:
            raise ValueError("Scoped intake requires the accepted installed Windows baseline")
        baseline = reused_context["acceptance"]
        expected = selection["TARGET_GAMEDATA_MANIFEST"] if combined else baseline["WINDOWS_GAMEDATA_MANIFEST"]
        if manifest != expected:
            raise ValueError("Selected public GameData differs from the authorized patch")
    bundle = state_root / ("attempt-" + uuid.uuid4().hex)
    bundle.mkdir()
    projection_reuse = None
    if not combined:
        write_json(bundle / "before-manifest.json", rows)
    if patch is None:
        snapshots = {}
        for role in ("PUBLIC_PRODUCT_DATA", "PRIVATE_CONTENT_UPSTREAM"):
            files = tree_files(source_root or root, profile, role, public_sha)
            snapshots[role] = {"BASE_SHA": public_sha, "CURRENT_SHA": public_sha, "BEFORE": files, "AFTER": files}
        write_json(bundle / "manifest.json", rows)
        plan = {"FORMAT_VERSION": 1, **baseline, "CANONICAL_BEFORE_MANIFEST": manifest,
                "SOURCE_SNAPSHOTS": snapshots, "CHANGES": [], "RUNTIME_EXCLUSIONS": [],
                "PROTECTED_GENERATED_FILES": profile.get("PROTECTED_GENERATED_FILES", []),
                "BEFORE_MANIFEST": descriptor(bundle, bundle / "before-manifest.json"),
                "CANONICAL_MANIFEST": descriptor(bundle, bundle / "manifest.json")}
        write_json(bundle / "reconciliation.json", plan)
        projected = {}
    elif combined:
        plan, projection_reuse = reconciled_patch_content(root, profile, bundle, selection, reused_context, rows)
        projected = {}
    else:
        plan, projected = unchanged_patch_content(root, profile, bundle, public_sha, dump_sha, reused_context, rows), {}
    if not combined:
        validate_reconciliation(bundle, plan, selected_patch=patch is not None)
    finished = now()
    attempt = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": public_sha, "LOCAL_WINDOWS_SOURCE_SHA": public_sha,
               "ATTEMPT_ID": attempt_id, "ATTEMPT_STARTED_UTC": started,
               "CONTENT_DUMP_SHA": dump_sha, "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"],
               "PUBLIC_FETCH": public_fetch, "CONTENT_DUMP_FETCH": dump_fetch,
               "CREATED_UTC": finished, "WINDOWS_BUILD": "NOT_RUN", "WINDOWS_USER_ACCEPTED": "NO",
               "PHASE_TIMINGS": {"GAMEDATA_INTAKE_SECONDS": round((timestamp(finished) - timestamp(started)).total_seconds(), 3)},
               "RECONCILIATION": descriptor(bundle, bundle / ("reconciliation-summary.json" if combined else "reconciliation.json")),
               "CANONICAL_MANIFEST": descriptor(bundle, bundle / "manifest.json"),
               "LAUNCHER_SHA256": digest((Path(source_root or root) / "start-engines.ps1").read_bytes())}
    if patch is not None:
        path, expected, tooling_sha = patch
        if (public_sha != selection["TARGET_PUBLIC_SHA"] or dump_sha != selection["TARGET_CONTENT_DUMP_SHA"]
                or baseline["WINDOWS_GAMEDATA_MANIFEST"] != selection["INSTALLED_GAMEDATA_MANIFEST"]
                or plan["WINDOWS_GAMEDATA_MANIFEST"] != selection["TARGET_GAMEDATA_MANIFEST"]
                or plan["CANONICAL_BEFORE_MANIFEST"] != selection["INSTALLED_GAMEDATA_MANIFEST"] or projected):
            raise ValueError("Windows patch GameData differs from the approved installed-to-target transition")
        attempt["WINDOWS_PATCH_SELECTION"] = stash(bundle, "patch-selection.json", encoded(selection) + b"\n")
        attempt["WINDOWS_PATCH_TOOL_SOURCE_SHA"] = tooling_sha
    if projection_reuse is not None:
        attempt["WINDOWS_INSTALLED_PUBLIC_PROJECTION_REUSE"] = projection_reuse
    write_json(bundle / "prepared.json", attempt)
    write_json(state_root / "latest-plan.json", {"BUNDLE": str(bundle), "PLAN_SHA256": digest(encoded(plan))})
    return bundle, attempt, plan, projected, states


def apply_content(root, profile, approved_plan_sha256, resolutions=None, generated_receipt=None, surfaces_receipt=None,
                  *, already_present=None, source_root=None, content_overlay=None):
    bundle, attempt, plan, projected, states = intake(root, profile, resolutions, generated_receipt, surfaces_receipt,
                                                       already_present=already_present, source_root=source_root,
                                                       content_overlay=content_overlay)
    if digest(encoded(plan)) != approved_plan_sha256:
        raise ValueError("Fresh content plan differs from the approved plan")
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    excluded = {row["PATH"]: row["CANONICAL_BEFORE"] for row in plan.get("RUNTIME_EXCLUSIONS", [])}
    adopted = {row["PATH"] for row in plan.get("ALREADY_PRESENT_CONTENT", {}).get("FILES", [])}
    old = {}
    try:
        if {row["path"]: file_state(checked(canonical, row["path"])) for row in read_json(bundle / "before-manifest.json")} != states:
            raise ValueError("Canonical data changed before reconciliation")
        for path, data in projected.items():
            if path in adopted:
                continue
            target = checked(canonical, path, exists=False)
            previous = target.read_bytes() if target.is_file() else None
            if data == previous:
                continue
            old[path] = ("RUNTIME_EXCLUSION", excluded[path]) if path in excluded else previous
            if data is None:
                target.unlink(missing_ok=True)
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                temporary = target.with_name(target.name + ".release-contract-tmp")
                if temporary.exists():
                    raise ValueError("Canonical temporary path already exists")
                temporary.write_bytes(data)
                os.replace(temporary, target)
        actual, _ = inventory(canonical)
        if actual != read_json(bundle / "manifest.json"):
            raise ValueError("Reconciled physical content differs from approved complete result")
    except Exception:
        for path, data in old.items():
            target = checked(canonical, path, exists=False)
            if isinstance(data, tuple):
                archive = data[1]
                if archive is None:
                    target.unlink(missing_ok=True)
                else:
                    target.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(load_descriptor(bundle, archive), target)
            elif data is None:
                target.unlink(missing_ok=True)
            else:
                target.write_bytes(data)
        raise
    write_json(Path(profile["STATE_ROOT"]) / "canonical-state.json",
               {**{key: attempt[key] for key in TUPLE}, "APPLIED_RECONCILIATION_BUNDLE": str(bundle),
                "APPLIED_RECONCILIATION_SHA256": digest((bundle / "reconciliation.json").read_bytes())})
    return bundle


def process_parent(pid):
    if os.name != "nt":
        try:
            return int(Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()[1])
        except (OSError, ValueError, IndexError):
            return 0
    from ctypes import wintypes
    class Entry(ctypes.Structure):
        _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD), ("th32ProcessID", wintypes.DWORD),
                    ("th32DefaultHeapID", ctypes.c_size_t), ("th32ModuleID", wintypes.DWORD),
                    ("cntThreads", wintypes.DWORD), ("th32ParentProcessID", wintypes.DWORD),
                    ("pcPriClassBase", wintypes.LONG), ("dwFlags", wintypes.DWORD), ("szExeFile", wintypes.WCHAR * 260)]
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    kernel.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(Entry)]
    kernel.Process32FirstW.restype = wintypes.BOOL
    kernel.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(Entry)]
    kernel.Process32NextW.restype = wintypes.BOOL
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    kernel.CloseHandle.restype = wintypes.BOOL
    handle = kernel.CreateToolhelp32Snapshot(2, 0)
    if handle == ctypes.c_void_p(-1).value:
        return 0
    entry = Entry()
    entry.dwSize = ctypes.sizeof(entry)
    try:
        more = kernel.Process32FirstW(handle, ctypes.byref(entry))
        while more:
            if entry.th32ProcessID == pid:
                return int(entry.th32ParentProcessID)
            more = kernel.Process32NextW(handle, ctypes.byref(entry))
    finally:
        kernel.CloseHandle(handle)
    return 0


def feature_source(root):
    """Identify a development checkout without promoting it to public master."""
    head = git(root, "rev-parse", "HEAD").decode().strip()
    branch = git(root, "symbolic-ref", "--short", "HEAD").decode().strip()
    if not branch.startswith("codex/") or not re.fullmatch("[0-9a-f]{40}", head):
        raise ValueError("Feature validation requires an isolated codex/ branch")
    paths = (*PRODUCT_PATHS, "Tools", "SharedBuild", "Directory.Build.props", "global.json", "NuGet.Config")
    patch = git(root, "diff", "--binary", "--no-ext-diff", "--no-renames", "HEAD", "--", *paths)
    untracked = []
    for name in sorted(set(git(root, "ls-files", "--others", "--exclude-standard", "-z", "--", *paths).split(b"\0")) - {b""}):
        path = checked(root, name.decode())
        before = file_state(path)
        hashed = digest(path.read_bytes())
        if file_state(path) != before:
            raise ValueError("Feature source changed during measurement")
        untracked.append({"path": path.relative_to(root).as_posix(), "size": before[2], "sha256": hashed})
    return {"HEAD": head, "BRANCH": branch, "TRACKED_DIFF_SHA256": digest(patch), "UNTRACKED_SOURCE": untracked}


def feature_command(root, child):
    """Use the existing build wrapper or a rooted, explicit development project."""
    approved = [os.environ.get("ComSpec", r"C:\Windows\System32\cmd.exe"), "/d", "/c",
                str(Path(root) / "NewZoneEngineBuild/build.cmd")]
    if len(child) == len(approved) and all(os.path.normcase(os.path.normpath(a)) == os.path.normcase(os.path.normpath(b))
                                          for a, b in zip(child, approved)):
        return None
    if len(child) >= 4 and all(os.path.normcase(os.path.normpath(a)) == os.path.normcase(os.path.normpath(b))
                              for a, b in zip(child[:3], approved[:3])):
        wrapper = os.path.normcase(os.path.normpath(child[3]))
        dao_wrapper = checked(root, "Tools/run_mission_dao_validation.cmd")
        connected_wrapper = checked(root, "Tools/run_newengine_connected_acceptance.cmd")
        if wrapper == os.path.normcase(str(dao_wrapper)) and child[4:] in (["--chests-only"], ["--mission-acceptance-only"]):
            return checked(root, "Tools/MissionDaoValidation/MissionDaoValidation.csproj")
        owned_connected_wrapper = wrapper == os.path.normcase(str(connected_wrapper))
        connected_endpoints = len(child) >= 11 and (child[4], child[6], child[9]) == (
            "--engine", "--login-engine", "--world-engine")
        chest_validation = connected_endpoints and len(child) == 11 and child[8] == "--chests-only"
        team_validation = connected_endpoints and len(child) == 13 and child[8] == "--team-missions" and child[11] == "--chat-engine"
        if owned_connected_wrapper and (chest_validation or team_validation):
            expected = [(child[5], ("AORebirth/Built/Debug/ZoneEngine_New/ZoneEngine_New.dll",)),
                        (child[7], ("AORebirth/Built/Debug/LoginEngine.exe", "AORebirth/Built/Debug/LoginEngine.dll")),
                        (child[10], ("AORebirth/Built/Debug/WorldEngine/WorldEngine.dll",))]
            if team_validation:
                expected.append((child[12], ("AORebirth/Built/Debug/ChatEngine.exe", "AORebirth/Built/Debug/ChatEngine.dll")))
            for actual, candidates in expected:
                if not Path(actual).is_absolute() or Path(actual).resolve(strict=True) not in {checked(root, name) for name in candidates if (Path(root) / name).is_file()}:
                    raise ValueError("Connected feature validation requires this checkout's measured engine outputs")
            return checked(root, "Tools/ZoneEngineSchemaValidation/ZoneEngineSchemaValidation.csproj")
        raise ValueError("Unknown feature validation wrapper or arguments")
    if len(child) < 3 or Path(child[0]).name.lower() not in ("dotnet", "dotnet.exe") or child[1] not in ("build", "test", "run"):
        raise ValueError("Feature validation accepts only the approved build wrapper or dotnet build/test/run")
    if any(value.lower() == "--no-build" for value in child):
        raise ValueError("Feature validation must compile the measured source")
    if child[1] == "run":
        if len(child) < 4 or child[2] != "--project":
            raise ValueError("Feature tool execution requires an explicit --project")
        name = child[3]
    else:
        name = child[2]
    project = checked(root, name.replace("\\", "/"))
    relative_project = project.relative_to(root)
    if project.suffix.lower() != ".csproj" or relative_project.parts[0] not in ("AORebirth", "Tools", "WindowsBuildNet10"):
        raise ValueError("Feature project must belong to this product checkout")
    if child[1] == "run" and not (relative_project.parts[0] == "Tools" and
            (project.parent.name.endswith("Validation") or project.parent.name == "MissionChestRKCatalog")):
        raise ValueError("Feature execution is limited to existing validation tools")
    return project


def run_feature_validation(root, profile, child):
    project = feature_command(root, child)
    source_only_dao = (project == Path(root) / "Tools/MissionDaoValidation/MissionDaoValidation.csproj"
                       and len(child) == 5 and Path(child[3]).name.lower() == "run_mission_dao_validation.cmd")
    source_only_windows_package = (
        project == Path(root) / "Tools/WindowsLocalPackage/Tests/WindowsLocalPackageValidation/WindowsLocalPackageValidation.csproj"
        and len(child) >= 7 and child[1:3] == ["run", "--project"]
        and child[4:7] == ["--configuration", "Release", "--"])
    source_only_tool = source_only_dao or source_only_windows_package
    source = feature_source(root)
    if Path(profile["CANONICAL_GAMEDATA_ROOT"]) == Path(root) / "GameData":
        prepare_repository_gamedata(root)
    rows, states = inventory(profile["CANONICAL_GAMEDATA_ROOT"])
    current, directories = content_states(profile["CANONICAL_GAMEDATA_ROOT"])
    if current != states:
        raise ValueError("Selected content changed during feature intake")
    bundle = Path(profile["STATE_ROOT"]) / ("feature-validation-" + uuid.uuid4().hex)
    bundle.mkdir(parents=True)
    write_json(bundle / "manifest.json", rows, exclusive=True)
    attempt = {"FORMAT_VERSION": 1, "BUILD_PURPOSE": "FEATURE_VALIDATION", "DEPLOYABLE": False,
               "WINDOWS_USER_ACCEPTED": "NO", "FEATURE_SOURCE": source,
               "SELECTED_GAMEDATA_MANIFEST": validate_manifest(rows),
               "COMMAND": child, "STARTED_UTC": now(), "VALIDATION_RESULT": "NOT_RUN"}
    token = uuid.uuid4().hex + uuid.uuid4().hex
    active = bundle / "active.json"
    write_json(active, {"BUILD_PURPOSE": "FEATURE_VALIDATION", "REPOSITORY_ROOT": str(Path(root).resolve()), "TOKEN_SHA256": digest(token.encode()),
                       "OWNER_PID": os.getpid(), "FEATURE_SOURCE": source, "FILE_STATES": states,
                       "DIRECTORY_STATES": directories, "CREATED_UTC": now()}, exclusive=True)
    env = dict(os.environ, AO_REBIRTH_BUILD_STATE=str(active), AO_REBIRTH_BUILD_TOKEN=token, AO_REBIRTH_BUILD_CHILD="1",
               MSBUILDDISABLENODEREUSE="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    try:
        result = subprocess.run(child, cwd=root, env=env, check=False)
        attempt.update(EXIT_CODE=result.returncode, FINISHED_UTC=now(), VALIDATION_RESULT="FAIL")
        if result.returncode == 0:
            if feature_source(root) != source or content_states(profile["CANONICAL_GAMEDATA_ROOT"]) != (states, directories):
                raise ValueError("Feature source or selected content changed during validation")
            if source_only_tool and not (active.parent / "build-observations").exists():
                observations = {"WRAPPER_ENTERED": False, "PRODUCT_HOOKS": []}
            else:
                observations = collect_build_observations(active)
            if not observations["PRODUCT_HOOKS"] and not source_only_tool:
                raise ValueError("Feature validation did not observe the product compiler guard")
            if project is None and (not observations["WRAPPER_ENTERED"] or not
                    {"ChatEngine.WinNet10", "LoginEngine.WinNet10", "WorldEngine", "ZoneEngine_New"} <= set(observations["PRODUCT_HOOKS"])):
                raise ValueError("Approved feature build wrapper did not compile all four engines")
            outputs = {checked(root, name) for name in OUTPUTS if (Path(root) / name).is_file()}
            if project is not None and (project.parent / "bin").is_dir():
                outputs.update(path for path in (project.parent / "bin").rglob(project.stem + ".dll") if path.is_file())
            if source_only_tool:
                tool = checked(root, "Tools/MissionDaoValidation/bin/Release/net10.0/MissionDaoValidation.dll"
                    if source_only_dao else
                    "Tools/WindowsLocalPackage/Tests/WindowsLocalPackageValidation/bin/Release/net48/WindowsLocalPackageValidation.exe")
                state = file_state(tool)
                tool_hash = digest(tool.read_bytes())
                if not state[2] or file_state(tool) != state:
                    raise ValueError("Source-only validation assembly changed during measurement")
                attempt["SOURCE_ONLY_VALIDATION_TOOL"] = {"path": tool.relative_to(root).as_posix(),
                    "bytes": state[2], "sha256": tool_hash,
                    "METHOD": ("EXISTING_CHESTS_ONLY_WRAPPER_COMPILES_LINKED_PERSISTENCE_SOURCES"
                               if source_only_dao else "EXACT_WINDOWS_PACKAGE_TOOL_COMPILES_OFFLINE_VALIDATION_SOURCES")}
                outputs.add(tool)
            attempt["AVAILABLE_OUTPUTS_POST_COMMAND"] = [{"path": path.relative_to(root).as_posix(),
                    "bytes": path.stat().st_size, "sha256": digest(path.read_bytes())} for path in sorted(outputs)]
            attempt.update(VALIDATION_RESULT="PASS", PRODUCT_COMPILER_HOOKS=observations["PRODUCT_HOOKS"])
        return result.returncode
    except Exception as error:
        attempt.update(VALIDATION_RESULT="FAIL", VALIDATION_FAILURE_TYPE=type(error).__name__)
        raise
    finally:
        attempt.setdefault("FINISHED_UTC", now())
        write_json(bundle / "feature-validation.json", attempt, exclusive=True)
        active.unlink(missing_ok=True)
        print("FEATURE_VALIDATION_RECEIPT=" + (bundle / "feature-validation.json").relative_to(root).as_posix())
        print("DEPLOYABLE=NO; WINDOWS_USER_ACCEPTED=NO")


def verify_build_token(root, profile, entrypoint=None, product=None, publishing=False):
    state_path = Path(os.environ.get("AO_REBIRTH_BUILD_STATE", ""))
    state_root = Path(profile["STATE_ROOT"]).resolve()
    if not state_path.is_file() or not state_path.resolve().is_relative_to(state_root):
        raise ValueError("Direct product MSBuild lacks a live governed build attempt")
    state = read_json(state_path)
    token = os.environ.get("AO_REBIRTH_BUILD_TOKEN", "")
    if not token or digest(token.encode()) != state["TOKEN_SHA256"]:
        raise ValueError("Build capability is missing or forged")
    pid, visited = os.getpid(), set()
    while pid and pid not in visited and pid != state["OWNER_PID"]:
        visited.add(pid)
        pid = process_parent(pid)
    if not pid or pid != state["OWNER_PID"]:
        raise ValueError("Build attempt is stale or not an ancestor of this compiler")
    purpose = state.get("BUILD_PURPOSE", "PRODUCTION_RELEASE")
    if profile.get("FEATURE_ONLY") and purpose != "FEATURE_VALIDATION":
        raise ValueError("A development-only profile cannot authorize a release")
    if purpose == "FEATURE_VALIDATION":
        if publishing:
            raise ValueError("Feature validation cannot publish production output")
        if state.get("REPOSITORY_ROOT") != str(Path(root).resolve()):
            raise ValueError("Feature capability belongs to another checkout")
        if feature_source(root) != state["FEATURE_SOURCE"]:
            raise ValueError("Feature source changed during validation")
    elif purpose == "PRODUCTION_RELEASE":
        tooling_sha = state.get("WINDOWS_PATCH_TOOL_SOURCE_SHA")
        if tooling_sha:
            if publishing or entrypoint or product in PATCH_ENGINE_PRODUCTS:
                raise ValueError("ZoneEngine-only Windows patch cannot publish or build another engine")
            source_exact(root, state["PUBLIC_MASTER_SHA"], profile.get("LOCAL_CONFIG_OVERRIDES", ()), tooling_sha)
        else:
            source_exact(root, state["PUBLIC_MASTER_SHA"], profile.get("LOCAL_CONFIG_OVERRIDES", ()))
    else:
        raise ValueError("Unknown build capability purpose")
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    actual, directories = content_states(canonical)
    if actual != state["FILE_STATES"] or directories != state["DIRECTORY_STATES"]:
        raise ValueError("Canonical file set/state changed during build")
    observations = []
    if entrypoint:
        if entrypoint != "NewZoneEngineBuild/build.cmd":
            raise ValueError("Unknown governed build entrypoint")
        observations.append(("WRAPPER", entrypoint))
    if product:
        if not re.fullmatch(r"[A-Za-z0-9_.-]+", product):
            raise ValueError("Unknown product compiler hook")
        observations.append(("PRODUCT", product))
    event_root = state_path.parent / "build-observations"
    if event_root.is_symlink() or getattr(event_root, "is_junction", lambda: False)():
        raise ValueError("Build observation directory link rejected")
    event_root.mkdir(exist_ok=True)
    state_hash = digest(state_path.read_bytes())
    for kind, name in observations:
        write_json(event_root / (uuid.uuid4().hex + ".json"),
                   {"STATE_SHA256": state_hash, "KIND": kind, "NAME": name,
                    "OBSERVED_PID": os.getpid(), "OBSERVED_AT_UTC": now()}, exclusive=True)
    return state


def collect_build_observations(state_path):
    """Aggregate immutable per-hook events after the approved build child has exited."""
    state_path = Path(state_path)
    state, state_hash = read_json(state_path), digest(state_path.read_bytes())
    event_root = checked(state_path.parent, "build-observations")
    wrapper, products = False, set()
    for path in sorted(event_root.iterdir()):
        event = read_json(checked(event_root, path.name))
        if (set(event) != {"STATE_SHA256", "KIND", "NAME", "OBSERVED_PID", "OBSERVED_AT_UTC"}
                or event["STATE_SHA256"] != state_hash
                or type(event["OBSERVED_PID"]) is not int or event["OBSERVED_PID"] <= 0
                or timestamp(event["OBSERVED_AT_UTC"]) < timestamp(state["CREATED_UTC"])):
            raise ValueError("Build observation does not bind immutable live capability")
        if event["KIND"] == "WRAPPER" and event["NAME"] == "NewZoneEngineBuild/build.cmd":
            wrapper = True
        elif event["KIND"] == "PRODUCT" and re.fullmatch(r"[A-Za-z0-9_.-]+", event["NAME"]):
            products.add(event["NAME"])
        else:
            raise ValueError("Unknown governed build observation")
    return {"WRAPPER_ENTERED": wrapper, "PRODUCT_HOOKS": sorted(products)}


def measured_binaries(root, names):
    binaries = []
    for name in names:
        output = checked(root, name)
        before = file_state(output)
        output_hash = digest(output.read_bytes())
        if file_state(output) != before:
            raise ValueError("Windows output changed during final measurement")
        binaries.append({"path": name, "bytes": before[2], "sha256": output_hash})
    return binaries


def data_only_source_changes(root, base, candidate):
    public_ancestor(root, base, candidate)
    raw = git(root, "--no-replace-objects", "diff", "--no-ext-diff", "--no-renames", "--name-only", "-z",
              base, candidate, "--")
    changed = sorted(path for path in raw.decode("utf-8").split("\0") if path)
    for path in changed:
        if path.startswith("GameData/") and runtime_content_path(path[len("GameData/"):]):
            continue
        if re.fullmatch(r"GameData\.Packed/(?:index\.json|[0-9]+\.xz)", path):
            continue
        if path not in DATA_ONLY_VALIDATION_PATHS and not (path.startswith("docs/") and path.endswith(".md")):
            raise ValueError("DATA_ONLY binary reuse cannot include changed runtime or build inputs: " + path)
    return changed


def data_only_binary_match(attempt, prior_build, prior_startup):
    def identities(receipt):
        rows = receipt["BINARIES"]
        if len(rows) != len(OUTPUTS) or {row["path"] for row in rows} != set(OUTPUTS):
            raise ValueError("DATA_ONLY reuse requires each of the eight accepted Windows outputs")
        return {row["path"]: (row["bytes"], row["sha256"]) for row in rows}
    if not identities(attempt) == identities(prior_build) == identities(prior_startup):
        raise ValueError("Current Windows binary bytes differ from the accepted build and startup")


def validate_runtime_catalogs(root, profile, bundle, attempt, plan):
    contract = release_catalog_contract()
    required = contract.required_catalog_paths(root)
    rows = read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"]))
    result = catalog_manifest_validation(required, rows, plan)
    if contract.verify_runtime_catalogs(root, Path(profile["CANONICAL_GAMEDATA_ROOT"]), runtime_content_path) != required:
        raise ValueError("Required runtime catalog validation scope changed")
    return result


def scoped_data_only_request(root, path):
    request = read_json(ignored_content_evidence(root, path))
    required = {"FORMAT_VERSION", "BASELINE_ACCEPTANCE", "RECOVERY_PUBLIC_ADDITIONS", "CONTENT_PATHS", "CONTENT_EXPECTATIONS",
                "CONSUMER_PATHS", "APPROVAL"}
    if (not isinstance(request, dict) or not required <= set(request)
            or set(request) - required or request["FORMAT_VERSION"] != 1
            or set(request["CONTENT_PATHS"]) != {"PUBLIC_PRODUCT_DATA", "PRIVATE_CONTENT_UPSTREAM"}):
        raise ValueError("Scoped DATA_ONLY selection schema differs")
    selected = []
    for authority, paths in request["CONTENT_PATHS"].items():
        if not isinstance(paths, list) or paths != sorted(set(paths)):
            raise ValueError("Scoped content paths must be unique and ordered")
        for name in paths:
            relative(name)
            if not runtime_content_path(name):
                raise ValueError("Scoped content must be admitted runtime data")
            selected.append((authority, name))
    if not selected or len({name.casefold() for _, name in selected}) != len(selected):
        raise ValueError("Scoped content ownership must be explicit and unambiguous")
    additions = request["RECOVERY_PUBLIC_ADDITIONS"]
    consumers = request["CONSUMER_PATHS"]
    if (not isinstance(additions, list) or additions != sorted(set(additions))
            or not isinstance(consumers, list) or not consumers or consumers != sorted(set(consumers))):
        raise ValueError("Ordered recovery paths and reviewed consumer closure required")
    approval = request["APPROVAL"]
    if (set(approval) != {"BY", "INSTRUCTION_PATH", "INSTRUCTION_SHA256", "TEXT"}
            or approval["BY"] != "Mike" or not isinstance(approval["TEXT"], str)):
        raise ValueError("Actual owner instruction required for the scoped content selection")
    instruction = ignored_content_evidence(root, approval["INSTRUCTION_PATH"]).read_bytes()
    if (digest(instruction) != approval["INSTRUCTION_SHA256"]
            or approval["TEXT"].replace("\r\n", "\n") not in instruction.decode("utf-8-sig").replace("\r\n", "\n")
            or "DATA_ONLY" not in approval["TEXT"] or any(name not in approval["TEXT"] for _, name in selected)):
        raise ValueError("Scoped selection differs from the actual owner instruction")
    for name in additions:
        relative(name)
        if not runtime_content_path(name):
            raise ValueError("Recovery additions must be admitted public runtime content")
    for name in consumers:
        relative(name)
        if not name.startswith("AORebirth/") or not name.endswith(".cs"):
            raise ValueError("Reviewed runtime consumer source paths required")
    return request, instruction


def scoped_baseline_evidence(bundle, prior, acceptance_path):
    paths = prior["descriptors"]
    accepted = prior["acceptance"]
    values = {"ACCEPTANCE": Path(acceptance_path), "BUILD_ATTEMPT": paths["attempt_path"],
              "STARTUP_RECEIPT": paths["windows_path"],
              "ACCEPTANCE_EVIDENCE": load_descriptor(Path(acceptance_path).parent, accepted["EXPLICIT_ACCEPTANCE_EVIDENCE"])}
    return {key: stash(bundle, "scoped-baseline/" + key.lower() + ".json", path.read_bytes())
            for key, path in values.items()}


def scoped_before_image(bundle, name, old_bundle, old_plan, path, data):
    """Reuse an immutable receipt payload; never hardlink mutable canonical data."""
    for row in old_plan.get("CHANGES", []):
        if row["PATH"] != path:
            continue
        for field in ("CANONICAL_BEFORE", "CANONICAL_AFTER"):
            if row.get(field) and load_optional(old_bundle, row[field]) == data:
                source = load_descriptor(old_bundle, row[field])
                target = checked(bundle, name, exists=False)
                target.parent.mkdir(parents=True, exist_ok=True)
                try:
                    os.link(source, target)
                except OSError:
                    return stash(bundle, name, data)
                return descriptor(bundle, target)
    return stash(bundle, name, data)


def validate_scoped_data_only(bundle, plan, *, portable=False):
    proof = plan.get("SCOPED_DATA_ONLY")
    if proof is None:
        return
    expected = {"FORMAT_VERSION", "AUTHORITY_PUBLIC_SHA", "RUNTIME_PUBLIC_SHA", "AUTHORITY_CONTENT_SHA",
                "SOURCE_AUTHORITY_SNAPSHOTS", "REQUEST", "INSTRUCTION", "BASELINE", "BASELINE_MANIFEST",
                "BASELINE_RECONCILIATION", "RECORDED_STATE", "RECORDED_RECONCILIATION", "RECORDED_MANIFEST",
                "RECOVERY_ADDITIONS", "DRIFT_BEFORE_IMAGES", "BEFORE_FILE_STATES", "CONSUMERS", "DEFERRED_SOURCE_CHANGES"}
    if not isinstance(proof, dict) or set(proof) != expected or proof["FORMAT_VERSION"] != 1:
        raise ValueError("Scoped DATA_ONLY proof schema differs")
    if "PRIOR_LOCAL_RECONCILIATION" in plan:
        raise ValueError("Scoped recovery must anchor its exact accepted checkpoint without replaying history")
    request = read_json(load_descriptor(bundle, proof["REQUEST"]))
    instruction = load_descriptor(bundle, proof["INSTRUCTION"]).read_bytes()
    approval = request["APPROVAL"]
    if (approval["BY"] != "Mike" or digest(instruction) != approval["INSTRUCTION_SHA256"]
            or approval["TEXT"].replace("\r\n", "\n") not in instruction.decode("utf-8-sig").replace("\r\n", "\n")):
        raise ValueError("Scoped DATA_ONLY owner evidence changed")
    baseline = proof["BASELINE"]
    accepted = read_json(load_descriptor(bundle, baseline["ACCEPTANCE"]))
    original = read_json(load_descriptor(bundle, proof["BASELINE_RECONCILIATION"]))
    baseline_rows = read_json(load_descriptor(bundle, proof["BASELINE_MANIFEST"]))
    # Historical receipts bound the installed source and a separate data revision.
    # New scoped builds retain the baseline for binary checks and select the
    # entire verified public commit for both the target source and its data.
    single_revision = proof["AUTHORITY_PUBLIC_SHA"] == proof["AUTHORITY_CONTENT_SHA"]
    target = proof["AUTHORITY_PUBLIC_SHA"] if single_revision else proof["RUNTIME_PUBLIC_SHA"]
    if (request["BASELINE_ACCEPTANCE"]["SHA256"] != baseline["ACCEPTANCE"]["SHA256"]
            or original["WINDOWS_GAMEDATA_MANIFEST"] != accepted["WINDOWS_GAMEDATA_MANIFEST"]
            or validate_manifest(baseline_rows) != accepted["WINDOWS_GAMEDATA_MANIFEST"]
            or proof["RUNTIME_PUBLIC_SHA"] != accepted["PUBLIC_MASTER_SHA"]
            or plan["PUBLIC_MASTER_SHA"] != target
            or plan["CONTENT_DUMP_SHA"] != proof["AUTHORITY_CONTENT_SHA"]):
        raise ValueError("Scoped DATA_ONLY accepted runtime/content baseline differs")
    baseline_attempt = read_json(load_descriptor(bundle, baseline["BUILD_ATTEMPT"]))
    if (baseline_attempt["RECONCILIATION"]["SHA256"] != proof["BASELINE_RECONCILIATION"]["SHA256"]
            or baseline_attempt["CANONICAL_MANIFEST"]["SHA256"] != proof["BASELINE_MANIFEST"]["SHA256"]):
        raise ValueError("Scoped DATA_ONLY baseline descriptors changed")
    # Reuse the established exact acceptance/startup/authorization checks. This context
    # is only verifier input; it is never written or represented as a new receipt.
    source = Path(__file__).resolve().parents[1]
    changed = data_only_source_changes(source, proof["RUNTIME_PUBLIC_SHA"], target) if single_revision else []
    validate_data_only_reuse(source, bundle, {
        "WINDOWS_DATA_ONLY_REUSE": {**baseline, "PUBLIC_NON_RUNTIME_CHANGES": changed},
        "PUBLIC_MASTER_SHA": target,
        "WINDOWS_GAMEDATA_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"],
        "BUILD_STARTED_UTC": now(), "BINARIES": baseline_attempt["BINARIES"]})
    current = {row["path"]: row for row in baseline_rows}
    source_before = {role: dict(snapshot["AFTER"]) for role, snapshot in original["SOURCE_SNAPSHOTS"].items()}
    authority = proof["SOURCE_AUTHORITY_SNAPSHOTS"]
    if set(authority) != {"PUBLIC_PRODUCT_DATA", "PRIVATE_CONTENT_UPSTREAM"}:
        raise ValueError("Both current content authorities required")
    additions = proof["RECOVERY_ADDITIONS"]
    if [row["path"] for row in additions] != request["RECOVERY_PUBLIC_ADDITIONS"]:
        raise ValueError("Checkpoint recovery addition selection differs")
    for row in additions:
        validate_manifest([row])
        path = row["path"]
        if (path in current or not runtime_content_path(path)
                or authority["PUBLIC_PRODUCT_DATA"].get(path) != {key: row[key] for key in ("blob", "size")}):
            raise ValueError("Checkpoint recovery is not an exact current public addition")
        current[path] = row
        source_before["PUBLIC_PRODUCT_DATA"][path] = {key: row[key] for key in ("blob", "size")}
    before = read_json(load_descriptor(bundle, plan["BEFORE_MANIFEST"]))
    file_states = read_json(load_descriptor(bundle, proof["BEFORE_FILE_STATES"]))
    if (set(file_states) != {row["path"] for row in before}
            or any(not isinstance(file_states[row["path"]], list) or len(file_states[row["path"]]) != 5
                   or file_states[row["path"]][2] != row["size"] for row in before)):
        raise ValueError("Recovered canonical file-state evidence differs from its complete manifest")
    if sorted(current.values(), key=lambda row: row["path"]) != before:
        raise ValueError("Canonical drift is not covered by accepted bytes and current public additions")
    recorded = read_json(load_descriptor(bundle, proof["RECORDED_STATE"]))
    old_plan = read_json(load_descriptor(bundle, proof["RECORDED_RECONCILIATION"]))
    recorded_rows = read_json(load_descriptor(bundle, proof["RECORDED_MANIFEST"]))
    if (recorded["APPLIED_RECONCILIATION_SHA256"] != proof["RECORDED_RECONCILIATION"]["SHA256"]
            or old_plan["CANONICAL_MANIFEST"]["SHA256"] != proof["RECORDED_MANIFEST"]["SHA256"]
            or any(recorded[key] != old_plan[key] for key in TUPLE)
            or validate_manifest(recorded_rows) != recorded["WINDOWS_GAMEDATA_MANIFEST"]):
        raise ValueError("Recorded checkpoint identity changed during recovery")
    old = {row["path"]: row for row in recorded_rows}
    drift = sorted(path for path in old.keys() | current.keys() if old.get(path) != current.get(path))
    if [row["PATH"] for row in proof["DRIFT_BEFORE_IMAGES"]] != drift:
        raise ValueError("Checkpoint recovery omits an actual before-image")
    for row in proof["DRIFT_BEFORE_IMAGES"]:
        actual = row["IDENTITY"] if portable else content_identity(load_optional(bundle, row["CONTENT"]), row["PATH"])
        if actual != current.get(row["PATH"]) or row["IDENTITY"] != actual:
            raise ValueError("Checkpoint recovery before-image differs from observed canonical bytes")
        if portable and row["CONTENT"] != (None if actual is None else {key: actual[key] for key in ("size", "sha256", "blob")}):
            raise ValueError("Portable checkpoint before-image identity differs")
    selected = request["CONTENT_PATHS"]
    if set(selected) != set(source_before):
        raise ValueError("Scoped source ownership differs")
    deferred = {}
    for role, before_source in source_before.items():
        after_source = dict(before_source)
        paths = selected[role]
        if paths != sorted(set(paths)):
            raise ValueError("Scoped source paths are duplicated")
        if (set(request["CONTENT_EXPECTATIONS"][role]) != set(paths)
                or any(request["CONTENT_EXPECTATIONS"][role][path] != authority[role].get(path) for path in paths)):
            raise ValueError("Validated selected content identities changed")
        for path in paths:
            if not runtime_content_path(path) or path not in approval["TEXT"]:
                raise ValueError("Unapproved scoped runtime path")
            if path in authority[role]:
                after_source[path] = authority[role][path]
            else:
                after_source.pop(path, None)
        snapshot = plan["SOURCE_SNAPSHOTS"][role]
        if snapshot["BEFORE"] != before_source or snapshot["AFTER"] != after_source:
            raise ValueError("Selected content closure differs from current authenticated authority")
        deferred[role] = [{"PATH": path, "STATUS": action} for path, action in changes(after_source, authority[role])]
    if single_revision and (any(deferred.values()) or authority["PRIVATE_CONTENT_UPSTREAM"]
                            or selected["PRIVATE_CONTENT_UPSTREAM"]):
        raise ValueError("Scoped GameData must equal the entire selected public tree")
    if proof["DEFERRED_SOURCE_CHANGES"] != deferred:
        raise ValueError("Scoped selection hides a deferred authority change")
    consumers = proof["CONSUMERS"]
    if ([row["PATH"] for row in consumers] != request["CONSUMER_PATHS"] or not consumers
            or any(not patch_hash(row["RUNTIME_BLOB"], 40) or row["RUNTIME_BLOB"] != row["AUTHORITY_BLOB"] for row in consumers)):
        raise ValueError("Selected runtime consumer compatibility changed")
    source = Path(__file__).resolve().parents[1]
    public_ancestor(source, proof["RUNTIME_PUBLIC_SHA"], proof["AUTHORITY_PUBLIC_SHA"])
    for row in consumers:
        for revision, field in ((proof["RUNTIME_PUBLIC_SHA"], "RUNTIME_BLOB"), (proof["AUTHORITY_PUBLIC_SHA"], "AUTHORITY_BLOB")):
            if git(source, "rev-parse", revision + ":" + row["PATH"]).decode().strip() != row[field]:
                raise ValueError("Scoped consumer evidence differs from authoritative Git history")
    selected_paths = {path for paths in selected.values() for path in paths}
    after = read_json(load_descriptor(bundle, plan["CANONICAL_MANIFEST"]))
    actual_delta = {path for path, _ in changes({row['path']: row for row in before}, {row['path']: row for row in after})}
    if actual_delta != selected_paths:
        raise ValueError("Physical DATA_ONLY delta must equal the complete approved path selection")


def prepare_scoped_data_only(root, profile, request_path, resolutions=None, *, source_root=None, bundle_path=None):
    request_path = ignored_content_evidence(root, request_path)
    source = source_root or root
    request, instruction = scoped_data_only_request(root, request_path)
    baseline_path = ignored_content_evidence(root, request["BASELINE_ACCEPTANCE"]["PATH"])
    if digest(baseline_path.read_bytes()) != request["BASELINE_ACCEPTANCE"]["SHA256"]:
        raise ValueError("Scoped DATA_ONLY baseline acceptance changed")
    prior = load_accepted_release(root, baseline_path, selected_checkpoint=True)
    public, dump, public_fetch, dump_fetch = fresh_sources(source, profile)
    runtime = prior["acceptance"]["PUBLIC_MASTER_SHA"]
    public_ancestor(source, runtime, public)
    target = public if public == dump else runtime
    if public == dump:
        data_only_source_changes(source, runtime, public)
        if request["CONTENT_PATHS"]["PRIVATE_CONTENT_UPSTREAM"] or resolutions:
            raise ValueError("Select only committed public GameData for a scoped DATA_ONLY release")
    authority = {role: tree_files(source, profile, role, sha) for role, sha in
                 (("PUBLIC_PRODUCT_DATA", public), ("PRIVATE_CONTENT_UPSTREAM", dump))}
    if (set(request["CONTENT_EXPECTATIONS"]) != set(authority)
            or any(set(request["CONTENT_EXPECTATIONS"][role]) != set(paths)
                   or any(request["CONTENT_EXPECTATIONS"][role][path] != authority[role].get(path) for path in paths)
                   for role, paths in request["CONTENT_PATHS"].items())):
        raise ValueError("Validated selected content identities changed")
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    rows, states = inventory(canonical)
    by_path = {row["path"]: row for row in rows}
    if bundle_path is None:
        bundle = Path(profile["STATE_ROOT"]) / ("attempt-" + uuid.uuid4().hex)
        bundle.mkdir()
    else:
        bundle = Path(bundle_path).resolve(strict=True)
        if (bundle.parent != Path(profile["STATE_ROOT"]).resolve()
                or not re.fullmatch(r"attempt-[0-9a-f]{32}", bundle.name) or not bundle.is_dir() or any(bundle.iterdir())):
            raise ValueError("Scoped output must be a fresh empty monitored bundle within release state")
    write_json(bundle / "before-manifest.json", rows)
    write_json(bundle / "before-file-states.json", states)
    recorded_path = Path(profile["STATE_ROOT"]) / "canonical-state.json"
    recorded = read_json(recorded_path)
    old_bundle = Path(recorded["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
    if not old_bundle.is_relative_to(Path(profile["STATE_ROOT"]).resolve()):
        raise ValueError("Recorded checkpoint escaped release state")
    old_plan_path = old_bundle / "reconciliation.json"
    old_plan = read_json(old_plan_path)
    proof = {"FORMAT_VERSION": 1, "AUTHORITY_PUBLIC_SHA": public, "RUNTIME_PUBLIC_SHA": runtime,
        "AUTHORITY_CONTENT_SHA": dump, "SOURCE_AUTHORITY_SNAPSHOTS": authority,
        "REQUEST": stash(bundle, "scope/request.json", Path(request_path).read_bytes()),
        "INSTRUCTION": stash(bundle, "scope/owner-instruction.txt", instruction),
        "BASELINE": scoped_baseline_evidence(bundle, prior, baseline_path),
        "BASELINE_MANIFEST": stash(bundle, "scope/accepted-manifest.json", load_descriptor(prior["descriptors"]["bundle"], prior["build_attempt"]["CANONICAL_MANIFEST"]).read_bytes()),
        "BASELINE_RECONCILIATION": stash(bundle, "scope/accepted-reconciliation.json", load_descriptor(prior["descriptors"]["bundle"], prior["build_attempt"]["RECONCILIATION"]).read_bytes()),
        "RECORDED_STATE": stash(bundle, "scope/recorded-state.json", recorded_path.read_bytes()),
        "RECORDED_RECONCILIATION": stash(bundle, "scope/recorded-reconciliation.json", old_plan_path.read_bytes()),
        "RECORDED_MANIFEST": stash(bundle, "scope/recorded-manifest.json", load_descriptor(old_bundle, old_plan["CANONICAL_MANIFEST"]).read_bytes()),
        "BEFORE_FILE_STATES": descriptor(bundle, bundle / "before-file-states.json"),
        "RECOVERY_ADDITIONS": [by_path[path] for path in request["RECOVERY_PUBLIC_ADDITIONS"]],
        "DRIFT_BEFORE_IMAGES": [], "CONSUMERS": [], "DEFERRED_SOURCE_CHANGES": {}}
    old_rows = {row["path"]: row for row in read_json(load_descriptor(bundle, proof["RECORDED_MANIFEST"]))}
    for path in sorted(old_rows.keys() | by_path.keys()):
        if old_rows.get(path) != by_path.get(path):
            payload = checked(canonical, path, exists=False)
            proof["DRIFT_BEFORE_IMAGES"].append({"PATH": path, "IDENTITY": by_path.get(path),
                "CONTENT": scoped_before_image(bundle, "recovery-before/" + str(len(proof["DRIFT_BEFORE_IMAGES"])),
                    old_bundle, old_plan, path, payload.read_bytes() if payload.is_file() else None)})
    for path in request["CONSUMER_PATHS"]:
        proof["CONSUMERS"].append({"PATH": path,
            "RUNTIME_BLOB": git(source, "rev-parse", runtime + ":" + path).decode().strip(),
            "AUTHORITY_BLOB": git(source, "rev-parse", public + ":" + path).decode().strip()})
    snapshots = {role: {"BASE_SHA": row["CURRENT_SHA"], "CURRENT_SHA": dump if role == "PRIVATE_CONTENT_UPSTREAM" else target,
                       "BEFORE": dict(row["AFTER"]), "AFTER": dict(row["AFTER"])}
                 for role, row in prior["reconciliation"]["SOURCE_SNAPSHOTS"].items()}
    for row in proof["RECOVERY_ADDITIONS"]:
        for phase in ("BEFORE", "AFTER"):
            snapshots["PUBLIC_PRODUCT_DATA"][phase][row["path"]] = {key: row[key] for key in ("blob", "size")}
    def payload(role, row):
        return None if row is None else source_blob(source, profile, role, row["blob"])

    projected, records = {}, []
    target_rows = dict(by_path)
    for role, paths in request["CONTENT_PATHS"].items():
        snapshot = snapshots[role]
        for path in paths:
            base_row, target_row = snapshot["BEFORE"].get(path), authority[role].get(path)
            base, incoming = payload(role, base_row), payload(role, target_row)
            private = checked(canonical, path, exists=False)
            private = private.read_bytes() if private.is_file() else None
            resolved = (resolutions or {}).get(role + ":" + path, {})
            result = merge_bytes(base, incoming, private, resolved)
            if path in profile.get("PROTECTED_GENERATED_FILES", ()) and private != result:
                raise ValueError("Scoped selection changes protected generated content")
            if target_row is None:
                snapshot["AFTER"].pop(path, None)
            else:
                snapshot["AFTER"][path] = target_row
            prefix = "scoped-payload/" + str(len(records)) + "/"
            records.append({"AUTHORITY": role, "PATH": path, "STATUS": "A" if base is None else "D" if incoming is None else "M",
                **{key: stash(bundle, prefix + key.lower(), value) for key, value in
                   (("UPSTREAM_BEFORE", base), ("UPSTREAM_AFTER", incoming), ("CANONICAL_BEFORE", private), ("CANONICAL_AFTER", result))},
                "RESOLUTIONS": resolved})
            projected[path] = result
            if result is None:
                target_rows.pop(path, None)
            else:
                target_rows[path] = content_identity(result, path)
        proof["DEFERRED_SOURCE_CHANGES"][role] = [{"PATH": path, "STATUS": action} for path, action in changes(snapshot["AFTER"], authority[role])]
    target_rows = sorted(target_rows.values(), key=lambda row: row["path"])
    if public == dump:
        verify_repository_gamedata(source, public, target_rows)
    write_json(bundle / "manifest.json", target_rows)
    plan = {"FORMAT_VERSION": 1, "PUBLIC_MASTER_SHA": target, "CONTENT_DUMP_SHA": dump,
        "CANONICAL_BEFORE_MANIFEST": validate_manifest(rows), "WINDOWS_GAMEDATA_MANIFEST": validate_manifest(target_rows),
        "SOURCE_SNAPSHOTS": snapshots, "CHANGES": records, "PROTECTED_GENERATED_FILES": profile.get("PROTECTED_GENERATED_FILES", []),
        "BEFORE_MANIFEST": descriptor(bundle, bundle / "before-manifest.json"),
        "CANONICAL_MANIFEST": descriptor(bundle, bundle / "manifest.json"), "SCOPED_DATA_ONLY": proof}
    if "GENERATED_ITEMS_PROVENANCE" in prior["reconciliation"]:
        plan["GENERATED_ITEMS_PROVENANCE"] = prior["reconciliation"]["GENERATED_ITEMS_PROVENANCE"]
    validate_reconciliation(bundle, plan)
    write_json(bundle / "reconciliation.json", plan)
    started = now()
    attempt_id = uuid.uuid4().hex
    for fetch in (public_fetch, dump_fetch):
        fetch["ATTEMPT_ID"] = attempt_id
    public_fetch["SELECTED_SHA"] = target
    attempt = {"FORMAT_VERSION": 1, **{key: plan[key] for key in TUPLE}, "LOCAL_WINDOWS_SOURCE_SHA": target,
        "ATTEMPT_ID": attempt_id, "ATTEMPT_STARTED_UTC": min(public_fetch["FETCHED_AT_UTC"], dump_fetch["FETCHED_AT_UTC"]),
        "PUBLIC_FETCH": public_fetch, "CONTENT_DUMP_FETCH": dump_fetch, "CREATED_UTC": started,
        "WINDOWS_BUILD": "NOT_RUN", "WINDOWS_USER_ACCEPTED": "NO", "CONTENT_SOURCE_WORKTREE": str(source),
        "RECONCILIATION": descriptor(bundle, bundle / "reconciliation.json"), "CANONICAL_MANIFEST": plan["CANONICAL_MANIFEST"],
        "LAUNCHER_SHA256": digest((source / "start-engines.ps1").read_bytes()), "PHASE_TIMINGS": {},
        "WINDOWS_SCOPED_DATA_ONLY": content_identity(encoded(proof))}
    write_json(bundle / "prepared.json", attempt)
    write_json(Path(profile["STATE_ROOT"]) / "latest-plan.json", {"BUNDLE": str(bundle), "PLAN_SHA256": digest(encoded(plan))})
    return bundle, attempt, plan, projected, states


def apply_scoped_data_only(root, profile, request_path, approved, *, source_root=None):
    request_path = ignored_content_evidence(root, request_path)
    latest = read_json(Path(profile["STATE_ROOT"]) / "latest-plan.json")
    bundle = Path(latest["BUNDLE"]).resolve(strict=True)
    if not bundle.is_relative_to(Path(profile["STATE_ROOT"]).resolve()):
        raise ValueError("Scoped plan escaped release state")
    plan = read_json(bundle / "reconciliation.json")
    if digest(encoded(plan)) != approved or latest["PLAN_SHA256"] != approved:
        raise ValueError("Fresh scoped plan differs from the approved plan")
    proof = plan.get("SCOPED_DATA_ONLY", {})
    request, _ = scoped_data_only_request(root, request_path)
    if digest(Path(request_path).read_bytes()) != proof["REQUEST"]["SHA256"]:
        raise ValueError("Approved scoped selection changed")
    source = source_root or root
    public, dump, _, _ = fresh_sources(source, profile)
    if (public, dump) != (proof["AUTHORITY_PUBLIC_SHA"], proof["AUTHORITY_CONTENT_SHA"]):
        raise ValueError("Scoped content authority changed before activation")
    if digest((Path(profile["STATE_ROOT"]) / "canonical-state.json").read_bytes()) != proof["RECORDED_STATE"]["SHA256"]:
        raise ValueError("Recorded canonical checkpoint changed before recovery")
    validate_reconciliation(bundle, plan)
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    states = read_json(load_descriptor(bundle, proof["BEFORE_FILE_STATES"]))
    current, _ = content_states(canonical)
    if {key: list(value) for key, value in current.items()} != states:
        raise ValueError("Canonical file identities changed before scoped reconciliation")
    applied = []
    temporary = None
    try:
        for row in plan["CHANGES"]:
            path = row["PATH"]
            target = checked(canonical, path, exists=False)
            data = load_optional(bundle, row["CANONICAL_AFTER"])
            applied.append(row)
            if data is None:
                target.unlink()
            else:
                target.parent.mkdir(parents=True, exist_ok=True)
                temporary = target.with_name(target.name + ".release-contract-tmp")
                if temporary.exists():
                    raise ValueError("Canonical temporary path already exists")
                temporary.write_bytes(data)
                os.replace(temporary, target)
                temporary = None
        target_rows = read_json(bundle / "manifest.json")
        after_states, _ = content_states(canonical)
        if set(after_states) != {row["path"] for row in target_rows}:
            raise ValueError("Scoped reconciliation file set differs")
        changed = {row["PATH"] for row in plan["CHANGES"]}
        for row in target_rows:
            path = row["path"]
            if path not in changed:
                if list(after_states[path]) != states[path]:
                    raise ValueError("Unchanged canonical file identity drifted: " + path)
            elif content_identity(checked(canonical, path).read_bytes(), path) != row:
                raise ValueError("Activated scoped content differs: " + path)
        write_json(bundle / "applied-file-states.json", after_states)
        summary = summarize_reconciliation(bundle, plan)
        write_json(bundle / "reconciliation-summary.json", summary)
        checkpoint_path = Path(profile["STATE_ROOT"]) / "canonical-state.json"
        checkpoint_tmp = bundle / "next-canonical-state.json"
        write_json(checkpoint_tmp, {
            **{key: plan[key] for key in TUPLE}, "APPLIED_RECONCILIATION_BUNDLE": str(bundle),
            "APPLIED_RECONCILIATION_SHA256": digest((bundle / "reconciliation.json").read_bytes())})
        os.replace(checkpoint_tmp, checkpoint_path)
    except Exception:
        if temporary is not None and temporary.is_file():
            temporary.unlink()
        for row in reversed(applied):
            target = checked(canonical, row["PATH"], exists=False)
            data = load_optional(bundle, row["CANONICAL_BEFORE"])
            if data is None:
                target.unlink(missing_ok=True)
            else:
                target.write_bytes(data)
        raise
    print("CANONICAL_GAMEDATA_RECONCILED=YES")
    print("WINDOWS_GAMEDATA_MANIFEST=" + plan["WINDOWS_GAMEDATA_MANIFEST"])
    print("SCOPED_RUNTIME_PATHS=" + str(len(plan["CHANGES"])))
    return bundle


def reuse_scoped_data_only(root, profile, baseline_path, expected_sha256, request_path, *, source_root=None):
    request_path = ignored_content_evidence(root, request_path)
    baseline_path = ignored_content_evidence(root, baseline_path)
    request, _ = scoped_data_only_request(root, request_path)
    if (digest(Path(baseline_path).read_bytes()) != expected_sha256
            or request["BASELINE_ACCEPTANCE"]["SHA256"] != expected_sha256):
        raise ValueError("Scoped Windows reuse baseline changed")
    checkpoint = read_json(Path(profile["STATE_ROOT"]) / "canonical-state.json")
    bundle = Path(checkpoint["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
    if not bundle.is_relative_to(Path(profile["STATE_ROOT"]).resolve()):
        raise ValueError("Scoped checkpoint escaped release state")
    if digest((bundle / "reconciliation.json").read_bytes()) != checkpoint["APPLIED_RECONCILIATION_SHA256"]:
        raise ValueError("Applied scoped checkpoint changed")
    plan = read_json(bundle / "reconciliation-summary.json")
    validate_reconciliation_summary(bundle, plan)
    proof = plan["SCOPED_DATA_ONLY"]
    if digest(Path(request_path).read_bytes()) != proof["REQUEST"]["SHA256"]:
        raise ValueError("Applied scoped selection changed")
    source = source_root or root
    public, dump, public_fetch, dump_fetch = fresh_sources(source, profile)
    if (public, dump) != (proof["AUTHORITY_PUBLIC_SHA"], proof["AUTHORITY_CONTENT_SHA"]):
        raise ValueError("Scoped authority changed before Windows reuse")
    expected_states = read_json(load_descriptor(bundle, proof["BEFORE_FILE_STATES"]))
    actual_states, _ = content_states(profile["CANONICAL_GAMEDATA_ROOT"])
    rows = read_json(bundle / "manifest.json")
    changed = {row["PATH"] for row in plan["CHANGES"]}
    if set(actual_states) != {row["path"] for row in rows}:
        raise ValueError("Applied scoped canonical file set changed")
    for row in rows:
        path = row["path"]
        if path in changed or list(actual_states[path]) != expected_states.get(path):
            if content_identity(checked(Path(profile["CANONICAL_GAMEDATA_ROOT"]), path).read_bytes(), path) != row:
                raise ValueError("Applied scoped canonical bytes changed: " + path)
    attempt = read_json(bundle / "prepared.json")
    attempt["WINDOWS_SCOPED_DATA_ONLY"] = content_identity(encoded(proof))
    started = now()
    for fetch in (public_fetch, dump_fetch):
        fetch["ATTEMPT_ID"] = attempt["ATTEMPT_ID"]
    public_fetch["SELECTED_SHA"] = plan["PUBLIC_MASTER_SHA"]
    attempt.update(PUBLIC_FETCH=public_fetch, CONTENT_DUMP_FETCH=dump_fetch)
    baseline = proof["BASELINE"]
    prior_build = read_json(load_descriptor(bundle, baseline["BUILD_ATTEMPT"]))
    prior_startup = read_json(load_descriptor(bundle, baseline["STARTUP_RECEIPT"]))
    required = tuple(row["path"] for row in prior_build["WINDOWS_RUNTIME_CATALOG_VALIDATION"])
    attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"] = catalog_manifest_validation(required, rows, plan)
    if attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"] != prior_build["WINDOWS_RUNTIME_CATALOG_VALIDATION"]:
        raise ValueError("Scoped selection changed a required catalog without new reader validation")
    attempt["BINARIES"] = measured_binaries(root, OUTPUTS)
    write_json(bundle / "verified-canonical-file-states.json", actual_states)
    attempt["SCOPED_CANONICAL_FILE_STATES"] = descriptor(bundle, bundle / "verified-canonical-file-states.json")
    data_only_binary_match(attempt, prior_build, prior_startup)
    finished = now()
    changes = data_only_source_changes(source, proof["RUNTIME_PUBLIC_SHA"], plan["PUBLIC_MASTER_SHA"])
    attempt.update(WINDOWS_BUILD="PASS", WINDOWS_BUILD_METHOD=DATA_ONLY_BUILD_METHOD,
        WINDOWS_DATA_ONLY_REUSE={**baseline, "PUBLIC_NON_RUNTIME_CHANGES": changes}, PRODUCT_COMPILER_HOOKS=[],
        APPROVED_BUILD_ENTRYPOINT="reuse-data-only", BUILD_STARTED_UTC=started, BUILD_FINISHED_UTC=finished,
        DEPLOYABLE="NO", RECONCILIATION=descriptor(bundle, bundle / "reconciliation-summary.json"))
    attempt["PHASE_TIMINGS"].update(WINDOWS_COMPILATION_SECONDS=0,
        WINDOWS_BINARY_REUSE_VERIFICATION_SECONDS=round((timestamp(finished) - timestamp(started)).total_seconds(), 3))
    attempt["WINDOWS_CONTENT_VALIDATION"] = {"METHOD": "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT",
        "SUMMARY_SHA256": attempt["RECONCILIATION"]["SHA256"], "LOCAL_REPLAY_SHA256": plan["LOCAL_REPLAY_SHA256"],
        "CANONICAL_MANIFEST": plan["WINDOWS_GAMEDATA_MANIFEST"], "VALIDATED_AT_UTC": finished}
    require_successful_attempt(bundle, attempt, repository_root=source)
    write_json(bundle / "build-attempt.json", attempt, exclusive=True)
    print("BUILD_ATTEMPT_RECEIPT=" + (bundle / "build-attempt.json").relative_to(root).as_posix())
    print("WINDOWS_BUILD_METHOD=" + DATA_ONLY_BUILD_METHOD)
    print("WINDOWS_USER_ACCEPTED=NO")
    return bundle


def reuse_data_only_windows(root, profile, baseline_path, expected_sha256):
    baseline_path = Path(baseline_path).resolve(strict=True)
    raw = baseline_path.read_bytes()
    if not patch_hash(expected_sha256, 64) or digest(raw) != expected_sha256:
        raise ValueError("Approved DATA_ONLY Windows acceptance digest differs")
    prior = load_accepted_release(baseline_path.parent, baseline_path, selected_checkpoint=True)
    if prior["acceptance"].get("WINDOWS_USER_ACCEPTED") != "YES":
        raise ValueError("DATA_ONLY reuse requires the prior explicit Windows acceptance")
    bundle, attempt, plan, _, states = intake(root, profile)
    if (plan["CANONICAL_BEFORE_MANIFEST"] != plan["WINDOWS_GAMEDATA_MANIFEST"]
            or attempt["WINDOWS_GAMEDATA_MANIFEST"] == prior["acceptance"]["WINDOWS_GAMEDATA_MANIFEST"]):
        raise ValueError("DATA_ONLY reuse requires changed and fully reconciled canonical GameData")
    started = now()
    changed = data_only_source_changes(root, prior["acceptance"]["PUBLIC_MASTER_SHA"], attempt["PUBLIC_MASTER_SHA"])
    attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"] = validate_runtime_catalogs(root, profile, bundle, attempt, plan)
    attempt["BINARIES"] = measured_binaries(root, OUTPUTS)
    data_only_binary_match(attempt, prior["build_attempt"], prior["windows"])
    if content_states(profile["CANONICAL_GAMEDATA_ROOT"])[0] != states:
        raise ValueError("Canonical file set or state changed during Windows binary reuse verification")
    summary = summarize_reconciliation(bundle, plan)
    write_json(bundle / "reconciliation-summary.json", summary, exclusive=True)
    path = prior["descriptors"]
    evidence = dict(
        ACCEPTANCE=stash(bundle, "data-only-prior-acceptance.json", raw),
        BUILD_ATTEMPT=stash(bundle, "data-only-prior-build.json", path["attempt_path"].read_bytes()),
        STARTUP_RECEIPT=stash(bundle, "data-only-prior-startup.json", path["windows_path"].read_bytes()),
        ACCEPTANCE_EVIDENCE=stash(bundle, "data-only-prior-human-acceptance.json",
            load_descriptor(baseline_path.parent, prior["acceptance"]["EXPLICIT_ACCEPTANCE_EVIDENCE"]).read_bytes()),
        PUBLIC_NON_RUNTIME_CHANGES=changed,
    )
    finished = now()
    attempt.update(WINDOWS_BUILD="PASS", WINDOWS_BUILD_METHOD=DATA_ONLY_BUILD_METHOD,
                   WINDOWS_DATA_ONLY_REUSE=evidence, PRODUCT_COMPILER_HOOKS=[],
                   APPROVED_BUILD_ENTRYPOINT="reuse-data-only", BUILD_STARTED_UTC=started, BUILD_FINISHED_UTC=finished,
                   DEPLOYABLE="NO", RECONCILIATION=descriptor(bundle, bundle / "reconciliation-summary.json"))
    attempt["PHASE_TIMINGS"].update(WINDOWS_COMPILATION_SECONDS=0,
        WINDOWS_BINARY_REUSE_VERIFICATION_SECONDS=round((timestamp(finished) - timestamp(started)).total_seconds(), 3))
    attempt["WINDOWS_CONTENT_VALIDATION"] = {"METHOD": "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT",
        "SUMMARY_SHA256": attempt["RECONCILIATION"]["SHA256"], "LOCAL_REPLAY_SHA256": summary["LOCAL_REPLAY_SHA256"],
        "CANONICAL_MANIFEST": attempt["WINDOWS_GAMEDATA_MANIFEST"], "VALIDATED_AT_UTC": finished}
    require_successful_attempt(bundle, attempt, repository_root=root)
    receipt = bundle / "build-attempt.json"
    write_json(receipt, attempt, exclusive=True)
    print("BUILD_ATTEMPT_RECEIPT=" + receipt.relative_to(root).as_posix())
    print("WINDOWS_BUILD_METHOD=" + DATA_ONLY_BUILD_METHOD)
    print("WINDOWS_USER_ACCEPTED=NO")
    print("DEPLOYABLE=NO")


def load_windows_patch_baseline(selection, baseline_path, expected):
    baseline_path = Path(baseline_path).resolve(strict=True)
    if not patch_hash(expected, 64) or digest(baseline_path.read_bytes()) != expected:
        raise ValueError("Approved Windows reuse baseline SHA-256 differs")
    prior = load_accepted_release(baseline_path.parent, baseline_path, selected_checkpoint=True)
    if digest(baseline_path.read_bytes()) != expected:
        raise ValueError("Approved Windows reuse baseline changed during validation")
    accepted = prior["acceptance"]
    if any(accepted[key] != selection["INSTALLED_" + field] for key, field in
           (("PUBLIC_MASTER_SHA", "PUBLIC_SHA"), ("CONTENT_DUMP_SHA", "CONTENT_DUMP_SHA"),
            ("WINDOWS_GAMEDATA_MANIFEST", "GAMEDATA_MANIFEST"))):
        raise ValueError("Windows reuse baseline differs from the verified installed patch base")
    return prior


def reuse_windows_inputs(root, bundle, prior, baseline_path):
    unchanged = tuple(name for name in OUTPUTS if name not in PATCH_OUTPUTS)
    reused = measured_binaries(root, unchanged)
    if {row["path"]: row for row in reused} != {row["path"]: row for row in prior["build_attempt"]["BINARIES"]
                                                if row["path"] in unchanged}:
        raise ValueError("Reused Windows binaries differ from the accepted baseline")
    return reused, {
        "ACCEPTANCE": stash(bundle, "reused-windows-acceptance.json", Path(baseline_path).read_bytes()),
        "BUILD_ATTEMPT": stash(bundle, "reused-windows-build.json", prior["descriptors"]["attempt_path"].read_bytes()),
        "STARTUP_RECEIPT": stash(bundle, "reused-windows-startup.json", prior["descriptors"]["windows_path"].read_bytes()),
    }


def compiler_capability(bundle, attempt, states, directories, source_sha, tool_sha):
    token = uuid.uuid4().hex + uuid.uuid4().hex
    active = bundle / "active.json"
    capability = {"TOKEN_SHA256": digest(token.encode()), "OWNER_PID": os.getpid(),
                  "PUBLIC_MASTER_SHA": source_sha, "FILE_STATES": states,
                  "DIRECTORY_STATES": directories, "CREATED_UTC": now()}
    if tool_sha:
        capability["WINDOWS_PATCH_TOOL_SOURCE_SHA"] = tool_sha
    write_json(active, capability, exclusive=True)
    env = dict(os.environ, AO_REBIRTH_BUILD_STATE=str(active), AO_REBIRTH_BUILD_TOKEN=token,
               AO_REBIRTH_BUILD_CHILD="1")
    attempt["BUILD_STARTED_UTC"] = now()
    return active, env


def zone_command():
    dotnet = Path(os.environ.get("ProgramFiles", r"C:\Program Files")) / "dotnet/dotnet.exe"
    return [str(dotnet), "build", PATCH_ENTRYPOINT, "-c", "Debug", "--no-incremental", "--nologo", "/m:1", "/nr:false"]


def compile_projection(root, profile, bundle, attempt, states, tool_sha):
    current, directories = content_states(profile["CANONICAL_GAMEDATA_ROOT"])
    if current != states:
        raise ValueError("Canonical files changed before compilation")
    source = attempt["LOCAL_WINDOWS_SOURCE_SHA"]
    source_exact(root, source, (), tool_sha)
    active, env = compiler_capability(bundle, attempt, states, directories, source, tool_sha)
    try:
        result = subprocess.run(zone_command(), cwd=root, env=env, timeout=300, check=False)
        attempt["WINDOWS_BUILD_EXIT_CODE"] = result.returncode
        attempt["BUILD_FINISHED_UTC"] = now()
        attempt["PHASE_TIMINGS"]["WINDOWS_COMPILATION_SECONDS"] = round(
            (timestamp(attempt["BUILD_FINISHED_UTC"]) - timestamp(attempt["BUILD_STARTED_UTC"])).total_seconds(), 3)
        if result.returncode:
            raise ValueError("ZoneEngine patch compilation failed")
        observed = collect_build_observations(active)
        products = set(observed["PRODUCT_HOOKS"])
        if observed["WRAPPER_ENTERED"] or "ZoneEngine_New" not in products or products & PATCH_ENGINE_PRODUCTS:
            raise ValueError("Scoped build must compile only ZoneEngine and dependencies")
        source_exact(root, source, (), tool_sha)
        attempt.update(PRODUCT_COMPILER_HOOKS=observed["PRODUCT_HOOKS"], APPROVED_BUILD_ENTRYPOINT=PATCH_ENTRYPOINT,
                       WINDOWS_BUILD="PASS")
    finally:
        active.unlink(missing_ok=True)


def run_build(root, profile, child, patch=None, reuse=None):
    if patch is None:
        approved = [os.environ.get("ComSpec", r"C:\Windows\System32\cmd.exe"), "/d", "/c",
                    str(Path(root) / "NewZoneEngineBuild/build.cmd")]
    else:
        approved = zone_command()
    if len(child) != len(approved) or any(os.path.normcase(os.path.normpath(actual)) != os.path.normcase(os.path.normpath(expected))
                                        for actual, expected in zip(child, approved)):
        raise ValueError("run-build may invoke only the tracked approved build entrypoint without overrides")
    if patch is None:
        bundle, attempt, plan, projected, states = intake(root, profile)
    else:
        if reuse is None:
            raise ValueError("ZoneEngine-only build requires the approved Windows artifact baseline")
        selection = read_patch_selection(patch[0], patch[1])
        prior = load_windows_patch_baseline(selection, *reuse)
        bundle, attempt, plan, projected, states = intake(root, profile, patch=patch, reused_context=prior)
    combined = patch is not None and selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH"
    if not combined and plan["CANONICAL_BEFORE_MANIFEST"] != plan["WINDOWS_GAMEDATA_MANIFEST"]:
        raise ValueError("Approved content A/M/D must be reconciled before Windows build; inspect latest-plan.json")
    attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"] = validate_runtime_catalogs(root, profile, bundle, attempt, plan)
    current_states, directories = content_states(profile["CANONICAL_GAMEDATA_ROOT"])
    if current_states != states:
        raise ValueError("Canonical file set/state changed before compilation")
    if patch is not None:
        reused, reuse_evidence = reuse_windows_inputs(root, bundle, prior, reuse[0])
        if reuse_evidence["ACCEPTANCE"]["SHA256"] != reuse[1]:
            raise ValueError("Approved Windows reuse baseline changed before compilation")
        attempt["WINDOWS_REUSED_OUTPUTS"] = reuse_evidence
    active, env = compiler_capability(bundle, attempt, states, directories, attempt["PUBLIC_MASTER_SHA"],
                                      patch[2] if patch else None)
    try:
        result = subprocess.run(child, cwd=root, env=env, check=False)
        attempt["WINDOWS_BUILD_EXIT_CODE"] = result.returncode
        attempt["BUILD_FINISHED_UTC"] = now()
        attempt["PHASE_TIMINGS"]["WINDOWS_COMPILATION_SECONDS"] = round(
            (timestamp(attempt["BUILD_FINISHED_UTC"]) - timestamp(attempt["BUILD_STARTED_UTC"])).total_seconds(), 3)
        if result.returncode:
            attempt["WINDOWS_BUILD"] = "FAIL"
        else:
            observed = collect_build_observations(active)
            required = {"ChatEngine.WinNet10", "LoginEngine.WinNet10", "WorldEngine", "ZoneEngine_New"}
            products = set(observed["PRODUCT_HOOKS"])
            if patch is None:
                if observed.get("WRAPPER_ENTERED") is not True or not required <= products:
                    raise ValueError("Approved wrapper and all four product compiler hooks were not observed")
                attempt["APPROVED_BUILD_ENTRYPOINT"] = "NewZoneEngineBuild/build.cmd"
                source_exact(root, attempt["PUBLIC_MASTER_SHA"], profile.get("LOCAL_CONFIG_OVERRIDES", ()))
            else:
                if observed.get("WRAPPER_ENTERED") is not False or "ZoneEngine_New" not in products or products & PATCH_ENGINE_PRODUCTS:
                    raise ValueError("Only the selected ZoneEngine compiler and its dependencies may run")
                attempt["APPROVED_BUILD_ENTRYPOINT"] = PATCH_ENTRYPOINT
                source_exact(root, attempt["PUBLIC_MASTER_SHA"], profile.get("LOCAL_CONFIG_OVERRIDES", ()), patch[2])
            attempt["PRODUCT_COMPILER_HOOKS"] = observed["PRODUCT_HOOKS"]
            after, _ = inventory(profile["CANONICAL_GAMEDATA_ROOT"])
            if validate_manifest(after) != attempt["WINDOWS_GAMEDATA_MANIFEST"]:
                raise ValueError("Canonical content mutated during compilation")
            binaries = measured_binaries(root, OUTPUTS)
            if patch is not None:
                if [row for row in binaries if row["path"] not in PATCH_OUTPUTS] != reused:
                    raise ValueError("A reused Windows output changed during ZoneEngine compilation")
                attempt["WINDOWS_BINARY_BUILD_SCOPE"] = {
                    row["path"]: ("BUILT" if row["path"] in PATCH_OUTPUTS else "REUSED") for row in binaries
                }
            attempt["BINARIES"] = binaries
            if combined:
                summary = plan
            else:
                summary = summarize_reconciliation(bundle, plan, selected_patch=patch is not None)
                if patch is not None:
                    old_summary = prior["reconciliation"]
                    summary["PRIOR_CHECKPOINT"] = {key: old_summary[key] for key in (*TUPLE, "LOCAL_REPLAY_SHA256")}
                    validate_reconciliation_summary(bundle, summary, selected_patch=True)
                write_json(bundle / "reconciliation-summary.json", summary, exclusive=True)
            attempt["RECONCILIATION"] = descriptor(bundle, bundle / "reconciliation-summary.json")
            attempt["WINDOWS_CONTENT_VALIDATION"] = {"METHOD": "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT",
                        "SUMMARY_SHA256": attempt["RECONCILIATION"]["SHA256"],
                        "LOCAL_REPLAY_SHA256": summary["LOCAL_REPLAY_SHA256"],
                        "CANONICAL_MANIFEST": attempt["WINDOWS_GAMEDATA_MANIFEST"], "VALIDATED_AT_UTC": now()}
            attempt["WINDOWS_BUILD"] = "PASS"
        write_json(bundle / "build-attempt.json", attempt, exclusive=True)
        print("BUILD_ATTEMPT_RECEIPT=" + (bundle / "build-attempt.json").relative_to(root).as_posix())
        print("WINDOWS_USER_ACCEPTED=NO")
        return result.returncode
    except Exception as error:
        if not (bundle / "build-attempt.json").exists():
            attempt.update(WINDOWS_BUILD="FAIL", BUILD_FINISHED_UTC=now(), VALIDATION_FAILURE_TYPE=type(error).__name__)
            write_json(bundle / "build-attempt.json", attempt, exclusive=True)
        raise
    finally:
        active.unlink(missing_ok=True)


def content_identity(data, path=None):
    if data is None:
        return None
    result = {"size": len(data), "sha256": digest(data), "blob": blob(data)}
    return {"path": path, **result} if path is not None else result


def summarize_reconciliation(bundle, reconciliation, *, selected_patch=False):
    """Export identities only after the ignored local three-way payload replay succeeds."""
    validate_reconciliation(bundle, reconciliation, selected_patch=selected_patch)
    records = []
    for change in reconciliation["CHANGES"]:
        approvals = {}
        for pointer, resolution in change["RESOLUTIONS"].items():
            approvals[pointer] = {key: resolution[key] for key in ("ACTION", "INPUT_HASHES", "APPROVAL")}
            if resolution["ACTION"] == "RESOLVED_VALUE":
                approvals[pointer]["RESOLVED_VALUE_SHA256"] = value_hash(resolution["VALUE"])
        records.append({**{key: change[key] for key in ("AUTHORITY", "PATH", "STATUS")},
                        **{key: content_identity(load_optional(bundle, change[key]),
                                                change["PATH"] if key.startswith("CANONICAL_") else None)
                           for key in ("UPSTREAM_BEFORE", "UPSTREAM_AFTER", "CANONICAL_BEFORE", "CANONICAL_AFTER")},
                        "RESOLUTION_APPROVALS": approvals})
    summary = {key: reconciliation[key] for key in ("FORMAT_VERSION", *TUPLE, "CANONICAL_BEFORE_MANIFEST",
                "SOURCE_SNAPSHOTS", "PROTECTED_GENERATED_FILES", "BEFORE_MANIFEST", "CANONICAL_MANIFEST")}
    summary.update(PROOF_KIND="PORTABLE_MEASURED_RECONCILIATION_V1", CHANGES=records,
                   LOCAL_REPLAY_SHA256=digest(encoded(reconciliation)))
    for key in ("REQUIRED_CURRENT_CATALOGS", "GENERATED_ITEMS_PROVENANCE", "GENERATED_SURFACES_PROVENANCE", "SCOPED_DATA_ONLY"):
        if key in reconciliation:
            summary[key] = reconciliation[key]
    if "SCOPED_DATA_ONLY" in summary:
        proof = dict(summary["SCOPED_DATA_ONLY"])
        proof["DRIFT_BEFORE_IMAGES"] = [{**row, "CONTENT": None if row["IDENTITY"] is None else
            {key: row["IDENTITY"][key] for key in ("size", "sha256", "blob")}} for row in proof["DRIFT_BEFORE_IMAGES"]]
        summary["SCOPED_DATA_ONLY"] = proof
    if "CATALOG_RESTORATIONS" in reconciliation:
        summary["CATALOG_RESTORATIONS"] = []
        for row in reconciliation["CATALOG_RESTORATIONS"]:
            justification = "SOURCE_CONTRACT" if "SOURCE_CONTRACT" in row else "APPROVAL"
            item = {**{key: row[key] for key in ("AUTHORITY", "PATH", justification)},
                **{key: content_identity(load_optional(bundle, row[key]), row["PATH"])
                   for key in ("CANONICAL_BEFORE", "CANONICAL_AFTER")}}
            if "ENTRIES" in row:
                item.update(ENTRIES=row["ENTRIES"], ENTRY_PROOF=row["ENTRY_PROOF"],
                    UPSTREAM_CURRENT=content_identity(load_optional(bundle, row["UPSTREAM_CURRENT"])))
            summary["CATALOG_RESTORATIONS"].append(item)
    if "GENERATED_ITEMS_ADOPTION" in reconciliation:
        summary["GENERATED_ITEMS_ADOPTION"] = {key: content_identity(load_optional(bundle, item), "items.dat")
            for key, item in reconciliation["GENERATED_ITEMS_ADOPTION"].items()}
    if "GENERATED_SURFACES_ADOPTIONS" in reconciliation:
        summary["GENERATED_SURFACES_ADOPTIONS"] = [{"PATH": row["PATH"], "BEFORE_CELLS": row["BEFORE_CELLS"],
            **{key: content_identity(load_optional(bundle, row[key]), row["PATH"])
               for key in ("CANONICAL_BEFORE", "CANONICAL_AFTER")}}
            for row in reconciliation["GENERATED_SURFACES_ADOPTIONS"]]
    if "PRIVATE_CATALOG_ADOPTIONS" in reconciliation:
        summary["PRIVATE_CATALOG_ADOPTIONS"] = [{**{key: row[key] for key in ("PATH", "SHA256", "APPROVAL")},
            "APPROVAL_INSTRUCTION": content_identity(load_optional(bundle, row["APPROVAL_INSTRUCTION"])),
            **{key: content_identity(load_optional(bundle, row[key]), row["PATH"])
               for key in ("CANONICAL_BEFORE", "CANONICAL_AFTER")}}
            for row in reconciliation["PRIVATE_CATALOG_ADOPTIONS"]]
    if "RUNTIME_EXCLUSIONS" in reconciliation:
        summary["RUNTIME_EXCLUSIONS"] = [{"PATH": row["PATH"], "REASON": row["REASON"],
            **{key: content_identity(load_optional(bundle, row[key]), row["PATH"])
               for key in ("CANONICAL_BEFORE", "EXCLUDED_CONTENT")}}
            for row in reconciliation["RUNTIME_EXCLUSIONS"]]
    if "ALREADY_PRESENT_CONTENT" in reconciliation:
        proof = reconciliation["ALREADY_PRESENT_CONTENT"]
        summary["ALREADY_PRESENT_CONTENT"] = {**proof,
            "APPROVAL_INSTRUCTION": content_identity(load_optional(bundle, proof["APPROVAL_INSTRUCTION"]))}
    prior = reconciliation.get("PRIOR_LOCAL_RECONCILIATION")
    if prior:
        prior_path = load_descriptor(Path(prior["STATE_ROOT"]), prior["RECONCILIATION"])
        prior_value = read_json(prior_path)
        summary["PRIOR_CHECKPOINT"] = {**{key: prior_value[key] for key in TUPLE},
                                       "LOCAL_REPLAY_SHA256": digest(encoded(prior_value))}
    validate_reconciliation_summary(bundle, summary, selected_patch=selected_patch)
    return summary


def validate_reconciliation_summary(bundle, summary, *, selected_patch=False):
    required = {"FORMAT_VERSION", *TUPLE, "CANONICAL_BEFORE_MANIFEST", "SOURCE_SNAPSHOTS",
                "PROTECTED_GENERATED_FILES", "BEFORE_MANIFEST", "CANONICAL_MANIFEST", "PROOF_KIND",
                "CHANGES", "LOCAL_REPLAY_SHA256"}
    optional = {"PRIOR_CHECKPOINT", "REQUIRED_CURRENT_CATALOGS", "CATALOG_RESTORATIONS", "GENERATED_ITEMS_PROVENANCE", "GENERATED_ITEMS_ADOPTION", "GENERATED_SURFACES_PROVENANCE", "GENERATED_SURFACES_ADOPTIONS", "PRIVATE_CATALOG_ADOPTIONS", "RUNTIME_EXCLUSIONS", "ALREADY_PRESENT_CONTENT", "SCOPED_DATA_ONLY"}
    if (not required <= set(summary) or set(summary) - required - optional or summary["FORMAT_VERSION"] != 1
            or summary["PROOF_KIND"] != "PORTABLE_MEASURED_RECONCILIATION_V1"
            or not re.fullmatch("[0-9a-f]{64}", summary["LOCAL_REPLAY_SHA256"])):
        raise ValueError("One bounded measured reconciliation summary is required")
    before = read_json(load_descriptor(bundle, summary["BEFORE_MANIFEST"]))
    after = read_json(load_descriptor(bundle, summary["CANONICAL_MANIFEST"]))
    if (validate_manifest(before) != summary["CANONICAL_BEFORE_MANIFEST"]
            or validate_manifest(after) != summary["WINDOWS_GAMEDATA_MANIFEST"]):
        raise ValueError("Complete reconciliation summary manifests differ")
    snapshots, expected = summary["SOURCE_SNAPSHOTS"], set()
    if set(snapshots) != {"PRIVATE_CONTENT_UPSTREAM", "PUBLIC_PRODUCT_DATA"}:
        raise ValueError("Both complete authority snapshots are required")
    for authority, snapshot in snapshots.items():
        if (set(snapshot) != {"BASE_SHA", "CURRENT_SHA", "BEFORE", "AFTER"}
                or any(not re.fullmatch("[0-9a-f]{40}", snapshot[key]) for key in ("BASE_SHA", "CURRENT_SHA"))):
            raise ValueError("Authority snapshot identity differs")
        target = summary["CONTENT_DUMP_SHA" if authority == "PRIVATE_CONTENT_UPSTREAM" else "PUBLIC_MASTER_SHA"]
        if snapshot["CURRENT_SHA"] != target:
            raise ValueError("Authority snapshot does not bind frozen source")
        for state in (snapshot["BEFORE"], snapshot["AFTER"]):
            if not isinstance(state, dict):
                raise ValueError("Complete authority path state required")
            for path, row in state.items():
                relative(path)
                if (set(row) != {"blob", "size"} or type(row["size"]) is not int or row["size"] < 0
                        or not re.fullmatch("[0-9a-f]{40}", row["blob"])):
                    raise ValueError("Authority path identity differs")
        expected |= {(authority, path, action) for path, action in changes(snapshot["BEFORE"], snapshot["AFTER"])}
    if "PRIOR_CHECKPOINT" in summary:
        prior = summary["PRIOR_CHECKPOINT"]
        if (set(prior) != {*TUPLE, "LOCAL_REPLAY_SHA256"}
                or not re.fullmatch("[0-9a-f]{64}", prior["LOCAL_REPLAY_SHA256"])
                or not patch_hash(prior["WINDOWS_GAMEDATA_MANIFEST"], 64)
                or snapshots["PRIVATE_CONTENT_UPSTREAM"]["BASE_SHA"] != prior["CONTENT_DUMP_SHA"]
                or snapshots["PUBLIC_PRODUCT_DATA"]["BASE_SHA"] != prior["PUBLIC_MASTER_SHA"]):
            raise ValueError("Measured canonical checkpoint/source identity differs")
    actual, seen = {row["path"]: row for row in before}, set()
    for change in summary["CHANGES"]:
        if set(change) != {"AUTHORITY", "PATH", "STATUS", "UPSTREAM_BEFORE", "UPSTREAM_AFTER", "CANONICAL_BEFORE", "CANONICAL_AFTER", "RESOLUTION_APPROVALS"}:
            raise ValueError("Bounded content transition schema differs")
        authority, path, action = change["AUTHORITY"], change["PATH"], change["STATUS"]
        relative(path)
        key = authority, path, action
        if key not in expected or key in seen:
            raise ValueError("Unexpected or duplicate authority transition")
        seen.add(key)
        for field, state in (("UPSTREAM_BEFORE", "BEFORE"), ("UPSTREAM_AFTER", "AFTER")):
            identity, source = change[field], snapshots[authority][state].get(path)
            if (identity is None) != (source is None):
                raise ValueError("Upstream addition/removal summary differs")
            if identity is not None and (set(identity) != {"size", "sha256", "blob"}
                    or type(identity["size"]) is not int or identity["size"] < 0
                    or not re.fullmatch("[0-9a-f]{64}", identity["sha256"])
                    or {key: identity[key] for key in ("size", "blob")} != source):
                raise ValueError("Upstream summary blob/size/hash differs")
        for field in ("CANONICAL_BEFORE", "CANONICAL_AFTER"):
            if change[field] is not None:
                validate_manifest([change[field]])
                if change[field]["path"] != path:
                    raise ValueError("Canonical transition path differs")
        if change["CANONICAL_BEFORE"] != actual.get(path):
            raise ValueError("Canonical transition does not bind full before manifest")
        approvals = change["RESOLUTION_APPROVALS"]
        if not isinstance(approvals, dict):
            raise ValueError("Explicit resolution bindings required")
        for pointer, approval in approvals.items():
            fields = {"ACTION", "INPUT_HASHES", "APPROVAL"}
            if approval.get("ACTION") == "RESOLVED_VALUE":
                fields.add("RESOLVED_VALUE_SHA256")
            if (not isinstance(pointer, str) or set(approval) != fields or not approval["APPROVAL"]
                    or approval["ACTION"] not in ("PRESERVE_PRIVATE", "RESOLVED_VALUE")
                    or set(approval["INPUT_HASHES"]) != {"BASE", "UPSTREAM", "PRIVATE"}
                    or any(value != "MISSING" and not re.fullmatch("[0-9a-f]{64}", value)
                           for value in approval["INPUT_HASHES"].values())
                    or ("RESOLVED_VALUE_SHA256" in approval and not re.fullmatch("[0-9a-f]{64}", approval["RESOLVED_VALUE_SHA256"]))):
                raise ValueError("Explicit resolution approval/hash binding differs")
        if path in summary["PROTECTED_GENERATED_FILES"] and change["CANONICAL_BEFORE"] != change["CANONICAL_AFTER"]:
            raise ValueError("Required generated/private content changed")
        if change["CANONICAL_AFTER"] is None:
            actual.pop(path, None)
        else:
            actual[path] = change["CANONICAL_AFTER"]
    validate_supplemental_content(bundle, summary, actual, portable=True, selected_patch=selected_patch)
    if seen != expected or sorted(actual.values(), key=lambda row: row["path"]) != after:
        raise ValueError("Complete A/M/D or unrelated canonical path preservation differs")
    verify_already_present_checkpoint(bundle, summary, before, after,
        summary.get("PRIOR_CHECKPOINT", {}).get("WINDOWS_GAMEDATA_MANIFEST"),
        portable=True, selected_patch=selected_patch)
    validate_scoped_data_only(bundle, summary, portable=True)
    return after


def export_accepted_bundle(repository_root, bundle, acceptance_path):
    """Copy only the fixed portable metadata/evidence graph; raw replay scratch stays local."""
    context = load_accepted_release(repository_root, acceptance_path)
    acceptance, windows, attempt = context["acceptance"], context["windows"], context["build_attempt"]
    summary = context["reconciliation"]
    files = {Path(acceptance_path).relative_to(bundle).as_posix()}
    objects = (acceptance, windows, attempt, summary)
    def collect(value):
        if isinstance(value, dict):
            if set(value) == {"PATH", "SHA256"}:
                files.add(load_descriptor(bundle, value).relative_to(bundle).as_posix())
            else:
                for nested in value.values():
                    collect(nested)
        elif isinstance(value, list):
            for nested in value:
                collect(nested)
    for value in objects:
        collect(value)
    files.update(windows["EVIDENCE"])
    target = bundle.parent / ("portable-" + attempt["ATTEMPT_ID"])
    target.mkdir()
    for name in sorted(files):
        source, destination = checked(bundle, name), target.joinpath(*relative(name).parts)
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, destination)
    result = target / Path(acceptance_path).relative_to(bundle)
    load_accepted_release(repository_root, result)
    return result


def attempt_patch_selection(bundle, attempt):
    selection_item = attempt.get("WINDOWS_PATCH_SELECTION")
    if selection_item is None:
        if any(key in attempt for key in ("WINDOWS_PATCH_TOOL_SOURCE_SHA", "WINDOWS_REUSED_OUTPUTS", "WINDOWS_BINARY_BUILD_SCOPE")):
            raise ValueError("Windows patch build is missing its exact approved selection")
        return None
    selection_path = load_descriptor(bundle, selection_item)
    selection = read_patch_selection(selection_path, selection_item["SHA256"])
    if (selection["TARGET_PUBLIC_SHA"] != attempt["PUBLIC_MASTER_SHA"]
            or selection["TARGET_CONTENT_DUMP_SHA"] != attempt["CONTENT_DUMP_SHA"]
            or selection["TARGET_GAMEDATA_MANIFEST"] != attempt["WINDOWS_GAMEDATA_MANIFEST"]
            or not patch_hash(attempt.get("WINDOWS_PATCH_TOOL_SOURCE_SHA"), 40)):
        raise ValueError("Frozen Windows patch selection differs from its build tuple")
    return selection


def frozen_release_decision(acceptance):
    if acceptance.get("WINDOWS_ACCEPTANCE_METHOD") == PULL_REQUEST_AUTHORIZATION:
        return all(acceptance.get(key) == value for key, value in WAIVED_PACKAGE_AUTHORIZATION.items())
    return acceptance.get("WINDOWS_USER_ACCEPTED") == "YES" and "WINDOWS_APPROVAL_WAIVED" not in acceptance


def validate_windows_reuse(bundle, attempt, selection):
    evidence = attempt.get("WINDOWS_REUSED_OUTPUTS")
    if not isinstance(evidence, dict) or set(evidence) != {"ACCEPTANCE", "BUILD_ATTEMPT", "STARTUP_RECEIPT"}:
        raise ValueError("Patch reuse requires the immutable prior Windows build and startup evidence")
    accepted = read_json(load_descriptor(bundle, evidence["ACCEPTANCE"]))
    prior_build = read_json(load_descriptor(bundle, evidence["BUILD_ATTEMPT"]))
    prior_startup = read_json(load_descriptor(bundle, evidence["STARTUP_RECEIPT"]))
    if (not frozen_release_decision(accepted) or accepted.get("ACCEPTED_BY") != "Mike"
            or accepted.get("BUILD_ATTEMPT_RECEIPT", {}).get("SHA256") != evidence["BUILD_ATTEMPT"]["SHA256"]
            or accepted.get("WINDOWS_RECEIPT", {}).get("SHA256") != evidence["STARTUP_RECEIPT"]["SHA256"]
            or accepted.get("WINDOWS_RECEIPT_SHA256") != evidence["STARTUP_RECEIPT"]["SHA256"]
            or prior_build.get("WINDOWS_BUILD") != "PASS" or prior_startup.get("WINDOWS_STARTUP") != "PASS"):
        raise ValueError("Patch reused outputs lack a valid prior accepted Windows chain")
    for key, field in (("PUBLIC_MASTER_SHA", "PUBLIC_SHA"), ("CONTENT_DUMP_SHA", "CONTENT_DUMP_SHA"),
                       ("WINDOWS_GAMEDATA_MANIFEST", "GAMEDATA_MANIFEST")):
        if not all(value.get(key) == selection["INSTALLED_" + field] for value in (accepted, prior_build, prior_startup)):
            raise ValueError("Patch reuse evidence has a different installed base tuple")
    expected_scope = {path: ("BUILT" if path in PATCH_OUTPUTS else "REUSED") for path in OUTPUTS}
    if attempt.get("WINDOWS_BINARY_BUILD_SCOPE") != expected_scope:
        raise ValueError("Actual Windows output scope must be ZoneEngine-only")
    rows = [{row["path"]: row for row in value.get("BINARIES", []) if row["path"] not in PATCH_OUTPUTS}
            for value in (attempt, prior_build, prior_startup)]
    if rows[0] != rows[1] or rows[0] != rows[2]:
        raise ValueError("Windows reused output bytes differ from the prior build/startup")
    return prior_build


def validate_data_only_reuse(root, bundle, attempt):
    evidence = attempt.get("WINDOWS_DATA_ONLY_REUSE")
    if (root is None or not isinstance(evidence, dict)
            or set(evidence) != {"ACCEPTANCE", "BUILD_ATTEMPT", "STARTUP_RECEIPT", "ACCEPTANCE_EVIDENCE",
                                "PUBLIC_NON_RUNTIME_CHANGES"}):
        raise ValueError("DATA_ONLY reuse requires its prior Windows evidence and public source comparison")
    accepted = read_json(load_descriptor(bundle, evidence["ACCEPTANCE"]))
    build = read_json(load_descriptor(bundle, evidence["BUILD_ATTEMPT"]))
    startup = read_json(load_descriptor(bundle, evidence["STARTUP_RECEIPT"]))
    instruction = read_json(load_descriptor(bundle, evidence["ACCEPTANCE_EVIDENCE"]))
    if (accepted.get("FORMAT_VERSION") != 1 or accepted.get("WINDOWS_USER_ACCEPTED") != "YES"
            or not frozen_release_decision(accepted) or accepted.get("ACCEPTED_BY") != "Mike"
            or accepted["BUILD_ATTEMPT_RECEIPT"]["SHA256"] != evidence["BUILD_ATTEMPT"]["SHA256"]
            or startup["BUILD_ATTEMPT_RECEIPT"]["SHA256"] != evidence["BUILD_ATTEMPT"]["SHA256"]
            or accepted["WINDOWS_RECEIPT"]["SHA256"] != evidence["STARTUP_RECEIPT"]["SHA256"]
            or accepted["WINDOWS_RECEIPT_SHA256"] != evidence["STARTUP_RECEIPT"]["SHA256"]
            or accepted["EXPLICIT_ACCEPTANCE_EVIDENCE"]["SHA256"] != evidence["ACCEPTANCE_EVIDENCE"]["SHA256"]
            or build.get("WINDOWS_BUILD") != "PASS" or startup.get("WINDOWS_STARTUP") != "PASS"
            or startup.get("WINDOWS_BUILD") != "PASS"
            or timestamp(accepted["ACCEPTED_UTC"]) > timestamp(attempt["BUILD_STARTED_UTC"])
            or any(build.get(key) != accepted[key] or startup.get(key) != accepted[key] for key in TUPLE)):
        raise ValueError("DATA_ONLY reuse lacks the prior exact accepted build and startup chain")
    expected = {key: accepted[key] for key in (*TUPLE, "WINDOWS_RECEIPT_SHA256")}
    validate_release_authorization(accepted, startup, instruction, expected)
    if attempt["WINDOWS_GAMEDATA_MANIFEST"] == accepted["WINDOWS_GAMEDATA_MANIFEST"]:
        raise ValueError("DATA_ONLY reuse requires a changed canonical GameData manifest")
    changed = data_only_source_changes(root, accepted["PUBLIC_MASTER_SHA"], attempt["PUBLIC_MASTER_SHA"])
    if evidence["PUBLIC_NON_RUNTIME_CHANGES"] != changed:
        raise ValueError("DATA_ONLY public source comparison differs from the recorded Git inputs")
    data_only_binary_match(attempt, build, startup)


def validate_installed_public_projection(attempt, selection, reconciliation, prior_build):
    checkpoint_public = reconciliation.get("PRIOR_CHECKPOINT", {}).get("PUBLIC_MASTER_SHA")
    installed_public = selection["INSTALLED_PUBLIC_SHA"]
    proof = attempt.get("WINDOWS_INSTALLED_PUBLIC_PROJECTION_REUSE")
    if checkpoint_public == installed_public:
        if proof is not None:
            raise ValueError("Unexpected ancestor public projection reuse")
        return
    snapshot = reconciliation["SOURCE_SNAPSHOTS"]["PUBLIC_PRODUCT_DATA"]
    if (not patch_hash(checkpoint_public, 40) or snapshot["BASE_SHA"] != checkpoint_public
            or proof != {"CANONICAL_BASE_PUBLIC_SHA": checkpoint_public, "INSTALLED_PUBLIC_SHA": installed_public,
                         "SOURCE_PROJECTION_SHA256": digest(encoded(snapshot["BEFORE"])),
                         "INSTALLED_RECONCILIATION_SHA256": prior_build["RECONCILIATION"]["SHA256"]}):
        raise ValueError("Installed scoped build lacks its measured equivalent ancestor content projection")


def require_successful_attempt(bundle, attempt, *, selected_checkpoint=False, repository_root=None):
    if attempt.get("BUILD_PURPOSE", "PRODUCTION_RELEASE") != "PRODUCTION_RELEASE":
        raise ValueError("Feature validation is not a production build or Windows acceptance")
    method = attempt.get("WINDOWS_BUILD_METHOD")
    data_only = method == DATA_ONLY_BUILD_METHOD
    projected = "WINDOWS_RUNTIME_PROJECTION" in attempt
    if (method not in (None, DATA_ONLY_BUILD_METHOD) or data_only != ("WINDOWS_DATA_ONLY_REUSE" in attempt)
            or attempt.get("FORMAT_VERSION") != 1 or attempt.get("WINDOWS_BUILD") != "PASS"
            or (not data_only and attempt.get("WINDOWS_BUILD_EXIT_CODE") != 0) or not attempt.get("BUILD_FINISHED_UTC")
            or not attempt.get("BUILD_STARTED_UTC") or timestamp(attempt["BUILD_STARTED_UTC"]) > timestamp(attempt["BUILD_FINISHED_UTC"])
            or not patch_hash(attempt.get("LOCAL_WINDOWS_SOURCE_SHA"), 40)
            or (not projected and attempt.get("LOCAL_WINDOWS_SOURCE_SHA") != attempt.get("PUBLIC_MASTER_SHA"))):
        raise ValueError("Prepared, failed or unfinished Windows build cannot be accepted")
    selection = attempt_patch_selection(bundle, attempt)
    products = set(attempt.get("PRODUCT_COMPILER_HOOKS", []))
    if data_only:
        entrypoint = "reuse-data-only"
        hooks_match = (selection is None and attempt.get("PRODUCT_COMPILER_HOOKS") == []
                       and attempt.get("WINDOWS_USER_ACCEPTED") == attempt.get("DEPLOYABLE") == "NO"
                       and "WINDOWS_BUILD_EXIT_CODE" not in attempt
                       and attempt.get("PHASE_TIMINGS", {}).get("WINDOWS_COMPILATION_SECONDS") == 0)
    elif selection is None and not projected:
        entrypoint = "NewZoneEngineBuild/build.cmd"
        hooks_match = {"ChatEngine.WinNet10", "LoginEngine.WinNet10", "WorldEngine", "ZoneEngine_New"} <= products
    else:
        entrypoint = PATCH_ENTRYPOINT
        hooks_match = "ZoneEngine_New" in products and not products & PATCH_ENGINE_PRODUCTS
    if (not re.fullmatch("[0-9a-f]{32}", attempt.get("ATTEMPT_ID", ""))
            or attempt.get("APPROVED_BUILD_ENTRYPOINT") != entrypoint or not hooks_match):
        raise ValueError("Successful approved wrapper and product build observations are required")
    if any(not re.fullmatch("[0-9a-f]{40}", attempt.get(key, "")) for key in ("PUBLIC_MASTER_SHA", "CONTENT_DUMP_SHA")):
        raise ValueError("Exact public and dump source SHAs are required")
    for key, field in (("PUBLIC_FETCH", "PUBLIC_MASTER_SHA"), ("CONTENT_DUMP_FETCH", "CONTENT_DUMP_SHA")):
        fetch = attempt.get(key, {})
        expected_role, expected_method = (("PUBLIC_PRODUCT", "GIT_FETCH") if key == "PUBLIC_FETCH"
                                         else ("PUBLIC_PRODUCT_DATA", "GIT_TREE") if attempt["CONTENT_DUMP_SHA"] == attempt["PUBLIC_MASTER_SHA"]
                                         else ("PRIVATE_CONTENT_UPSTREAM", "AUTHENTICATED_GITHUB_API"))
        selected_fetch = key == "PUBLIC_FETCH" and (selection is not None or "WINDOWS_SCOPED_DATA_ONLY" in attempt)
        identity_matches = (patch_hash(fetch.get("TIP_SHA"), 40) and fetch.get("SELECTED_SHA") == attempt[field]
                            if selected_fetch else fetch.get("TIP_SHA") == attempt[field] and "SELECTED_SHA" not in fetch)
        overlay = fetch.get("RELEASE_TOOLING_OVERLAY")
        if selected_fetch and selection is not None and selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH" and fetch.get("TIP_SHA") != attempt[field]:
            validate_release_tooling_overlay(overlay, attempt[field], fetch.get("TIP_SHA"))
        elif overlay is not None:
            raise ValueError("Unexpected public release-tooling overlay")
        if (fetch.get("RESULT") != "SUCCESS" or not identity_matches
                or fetch.get("ATTEMPT_ID") != attempt["ATTEMPT_ID"] or fetch.get("ROLE") != expected_role
                or fetch.get("METHOD") != expected_method or not fetch.get("FETCHED_AT_UTC")
                or not timestamp(attempt["ATTEMPT_STARTED_UTC"]) <= timestamp(fetch["FETCHED_AT_UTC"]) <= timestamp(attempt["BUILD_STARTED_UTC"])):
            raise ValueError("Fresh successful pre-build source/content fetch is required")
    binaries = attempt.get("BINARIES", [])
    if {row["path"] for row in binaries} != set(OUTPUTS) or len(binaries) != len(OUTPUTS):
        raise ValueError("All eight actual current build outputs must be bound")
    for row in binaries:
        if type(row.get("bytes")) is not int or row["bytes"] <= 0 or not re.fullmatch("[0-9a-f]{64}", row.get("sha256", "")):
            raise ValueError("Measured Windows output identity is invalid")
    if data_only:
        validate_data_only_reuse(repository_root, bundle, attempt)
    prior_build = validate_windows_reuse(bundle, attempt, selection) if selection is not None else None
    reconciliation = read_json(load_descriptor(bundle, attempt["RECONCILIATION"]))
    scoped = reconciliation.get("SCOPED_DATA_ONLY")
    if ("WINDOWS_SCOPED_DATA_ONLY" in attempt) != (scoped is not None):
        raise ValueError("Scoped DATA_ONLY declaration and reconciliation differ")
    if scoped is not None and (not data_only
            or content_identity(encoded(scoped)) != attempt["WINDOWS_SCOPED_DATA_ONLY"]
            or attempt["PUBLIC_FETCH"]["TIP_SHA"] != scoped["AUTHORITY_PUBLIC_SHA"]
            or attempt["CONTENT_DUMP_FETCH"]["TIP_SHA"] != scoped["AUTHORITY_CONTENT_SHA"]):
        raise ValueError("Scoped DATA_ONLY frozen authority/runtime selection differs")
    if scoped is not None:
        states = read_json(load_descriptor(bundle, attempt["SCOPED_CANONICAL_FILE_STATES"]))
        expected_rows = read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"]))
        if (set(states) != {row["path"] for row in expected_rows}
                or any(not isinstance(states[row["path"]], list) or len(states[row["path"]]) != 5
                       or states[row["path"]][2] != row["size"] for row in expected_rows)):
            raise ValueError("Scoped canonical state cache differs from the complete target manifest")
    combined = selection is not None and selection["PATCH_CLASS"] == "RUNTIME_CONTENT_PATCH"
    rows = validate_reconciliation_summary(bundle, reconciliation,
                                          selected_patch=not combined and (selection is not None or selected_checkpoint))
    if projected:
        runtime_patch().validate(release_api(), bundle, attempt, rows, reconciliation)
    if combined:
        checkpoint = reconciliation.get("PRIOR_CHECKPOINT", {})
        if (reconciliation["CANONICAL_BEFORE_MANIFEST"] != selection["INSTALLED_GAMEDATA_MANIFEST"]
                or not reconciliation["CHANGES"]
                or checkpoint.get("CONTENT_DUMP_SHA") != selection["INSTALLED_CONTENT_DUMP_SHA"]
                or checkpoint.get("WINDOWS_GAMEDATA_MANIFEST") != selection["INSTALLED_GAMEDATA_MANIFEST"]):
            raise ValueError("Frozen combined patch requires its applied installed-to-target content transition")
        validate_installed_public_projection(attempt, selection, reconciliation, prior_build)
        validate_patch_source_projections(selection, reconciliation)
    elif "WINDOWS_INSTALLED_PUBLIC_PROJECTION_REUSE" in attempt:
        raise ValueError("Unexpected installed public projection reuse")
    if "WINDOWS_RUNTIME_CATALOG_VALIDATION" in attempt:
        catalog_validation = attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"]
        validate_manifest(catalog_validation)
        measured_catalogs = tuple(row["path"] for row in catalog_validation)
        if catalog_validation != catalog_manifest_validation(measured_catalogs, rows, reconciliation):
            raise ValueError("Windows runtime catalog validation differs from the authoritative accepted manifest")
    elif source_declares_runtime_catalog_validation(attempt["PUBLIC_MASTER_SHA"]):
        raise ValueError("Windows runtime catalog validation is required by the accepted source")
    validation = attempt.get("WINDOWS_CONTENT_VALIDATION", {})
    if (set(validation) != {"METHOD", "SUMMARY_SHA256", "LOCAL_REPLAY_SHA256", "CANONICAL_MANIFEST", "VALIDATED_AT_UTC"}
            or validation["METHOD"] != "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT"
            or validation["SUMMARY_SHA256"] != attempt["RECONCILIATION"]["SHA256"]
            or validation["LOCAL_REPLAY_SHA256"] != reconciliation["LOCAL_REPLAY_SHA256"]
            or validation["CANONICAL_MANIFEST"] != attempt["WINDOWS_GAMEDATA_MANIFEST"]
            or timestamp(validation["VALIDATED_AT_UTC"]) < timestamp(attempt["BUILD_FINISHED_UTC"])):
        raise ValueError("Successful Windows local replay and whole-tree measurement attestation required")
    if (any(attempt[key] != reconciliation[key] for key in TUPLE)
            or read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"])) != rows):
        raise ValueError("Build tuple/content reconciliation mismatch")
    generated = reconciliation.get("GENERATED_ITEMS_PROVENANCE")
    if generated and timestamp(generated["CREATED_UTC"]) > timestamp(attempt["BUILD_STARTED_UTC"]):
        raise ValueError("Generated items must be adopted before the actual Windows build")
    surfaces = reconciliation.get("GENERATED_SURFACES_PROVENANCE")
    if surfaces and timestamp(surfaces["CREATED_UTC"]) > timestamp(attempt["BUILD_STARTED_UTC"]):
        raise ValueError("Generated surfaces must be adopted before the actual Windows build")
    return rows, reconciliation


def current_matches(root, profile, bundle, attempt):
    if not attempt["LOCAL_WINDOWS_SOURCE_SHA"] == attempt["PUBLIC_MASTER_SHA"] == attempt["CONTENT_DUMP_SHA"]:
        raise ValueError("Current release startup requires a single public code and GameData revision")
    require_successful_attempt(bundle, attempt, repository_root=root)
    if "WINDOWS_RUNTIME_CATALOG_VALIDATION" not in attempt:
        raise ValueError("Current Windows startup requires runtime catalog validation")
    selection = attempt.get("WINDOWS_PATCH_SELECTION")
    scoped = "WINDOWS_SCOPED_DATA_ONLY" in attempt
    projected = "WINDOWS_RUNTIME_PROJECTION" in attempt
    if projected:
        module = runtime_patch()
        build = module.source_check(release_api(), root, profile, bundle, attempt)
        projection = attempt["WINDOWS_RUNTIME_PROJECTION"]
        if module.output_files(release_api(), root) != projection["ZONE_OUTPUTS"]:
            raise ValueError("Activated dependency closure changed")
        state = read_json(Path(profile["STATE_ROOT"]) / "canonical-state.json")
        if (any(state[key] != attempt[key] for key in TUPLE)
                or Path(state["APPLIED_RECONCILIATION_BUNDLE"]) != bundle or
                state["APPLIED_RECONCILIATION_SHA256"] != projection["PLAN"]["SHA256"]):
            raise ValueError("Activated checkpoint changed")
    elif scoped:
        selected = Path(attempt["CONTENT_SOURCE_WORKTREE"]).resolve(strict=True)
        source = root if selected == Path(root).resolve() else canonical_content_source_worktree(root, selected)
        authority = fresh_public(source, profile)
        proof = read_json(load_descriptor(bundle, attempt["RECONCILIATION"]))["SCOPED_DATA_ONLY"]
        if authority != proof["AUTHORITY_PUBLIC_SHA"]:
            raise ValueError("Scoped startup authority changed")
        source_exact(source, authority, profile.get("LOCAL_CONFIG_OVERRIDES", ()))
        public_ancestor(source, attempt["PUBLIC_MASTER_SHA"], authority)
    elif selection is None:
        source_exact(root, attempt["PUBLIC_MASTER_SHA"], profile.get("LOCAL_CONFIG_OVERRIDES", ()))
    else:
        authority = fresh_public(root, profile)
        verify_patch_source(root, profile, authority, load_descriptor(bundle, selection), selection["SHA256"],
                            attempt["WINDOWS_PATCH_TOOL_SOURCE_SHA"])
    required_catalogs = (tuple(row["path"] for row in read_json(load_descriptor(bundle, proof["BASELINE"]["BUILD_ATTEMPT"]))["WINDOWS_RUNTIME_CATALOG_VALIDATION"])
                         if scoped else release_catalog_contract().required_catalog_paths(build if projected else root))
    measured_catalogs = tuple(row["path"] for row in attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"])
    if measured_catalogs != required_catalogs:
        raise ValueError("Windows runtime catalog validation scope differs from the current source")
    if projected:
        module.check_content(release_api(), Path(profile["CANONICAL_GAMEDATA_ROOT"]),
                             read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"])),
                             read_json(load_descriptor(bundle, projection["STATES"])))
    elif scoped:
        rows = read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"]))
        expected = read_json(load_descriptor(bundle, attempt["SCOPED_CANONICAL_FILE_STATES"]))
        actual, _ = content_states(profile["CANONICAL_GAMEDATA_ROOT"])
        if set(actual) != {row["path"] for row in rows}:
            raise ValueError("Current Windows GameData file set differs from the scoped release")
        for row in rows:
            path = row["path"]
            if list(actual[path]) != expected.get(path) and content_identity(
                    checked(Path(profile["CANONICAL_GAMEDATA_ROOT"]), path).read_bytes(), path) != row:
                raise ValueError("Current Windows GameData bytes differ from the scoped release: " + path)
    else:
        rows, _ = inventory(profile["CANONICAL_GAMEDATA_ROOT"])
        if validate_manifest(rows) != attempt["WINDOWS_GAMEDATA_MANIFEST"]:
            raise ValueError("Current Windows GameData differs from the build handed to Mike")
    for row in attempt["BINARIES"]:
        path = checked(root, row["path"])
        if path.stat().st_size != row["bytes"] or digest(path.read_bytes()) != row["sha256"]:
            raise ValueError("Current Windows binary differs from the completed build")


def validate_startup(bundle, windows, attempt):
    if (windows.get("WINDOWS_BUILD") != "PASS" or windows.get("WINDOWS_STARTUP") != "PASS"
            or windows.get("WINDOWS_PRODUCT_SOURCE_SHA") != attempt["LOCAL_WINDOWS_SOURCE_SHA"]
            or windows.get("WINDOWS_RUNTIME_PROJECTION") != attempt.get("WINDOWS_RUNTIME_PROJECTION")
            or windows.get("WINDOWS_RUNTIME_DIFFS") != 0
            or any(windows.get(key) != attempt[key] for key in TUPLE)
            or windows.get("WINDOWS_PATCH_SELECTION") != attempt.get("WINDOWS_PATCH_SELECTION")
            or windows.get("WINDOWS_BUILD_METHOD") != attempt.get("WINDOWS_BUILD_METHOD")
            or windows.get("WORLD_RECOVERY_COMPLETE") is not True):
        raise ValueError("Actual successful current-tuple Windows startup required")
    if {row["path"]: (row["sha256"], row["bytes"]) for row in windows.get("BINARIES", [])} != {
            row["path"]: (row["sha256"], row["bytes"]) for row in attempt["BINARIES"]}:
        raise ValueError("Startup binary identity differs from actual build")
    evidence = windows.get("EVIDENCE", {})
    for name, expected in evidence.items():
        if digest(checked(bundle, name).read_bytes()) != expected:
            raise ValueError("Raw Windows evidence changed")
    raw = read_json(load_descriptor(bundle, windows["RAW_WINDOWS_RECEIPT"]))
    if (any(raw.get(key) != windows.get(key) for key in (*TUPLE, "WINDOWS_PRODUCT_SOURCE_SHA", "WINDOWS_RUNTIME_DIFFS", "WINDOWS_BUILD", "WINDOWS_STARTUP", "WORLD_EPOCH", "BINARIES"))
            or sorted(raw.get("EVIDENCE", {}).values()) != sorted(evidence.values())):
        raise ValueError("Derived readiness receipt differs from its immutable actual raw receipt")
    ready_paths = [path for path in evidence if PurePosixPath(path).name == "startup-ready.json"]
    world_paths = [path for path in evidence if PurePosixPath(path).name == "world-status.json"]
    observation_paths = [path for path in evidence if PurePosixPath(path).name == "world-status-observation.json"]
    status_paths = [path for path in evidence if PurePosixPath(path).name == "status.log"]
    if any(len(paths) != 1 for paths in (ready_paths, world_paths, observation_paths, status_paths)):
        raise ValueError("Actual startup process/status and raw World evidence required")
    ready, world = read_json(checked(bundle, ready_paths[0])), read_json(checked(bundle, world_paths[0]))
    startup = ready.get("COMMANDS", {}).get("startup", {})
    status = ready.get("COMMANDS", {}).get("status", {})
    if (ready.get("PUBLIC_MASTER_SHA") != attempt["PUBLIC_MASTER_SHA"] or ready.get("FAILURE") is not None
            or startup.get("exit_code") != 0 or status.get("exit_code") != 0
            or not startup.get("started_utc") or timestamp(startup["started_utc"]) < timestamp(attempt["BUILD_FINISHED_UTC"])
            or set(row["engine"] for row in ready.get("HELD_PROCESSES", [])) != {"ChatEngine", "LoginEngine", "WorldEngine", "ZoneEngine_New"}
            or any(row.get("handle_opened") is not True for row in ready["HELD_PROCESSES"])):
        raise ValueError("Startup does not prove a fresh successful measured generation")
    held = ready["HELD_PROCESSES"]
    if len(held) != 4 or len({row.get("pid") for row in held}) != 4:
        raise ValueError("Actual retained startup process identities are incomplete")
    status_text = checked(bundle, status_paths[0]).read_text(encoding="utf-8-sig")
    for row in held:
        engine = row["engine"]
        suffix = next(path for path in OUTPUTS if path.endswith("/" + engine + ".exe")).lower()
        executable = row.get("executable", "").replace("\\", "/").lower()
        if (type(row.get("pid")) is not int or row["pid"] <= 0 or not executable.endswith("/" + suffix)
                or executable != row.get("expected_executable", "").replace("\\", "/").lower()
                or timestamp(row["start_time_utc"]) < timestamp(attempt["BUILD_FINISHED_UTC"])
                or not re.search(r"engine=" + re.escape(engine) + r"\b[^\r\n]*processPid=" + str(row["pid"]) + r"\b[^\r\n]*ownership=PASS", status_text)):
            raise ValueError("Actual current executable/listener ownership is unproven")
    selections = [read_json(load_descriptor(bundle, item)) for item in windows.get("GAMEDATA_SELECTION_EVIDENCE", [])]
    if len(selections) != 4 or {row.get("Engine") for row in selections} != {row["engine"] for row in held}:
        raise ValueError("Measured launcher GameData selection is missing")
    selected_root = windows.get("CANONICAL_GAMEDATA_ROOT_AT_STARTUP", "")
    if not selected_root or read_json(load_descriptor(bundle, windows["STARTUP_GAMEDATA_MANIFEST"])) != read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"])):
        raise ValueError("Started engines are not bound to the complete canonical manifest")
    for selection in selections:
        process = next(row for row in held if row["engine"] == selection["Engine"])
        if (selection.get("Pid") != process["pid"]
                or timestamp(selection["ProcessStartUtc"]) != timestamp(process["start_time_utc"])
                or ntpath.normcase(ntpath.normpath(selection.get("Path", ""))) != ntpath.normcase(ntpath.normpath(process["executable"]))
                or selection.get("BuildAttemptSha256") != windows["BUILD_ATTEMPT_RECEIPT"]["SHA256"]
                or selection.get("PublicMasterSha") != attempt["PUBLIC_MASTER_SHA"]
                or selection.get("GameDataManifest") != attempt["WINDOWS_GAMEDATA_MANIFEST"]
                or selection.get("LauncherSha256") != attempt["LAUNCHER_SHA256"]
                or (selection.get("InheritedOverride") or "").strip()
                or ntpath.normcase(ntpath.normpath(selection.get("ResolvedGameDataRoot", ""))) != ntpath.normcase(ntpath.normpath(selected_root))):
            raise ValueError("Started process used a different data root/overlay/generation/build")
    for name, marker in (("LoginEngine.out.full.log", "LoginEngine GameData root: "),
                         ("ZoneEngine_New.out.delta.log", "GameData ready root=")):
        paths = [path for path in evidence if PurePosixPath(path).name == name]
        if len(paths) != 1:
            raise ValueError("Actual Login/Zone loader-root logs are required")
        matches = [line.split(marker, 1)[1].strip() for line in checked(bundle, paths[0]).read_text(encoding="utf-8-sig").splitlines() if marker in line]
        if name.startswith("Zone"):
            matches = [value.rsplit(" mobs=", 1)[0] for value in matches]
        if not matches or any(ntpath.normcase(ntpath.normpath(value)) != ntpath.normcase(ntpath.normpath(selected_root)) for value in matches):
            raise ValueError("Loader selected GameData differs from the measured canonical root")
    generated = read_json(load_descriptor(bundle, attempt["RECONCILIATION"])).get("GENERATED_ITEMS_PROVENANCE")
    if generated:
        zone_path = next(path for path in evidence if PurePosixPath(path).name == "ZoneEngine_New.out.delta.log")
        zone_text = checked(bundle, zone_path).read_text(encoding="utf-8-sig")
        loaded = re.findall(r"Loaded ([0-9]+) item templates from ([^\r\n]+)", zone_text)
        ready_counts = re.findall(r"ItemTemplateCatalog ready with ([0-9]+) templates", zone_text)
        validation = generated["VALIDATION"]
        expected_path = ntpath.normcase(ntpath.join(selected_root, "items.dat"))
        if (not loaded or not ready_counts or "Failed to load GameData items.dat" in zone_text or "GameData items.dat not found" in zone_text
                or any(int(count) != validation["DECODED_POPULATION"] or ntpath.normcase(ntpath.normpath(path.strip())) != expected_path for count, path in loaded)
                or any(int(count) != validation["DISTINCT_IDS"] for count in ready_counts)):
            raise ValueError("Current ItemTemplateCatalog did not load the regenerated canonical items.dat population")
    current = world.get("world", {})
    roles = {row.get("role") for row in current.get("instances", []) if row.get("connected") is True
             and 0 <= row.get("heartbeatAgeMs", -1) <= windows.get("WORLD_LEASE_TTL_MS", 15000)}
    if current.get("recovering") is not False or current.get("epoch") != windows.get("WORLD_EPOCH") or not {"RoleChat", "RoleZone"} <= roles:
        raise ValueError("Fresh World recovery/current registrations are unproven")
    observation = read_json(checked(bundle, observation_paths[0]))
    if (observation.get("sha256") != digest(checked(bundle, world_paths[0]).read_bytes())
            or observation.get("source") != attempt["PUBLIC_MASTER_SHA"]
            or timestamp(observation["requested_utc"]) < timestamp(startup["started_utc"])
            or timestamp(observation["captured_utc"]) < timestamp(observation["requested_utc"])):
        raise ValueError("Raw World observation is not bound to this fresh startup")


def explicit_mike_acceptance(evidence, expected):
    if (evidence.get("AUTHOR") != "Mike" or evidence.get("ROLE") != "user" or evidence.get("EXPLICIT_ACCEPTANCE") is not True
            or not evidence.get("MESSAGE_ID") or not evidence.get("RECORDED_UTC")
            or any(evidence.get(key) != value for key, value in expected.items())):
        raise ValueError("Explicit Mike acceptance of this exact frozen tuple/receipt is missing")
    timestamp(evidence["RECORDED_UTC"])
    text = evidence.get("TEXT", "").strip().lower().replace("\u2019", "'")
    mode = evidence.get("AUTHORIZATION_MODE")
    if mode is not None:
        if mode != PULL_REQUEST_AUTHORIZATION:
            raise ValueError("Unknown Windows release authorization method")
        public_pr, content_pr = (evidence.get(key) for key in ("SOURCE_PULL_REQUEST", "CONTENT_PULL_REQUEST"))
        if expected["PUBLIC_MASTER_SHA"] == expected["CONTENT_DUMP_SHA"]:
            if (type(public_pr) is not int or public_pr <= 0 or content_pr != public_pr
                    or not re.search(rf"\bfull authorization to build, merge, package, and deploy source pr #{public_pr} including gamedata\b", text)
                    or not re.search(r"\bdo not stop for another manual acceptance\b", text)):
                raise ValueError("Explicit release authority for the product PR including GameData is required")
            return PULL_REQUEST_AUTHORIZATION
        if (type(public_pr) is not int or public_pr <= 0 or type(content_pr) is not int or content_pr <= 0
                or not re.search(rf"\bfull authorization to build, merge, package, and deploy source pr #{public_pr}"
                                 rf" and private gamedata pr #{content_pr}\b", text)
                or not re.search(r"\bdo not stop for another manual acceptance\b", text)):
            raise ValueError("Human instruction must explicitly authorize both identified pull requests and release after automated checks")
        return PULL_REQUEST_AUTHORIZATION
    negative = r"\b(?:haven't|have not|hasn't|has not|didn't|did not|doesn't|does not|don't|do not|not|never|won't|will not|isn't|is not)\s+(?:\w+\s+){0,3}(?:accept(?:ed|ing)?|approv(?:e|ed|ing)|work(?:s|ing)?|pass(?:ed)?|good|ready)\b"
    if re.search(negative, text) or re.search(r"\breject(?:ed|ing)?\b", text):
        raise ValueError("Human evidence does not explicitly accept this build")
    # Questions and isolated approval vocabulary cannot manufacture a human acceptance.
    affirmative = r"(?:^|[.!;\n]\s*)(?:i (?:explicitly )?(?:accept|approve)\b|looks good\b|works on windows\b|working on windows\b|windows works\b|(?:this|it|the build|windows build) (?:works|is good|is accepted|is approved)\b)"
    direct = any("?" not in sentence and re.search(affirmative, sentence)
                 for sentence in re.split(r"(?<=[.!;\n])", text))
    prompted = text in ("yes", "yes.", "accept", "approve") and all(
        value in evidence.get("ACCEPTANCE_PROMPT", "") for value in expected.values())
    if not direct and not prompted:
        raise ValueError("A YES boolean or unrelated human text is not Windows acceptance")


def merged_pull_request_authorization(root, profile, evidence, expected):
    """Authenticate the authorized pull requests against the exact freshly measured release."""
    public_pr = evidence["SOURCE_PULL_REQUEST"]
    content_pr = evidence["CONTENT_PULL_REQUEST"]
    if content_pr != public_pr or expected["PUBLIC_MASTER_SHA"] != expected["CONTENT_DUMP_SHA"]:
        raise ValueError("New releases require one product PR owning both code and GameData")
    response = json.loads(command(["gh", "api", f"repos/{PUBLIC_REPOSITORY}/pulls/{public_pr}"],
                                  cwd=root, role="authorized public pull request"))
    sources = [(role, public_pr, PUBLIC_REPOSITORY, "master", key, response)
               for role, key in (("SOURCE", "PUBLIC_MASTER_SHA"), ("CONTENT", "CONTENT_DUMP_SHA"))]
    observed = {}
    for role, number, repository, branch, key, response in sources:
        base = response.get("base", {})
        if (response.get("number") != number or response.get("merged") is not True
                or response.get("merge_commit_sha") != expected[key] or base.get("ref") != branch
                or base.get("repo", {}).get("full_name", "").casefold() != repository.casefold()
                or timestamp(response["merged_at"]) < timestamp(evidence["RECORDED_UTC"])):
            raise ValueError("Authenticated merged pull request does not match the authorized release tuple")
        observed[role] = {"NUMBER": number, "MERGE_COMMIT_SHA": response["merge_commit_sha"],
                          "MERGED_AT_UTC": response["merged_at"]}
    return observed


def validate_release_authorization(acceptance, windows, evidence, expected):
    method = explicit_mike_acceptance(evidence, expected)
    recorded, accepted = timestamp(evidence["RECORDED_UTC"]), timestamp(acceptance["ACCEPTED_UTC"])
    ready = timestamp(windows["CREATED_UTC"])
    if method != acceptance.get("WINDOWS_ACCEPTANCE_METHOD") or not ready <= accepted or not recorded <= accepted:
        raise ValueError("Human authorization chronology differs from the measured Windows receipt")
    if method is None:
        if recorded < ready or "AUTHORIZED_PULL_REQUESTS" in acceptance:
            raise ValueError("Human acceptance chronology differs from the measured Windows receipt")
        return
    observed = acceptance.get("AUTHORIZED_PULL_REQUESTS", {})
    if set(observed) != {"SOURCE", "CONTENT"}:
        raise ValueError("Both merged pull requests must be bound to the accepted release")
    for role, key in (("SOURCE", "PUBLIC_MASTER_SHA"), ("CONTENT", "CONTENT_DUMP_SHA")):
        row = observed[role]
        if (set(row) != {"NUMBER", "MERGE_COMMIT_SHA", "MERGED_AT_UTC"}
                or row["NUMBER"] != evidence[f"{role}_PULL_REQUEST"]
                or row["MERGE_COMMIT_SHA"] != expected[key]
                or not recorded <= timestamp(row["MERGED_AT_UTC"]) <= ready):
            raise ValueError("Authorized merged pull request identity or chronology differs from release evidence")


def record_startup(root, profile, attempt_path, raw_receipt_path):
    attempt_path = checked(root, Path(attempt_path).as_posix())
    bundle, attempt = attempt_path.parent, read_json(attempt_path)
    current_matches(root, profile, bundle, attempt)
    raw = checked(root, Path(raw_receipt_path).as_posix())
    windows = read_json(raw)
    # Copy only the explicitly named raw evidence into the portable job bundle.
    copied = {}
    for index, (path, expected) in enumerate(windows.get("EVIDENCE", {}).items()):
        source = checked(root, path)
        if digest(source.read_bytes()) != expected:
            raise ValueError("Windows raw evidence digest mismatch")
        target = bundle / "startup-evidence" / str(index) / source.name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
        copied[target.relative_to(bundle).as_posix()] = expected
    windows["EVIDENCE"] = copied
    windows["BUILD_ATTEMPT_RECEIPT"] = descriptor(bundle, attempt_path)
    windows["RAW_WINDOWS_RECEIPT"] = stash(bundle, "raw-windows-receipt.json", raw.read_bytes())
    windows["WINDOWS_USER_ACCEPTED"] = "NO"
    if "WINDOWS_RUNTIME_PROJECTION" in attempt:
        windows["WINDOWS_RUNTIME_PROJECTION"] = attempt["WINDOWS_RUNTIME_PROJECTION"]
    if "WINDOWS_BUILD_METHOD" in attempt:
        windows["WINDOWS_BUILD_METHOD"] = attempt["WINDOWS_BUILD_METHOD"]
    if "WINDOWS_PATCH_SELECTION" in attempt:
        windows["WINDOWS_PATCH_SELECTION"] = attempt["WINDOWS_PATCH_SELECTION"]
    selections = bundle / "startup-selection"
    if not selections.is_dir():
        raise ValueError("Release-mode launcher selection evidence is absent")
    ready_path = next((path for path in copied if PurePosixPath(path).name == "startup-ready.json"), None)
    if ready_path is None:
        raise ValueError("Retained startup generation evidence is absent")
    held = read_json(checked(bundle, ready_path))["HELD_PROCESSES"]
    selected = []
    for path in selections.glob("*.json"):
        value = read_json(path)
        if any(value.get("Engine") == row["engine"] and value.get("Pid") == row["pid"]
               and timestamp(value["ProcessStartUtc"]) == timestamp(row["start_time_utc"]) for row in held):
            selected.append(descriptor(bundle, path))
    windows["GAMEDATA_SELECTION_EVIDENCE"] = selected
    windows["CANONICAL_GAMEDATA_ROOT_AT_STARTUP"] = str(Path(profile["CANONICAL_GAMEDATA_ROOT"]).resolve())
    windows["STARTUP_GAMEDATA_MANIFEST"] = attempt["CANONICAL_MANIFEST"]
    validate_startup(bundle, windows, attempt)
    timings = dict(attempt.get("PHASE_TIMINGS", {}))
    observation_path = next(path for path in copied if PurePosixPath(path).name == "world-status-observation.json")
    observed = read_json(checked(bundle, observation_path))["captured_utc"]
    started = read_json(checked(bundle, ready_path))["COMMANDS"]["startup"]["started_utc"]
    timings["WINDOWS_VALIDATION_SECONDS"] = round((timestamp(observed) - timestamp(started)).total_seconds(), 3)
    windows["PHASE_TIMINGS"] = timings
    target = bundle / "windows-receipt.json"
    write_json(target, windows, exclusive=True)
    print("WINDOWS_USER_ACCEPTED=NO")
    print("STOP_FOR_MIKE_TESTING=YES")
    return target


def accept_windows(root, profile, windows_path, evidence_path):
    windows_path = checked(root, Path(windows_path).as_posix())
    bundle, windows = windows_path.parent, read_json(windows_path)
    attempt_path = load_descriptor(bundle, windows["BUILD_ATTEMPT_RECEIPT"])
    attempt = read_json(attempt_path)
    current_matches(root, profile, bundle, attempt)
    validate_startup(bundle, windows, attempt)
    evidence_path = checked(root, Path(evidence_path).as_posix())
    evidence = read_json(evidence_path)
    expected = {**{key: attempt[key] for key in TUPLE}, "WINDOWS_RECEIPT_SHA256": digest(windows_path.read_bytes())}
    method = explicit_mike_acceptance(evidence, expected)
    authorized = {}
    if method is not None:
        selection = attempt_patch_selection(bundle, attempt)
        if selection is None or selection["PATCH_CLASS"] != "RUNTIME_CONTENT_PATCH":
            raise ValueError("Pull request release authorization requires the scoped reconciled patch build")
        authorized = {**WAIVED_PACKAGE_AUTHORIZATION, "WINDOWS_ACCEPTANCE_METHOD": method,
                      "AUTHORIZED_PULL_REQUESTS": merged_pull_request_authorization(root, profile, evidence, expected)}
    receipt = {"FORMAT_VERSION": 1, **expected, "WINDOWS_USER_ACCEPTED": "YES", "ACCEPTED_BY": "Mike",
               "ACCEPTED_UTC": now(), **authorized}
    validate_release_authorization(receipt, windows, evidence, expected)
    receipt.update(EXPLICIT_ACCEPTANCE_EVIDENCE=stash(bundle, "explicit-mike-acceptance.json", evidence_path.read_bytes()),
                   BUILD_ATTEMPT_RECEIPT=descriptor(bundle, attempt_path), WINDOWS_RECEIPT=descriptor(bundle, windows_path))
    if "WINDOWS_PATCH_SELECTION" in attempt:
        receipt["WINDOWS_PATCH_SELECTION"] = attempt["WINDOWS_PATCH_SELECTION"]
    target = bundle / "acceptance.json"
    write_json(target, receipt, exclusive=True)
    load_accepted_release(root, target)
    return export_accepted_bundle(root, bundle, target)


def load_accepted_release(repository_root, acceptance_path, *, selected_checkpoint=False):
    """Validate one portable immutable accepted bundle; no fetches or source writes."""
    repository_root = Path(repository_root).resolve(strict=True)
    acceptance_path = Path(acceptance_path)
    if acceptance_path.is_absolute():
        acceptance_path = checked(repository_root, acceptance_path.relative_to(repository_root).as_posix())
    else:
        acceptance_path = checked(repository_root, acceptance_path.as_posix())
    bundle, acceptance = acceptance_path.parent, read_json(acceptance_path)
    if (acceptance.get("FORMAT_VERSION") != 1 or not frozen_release_decision(acceptance)
            or acceptance.get("ACCEPTED_BY") != "Mike" or not acceptance.get("ACCEPTED_UTC")):
        raise ValueError("Explicit accepted Windows release is required")
    attempt_path = load_descriptor(bundle, acceptance["BUILD_ATTEMPT_RECEIPT"])
    windows_path = load_descriptor(bundle, acceptance["WINDOWS_RECEIPT"])
    attempt, windows = read_json(attempt_path), read_json(windows_path)
    # Portable metadata can be outside Git. Compare public commits in the checkout supplying this validator.
    rows, reconciliation = require_successful_attempt(bundle, attempt, selected_checkpoint=selected_checkpoint,
                                                       repository_root=Path(__file__).resolve().parents[1])
    validate_startup(bundle, windows, attempt)
    if (windows["BUILD_ATTEMPT_RECEIPT"] != acceptance["BUILD_ATTEMPT_RECEIPT"]
            or acceptance.get("WINDOWS_PATCH_SELECTION") != attempt.get("WINDOWS_PATCH_SELECTION")):
        raise ValueError("Windows receipt is bound to a different build attempt")
    expected = {**{key: attempt[key] for key in TUPLE}, "WINDOWS_RECEIPT_SHA256": digest(windows_path.read_bytes())}
    evidence = read_json(load_descriptor(bundle, acceptance["EXPLICIT_ACCEPTANCE_EVIDENCE"]))
    if any(acceptance.get(key) != value for key, value in expected.items()):
        raise ValueError("Acceptance evidence/receipt/tuple differs")
    validate_release_authorization(acceptance, windows, evidence, expected)
    if acceptance.get("WINDOWS_ACCEPTANCE_METHOD") == PULL_REQUEST_AUTHORIZATION:
        selection = attempt_patch_selection(bundle, attempt)
        if selection is None or selection["PATCH_CLASS"] != "RUNTIME_CONTENT_PATCH":
            raise ValueError("Pull request release authorization requires the scoped reconciled patch build")
    return {"acceptance": acceptance, "windows": windows, "build_attempt": attempt, "manifest": rows,
            "reconciliation": reconciliation, "tuple": expected,
            "descriptors": {"bundle": bundle, "windows_path": windows_path, "attempt_path": attempt_path},
            **({"data_only_reuse": True} if attempt.get("WINDOWS_BUILD_METHOD") == DATA_ONLY_BUILD_METHOD else {}),
            **({"authorization": dict(WAIVED_PACKAGE_AUTHORIZATION)}
               if acceptance.get("WINDOWS_ACCEPTANCE_METHOD") == PULL_REQUEST_AUTHORIZATION else {})}


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime-tool")
    parser.add_argument("--runtime-request", type=Path)
    parser.add_argument("mode", choices=("select-migration", "select-projection", "build-projection", "activate-projection", "restore-projection", "prepare-build", "reconcile-content", "run-build", "reuse-data-only",
        "run-feature-validation", "verify-build-token", "verify-startup-attempt", "record-startup", "accept-windows"))
    parser.add_argument("--repository-root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--profile", type=Path)
    parser.add_argument("--approved-plan-sha256")
    parser.add_argument("--patch-selection", type=Path)
    parser.add_argument("--approved-patch-selection-sha256")
    parser.add_argument("--patch-tool-source-sha")
    parser.add_argument("--content-public-sha", help="Exact authorized source for content reconciliation beneath a tooling-only overlay")
    parser.add_argument("--patch-windows-baseline", type=Path)
    parser.add_argument("--patch-windows-baseline-sha256")
    parser.add_argument("--data-only-windows-baseline", type=Path)
    parser.add_argument("--data-only-windows-baseline-sha256")
    parser.add_argument("--resolutions", type=Path)
    parser.add_argument("--already-present-content", type=Path)
    parser.add_argument("--content-source-worktree", type=Path)
    parser.add_argument("--scoped-data-only", type=Path,
                        help="Owner-authorized content closure retaining an exact accepted runtime")
    parser.add_argument("--scoped-state-bundle", type=Path,
                        help="Fresh empty release-state output directory allocated by the monitored runner")
    parser.add_argument("--generated-items-receipt", type=Path)
    parser.add_argument("--generated-surfaces-receipt", type=Path)
    parser.add_argument("--build-attempt")
    parser.add_argument("--windows-receipt")
    parser.add_argument("--acceptance-evidence")
    parser.add_argument("--entrypoint")
    parser.add_argument("--product")
    parser.add_argument("--publishing", action="store_true")
    parser.add_argument("--developer-build", action="store_true",
                        help="check ordinary compilation scope only; cannot validate or authorize release output")
    args, child = parser.parse_known_args(argv)
    try:
        root = args.repository_root.resolve(strict=True)
        if args.mode == "select-migration":
            allowed = {"mode", "repository_root", "patch_selection", "approved_patch_selection_sha256", "windows_receipt"}
            if child or any(k not in allowed and v for k, v in vars(args).items()) or not all(
                    (args.patch_selection, args.approved_patch_selection_sha256, args.windows_receipt)):
                raise ValueError("Supply only the planner selection, its digest and automated Windows receipt")
            selected = select_automated_migration(root, args.patch_selection, args.approved_patch_selection_sha256,
                                                 Path(args.windows_receipt))
            print("DATABASE_MIGRATION_SELECTION=" + args.approved_patch_selection_sha256)
            print("AFFECTED_ENGINES=" + ",".join(selected["IMPACTED_ENGINES"]))
            print("SCHEMA_COMPATIBILITY_AND_ROLLBACK_REQUIRED=YES")
            print("DEPLOYABLE=NO")
            return 0
        if args.mode in ("select-projection", "build-projection", "activate-projection", "restore-projection"):
            building = args.mode in ("select-projection", "build-projection")
            allowed = {"mode", "repository_root", "approved_plan_sha256"} | (
                {"runtime_request", "runtime_tool"} | ({"scoped_state_bundle"} if args.mode == "build-projection" else set()) if building else {"build_attempt"})
            if (child or any(value for k, value in vars(args).items() if k not in allowed)
                    or not all(vars(args)[k] for k in allowed) or not patch_hash(args.approved_plan_sha256, 64)):
                raise ValueError("Exact scoped release inputs required")
            api, module, profile = release_api(), runtime_patch(), profile_for(root)
            if building:
                module.run(api, root, profile, args)
            else:
                module.activate(api, root, profile, args, undo=args.mode == "restore-projection")
            return 0
        if args.runtime_tool or args.runtime_request:
            raise ValueError("Runtime projection input outside its governed operation")
        content_overlay = None
        if args.content_public_sha:
            if (args.mode not in ("prepare-build", "reconcile-content")
                    or not patch_hash(args.content_public_sha, 40) or not patch_hash(args.patch_tool_source_sha, 40)
                    or args.patch_selection or args.approved_patch_selection_sha256
                    or args.already_present_content or args.content_source_worktree):
                raise ValueError("Selected content source requires exact authorized SHA and release tooling for canonical reconciliation")
            content_overlay = (args.content_public_sha, args.patch_tool_source_sha)
        patch = (args.patch_selection, args.approved_patch_selection_sha256,
                 None if content_overlay else args.patch_tool_source_sha)
        reuse = (args.patch_windows_baseline, args.patch_windows_baseline_sha256)
        data_only = (args.data_only_windows_baseline, args.data_only_windows_baseline_sha256)
        if bool(any(data_only)) != (args.mode == "reuse-data-only") or (any(data_only) and not all(data_only)):
            raise ValueError("DATA_ONLY binary reuse requires the exact accepted Windows baseline and SHA-256")
        if any(patch) and (not all(patch) or args.mode not in ("prepare-build", "run-build")):
            raise ValueError("Patch intake requires an exact selection, digest and public tooling commit")
        if any(reuse) and (not all(reuse) or not all(patch) or args.mode not in ("prepare-build", "run-build")):
            raise ValueError("Windows reuse requires a hash-bound prior accepted baseline for the scoped build")
        patch = patch if all(patch) else None
        reuse = reuse if all(reuse) else None
        if args.developer_build:
            release_arguments = (args.profile, args.approved_plan_sha256, args.resolutions,
                                 args.generated_items_receipt, args.generated_surfaces_receipt, args.build_attempt, args.windows_receipt,
                                 args.acceptance_evidence, args.publishing, child, patch, reuse,
                                 args.already_present_content, args.content_source_worktree, args.scoped_data_only, args.scoped_state_bundle, content_overlay, any(data_only))
            if args.mode != "verify-build-token" or any(release_arguments):
                raise ValueError("Developer compilation cannot replace a governed build, publishing or release validation")
            print("WINDOWS_BUILD_SCOPE=DEVELOPER; PRIVATE_RELEASE_PROFILE=NOT_REQUIRED")
            print("DEPLOYABLE=NO; WINDOWS_USER_ACCEPTED=NO")
            return 0
        if args.scoped_data_only and (patch or content_overlay or args.already_present_content
                or args.generated_items_receipt or args.generated_surfaces_receipt
                or args.mode not in ("prepare-build", "reconcile-content", "reuse-data-only")):
            raise ValueError("Scoped DATA_ONLY is limited to governed preparation, reconciliation and binary reuse")
        if args.scoped_state_bundle and (not args.scoped_data_only or args.mode != "prepare-build"):
            raise ValueError("A monitored scoped bundle is limited to scoped content preparation")
        if (args.already_present_content or args.content_source_worktree) and (
                patch or args.mode not in ("prepare-build", "reconcile-content") and not args.scoped_data_only):
            raise ValueError("Already-present content and alternate source views are limited to canonical preparation/reconciliation")
        # A contributor can run non-deployable checks without release credentials.
        local_feature = (args.mode == "run-feature-validation" or
                         (args.mode == "verify-build-token" and not args.publishing
                          and os.environ.get("AO_REBIRTH_BUILD_CHILD") == "1"))
        if (local_feature and not args.profile and not os.environ.get("AO_REBIRTH_RELEASE_CONFIG")
                and not (root / ".local/release-contract.json").exists()):
            state = root / ".local/release-contract"
            if state.resolve() != state or not git(root, "check-ignore", "--", ".local/release-contract/probe.json").strip():
                raise ValueError("Development receipts must remain local to the checkout")
            profile = {"STATE_ROOT": str(state), "CANONICAL_GAMEDATA_ROOT": str(root / "GameData"),
                       "FEATURE_ONLY": True}
        else:
            profile = profile_for(root, args.profile)
        source_root = canonical_content_source_worktree(root, args.content_source_worktree) if args.content_source_worktree else None
        if args.generated_items_receipt and args.mode not in ("prepare-build", "reconcile-content"):
            raise ValueError("Generated items may be adopted only through existing content preparation/reconciliation")
        if args.generated_surfaces_receipt and args.mode not in ("prepare-build", "reconcile-content"):
            raise ValueError("Generated surfaces may be adopted only through existing content preparation/reconciliation")
        if args.mode == "verify-build-token":
            verify_build_token(root, profile, args.entrypoint, args.product, args.publishing)
        elif args.mode == "verify-startup-attempt":
            if not args.build_attempt:
                raise ValueError("A successful current build attempt is required")
            attempt_path = checked(root, args.build_attempt)
            current_matches(root, profile, attempt_path.parent, read_json(attempt_path))
        elif args.mode in ("run-build", "run-feature-validation"):
            child = child[1:] if child[:1] == ["--"] else child
            if not child:
                raise ValueError("Existing build child command is required")
            if args.mode == "run-feature-validation":
                return run_feature_validation(root, profile, child)
            return run_build(root, profile, child, patch=patch, reuse=reuse)
        elif child:
            raise ValueError("Unknown contract command arguments")
        elif args.mode == "reuse-data-only":
            if any((args.approved_plan_sha256, args.resolutions, args.acceptance_evidence, args.build_attempt,
                    args.windows_receipt, args.entrypoint, args.product, args.publishing)):
                raise ValueError("DATA_ONLY reuse only verifies already-reconciled GameData and retained binaries")
            if args.scoped_data_only:
                reuse_scoped_data_only(root, profile, *data_only, args.scoped_data_only, source_root=source_root)
            else:
                reuse_data_only_windows(root, profile, *data_only)
        elif args.mode == "reconcile-content":
            if not args.approved_plan_sha256:
                raise ValueError("Explicit hash-bound safe content-plan approval required")
            if args.scoped_data_only:
                apply_scoped_data_only(root, profile, args.scoped_data_only, args.approved_plan_sha256, source_root=source_root)
            else:
                apply_content(root, profile, args.approved_plan_sha256, read_json(args.resolutions) if args.resolutions else None,
                              args.generated_items_receipt, args.generated_surfaces_receipt,
                              already_present=args.already_present_content, source_root=source_root,
                              content_overlay=content_overlay)
        elif args.mode == "prepare-build":
            prior = load_windows_patch_baseline(read_patch_selection(patch[0], patch[1]), *reuse) if patch and reuse else None
            if args.scoped_data_only:
                bundle, attempt, plan, _, _ = prepare_scoped_data_only(root, profile, args.scoped_data_only,
                    read_json(args.resolutions) if args.resolutions else None, source_root=source_root, bundle_path=args.scoped_state_bundle)
            else:
                bundle, attempt, plan, _, _ = intake(root, profile, read_json(args.resolutions) if args.resolutions else None,
                                                args.generated_items_receipt, args.generated_surfaces_receipt,
                                                patch=patch, reused_context=prior,
                                                already_present=args.already_present_content, source_root=source_root,
                                                content_overlay=content_overlay)
            print("CONTENT_PLAN_SHA256=" + digest(encoded(plan)))
            print("BUILD_ATTEMPT_RECEIPT=" + (bundle / "prepared.json").relative_to(root).as_posix())
            catalog_rows = read_json(load_descriptor(bundle, attempt["CANONICAL_MANIFEST"]))
            required_catalogs = release_catalog_contract().required_catalog_paths(source_root or root)
            catalog_manifest_validation(required_catalogs, catalog_rows, plan)
            if ("PROOF_KIND" not in plan and plan["CANONICAL_BEFORE_MANIFEST"] != plan["WINDOWS_GAMEDATA_MANIFEST"]
                    or plan.get("ALREADY_PRESENT_CONTENT")):
                raise ValueError("Canonical content must be reconciled before build")
        elif args.mode == "record-startup":
            if not args.build_attempt or not args.windows_receipt:
                raise ValueError("Successful actual build attempt and raw startup receipt required")
            record_startup(root, profile, args.build_attempt, args.windows_receipt)
        elif args.mode == "accept-windows":
            if not args.windows_receipt or not args.acceptance_evidence:
                raise ValueError("Frozen Windows receipt and explicit Mike acceptance evidence required")
            print("WINDOWS_ACCEPTANCE=" + accept_windows(root, profile, args.windows_receipt, args.acceptance_evidence).relative_to(root).as_posix())
        return 0
    except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
        print("WINDOWS_RELEASE_CONTRACT=FAIL " + str(error), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
