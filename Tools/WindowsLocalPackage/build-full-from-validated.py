"""Produce a complete standalone ZIP while reusing validated compressed assets.

The six measured launcher/broker replacements already have a complete target
manifest. This producer changes their container into a normal standalone ZIP;
it never copies updater helpers or extracts/recompresses unchanged GameData.
"""

from __future__ import annotations

import argparse
import copy
import csv
import hashlib
import io
import json
import os
from pathlib import Path
import re
import stat
import struct
import subprocess
import sys
import time
import uuid
import zipfile


BLOCK = 1024 * 1024
MAX_SMALL_INPUT = 32 * BLOCK
REPLACEMENTS = {
    "AORebirth.exe", "tools/AccountBroker/AORebirth.AccountBroker.Service.exe",
    "tools/AccountBroker/AORebirth.AccountBroker.dll", "provenance.json",
    "inventory.csv", "package-manifest.json",
}
REPLACEMENT_ZIP_FILES = {
    *("standalone-update/payload/" + name for name in REPLACEMENTS),
    "standalone-update/patch.json", "standalone-update/apply-patch.ps1",
    "Update AORebirth.cmd", "Undo AORebirth update.cmd", "READ ME - Local update.txt",
}


def require(value, message):
    if not value:
        raise ValueError(message)


def plain(path):
    path = Path(os.path.abspath(path))
    for part in (path, *path.parents):
        try:
            value = part.lstat()
        except FileNotFoundError:
            continue
        require(not part.is_symlink() and not getattr(value, "st_file_attributes", 0) & 0x400,
                "Archive paths cannot contain reparse points")
    return path


def identity(path):
    value = path.stat()
    return value.st_dev, value.st_ino, value.st_size, value.st_mtime_ns


def sha(data):
    return hashlib.sha256(data).hexdigest()


def file_sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def json_object(pairs):
    result = {}
    for name, value in pairs:
        require(name not in result, "Duplicate JSON property")
        result[name] = value
    return result


def json_bytes(data):
    return json.loads(data.decode("utf-8-sig"), object_pairs_hook=json_object)


def canonical(name):
    name = name.replace("\\", "/")
    path = name[:-1] if name.endswith("/") else name
    require(path and not path.startswith("/") and ":" not in path and "\x00" not in path,
            "Unsafe ZIP member path")
    require(all(part not in ("", ".", "..") and not part.endswith((".", " ")) for part in path.split("/")),
            "Noncanonical ZIP member path")
    return name


def index_archive(archive):
    require(0 < len(archive.infolist()) <= 32768, "Archive inventory exceeds its bound")
    result, seen = {}, set()
    for info in archive.infolist():
        name = canonical(info.filename)
        require(name.casefold() not in seen, "Duplicate Windows ZIP member")
        seen.add(name.casefold())
        require(not info.flag_bits & 1 and not stat.S_ISLNK(info.external_attr >> 16),
                "Encrypted or symlink ZIP members are unsupported")
        require(info.compress_type in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED),
                "Unsupported ZIP compression method")
        if name.endswith("/"):
            require(info.file_size == 0, "A ZIP directory contains data")
        result[name] = info
    return result


def small_member(archive, index, name):
    require(index[name].file_size <= MAX_SMALL_INPUT, "Replacement or metadata exceeds its bounded size")
    return archive.read(index[name])


def manifest_rows(document):
    require(document["schemaVersion"] == 2 and document["architecture"] == "win-x64", "Unsupported standalone manifest")
    result, folded = {}, set()
    for row in document["files"]:
        name = canonical(row["path"])
        require(not name.endswith("/") and name.casefold() not in folded, "Duplicate manifest member")
        folded.add(name.casefold())
        require(type(row["length"]) is int and row["length"] >= 0 and re.fullmatch(r"[0-9a-f]{64}", row["sha256"]),
                "Invalid manifest identity")
        result[name] = row["length"], row["sha256"]
    require(result, "The complete runtime inventory is required")
    return result


