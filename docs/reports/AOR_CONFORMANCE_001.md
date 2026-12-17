# AOR-CONFORMANCE-001 | Item conversion

Baseline `3e65c22e50ab38ed6c631d06e618cc24c0ed490a`. The [audit](../Audits/GhidraConformance/AOREBIRTH_GHIDRA_CONFORMANCE_AUDIT.md) and [roadmap](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) identify REQ-DATA, ACT-LOSS and ACT-DOOR. This repair ends at deserialization. Eligibility, execution, movement and the four engine boundaries are unchanged.

## Source to runtime

**OBSERVED** The read-only evidence revision was `9ab6b7b552f789c4f2a83f780836f70a7bd07e95`. The independently decoded investigation 024 archive (`original_gameplay_effects/index.jsonl` and `definitions.bin`, manifest SHA-256 `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87`) stores programs under field 22/36 and ordered event lists under field 2. The `doorKeys` table in the housing archive's `housing.json` independently identifies each destination. The verifier checks the input manifests before reading. No client content is executed.

**PROVEN** `ItemDatExporter.BuildTemplates` supplies AODB 1.0.13 typed objects, file stats and raw records. The old mapper used the typed object's event and action lists even when the reader stopped early. The payload retained after the 12-byte header still contained the missing programs.

| Original item | Typed read stopped at | Recovered action | Added SpellData |
| --- | --- | --- | ---: |
| 81797 Clan Member Chip - Omni Style | 51029 rejects field 15/23 | Use, one criterion | 0 |
| 160646 LC - testcontroller | 51051 rejects event 24 | Use, three ordered words | 3 |
| 205407, 205408, 205409, 205410, 209562, 209563, 209564, 209565, 209566, 209567 Knut multitemplate test1 | 51051 rejects event 14 | Wear, one criterion each | 10 |
| 213967, 213968 Gloves of High Sensation | Constructor 0 fails class admission | Wear, two criteria each | 20 |

`ItemProgramReader` walks the little-endian payload for the incomplete item classes above. It checks field and array framing, uses AODB's SpellData and Criterion readers, rejects unknown layouts and requires complete consumption. Both emitted views use the same fresh lists. The first OnUse entry on 160646 remains exactly once. Item 81798 has no action list to recover. The original typed-read diagnostics and bytes remain available for further work. All other template fields match the audited baseline.

The 15 new event groups contain 31 occurrences of 53045 (including the signed −10 on 160646) and two of 53039. The existing texture projection retains all three source words in the RDB view and passes the first two to the positional consumer.

**PROVEN** Opcode 53137 already retained its single numeric operand in spell stat 39. `FunctionSets.cfg` specified a four-byte skip (`4x`). The corrected `1n` consumes that word. Conditional criteria, source order and sibling functions are unchanged.

| Item | Event and zero-based position | Destination |
| --- | --- | ---: |
| 118262 New Citizens Omni-Tek Apartment Complex | OnEnter 0 | 1406 |
| 118263 New Citizen Neutral Apartment Complex | OnEnter 0 | 1407 |
| 118264 New Clan Citizens Apartment Complex | OnEnter 0 | 1405 |
| 225624 Jobe Apartment Door | OnEnter 0 | 4327 |
| 225625 Jobe Luxury Apartment Door | OnEnter 0 | 4534 |
| 281160 Orbital Apartment Door | OnUseItemOn 2, after 53044 and 53064 | 6001 |

`ItemRdbMapper` writes DatItemTemplate actions and events plus the RDB mirror. `ItemsDatWriter` serializes 14 MessagePack slices compressed with zlib to `GameData/items.dat`. `ItemsDatReader.Read` and `DatItemMapper.ToTemplate` expose the grouped requirements, spell arguments and per-spell conditions through ItemTemplate. The runtime tests assert these values without calling gameplay handlers.

## Reconciliation

The audited catalog SHA-256 was `f470fa9d8683f95e6642f0115d0a8641eee1ab92e8d6acac5412e2afe8604ebe`. The pre-fix extractor in the working tree produced `eefd3610664b2cc0cab38423465666fa9f1e82f34f7d866a0b3a11c06d489344`. Its only decoded differences were 25 enum spellings in 17 records from an unrelated local Operator.cs edit (121, MustBeInRaid). Repeated corrected extractions produced `3d497d4d87b8ceb91d76356eb6fa024644a2a00a2e0e5dfa82345a508f3d1070`.

