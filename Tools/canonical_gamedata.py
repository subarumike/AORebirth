"""Maintain AORebirth's repository-owned, lossless navigation mesh files."""
import argparse
import concurrent.futures
import hashlib
import json
import lzma
import os
from pathlib import Path
import re
import tempfile


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def paths(root, zone):
    if not re.fullmatch(r"[0-9]+", zone):
        raise ValueError(f"Invalid playfield {zone!r}")
    mesh = root / "GameData" / "Playfields" / zone / "Navmesh.dat"
    archive = root / "GameData.Packed" / (zone + ".xz")
    for path in (mesh, archive):
        if path.resolve() != path:
            raise ValueError(f"Linked content path {path}")
    return mesh, archive


def unpack(archive, row, output=None):
    if digest(archive) != row["packed"]:
        raise ValueError(f"Packed bytes differ for {archive.name}")
    result = hashlib.sha256()
    size = 0
    with lzma.open(archive, "rb") as source:
        while block := source.read(1024 * 1024):
            if not size and not block.startswith(b"AONM"):
                raise ValueError(f"Unknown mesh format for {archive.name}")
            size += len(block)
            if size > row["size"]:
                raise ValueError(f"Mesh exceeds manifest size for {archive.name}")
            result.update(block)
            if output is not None:
                output.write(block)
    if size != row["size"] or result.hexdigest() != row["sha256"]:
        raise ValueError(f"Restored mesh differs for {archive.name}")


def pack(root, zone, previous):
    mesh, archive = paths(root, zone)
    sha = digest(mesh)
    if previous and previous["sha256"] == sha and archive.exists() and digest(archive) == previous["packed"]:
        return previous
    with tempfile.NamedTemporaryFile(dir=archive.parent, delete=False) as temp:
        scratch = Path(temp.name)
    try:
        with mesh.open("rb") as source, lzma.open(scratch, "wb", preset=3) as target:
            while block := source.read(1024 * 1024):
                target.write(block)
        if scratch.stat().st_size >= 100_000_000:
            raise ValueError(f"Packed file too large for GitHub: {archive.name}")
        row = {"size": mesh.stat().st_size, "sha256": sha, "packed": digest(scratch)}
        unpack(scratch, row)
        os.replace(scratch, archive)
        return row
    finally:
        scratch.unlink(missing_ok=True)


def restore(root, zone, row, verify):
    mesh, archive = paths(root, zone)
    if mesh.exists():
        if mesh.stat().st_size != row["size"] or digest(mesh) != row["sha256"]:
            raise ValueError(f"Local mesh differs. Review it before replacing or packing {mesh}")
        if verify:
            unpack(archive, row)
        elif digest(archive) != row["packed"]:
            raise ValueError(f"Packed bytes differ for {archive.name}")
        return
    if verify:
        raise FileNotFoundError(mesh)
    mesh.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=mesh.parent, delete=False) as temp:
        scratch = Path(temp.name)
    try:
        with scratch.open("wb") as output:
            unpack(archive, row, output)
        os.link(scratch, mesh)
    finally:
        scratch.unlink(missing_ok=True)


def run(root, command, jobs=4, check=None):
    root = root.resolve()
    directory = root / "GameData.Packed"
    index = directory / "index.json"
    if index.resolve() != index:
        raise ValueError("Linked mesh index")
    packing = command == "pack"
    rows = {} if packing and not index.exists() else json.loads(index.read_bytes())
    zones = {p.parent.name for p in (root / "GameData/Playfields").glob("*/Navmesh.dat")}
    if packing:
        directory.mkdir(exist_ok=True)
        if not zones or rows.keys() - zones:
            raise ValueError("Refusing to remove a mesh. Run prepare first.")
    else:
        if not rows or zones - rows.keys() or {p.stem for p in directory.glob("*.xz")} != rows.keys():
            raise ValueError("Mesh set does not match the index")
        zones = set(rows)

    def process(zone):
        if packing:
            return zone, pack(root, zone, rows.get(zone))
        restore(root, zone, rows[zone], command == "verify")
        return zone, rows[zone]

    results = {}
    with concurrent.futures.ThreadPoolExecutor(max_workers=jobs) as pool:
        for task in concurrent.futures.as_completed([pool.submit(process, zone) for zone in sorted(zones)]):
            zone, row = task.result()
            results[zone] = row
            if check:
                check()
    if packing:
        temp = index.with_suffix(".new")
        with temp.open("x", encoding="utf-8", newline="\n") as output:
            json.dump(results, output, indent=2, sort_keys=True)
            output.write("\n")
        os.replace(temp, index)
    print(f"{command}: {len(results)} meshes, {sum(x['size'] for x in results.values())} bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["prepare", "verify", "pack"])
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--jobs", type=int, default=4)
    args = parser.parse_args()
    run(args.root, args.command, args.jobs)
