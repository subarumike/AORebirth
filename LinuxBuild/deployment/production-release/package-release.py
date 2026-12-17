#!/usr/bin/env python3
"""Build a self-contained, deterministic deployment archive from accepted source."""
import argparse
import gzip
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import runpy
import subprocess
import tarfile
import tempfile
from typing import NamedTuple

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
PREFIX = "LinuxBuild/deployment/production-release/"
ENTRY = PREFIX + "upgrade-active-services.sh"
ROOTS = {
    ENTRY: "operator / README.md",
    "LinuxBuild/Tools/content_provenance.py": "LinuxBuild/content-provenance.sh",
    PREFIX + "create-release-manifest.sh": "release builder",
    PREFIX + "package-release.py": "release operator",
    PREFIX + "README.md": "release operator",
    "LinuxBuild/deployment/systemd/ao-rebirth-loginengine.service": "release.manifest",
    "LinuxBuild/deployment/systemd/ao-rebirth-zoneengine.service": "release.manifest",
}
ARTIFACTS = {
    "LOGINENGINE_ARTIFACT_DIR": "LinuxBuild/artifacts/loginengine/linux-x64/self-contained",
    "ZONEENGINE_ARTIFACT_DIR": "LinuxBuild/artifacts/zoneengine/linux-x64/self-contained",
}
# The guarded service upgrader retains its existing self-contained contract.
# Offline candidates carry all four native apphosts and no promotion receipts.
APPHOSTS = {
    "LOGINENGINE_ARTIFACT_DIR": "LoginEngine",
    "CHATENGINE_ARTIFACT_DIR": "ChatEngine",
    "WORLDENGINE_ARTIFACT_DIR": "WorldEngine",
    "ZONEENGINE_ARTIFACT_DIR": "ZoneEngine_New",
}
CANDIDATE_ARTIFACTS = {
    key: "LinuxBuild/artifacts/" + key.split("_")[0].lower() + "/linux-x64/framework-dependent"
    for key in APPHOSTS
}
MANIFEST = "LinuxBuild/artifacts/production-release/release.manifest"
METADATA = "LinuxBuild/PACKAGE_IDENTITY.json"
INVENTORY = "LinuxBuild/PACKAGE_CONTENTS.tsv"


class GameDataFile(NamedTuple):
    path: Path
    size: int
    sha256: str


def sha(data):
    if isinstance(data, GameDataFile):
        return data.sha256
    return hashlib.sha256(data).hexdigest()


def safe_path(value):
    p = PurePosixPath(value)
    if not value or p.is_absolute() or ".." in p.parts or str(p) != value or any(c in value for c in "\r\n\t\\"):
        raise ValueError(f"unsafe package path: {value!r}")
    return value


def discover(root, roots=ROOTS):
    """Resolve every shell source recursively; unknown expressions fail closed."""
    found = dict(roots)
    pending = list(roots)
    while pending:
        relative = pending.pop()
        source = root / relative
        if not source.is_file() or source.is_symlink():
            raise ValueError(f"missing dependency: {relative}")
        if source.suffix != ".sh":
            continue
        for line in source.read_text().splitlines():
            match = re.match(r'^\s*(?:source|\.)\s+"([^"]+)"\s*(?:#.*)?$', line)
            if not match:
                if re.match(r"^\s*(?:source|\.)\s", line):
                    raise ValueError(f"unresolved dependency in {relative}: {line}")
                continue
            expression = match[1]
            for name, base in (("SCRIPT_DIR", source.parent), ("script_dir", source.parent), ("repository_root", root)):
                expression = expression.replace("${" + name + "}", str(base))
            if "$" in expression:
                raise ValueError(f"unresolved dependency in {relative}: {match[1]}")
            dependency = Path(expression).resolve().relative_to(root.resolve()).as_posix()
            safe_path(dependency)
            if dependency not in found:
                found[dependency] = relative
                pending.append(dependency)
    return found


def read_manifest(path):
    result = {}
    for line in path.read_text().splitlines():
        key, value = line.split("=", 1)
        if key in result:
            raise ValueError(f"duplicate manifest key: {key}")
        result[key] = value
    return result