def csv_rows(data):
    result = {}
    for row in csv.DictReader(io.StringIO(data.decode("utf-8-sig"), newline="")):
        require(set(row) == {"path", "length", "sha256"}, "Invalid inventory CSV")
        name = canonical(row["path"])
        require(name not in result, "Duplicate inventory CSV member")
        result[name] = int(row["length"]), row["sha256"]
    return result


def replacement_inputs(args, receipt_bytes):
    receipt = json_bytes(receipt_bytes)
    require(receipt["schemaVersion"] == 1 and receipt["status"] == "PASS", "Successful focused validation is required")
    for name in ("STARTUP_LIFECYCLE", "LOCAL_REGISTRATION", "OFFLINE_PACKAGE"):
        require(receipt["checks"][name] == "PASS", "Required focused validation did not pass: " + name)
    replacement_path = plain(args.replacements_archive)
    require(replacement_path.stat().st_size <= MAX_SMALL_INPUT, "The validated replacement ZIP exceeds its bounded size")
    data = replacement_path.read_bytes()
    require(sha(data) == args.replacements_sha256, "The replacement ZIP differs from the validated selection")
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        index = index_archive(archive)
        require(set(index) == REPLACEMENT_ZIP_FILES, "The replacement ZIP inventory changed")
        descriptor = json_bytes(small_member(archive, index, "standalone-update/patch.json"))
        require(descriptor["schemaVersion"] == 1 and re.fullmatch(r"[0-9a-f]{40}", descriptor["sourceHead"]),
                "The replacement source identity is invalid")
        require(len(descriptor["files"]) == 6 and {row["path"] for row in descriptor["files"]} == REPLACEMENTS,
                "Exactly six reviewed replacements are required")
        payloads = {}
        for row in descriptor["files"]:
            payload = small_member(archive, index, "standalone-update/payload/" + row["path"])
            require((len(payload), sha(payload)) == (row["length"], row["sha256"]), "A validated replacement changed")
            payloads[row["path"]] = payload
    target = json_bytes(payloads["package-manifest.json"])
    require(sha(payloads["package-manifest.json"]) == descriptor["targetPackageManifestSha256"], "The target manifest identity differs")
    require(receipt["basePackage"]["manifestSha256"] == descriptor["basePackageManifestSha256"], "Baseline evidence differs")
    provenance = json_bytes(payloads["provenance.json"])
    patch = provenance["standalonePatch"]
    require(patch["validationReceiptSha256"] == sha(receipt_bytes) and patch["validationReceiptBytes"] == len(receipt_bytes),
            "The complete-package replacements differ from their focused evidence")
    require(patch["sourceHead"] == descriptor["sourceHead"] == target["standalonePatch"]["sourceHead"],
            "Component source provenance differs across metadata")
    require(patch["baseArchiveSha256"] == receipt["basePackage"]["archiveSha256"], "Original archive evidence differs")
    require(patch["retainedEngineAndGameDataProvenance"] is True, "Original runtime provenance must be retained")
    for name in REPLACEMENTS - {"provenance.json", "inventory.csv", "package-manifest.json"}:
        matches = [row for row in receipt["outputs"] if Path(row["path"]).name == Path(name).name]
        require(len(matches) == 1 and (matches[0]["size"], matches[0]["sha256"]) == (len(payloads[name]), sha(payloads[name])),
                "A shipped component differs from the successful focused validation")
    return receipt, descriptor, target, provenance, payloads