A three-way comparison isolated the converter delta while retaining the audited enum spellings, including the disjoint changes in slice 13. For the final generation, the existing exporter project and its statically linked files were read from the proposed Git tree into the managed workspace under the checkout's build policy. This uses the baseline Operator.cs and leaves the unrelated working copy alone. Two independent extractions from this input produced identical files with SHA-256 `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b`. The complete decompressed bytes also matched every slice of the independently reconciled candidate. Only the compressed representation of slice 13 differed. The committed catalog is the direct output of the corrected extractor. No template values were patched by hand.

**PROVEN** The offline regression compared 120,842 items and 10,965 nanos in ID order. Exactly 20 records changed. All 131,787 others had identical serialized bytes. The changed records matched the original catalog with only the evidence-derived deltas applied. The check covered 425,868 spells across 121,941 event groups, 461,258 action criteria and 104,984 spell criteria. All opcode totals matched. The 23 state and 3,944 placement instructions outside items.dat were independently counted by opcode. None uses 53039, 53045 or 53137.

### Differences from the original resources

The following are independent comparisons with the source archive. Counts overlap. None represents an extra change to an unaffected record.

* Existing representation rules convert 39,605 zero kind headers to instance IDs. The RDB view retains one empty action group and 31 empty event groups. The runtime projection omits those groups. Records are joined by ID because the catalog is sorted.
* All 87,648 positional differences reproduce exactly from existing formatting rules. There are 56,761 configured skips alone, 20,981 hash conversions alone, 6,513 string trims alone, 3,155 skips with hash conversion, 237 skips with trimming and one hash with trimming. Six door omissions disappear and the two recovered texture rows enter this comparison. Matching the configured projection does not establish gameplay eligibility.
* The original seven 53033 target differences remain. ID 55695 maps 2 to 3. IDs 248798, 248799, 248807, 248808, 248811 and 248812 map 3 to 2. These are also the seven common-field differences. The audit treats target selection separately.
* The typed nano mirror differs from the source in both stat lists 23 and 24 for 10,965 nanos. All 10,965 runtime nano stat maps match file field 15/23. List 43 has no differences. Five additional item list-23, name, description and runtime stat differences are on 81797, 81798, 95540, 213967 and 213968. None of these fields changed. They lie outside the confirmed program and door corrections.
* The catalog still records 744 incomplete typed reads and 3,502 unread bytes in aggregate. Keeping the reader diagnostics preserves the evidence of the original failures even when the program lists have been independently recovered.

**UNVERIFIED** These tests do not establish that an inactive template should become eligible or that any existing server handler should change. Pre-existing discrepancies above are preserved, with no claim that every one is an intentional retail correction. No private package, live database or client session was involved.

## Validation

Use the existing monitored development runner with its normal capacity and process limits. The examples below show the child commands. Use an isolated empty output directory per extraction, a read-only evidence root, and the audited Git blob for BASELINE. Paths are placeholders. The corpus script rejects any other baseline SHA-256.