def package_files(root, manifest, destination, identity, *, candidate=False):
    artifacts = CANDIDATE_ARTIFACTS if candidate else ARTIFACTS
    dependencies = discover(root)
    files = {}

    def add(relative, data, mode, consumer):
        safe_path(relative)
        if relative in files:
            raise ValueError(f"duplicate package entry: {relative}")
        files[relative] = (data, mode, consumer)

    for relative, consumer in sorted(dependencies.items()):
        path = root / relative
        # Shell dependencies are executable even when normally sourced.
        add(relative, path.read_bytes(), 0o755 if path.suffix in (".sh", ".py") else 0o644, consumer)
    bound = dict(manifest)
    for key, relative in artifacts.items():
        artifact = Path(manifest[key])
        if not artifact.is_dir() or artifact.is_symlink():
            raise ValueError(f"invalid artifact: {artifact}")
        for path in sorted(artifact.rglob("*")):
            if path.is_symlink() or not (path.is_dir() or path.is_file()):
                raise ValueError(f"unsafe artifact entry: {path}")
            if path.is_file():
                mode = 0o755 if path.stat().st_mode & 0o111 else 0o644
                add(relative + "/" + path.relative_to(artifact).as_posix(), path.read_bytes(), mode, key)
        apphost = APPHOSTS[key]
        if files[relative + "/" + apphost][1] != 0o755:
            raise ValueError(f"artifact apphost is not executable: {apphost}")
        bound[key] = destination + "/" + relative
    for key, relative in (("LOGINENGINE_UNIT_PATH", "LinuxBuild/deployment/systemd/ao-rebirth-loginengine.service"),
                          ("ZONEENGINE_UNIT_PATH", "LinuxBuild/deployment/systemd/ao-rebirth-zoneengine.service")):
        if sha(files[relative][0]) != manifest[key.replace("_PATH", "_SHA256")]:
            raise ValueError(f"unit hash mismatch: {relative}")
        bound[key] = destination + "/" + relative
    add(MANIFEST, ("\n".join(f"{k}={v}" for k, v in bound.items()) + "\n").encode(), 0o600, ENTRY)
    if manifest.get("FORMAT") == "3":
        if manifest.get("ZONEENGINE_IMPLEMENTATION") != "new" or manifest.get("CONTENT_PROVENANCE_VERSION") != "1":
            raise ValueError("invalid editable content manifest mode")
        if not re.fullmatch(r"[0-9a-f]{64}", manifest.get("CONTENT_MANIFEST_SHA256", "")):
            raise ValueError("invalid editable content manifest digest")
        if any(not re.fullmatch(r"[1-9][0-9]*", manifest.get(k, "")) for k in ("CONTENT_FILE_COUNT", "CONTENT_TOTAL_BYTES")):
            raise ValueError("invalid editable content manifest counts")
        content_path = artifacts["ZONEENGINE_ARTIFACT_DIR"] + "/CONTENT_MANIFEST.json"
        if content_path not in files or sha(files[content_path][0]) != manifest["CONTENT_MANIFEST_SHA256"]:
            raise ValueError("editable content manifest hash mismatch")
        # Recheck the selected source and its restored meshes before streaming
        # the bound files straight into the existing standalone release layout.
        zone = artifacts["ZONEENGINE_ARTIFACT_DIR"]
        subprocess.run(["python3", str(root / "LinuxBuild/Tools/content_provenance.py"), "check",
                        manifest["ZONEENGINE_ARTIFACT_DIR"], manifest["SOURCE_SHA"], "linux",
                        manifest["CONTENT_MANIFEST_SHA256"], "--repository-content"], check=True)
        rows = json.loads(files[content_path][0])["files"]
        if (len(rows) != int(manifest["CONTENT_FILE_COUNT"]) or
                sum(row["size"] for row in rows) != int(manifest["CONTENT_TOTAL_BYTES"])):
            raise ValueError("editable content manifest counts mismatch")
        for row in rows:
            name = safe_path(row["path"])
            if name.startswith("GameData/"):
                add(zone + "/" + name, GameDataFile(root / name, row["size"], row["sha256"]), 0o644,
                    "ZONEENGINE_ARTIFACT_DIR")
            elif zone + "/" + name not in files or sha(files[zone + "/" + name][0]) != row["sha256"]:
                raise ValueError("published content mismatch: " + name)
        for key, artifact in artifacts.items():
            if artifact == zone:
                continue
            for name, (data, _, _) in files.items():
                if name.startswith(artifact + "/GameData/"):
                    source = zone + name[len(artifact):]
                    if source not in files or sha(files[source][0]) != sha(data):
                        raise ValueError(APPHOSTS[key] + " GameData mismatch: " + name)
        identity = dict(identity, world_content={"mode": "editable", "manifest_sha256": manifest["CONTENT_MANIFEST_SHA256"],
                                                "file_count": int(manifest["CONTENT_FILE_COUNT"]),
                                                "total_bytes": int(manifest["CONTENT_TOTAL_BYTES"])})
    identity = dict(identity, destination=destination, deployment_dependencies=[
        {"repository_path": p, "consumer": consumer, "required_in_archive": True,
         "archive_path": p, "executable_required": files[p][1] == 0o755, "sha256": sha(files[p][0])}
        for p, consumer in sorted(dependencies.items())])
    add(METADATA, (json.dumps(identity, sort_keys=True, indent=2) + "\n").encode(), 0o644, "release authority")
    rows = [f"{sha(data)}\t{mode:04o}\t{relative}" for relative, (data, mode, _) in sorted(files.items())]
    add(INVENTORY, ("\n".join(rows) + "\n").encode(), 0o644, "package integrity guard")
    return files


