# Playfield data and navigation meshes

## Current contributor workflow

Use the same public AORebirth revision for code, `GameData/` and
`GameData.Packed/`. Commit playfield metadata, spawn definitions and other
runtime files under `GameData/`. Navigation meshes are stored losslessly as
`GameData.Packed/<id>.xz` with a tracked `GameData.Packed/index.json`.
The runtime reads `GameData/Playfields/<id>/Navmesh.dat`. Git ignores these
restored files.

From the repository root, follow the [development storage policy](../ai/DEVELOPMENT_STORAGE_POLICY.md)
and use Python 3.11 or newer with LZMA support. On a fresh checkout or after
updating the selected revision, prepare missing meshes and verify the complete set.

```text
python -B Tools/canonical_gamedata.py prepare
python -B Tools/canonical_gamedata.py verify
```

`prepare` verifies the packed bytes, restores missing files and preserves
existing meshes. It stops on a differing local mesh. Review that difference
before replacing or repacking the file. `verify` checks both the compressed
bytes and the decompressed size and SHA-256 against the index. It requires
the restored files to exist.

For an intentional navigation change, prepare the full set **before** editing.
After editing the affected `Navmesh.dat` files, run both commands below.

```text
python -B Tools/canonical_gamedata.py pack
python -B Tools/canonical_gamedata.py verify
```

Review and commit the changed `.xz` files and index together. Keep unrelated
local changes separate. The release manifest covers the complete restored
runtime tree. Keep `AO_REBIRTH_PLAYFIELD_PACKAGE_ARCHIVE` unset for Linux
acceptance. The wrapper prepares the meshes from the verified revision.

## Historical structural archive

The remaining sections describe the former offline extraction artifact and
its reproducibility checks. Use them only to investigate historical evidence.
The archive has no role in current build, runtime or release intake.

The pinned `docs/generated/playfields/playfield-package-manifest.json` identifies
4,710 files / 264,151,897 extracted bytes. The archive owns only the
`AORebirth/GameData/Playfields` structural subtree. Existing tracked root GameData
catalogs, editable `AORebirth/GameData/PlayfieldContent` overlays, and `items.dat`
are not regenerated, archived, or replaced by this workflow.

This is **structural-only source material, not runtime activation authority**.
Geometry/placement extraction does not establish an NPC identity, a New-engine
profile bridge, mission logic, loot, combat, or permission to spawn anything.
The official placement corpus and capture-backed runtime gates remain separate.
The supplied installation's client version is deliberately unasserted. The
manifest records metadata raw-resource hashes where they exist, source/build
fingerprints of the inspected exporter, and the exact recorded extraction
invocation. It does not invent missing raw-resource identities or a Git SHA.

### Immutable archive

- File index SHA256: `aa7dca68a698a720c7781039d92b680d7eb62d89577d83e2ab9c1959149efb67`
- ZIP SHA256: `6b3c06c234923d07a8d476b710d650e620aafd0775602c2e38160af8bdc69b26`
- ZIP size: 264,668,325 bytes.
- Local integration artifact: `build-verify/playfield-package/aorebirth-playfields-structural-v1.zip` (ignored; not committed).

ZIP entries are sorted, stored without compression, timestamped identically, and
given fixed regular-file permissions. The generated ZIP32 central-directory
creator-platform byte is normalized because the framework otherwise stamps the
host OS. This normalization touches only new exporter output, never supplied
archives. `export` validates the source tree first and then requires the new
archive to match the pinned archive digest. The framework behavior is documented
in its [ZipArchiveEntry implementation](https://github.com/dotnet/runtime/blob/main/src/libraries/System.IO.Compression/src/System/IO/Compression/ZipArchiveEntry.cs).

### Historical tooling and command lines

Run from the repository root. On Windows use the `.cmd` wrapper; on Linux invoke
the `.sh` wrapper with `bash`. The tool is offline and has no runtime network,
database, game-client, engine-control, or migration authority.

```text
Tools\manage_playfield_package.cmd --self-test
Tools\manage_playfield_package.cmd validate-current --root AORebirth\GameData\Playfields --manifest docs\generated\playfields\playfield-package-manifest.json
Tools\manage_playfield_package.cmd import --root AORebirth\GameData\Playfields --manifest docs\generated\playfields\playfield-package-manifest.json --archive <explicit-local-archive>
Tools\manage_playfield_package.cmd export --root AORebirth\GameData\Playfields --manifest docs\generated\playfields\playfield-package-manifest.json --archive <new-local-output-archive>
```

`import` requires an absent or empty managed `GameData/Playfields` directory. It
verifies the archive's SHA256/size, rejects traversal, casing conflicts, duplicate,
missing, extra, directory, and symlink archive entries, bounds extracted lengths,
then verifies every staged file before moving the complete tree into place.
Existing files are never merged, overwritten, or pruned. A nonempty target stays
unchanged and causes failure. Only an empty managed directory or a private
importer-created staging directory can be removed. Source/output path chains
must not contain symlinks or Windows reparse points.

The pinned manifest is a trusted repository input; do not accept a replacement
manifest shipped alongside an untrusted archive. `create` is an explicit
maintainer operation for producing a separately reviewed new manifest/archive,
not a normal build step or a workaround for a hash mismatch:

```text
Tools\manage_playfield_package.cmd create --root AORebirth\GameData\Playfields --manifest <new-manifest-output> --archive <new-archive-output> --repository-root . --provenance-file docs\generated\playfields\playfield-package-extraction-provenance.json
```

Update extraction provenance only when a newly authorized offline extraction
actually occurs. `create`/`export` refuse existing outputs, including failed or
partial previous outputs; they do not delete or replace them implicitly.

### Historical Linux acceptance

Earlier acceptance runs required the external archive and checked its bytes
against the pinned structural manifest. These records establish the artifact
identity for those runs. Gameplay, profile parity, migration and deployment
each retain their own acceptance requirements.