def validate_baseline(archive, index, receipt, descriptor, target, provenance, payloads):
    require(all(name.startswith("AORebirth/") for name in index), "The original package has an unexpected root")
    base_bytes = small_member(archive, index, "AORebirth/package-manifest.json")
    require(sha(base_bytes) == descriptor["basePackageManifestSha256"], "Original package manifest differs")
    base = json_bytes(base_bytes)
    before, after = manifest_rows(base), manifest_rows(target)
    files = {name.removeprefix("AORebirth/") for name in index if not name.endswith("/")}
    require(files == set(before) | {"package-manifest.json"}, "Original ZIP lacks the complete runtime inventory")
    require(set(before) == set(after), "Unrelated runtime additions/removals are not supported")
    require({name for name in before if before[name] != after[name]} == REPLACEMENTS - {"package-manifest.json"},
            "Only the reviewed launcher, broker and metadata may change")
    require({key: value for key, value in target.items() if key not in ("files", "standalonePatch")} ==
            {key: value for key, value in base.items() if key != "files"}, "Original source/content provenance changed")
    for name, (size, _) in before.items():
        require(index["AORebirth/" + name].file_size == size, "Original ZIP member length differs from its manifest")
    for row in descriptor["files"]:
        name = row["path"]
        old = small_member(archive, index, "AORebirth/" + name)
        require((len(old), sha(old)) == (row["beforeLength"], row["beforeSha256"]), "Original changed component differs")
        if name != "package-manifest.json":
            require(after[name] == (len(payloads[name]), sha(payloads[name])), "Target manifest differs from its measured payload")
    old_provenance = json_bytes(small_member(archive, index, "AORebirth/provenance.json"))
    require({key: value for key, value in provenance.items() if key != "standalonePatch"} == old_provenance,
            "Original engine/content/build provenance was modified")
    require(csv_rows(payloads["inventory.csv"]) == {name: row for name, row in after.items() if name != "inventory.csv"},
            "Complete target CSV and manifest inventories differ")
    require(base["windowsGameDataManifestSha256"] == target["windowsGameDataManifestSha256"], "GameData changed")
    return base, before, after


def consume(source, count, digest, destination=None):
    require(count >= 0, "Invalid original ZIP record range")
    while count:
        data = source.read(min(BLOCK, count))
        require(data, "Unexpected end of original ZIP record")
        digest.update(data)
        if destination is not None:
            destination.write(data)
        count -= len(data)


def copy_compressed_record(writer, source, info, end, digest):
    """Adapt only the local filename; let pinned ZipFile write the central ZIP64.

    CPython's writer keeps filelist, NameToInfo and start_dir while producing
    entries. Registering an unchanged local record with its measured new offset
    permits the same maintained central-directory writer to handle ZIP64 offsets.
    No compressor, CRC or GameData reader runs for these reused records.
    """
    require(source.tell() == info.header_offset and writer.fp.tell() == writer.start_dir,
            "ZIP local record sequence changed")
    header = source.read(30)
    require(len(header) == 30 and header[:4] == b"PK\x03\x04", "Invalid original local ZIP header")
    digest.update(header)
    flags, method = struct.unpack_from("<HH", header, 6)
    name_length, extra_length = struct.unpack_from("<HH", header, 26)
    require(flags == info.flag_bits and method == info.compress_type, "Local/central ZIP flags differ")
    old_name, extra = source.read(name_length), source.read(extra_length)
    require(len(old_name) == name_length and len(extra) == extra_length, "Truncated local ZIP filename/extra")
    digest.update(old_name)
    digest.update(extra)
    encoding = "utf-8" if flags & 0x800 else "cp437"
    require(old_name.decode(encoding) == info.orig_filename, "Local/central ZIP names differ")
    require(source.tell() + info.compress_size <= end, "Overlapping original compressed ZIP records")
    normalized = canonical(info.filename)
    try:
        name = normalized.encode("ascii")
    except UnicodeEncodeError:
        name, flags = normalized.encode("utf-8"), flags | 0x800
    new_header = bytearray(header)
    struct.pack_into("<H", new_header, 6, flags)
    struct.pack_into("<H", new_header, 26, len(name))
    target_info = copy.copy(info)
    target_info.filename = target_info.orig_filename = normalized
    target_info.flag_bits = flags
    target_info.header_offset = writer.fp.tell()
    writer.fp.write(new_header)
    writer.fp.write(name)
    writer.fp.write(extra)
    consume(source, end - source.tell(), digest, writer.fp)
    writer.filelist.append(target_info)
    writer.NameToInfo[normalized] = target_info
    writer.start_dir = writer.fp.tell()
    return target_info