def write_archive(files, target, timestamp, *, level=9):
    # No host paths, owner IDs, gzip filenames or wall-clock times enter the tar.
    with target.open("xb") as output:
        with gzip.GzipFile(fileobj=output, mode="wb", filename="", mtime=0, compresslevel=level) as zipped:
            with tarfile.open(fileobj=zipped, mode="w", format=tarfile.PAX_FORMAT, copybufsize=1024 * 1024) as archive:
                for relative, (data, mode, _) in sorted(files.items()):
                    info = tarfile.TarInfo(relative)
                    info.mode, info.mtime = mode, timestamp
                    info.uid = info.gid = 0
                    if isinstance(data, GameDataFile):
                        if data.path.resolve(strict=True) != data.path or data.path.stat().st_size != data.size:
                            raise ValueError("GameData file changed: " + relative)
                        info.size = data.size
                        with data.path.open("rb") as stream:
                            archive.addfile(info, stream)
                    else:
                        info.size = len(data)
                        archive.addfile(info, io.BytesIO(data))


def check_offline_startup(root, environment):
    # The configuration parser needs a syntactically valid local DSN. The startup
    # probe does not connect. Never persist a connection or inherit operator values.
    settings = dict(Server="127.0.0.1", Port=33067, Database="aorebirth_offline",
                    Uid="offline", Pwd=os.urandom(16).hex(), SslMode="None")
    for key, apphost in APPHOSTS.items():
        folder = root / CANDIDATE_ARTIFACTS[key]
        env = dict(environment, AO_REBIRTH_CONFIG_PATH=str(folder / "Config.xml"),
                   AO_REBIRTH_BIND_MODE="Loopback", AO_REBIRTH_CHAT_LISTEN_IP="127.0.0.1",
                   AO_REBIRTH_REQUIRED_SQL_TYPE="MySql", AO_REBIRTH_EXPECTED_DATABASE="aorebirth_offline",
                   AO_REBIRTH_MYSQL_CONNECTION=";".join(f"{key}={value}" for key, value in settings.items()))
        subprocess.run([str(folder / apphost), "--validate-startup"], check=True, cwd=folder, env=env, timeout=300)
        print(apphost + "_OFFLINE_STARTUP=PASS", flush=True)


