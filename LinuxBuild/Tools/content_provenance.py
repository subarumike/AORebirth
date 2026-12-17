"""Measure editable runtime data at source acceptance and package verification."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import stat
import subprocess
import sys

MANIFEST = "CONTENT_MANIFEST.json"
PLAYFIELD_CONTENT_ROOT = "GameData/PlayfieldContent/"

def digest(data):
    return hashlib.sha256(data).hexdigest()

def pairs(items):
    result = {}
    for key, value in items:
        if key in result:
            raise ValueError("Duplicate JSON property")
        result[key] = value
    return result

def read_json(data):
    return json.loads(data.decode("utf-8-sig"), object_pairs_hook=pairs, parse_constant=lambda value: (_ for _ in ()).throw(ValueError("Non-finite JSON value")))

def verify_repository_content(repository, sha, rows, blobs):
    """Only the selected tree and the exact meshes reconstructed from it may ship."""
    policy = repository / "tools/windows_release_contract.py"
    if policy.resolve() != policy:
        raise ValueError("Linked GameData admission policy")
    git = ["git", "-C", str(repository)]
    inputs = ["GameData", "GameData.Packed", "tools/windows_release_contract.py"]
    entries = subprocess.check_output(git + ["ls-tree", "-r", "-z", sha, "--", *inputs])
    tracked = {}
    for item in entries.decode("utf-8").split("\0"):
        if not item:
            continue
        meta, name = item.split("\t", 1)
        mode, kind, oid = meta.split()
        if mode not in ("100644", "100755") or kind != "blob":
            raise ValueError("Unexpected linked or non-file content: " + name)
        tracked[name] = oid
    if ("tools/windows_release_contract.py" not in tracked or
            subprocess.run(git + ["diff", "--quiet", sha, "--", *inputs]).returncode):
        raise ValueError("GameData differs from the selected source revision")
    runtime_content_path = runpy.run_path(str(policy))["runtime_content_path"]
    expected = {path for path in tracked if path.startswith("GameData/")}
    for path in sorted(expected):
        # Check actual measured bytes even if the Git index skipped a stat check.
        if blobs.get(path) != tracked[path]:
            raise ValueError("GameData blob differs from the selected revision: " + path)
        if not runtime_content_path(path.removeprefix("GameData/")):
            raise ValueError("Unclassified runtime content: " + path)
    index = repository / "GameData.Packed/index.json"
    if "GameData.Packed/index.json" not in tracked or index.resolve() != index:
        raise ValueError("Missing or linked repository mesh index")
    meshes = read_json(index.read_bytes())
    if not isinstance(meshes, dict) or not meshes:
        raise ValueError("Empty repository mesh index")
    files = {row["path"]: row for row in rows if row["path"].startswith("GameData/")}
    for zone, mesh in meshes.items():
        path = f"GameData/Playfields/{zone}/Navmesh.dat"
        if (not re.fullmatch("[0-9]+", zone) or f"GameData.Packed/{zone}.xz" not in tracked
                or path in expected or path not in files or not isinstance(mesh, dict)
                or files[path]["size"] != mesh.get("size") or files[path]["sha256"] != mesh.get("sha256")):
            raise ValueError("Missing or inconsistent repository mesh: " + zone)
        expected.add(path)
    if files.keys() != expected:
        raise ValueError("Runtime GameData file set differs from the selected revision")

def inventory(root, repository=None, blobs=None):
    if root.is_symlink() or not root.is_dir():
        raise ValueError("Content package root must be a real directory")
    rows = []
    if repository is not None and os.path.lexists(root / "GameData"):
        raise ValueError("Unexpected second GameData tree in ZoneEngine publish output")
    for parent, name in ((repository or root, "GameData"), (root, "Content")):
        base = parent / name
        if not base.exists() and not base.is_symlink():
            if name == "Content":
                continue
            raise ValueError("GameData directory missing")
        if base.is_symlink() or not base.is_dir():
            raise ValueError("Content directory must not be a symlink")
        for directory, subdirs, files in os.walk(base, followlinks=False):
            for child in subdirs:
                if (Path(directory) / child).is_symlink():
                    raise ValueError("Content directory symlink rejected")
            for name in files:
                path = Path(directory) / name
                if not stat.S_ISREG(path.lstat().st_mode):
                    raise ValueError("Content special file rejected")
                relative = path.relative_to(parent).as_posix()
                if any(ord(c) < 32 for c in relative):
                    raise ValueError("Content path has control characters")
                with path.open("rb") as stream:
                    if stream.read(64).startswith(b"version https://git-lfs.github.com/spec/v1"):
                        raise ValueError("Unresolved Git LFS pointer: " + relative)
                    stream.seek(0)
                    checksum = hashlib.sha256()
                    blob = None
                    if (blobs is not None and relative.startswith("GameData/")
                            and not re.fullmatch(r"GameData/Playfields/[0-9]+/Navmesh\.dat", relative)):
                        blob = hashlib.sha1(f"blob {os.fstat(stream.fileno()).st_size}\0".encode())
                    if path.suffix.lower() == ".json":
                        data = stream.read()
                        try:
                            read_json(data)
                        except (ValueError, UnicodeError) as error:
                            raise ValueError("Content JSON is invalid: " + relative) from error
                        blocks = (data,)
                    else:
                        blocks = iter(lambda: stream.read(1024 * 1024), b"")
                    for block in blocks:
                        checksum.update(block)
                        if blob:
                            blob.update(block)
                    if blob:
                        blobs[relative] = blob.hexdigest()
                    rows.append({"path": relative, "size": stream.tell(), "sha256": checksum.hexdigest()})
    rows.sort(key=lambda row: row["path"])
    paths = {row["path"] for row in rows}
    if not any(path.startswith(PLAYFIELD_CONTENT_ROOT) and path.endswith("/Npcs.json") for path in paths):
        raise ValueError("Required editable NewEngine playfield NPC content missing")
    return rows

def execute(mode, root, sha, platform, expected=None, repository=None):
    if not re.fullmatch(r"[0-9a-f]{40}", sha) or platform not in ("linux", "windows", "windows-hosted-linux-publish"):
        raise ValueError("Invalid content source identity")
    blobs = {} if repository is not None else None
    actual = {"schemaVersion": 1, "sourceSha": sha, "buildPlatform": platform, "files": inventory(root, repository, blobs)}
    if repository is not None:
        verify_repository_content(repository, sha, actual["files"], blobs)
    path = root / MANIFEST
    if path.is_symlink():
        raise ValueError("Content manifest symlink rejected")
    if mode == "write":
        path.write_text(json.dumps(actual, indent=2) + "\n", encoding="utf-8", newline="\n")
    if not path.is_file():
        raise ValueError("Content manifest missing")
    data = path.read_bytes()
    recorded = read_json(data)
    if recorded != actual:
        raise ValueError("Editable content inventory, hash, or source identity mismatch")
    sha256 = digest(data)
    if expected and (not re.fullmatch(r"[0-9a-f]{64}", expected) or expected != sha256):
        raise ValueError("Content manifest digest mismatch")
    return {
        "CONTENT_PROVENANCE_VERSION": "1",
        "CONTENT_MANIFEST_SHA256": sha256,
        "CONTENT_FILE_COUNT": str(len(actual["files"])),
        "CONTENT_TOTAL_BYTES": str(sum(row["size"] for row in actual["files"]))
    }

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("write", "check"))
    parser.add_argument("root", type=Path)
    parser.add_argument("sha")
    parser.add_argument("platform")
    parser.add_argument("expected", nargs="?")
    parser.add_argument("--repository-content", action="store_true",
                        help="Bind the complete GameData in this source checkout before packaging")
    args = parser.parse_args()
    try:
        repository = Path(__file__).resolve().parents[2] if args.repository_content else None
        values = execute(args.mode, args.root, args.sha, args.platform, args.expected, repository)
        for key, value in values.items():
            print(key + "=" + value)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        print("CONTENT_PROVENANCE=FAIL " + str(error), file=sys.stderr)
        return 1
    return 0

if __name__ == "__main__":
    sys.exit(main())
