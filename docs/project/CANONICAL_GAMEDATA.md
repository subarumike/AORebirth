# Canonical GameData

The official AORebirth repository owns the engine, its production readers and their runtime inputs. Every normal change to a quest, conversation, script, loot table, spawn, recipe, progression rule or travel route belongs in the same repository as its reader. The private content dump is an optional source of research and generated candidates. It has no runtime, build or release authority.

Commit dependent engine and GameData changes in one integration change. Keep gameplay rules, item choices and rewards in editable definitions. The engine validates and executes those definitions. A generator supplies a candidate for review and cannot replace corrected records automatically.

## From a fresh checkout

Use 64-bit Python 3.11 or later with the standard library, the usual Windows build tools and a configured local database. Reserve space for the checkout and approximately 10 GB of expanded gameplay content. Follow the development storage policy on managed hosts.

```cmd
python -B Tools\canonical_gamedata.py prepare
cmd /d /c NewZoneEngineBuild\build.cmd
cmd /d /c start-engines.cmd
cmd /d /c status-engines.cmd --core
```

The Windows launcher also runs preparation before normal startup. The product resolves the checkout's top-level GameData directory. Published services may specify the equivalent materialized directory with `AO_REBIRTH_GAMEDATA_PATH`. Keep personal database connections, overrides, capture input, raw client databases, third-party binaries and release settings outside the content tree. New developers need no content-dump credentials. Clear development overrides before acceptance.

For Linux use the [four-engine development workflow](../../LinuxBuild/README.md). Both platforms use this same prepared directory. A development build grants no publication or deployment approval.

## Navigation meshes

Only the lossless representation of each playfield navigation mesh is tracked. The index in GameData.Packed names each playfield, its restored size, and SHA-256 of both representations. Python restores a missing Navmesh.dat in the corresponding playfield directory. An existing mismatched mesh stops preparation. Keep any local changes for comparison before replacing a file. On branch switches review a reported stale mesh, move it aside if needed, then rerun preparation.

Use `python -B Tools/canonical_gamedata.py verify` to check the complete set and decompress each packed file for comparison. After reviewing an authored mesh change, run `python -B Tools/canonical_gamedata.py pack` then verify. Review and commit the changed XZ objects and index together. No GameData file uses Git LFS. The existing historical LFS rules for unrelated research are independent of this workflow.

## Importing reviewed changes

1. Begin with a clean selected revision and retain the generator's exact previous input and output identities. Generate into an ignored directory outside the runtime tree. Keep extraction tools, client files, unfiltered names, capture identifiers and private paths in research storage.
2. Compare the previous generated record, the new candidate and the current tracked record by stable key and field. Apply independently supported fields only. If the current value diverged from the previous generated value, preserve the manual correction and resolve the conflict with its owner. Reject unexplained deletions, renamed keys, unresolved dependencies and newly ambiguous identities. Never synchronize by copying an output directory over GameData.
3. Use the existing schema and production reader for each change. Register any new reader, schema, path and dependency in the same review. Keep Faction.json as supplemental gameplay data pending an identified reader. Keep content-addressed mission catalogs immutable. A reviewed revision to a pinned catalog must update its identity and all dependent references together.
4. Compare the full inventory and Git diff with the selected source. Review all removals explicitly. Check text and decoded binary metadata for secrets, personal information and capture content. Document authorship and redistribution rights. Check individual blob sizes and the proposed transfer size before publication.
5. Run the relevant authorized checks. For this migration the release helper compares the logical inventory against Git blob IDs for direct content and the index for restored meshes. Commit the validated runtime delta with tests and documentation. Retain the private generation evidence separately.

## Release and rollback

Fetch the official repository and select the authorized master revision. Materialize its GameData and verify the complete manifest. The existing receipt field `CONTENT_DUMP_SHA` holds the same selected commit as `PUBLIC_MASTER_SHA` for new releases. Older receipts retain their historical meaning. Engine selection, release authorization, service configuration, database safety and rollback controls still apply. Windows, Linux and the installed payload must have the same logical GameData manifest. Package the restored files once. Keep research archives and packed transport files out of the runtime package.

## Initial publication

The reconciled runtime inventory contains 6,912 files and 10,292,193,061 bytes.
Git stores 6,432 directly, plus 480 lossless mesh archives and their index.
The complete logical SHA-256 manifest is
`419193e49ae09f14764f849375c8ca8b2a6df72a39a45a9a3da0fe6010c91b77`.
These counts describe the migration. Subsequent releases compute their own
manifest from their selected commit.

The historical mission samples belong to the ZoneEngine tests. Their fixture
retains the five layout generators, checksums, room links and verified placement
fields. It excludes packet bodies and player identifiers. Research inputs,
operational settings, account records, logs and deployment receipts stay outside
GameData.