def verify_archive(target, files, *, candidate_env=None):
    # Stream one member at a time. Offline validation can run the extracted
    # engines against the same verified checkout without expanding another
    # complete copy of the GameData payload to disk.
    expected = iter(sorted(files))
    content = []
    with tempfile.TemporaryDirectory(prefix="aorebirth-package-") as folder:
        root = Path(folder)
        with tarfile.open(target, "r|gz", bufsize=1024 * 1024) as archive:
            for member in archive:
                if member.name != next(expected, None):
                    raise ValueError("archive file set differs from dependency inventory")
                safe_path(member.name)
                data, mode, _ = files[member.name]
                if not member.isfile() or member.mode != mode:
                    raise ValueError(f"archive content/mode mismatch: {member.name}")
                checksum = hashlib.sha256()
                with archive.extractfile(member) as stream:
                    if candidate_env is not None and isinstance(data, GameDataFile):
                        if member.size != data.size:
                            raise ValueError("GameData size mismatch: " + member.name)
                        blob = hashlib.sha1(f"blob {member.size}\0".encode())
                        for block in iter(lambda: stream.read(1024 * 1024), b""):
                            checksum.update(block)
                            blob.update(block)
                        content.append({"path": member.name.split("/GameData/", 1)[1], "size": member.size,
                                        "sha256": checksum.hexdigest(), "blob": blob.hexdigest()})
                    else:
                        out = root / member.name
                        out.parent.mkdir(parents=True, exist_ok=True)
                        with out.open("xb") as output:
                            for block in iter(lambda: stream.read(1024 * 1024), b""):
                                checksum.update(block)
                                output.write(block)
                        out.chmod(mode)
                if checksum.hexdigest() != sha(data):
                    raise ValueError(f"archive content/mode mismatch: {member.name}")
        if next(expected, None) is not None:
            raise ValueError("archive file set differs from dependency inventory")
        subprocess.run(["bash", str(root / ENTRY), "--help"], check=True, capture_output=True, cwd=folder)
        if candidate_env is None:
            subprocess.run(["bash", str(root / (PREFIX + "package-integrity.sh")), str(root)], check=True, capture_output=True, cwd=folder)
        else:
            policy = runpy.run_path(str(ROOT / "tools/windows_release_contract.py"))
            print("WINDOWS_GAMEDATA_MANIFEST=" + policy["validate_manifest"](content))
            print("GAMEDATA_FILE_COUNT=" + str(len(content)))
            print("GAMEDATA_TOTAL_BYTES=" + str(sum(row["size"] for row in content)), flush=True)
            check_offline_startup(root, candidate_env)


def build_candidate(source_sha, env):
    if os.uname().sysname != "Linux" or os.uname().machine != "x86_64":
        raise ValueError("candidate requires native Linux x86_64")
    outputs = {
        "LOGINENGINE_ARTIFACT_DIR": "LinuxBuild/Projects/bin/LoginEngine.Linux/Release/net10.0",
        "CHATENGINE_ARTIFACT_DIR": "LinuxBuild/Projects/bin/ChatEngine.Linux/Release/net10.0",
        "WORLDENGINE_ARTIFACT_DIR": "AORebirth/Built/Release/WorldEngine",
        "ZONEENGINE_ARTIFACT_DIR": "AORebirth/Built/Release/ZoneEngine_New",
    }
    for name in outputs.values():
        path = ROOT / name
        if path.resolve() != path or path.exists():
            raise ValueError("candidate requires fresh engine outputs: " + name)
    linux = ROOT / "LinuxBuild"
    subprocess.run(["python3", "-B", str(ROOT / "Tools/canonical_gamedata.py"), "prepare", "--root", str(ROOT)],
                   check=True, cwd=ROOT, env=env)
    subprocess.run(["bash", str(linux / "build-linux.sh")], check=True, cwd=linux, env=env)
    manifest = dict(FORMAT="3", RELEASE_STATUS="CANDIDATE", SOURCE_SHA=source_sha, ZONEENGINE_IMPLEMENTATION="new")
    for key, name in outputs.items():
        manifest[key] = str(ROOT / name)
        with (ROOT / name / APPHOSTS[key]).open("rb") as apphost:
            # ELF64, little endian, x86-64.
            header = apphost.read(20)
            if header[:6] != b"\x7fELF\x02\x01" or header[18:20] != b"\x3e\x00":
                raise ValueError("expected Linux x86_64 apphost: " + name)
    for name in ("loginengine", "zoneengine"):
        unit = linux / ("deployment/systemd/ao-rebirth-" + name + ".service")
        manifest[name.upper() + "_UNIT_SHA256"] = sha(unit.read_bytes())
    zone = manifest["ZONEENGINE_ARTIFACT_DIR"]
    measured = subprocess.check_output(["python3", "-B", str(linux / "Tools/content_provenance.py"),
                                        "write", zone, source_sha, "linux", "--repository-content"],
                                       cwd=linux, env=env, text=True)
    manifest.update(line.split("=", 1) for line in measured.splitlines())
    subprocess.run(["dotnet", "run", "--project", "Tools/BackendIntegrationGuard/BackendIntegrationGuard.csproj",
                    "--configuration", "Release", "--no-build", "--", "--repository-root", "..",
                    "--publish", zone, "--source-sha", source_sha], cwd=linux, env=env, check=True)
    identity = dict(source_sha=source_sha, content_source_sha=source_sha, deployment_authorized=False,
                    package_kind="framework-dependent", runtime_identifier="linux-x64",
                    dotnet_sdk=subprocess.check_output(["dotnet", "--version"], cwd=linux, env=env, text=True).strip())
    return package_files(ROOT, manifest, ".", identity, candidate=True)