def tooling_identity():
    root = Path(__file__).resolve().parents[2]
    result = subprocess.run(["git", "-C", str(root), "rev-parse", "HEAD"], capture_output=True, text=True, timeout=15, check=True)
    return {"head": result.stdout.strip(), "producerSha256": file_sha(Path(__file__).resolve()),
            "python": sys.version, "zipfileSha256": file_sha(Path(zipfile.__file__).resolve())}


def produce(args, report):
    require(sys.implementation.name == "cpython" and sys.version_info[:2] == (3, 13),
            "This measured raw-record path requires the project's CPython 3.13 runtime")
    base_path, output = plain(args.base_archive), plain(args.output)
    require(output.parent.is_dir() and not output.exists(), "Select a fresh ZIP in the monitored operation's owned output directory")
    require(not output.with_name(output.name + ".sha256").exists(), "Preserve the existing output digest sidecar")
    require(re.fullmatch(r"[0-9a-f]{64}", args.replacements_sha256), "Pin the exact validated replacements ZIP SHA256")
    receipt_bytes = plain(args.focused_receipt).read_bytes()
    receipt, descriptor, target, provenance, payloads = replacement_inputs(args, receipt_bytes)
    expected_base = receipt["basePackage"]["archiveSha256"]
    require(re.fullmatch(r"[0-9a-f]{64}", expected_base), "Pin the exact accepted original ZIP SHA256")
    original_identity = identity(base_path)
    temporary = output.with_name(output.name + ".partial-" + uuid.uuid4().hex)
    started = time.monotonic()
    try:
        with zipfile.ZipFile(base_path) as original:
            index = index_archive(original)
            base, before, after = validate_baseline(original, index, receipt, descriptor, target, provenance, payloads)
            report["timingsSeconds"]["inputValidation"] = time.monotonic() - started
            infos = sorted(original.infolist(), key=lambda item: item.header_offset)
            require(infos[0].header_offset == 0, "Self-extracting/prefixed archives need a separate reviewed path")
            require(len({item.header_offset for item in infos}) == len(infos), "Duplicate original local ZIP offsets")
            input_digest = hashlib.sha256()
            copied = replaced = reused_compressed = reused_uncompressed = 0
            copy_started = time.monotonic()
            with base_path.open("rb") as source, temporary.open("xb") as destination:
                with zipfile.ZipFile(destination, "w", compression=zipfile.ZIP_DEFLATED, allowZip64=True, compresslevel=6) as writer:
                    require(all(hasattr(writer, name) for name in ("filelist", "NameToInfo", "start_dir")), "Unsupported standard ZIP writer state")
                    writer.comment = original.comment
                    written = {}
                    for ordinal, info in enumerate(infos):
                        end = infos[ordinal + 1].header_offset if ordinal + 1 < len(infos) else original.start_dir
                        require(source.tell() == info.header_offset and end > info.header_offset, "Original ZIP record ranges overlap")
                        name = canonical(info.filename)
                        relative = name.removeprefix("AORebirth/")
                        if relative in REPLACEMENTS:
                            consume(source, end - source.tell(), input_digest)
                            changed_info = copy.copy(info)
                            changed_info.filename = changed_info.orig_filename = name
                            writer.writestr(changed_info, payloads[relative], compress_type=zipfile.ZIP_DEFLATED, compresslevel=6)
                            written[name] = changed_info
                            replaced += 1
                        else:
                            written[name] = copy_compressed_record(writer, source, info, end, input_digest)
                            copied += 1
                            reused_compressed += info.compress_size
                            reused_uncompressed += info.file_size
                    # Preserve original central ordering independently of local ordering.
                    writer.filelist[:] = [written[canonical(info.filename)] for info in original.infolist()]
                    consume(source, original_identity[2] - source.tell(), input_digest)
                    require(input_digest.hexdigest() == expected_base and identity(base_path) == original_identity,
                            "Original ZIP differs from the exact accepted baseline; no output was published")
                    require(replaced == 6 and copied + replaced == len(infos), "Full archive replacement count differs")
                destination.flush()
                os.fsync(destination.fileno())
            report["timingsSeconds"]["rawCopyAndSixReplacements"] = time.monotonic() - copy_started
            require(identity(base_path) == original_identity, "Original archive changed before publication")
            verification_started = time.monotonic()
            with zipfile.ZipFile(temporary) as finished:
                output_index = index_archive(finished)
                require(set(output_index) == set(index), "Full output membership differs from the original standalone")
                for name, info in output_index.items():
                    require("\\" not in info.filename, "Output ZIP names must use portable forward slashes")
                    relative = name.removeprefix("AORebirth/")
                    if relative in REPLACEMENTS:
                        require(small_member(finished, output_index, name) == payloads[relative], "Written replacement differs")
                    else:
                        original_info = index[name]
                        require((info.file_size, info.compress_size, info.CRC, info.compress_type) ==
                                (original_info.file_size, original_info.compress_size, original_info.CRC, original_info.compress_type),
                                "A reused compressed payload identity changed")
            output_hash = file_sha(temporary)
            report["timingsSeconds"]["outputInventoryAndSha256"] = time.monotonic() - verification_started
            os.link(temporary, output)  # Publish atomically without overwriting any existing artifact.
            temporary.unlink()
            with output.with_name(output.name + ".sha256").open("x", encoding="ascii", newline="\n") as sidecar:
                sidecar.write(output_hash + "  " + output.name + "\n")
            report.update(status="PASS", fullDelivery=True, package=str(output), packageSha256=output_hash,
                          packageBytes=output.stat().st_size, baseArchiveSha256=expected_base,
                          replacementsArchiveSha256=args.replacements_sha256,
                          focusedReceiptSha256=sha(receipt_bytes), publicRuntimeSource=base["publicMasterSha"],
                          componentRepairSource=descriptor["sourceHead"], packagingTooling=tooling_identity(),
                          completeFiles=len(after) + 1, directoryEntries=sum(name.endswith("/") for name in index),
                          gameDataFiles=sum(name.startswith("GameData/") for name in after),
                          copiedCompressedRecords=copied, replacedFiles=replaced,
                          reusedCompressedBytes=reused_compressed, avoidedDecompressionBytes=reused_uncompressed,
                          unchangedContentExtractedOrRecompressed=False, customerUpdaterFilesIncluded=False,
                          targetManifestSha256=descriptor["targetPackageManifestSha256"],
                          gameDataManifestSha256=target["windowsGameDataManifestSha256"])
    finally:
        if temporary.exists():
            temporary.unlink()  # Only this fresh, explicitly owned partial output.
        report["timingsSeconds"]["total"] = time.monotonic() - started


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base-archive", required=True)
    parser.add_argument("--replacements-archive", required=True)
    parser.add_argument("--replacements-sha256", required=True)
    parser.add_argument("--focused-receipt", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--report")
    args = parser.parse_args()
    report_path = plain(args.report or (args.output + ".full-package-run.json"))
    require(report_path.parent.is_dir() and not report_path.exists(), "Select a fresh report in the owned output directory")
    require(report_path != plain(args.output) and report_path != plain(args.output + ".sha256"),
            "Report, archive and digest paths must be distinct")
    report = {"schemaVersion": 1, "status": "FAIL", "fullDelivery": True, "timingsSeconds": {},
              "scope": "COMPLETE_STANDALONE_FROM_EXACT_BASE_AND_VALIDATED_SIX_COMPONENT_REPLACEMENTS",
              "packagedStartup": "NOT_RUN_BY_ARCHIVE_PRODUCER", "deploymentPerformed": False, "failure": None}
    try:
        produce(args, report)
    except Exception as error:
        report["failure"] = str(error)
    with report_path.open("x", encoding="utf-8") as stream:
        json.dump(report, stream, indent=2)
        stream.write("\n")
    print("FULL_STANDALONE_PACKAGE=" + report["status"] + "; REPORT=" + str(report_path))
    if report["status"] == "PASS":
        print("REPLACEMENT_ZIP_PATH=" + report["package"])
        print("REPLACEMENT_ZIP_SHA256=" + report["packageSha256"])
    return 0 if report["status"] == "PASS" else 1


if __name__ == "__main__":
    raise SystemExit(main())