```text
dotnet build Tools/RDBDataExtractor/RDBDataExtractor.csproj -c Release --no-incremental --nologo /m:1 /nr:false
RDBDataExtractor.exe extract --self-test
RDBDataExtractor.exe extract --ao-path CLIENT_ROOT --gamedata-dir OUTPUT --overwrite --skip-playfields --skip-monster-data --skip-dynel-collision --skip-text
python -B -X faulthandler Tools/tests/verify_lossless_item_conversion.py --evidence-root EVIDENCE_ROOT --baseline BASELINE --candidate OUTPUT/items.dat --repeat REPEAT/items.dat
dotnet build Tools/MissionChestRKCatalog/MissionChestRKCatalog.csproj -c Release --nologo /m:1 /nr:false
MissionChestRKCatalog.exe --gamedata-root OUTPUT --output-root REPORT --reader-validation --exporter-assembly RDBDataExtractor.dll --ao-client-root CLIENT_ROOT
python -B Tools/canonical_gamedata.py verify
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test ROOT
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce ROOT BASE_SHA
python -B -X faulthandler -m unittest discover -s Tools/tests -p test_runtime_catalog_contract.py
python -B -X faulthandler -m unittest discover -s Tools/tests -p test_windows_release_contract.py -k test_pvp_and_pork_catalog_admission -k test_authoritative_catalog_validation -k test_hash_bound_prior_checkpoint -k test_already_present_content -k test_content_source_worktree
python -B Tools/runtime_catalog_contract.py --base BASE_SHA
cmd.exe /d /c tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 1536 --operation-timeout 540 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -p:MissionChestFocusedTests=true --filter "FullyQualifiedName~LosslessItemConversionTests|FullyQualifiedName~ItemsDatCompressionCompatibilityTests"
cmd.exe /d /c tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 1536 --operation-timeout 540 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -p:RuntimeCatalogFocusedTests=true --filter "FullyQualifiedName~RuntimeCatalogTests.LegacyPvpTitlesResolveTheirTextCategoryAndAuthoredFallback|FullyQualifiedName~GameDataContentProviderTests|FullyQualifiedName~MissionModuleDispatchTests"
cmd.exe /d /c tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "ROOT\NewZoneEngineBuild\build.cmd"
git diff --check
git diff --cached --check
git status --short
```

**PROVEN** Extractor self-test, repeat conversion, corpus comparison, production reader (131,807 distinct IDs), 21 new runtime regressions and seven existing compatibility tests passed. The architecture guard passed 43 mutation checks with 216 inherited findings and zero introduced. The 19 runtime catalog contract tests and all 11 required catalog paths passed. The 15 focused runtime catalog and dispatch tests passed. The feature validation wrapper observed Chat, Login, World and Zone compilation and verified all four outputs against the final working-tree inputs. Existing dependency and analyzer warnings remain. These are development checks against the local checkout, including its pre-existing changes.

**PROVEN** `GameData.Packed` indexes navigation meshes only. All 480 archives expanded to the expected 9,725,113,168 bytes. The item catalog is a direct Git blob and requires no packed counterpart. An offline Linux container (local SDK image `sha256:72dd743782f2ae7e5476fd64f6a460045e3998dc862218b80e6944cba79a01b0`, network disabled, read-only mounts) used `find` and `sha256sum -z` to independently compare path sets, byte lengths and SHA-256 values with the Windows inventory. Both views matched for 6,911 files totaling 10,222,908,839 working-tree bytes. Windows Git blob IDs were used to encode the combined manifest after byte identity checks.

* Working tree including the existing 14 edited spawn files — `acee77a89e8c18fbb5e462fe1641104d9610af98ce32af886002f0f2cfc716be`.
* Task-only Git projection using those 14 original blobs on both sides — `22d73b90cfa468a221d42fdb5da807ee646c4986379028b6712077fab7d5ce75`. `windows_release_contract.verify_repository_gamedata` passed for this projection using the actual staged Git tree.

### Validation bounds

* Five of seven release catalog admission fixtures passed. `test_already_present_content_preserves_owner_bytes_and_replays_applied_chain` and `test_already_present_content_rejects_stale_drift_and_tampered_proofs` failed before checking any converted catalog. The existing fixture in `Tools/tests/test_windows_release_contract.py` returns the literal bytes `ignored` for every Git invocation. Intake now calls `verify_repository_gamedata`, whose `repository_files` expects tab-delimited records from `git ls-tree -rlz`. The split at `tools/windows_release_contract.py:860` fails. The fixtures and policy are unchanged by Task 001.
* The [audit validation record](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json) still matches all three local policy hashes. The existing failure at `Tools/tests/test_patch_mode_governance.py:147` concerns the storage paragraph at `docs/project/BUILD_RELEASE_CONTRACT.md:202–205`, absent from the matching AGENTS.md section. Reused that failure per policy. The aggregate clean-proposal gate also requires a clean committed checkout. No aggregate pass or release readiness is claimed.
* Windows recorded intermittent access violations during intermediate Python runs and a .NET reader attempt on a working-tree export. The cause is unverified. The final comparisons used the repository-supported CPython 3.13.14 runtime with process-local CPU affinity and bounded Windows Jobs. Both the final reader and runtime tests succeeded. No global configuration, runtime safeguards or policy changed.