def require_same_source(expected_sha, runtime_sha):
    if expected_sha != runtime_sha:
        raise ValueError("release tooling and runtime must use the exact same accepted source SHA")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--expected-sha", required=True)
    parser.add_argument("--candidate", action="store_true", help="build and validate a four-engine offline package")
    parser.add_argument("--runtime-source-sha")
    parser.add_argument("--manifest", type=Path)
    parser.add_argument("--destination")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    git = lambda *a: subprocess.check_output(["git", "-C", str(ROOT), *a], text=True).strip()
    if not re.fullmatch(r"[0-9a-f]{40}", args.expected_sha):
        raise ValueError("source identity must be a full SHA")

    def check_source():
        untracked = "normal" if args.candidate else "no"
        if git("rev-parse", "HEAD") != args.expected_sha or git("status", "--porcelain", "--untracked-files=" + untracked):
            raise ValueError("expected exact committed clean source required")

    check_source()
    env = None
    if args.candidate:
        if any((args.runtime_source_sha, args.destination, args.manifest)):
            parser.error("candidate cannot use promotion inputs")
        if args.output.resolve().is_relative_to(ROOT) or args.output.exists():
            parser.error("candidate output must be a new archive outside the checkout")
        env = {key: value for key, value in os.environ.items()
               if not key.startswith("AO_REBIRTH_") and key != "NOTIFY_SOCKET"}
        env["AO_REBIRTH_GAMEDATA_PATH"] = str(ROOT / "GameData")
        files = build_candidate(args.expected_sha, env)
        check_source()
    else:
        if not all((args.runtime_source_sha, args.destination, args.manifest)):
            parser.error("release requires --runtime-source-sha, --destination and --manifest")
        require_same_source(args.expected_sha, args.runtime_source_sha)
        if not re.fullmatch(r"/srv/[a-zA-Z0-9_-]+", args.destination):
            raise ValueError("destination must be a single release directory under /srv")
        manifest = read_manifest(args.manifest)
        if manifest["SOURCE_SHA"] != args.expected_sha:
            raise ValueError("manifest source mismatch")
        for key in ARTIFACTS:
            path = Path(manifest[key])
            if (path / "SOURCE_SHA").read_text().strip() != args.expected_sha:
                raise ValueError("artifact source mismatch")
            if "LINUX_ACCEPTANCE=PASS" not in (path / "LINUX_ACCEPTANCE.env").read_text().splitlines():
                raise ValueError("native Linux acceptance required")
        identity = {"accepted_runtime_source_sha": args.runtime_source_sha,
                    "corrected_release_tooling_sha": args.expected_sha,
                    "final_release_source_sha": args.expected_sha,
                    "runtime_source_unchanged": True}
        files = package_files(ROOT, manifest, args.destination, identity)
    write_archive(files, args.output, int(git("show", "-s", "--format=%ct", "HEAD")), level=4 if args.candidate else 9)
    verify_archive(args.output, files, candidate_env=env)
    if args.candidate:
        check_source()
        print("SOURCE_SHA=" + args.expected_sha)
        print("DEPLOYMENT_AUTHORIZED=NO")
    print("DEPLOYMENT_DEPENDENCY_COMPLETENESS_GUARD=PASS")
    print("EXTRACTED_DEPLOYMENT_ENTRYPOINT=PASS")
    with args.output.open("rb") as stream:
        print("FINAL_RELEASE_ARCHIVE_SHA256=" + hashlib.file_digest(stream, "sha256").hexdigest())
    print("FINAL_RELEASE_ARCHIVE_SIZE=" + str(args.output.stat().st_size))


if __name__ == "__main__":
    main()
