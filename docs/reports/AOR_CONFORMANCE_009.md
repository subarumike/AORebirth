# AOR-CONFORMANCE-009 — Bank publication and inventory preservation

[Roadmap row 9](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md#L19) · [Finding NET-N3-343C287F](../Audits/GhidraConformance/AOREBIRTH_CONSOLIDATED_FINDINGS.json) · [Task 008 baseline](AOR_CONFORMANCE_008.md)

**Scope.** Local feature work on parent `2661bfc42623b84af9c71b3b6bc10df441845b46`. Fresh public master was `ada65912f91be2d3741f601e208c311fc486d92c`. Validation used the requested local parent with the pre-existing workspace edits present throughout. The commit omits those edits, including six unrelated hunks in ItemUseFunctions.cs. No GameData, database, movement, progression, client or release changes.

## Gameplay impact

**PROVEN in controlled server execution.** All seven opener definitions reached the existing bank path under their tested admission conditions. The server already sent a message, but every baseline frame had 12 bytes after the last field read by the original client. The corrected response ends exactly where the independent reader stops. Applying both encoders’ size formulas to the 81 observed pages gives a difference of 972 bytes. This calculation compares frame lengths only. The bank now offers 102 positions, accepts the last legal one, and refuses writes to two positions that the client cannot display. The tests confirm a refused deposit leaves an open backpack open.

| Player action | Task 008 behavior reproduced | Task 009 result |
|---|---|---|
| Open an empty or populated bank | An empty packet was 45 bytes. A three-row sparse packet was 141 bytes. A 97-row packet was 3,149 bytes. | 33, 129 and 3,137 bytes respectively including the 16-byte envelope. Owner, count, sorted placement, unsigned quantity and backpack identity survive. No trailing data. |
| Fill the bank, then add another item or split a stack | With 0–101 occupied, the next free index was 102. A split could allocate there. A bag deposit could also proceed past the displayable end. | First free is −1. The new split allocates no instance and writes nothing. Full-bank deposit retains the carried item, lock state and open bag, without a move acknowledgement. |
| Use the last legal position | A split/join and deposit reached 101, but the bank then advertised space. | Split seven into five and two, rejoin, deposit a four-item stack at 101 and withdraw to 64. Same owned instance, four persisted mutations and two move acknowledgements. A deposit targeting another player is refused. |
| Deposit an open bag when persistence rejects the change | Closed the carried bag before durable success. | No close or move acknowledgement on failure. A successful deposit still closes the bag before acknowledging the move. |
| Load existing items at 102 and 103 | Published indices outside the original window. A high slot could be split, and a retained bag handle could reach deletion of a child. | Both rows remain in the owner's bank at their saved indices. The packet contains only legal positions. The player receives a storage notice. Move, split, join, delete and stale bag-handle deletion cannot touch those items. |
| Open with inconsistent data or a stale session | Could publish a wrong-owner or partial snapshot. A direct call with a mismatched session binding reached the bank. | Reject a wrong owner, type, invalid placement, duplicate slot or instance, or failed template decode before committing a snapshot. Reject missing, detached, closed, dead or quarantined openers. A valid retry can load normally. |

**Inventory policy.** The native capacity and the migration decision are separate. Hydration alone can retain positions 102 and 103 in Bank.Content. This preserves the ownership view used for obtained-item checks, including bags, and keeps ordinary character inventories and overflow untouched. The normal allocator, client lookups and publication use only 0–101. A retained item is unavailable through the bank UI until a separately reviewed recovery policy moves it. No relocation, replacement, retirement, new storage or database migration runs here. The number of real players with retained items is unknown. No production database was queried.

## Original evidence

**OBSERVED.** Read-only AO Stripdown revision `8ad87fab7106cacd4942e741a982482c5183d6c3`. The historical observations inform comparisons only. Runtime has no dependency on them.

* `AO_NETWORK_INVENTORY_026.md`, `AO_INVENTORY_COMPATIBILITY_028.md` lines 30 and 38, `AO_INVENTORY_TRANSACTIONS_028.md` line 49 and `AO_ECON_COMPATIBILITY_035.md` line 71 distinguish Bank from BankCorpse. The 026 example has 97 rows and a 3,121-byte body. The larger 035 observations include **81** sparse bank publications, **5,127** rows and slots **0–101**, with slot 101 present 24 times. All 81 pages had unique in-range slots. The 97-row example is not added to this larger count. Full 102-row coverage is synthetic.
* The 035 page histogram gives 3 empty, 1 with 38 rows, 1 with 39, 49 with 50, 2 with 56, 1 with 97, 5 with 98, 9 with 99 and 10 with 101. Item identity types are 0 × 3,866, 51017 × 1,259 and 51053 × 2. The inventory trace records 16 matched main-to-bank and seven bank-to-character movements. The [local historical capture analysis](../generated/bank_wear_mirror_capture_result.md) also identifies the separate deposit acknowledgement and character inventory paths. The 035 source summary reports two unreadable archives and one bad CSV. No missing observation was inferred from those sources.
* **Fresh Ghidra check.** A monitored isolated copy of the project was processed with Ghidra 12.2_DEV using `analyzeHeadless <scratch> GamecodeRandomEvidence -process Gamecode.dll -readOnly -noanalysis -postScript ExportAppearanceTargets.java <scratch-output> <RVAs>` and a 300-second limit. Verified the executable SHA-256 against Gamecode.dll, `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. All 13 requested functions decompiled. No game process ran.
* **PROVEN.** Gamecode RVAs +72518 → +125baa → +2a5db decode the count and sparse entries. +2a20b reads the two halfwords, identity and ACG item data. +72537 → +125b89 → +2a580 emits the count and each occupied placement in ascending slot order, then returns. +125b1b passes 0x66 to the store constructor at +125b40. +2a55c accepts only nonnegative positions below capacity. +7254b installs the bank on the actor. +49618 searches from zero, +46ca4 withdraws toward main inventory and +46e44 releases the client wrapper. These observations support correcting the list and its bounds independently of the server's existing storage format.

## Production paths and root causes

1. **OpenBank 53092.** The seven OnUse rows each have no operands or row criteria, count 1, interval 0, target 2 and common field 35 equal to 9. MessageRouter and GenericCmdMessageHandler process Use (0x52526858). ItemUseService gates the carried or world object, schedules its delay, then revalidates it. ItemUseFunctions opens for the bound player. PlayerInventory loads the owner's rows through IInventoryRepository.GetBankItems and ItemBuilder, or reuses the hydrated page.
2. **Bank 0x343C287F.** The AOtomation BankMessage contract declared a trailing integer and identity. PlayerInventory filled both. The existing writer and reader agreed with one another, so a local round trip could miss the error. Removed just those two members and assignments. The counted array keeps X3F1 scaling, (N + 1) × 1009. A 13-byte N3 prefix and four-byte count precede N × 32 bytes. Each row carries slot, flags and quantity halfwords, item identity, low and high IDs, quality and its final word. BankCorpse 0x52213420, ordinary container frames and the transport header are unchanged.
3. **Mutations.** ClientContainerAddItem 0x1F4D5F7E and ClientMoveItemToInventory 0x5469373F reach InventoryMoveService. The bank target uses 0xDEAD and the owner's instance. Stored page and slot references use 105. The existing InventoryActionService commit controls publication. ContainerAddItem 0x47537A24 acknowledges success. Action 0x2049527C closes an open bag only after the deposit commits. CharacterAction 0x5E477770 split 0x34, join 0x35 and delete 0x70 use the same bounded page. The special bank-bag child delete path now checks visible entries. The change preserves existing stack, equipment, unique-item and persistence checks.
4. **Capacity.** The old 104-slot constant affected both allocation and loading. Merely reducing it would cause Container.Add to return false for existing surplus rows, which hydration ignored. The corrected loader validates the full set before publishing a page, keeps the two previously writable positions for ownership only, and rejects ambiguous or unsupported input. Bank.EnumerateSlots supplies the already bounded ordered projection. The tested requests cannot select a retained position.
5. **Missing templates.** ItemBuilder.TryFromInstanceRecord now rejects unresolved low or high template IDs on bank records. Previously a missing low became a placeholder and a missing high reused the low. Both endpoints resolved for all 5,127 observed rows. Other inventories keep their previous behavior.

## Affected content

Streamed all **131,807** definitions and **425,868** template spell records using the existing `requirement_conformance_census.records` reader. For each 53092 hit, compared the native 024 `original_gameplay_effects` definition with the canonical items.dat record by typed ID, name, event, ordinal, operands, criteria, count, interval, target and field 35. Checked the action programs with the same reader's `programs` join. Exactly seven instructions on seven items matched. No nano or perk definition owns this opcode. No balance, timer or template edits were necessary.

| Template | Actual content | Admission and result |
|---:|---|---|
| 116807 | Rubi-Ka Banking Service Terminal | 234 terminals in 198 playfields. World use reaches one bank publication. |
| 224406 | Bank Wormhole | 24 terminals in 12 playfields. Same bank route. |
| 227387 | Ancient Altar of Banking | 12 terminals in 12 playfields. Same bank route. |
| 205736 | Briefcase of Holding | Bureaucrat, Psychology ≥300, Title Level ≥4, no fighting opponents. Tested at and below both thresholds, wrong profession and with a registered attacker. The 125 cs delay remains. Death, departure or disconnect cancels delivery. |
| 287004 | TESTLIVEITEM: CoT Bank | Agent, level 220, Alien Level 30, Side 0 together, or GM level above zero. Tested both branches and individual failures. No claim of live distribution. |
| 288760 | Portable Bank Terminal - Seven Days | Immediate carried use, source retained. The product name does not establish expiry mechanics. |
| 288762 | Portable Bank Terminal | Immediate carried use, source retained. Using an opener from storage fails. |

**Placement comparison.** Parsed 630 canonical Dynels.dat files to their exact end, covering 12,627 placements. Compared playfield, record ordinal, identity pair and template with `original_economic_systems/vendors.json`. The two sets of 270 bank terminals in 222 playfields matched with zero extra or missing rows. The runtime test separately decodes these files using PlayfieldDynels.Deserialize, invokes SpawnService.CreateStaticDynel with the placement and its overrides, registers the result, positions a controlled actor at it, sends GenericCmd Use, ticks the queue and serializes the single owner response. All 270 produced a 33-byte empty frame. This checks factory and request behavior independently of the offline join. It does not simulate travel or boot all live playfields.

<details>
<summary>All static bank records grouped by template, with playfield ID and zero-based Dynels.dat ordinals in brackets</summary>

* **116807** — 505 [167, 168] · 550 [28, 29] · 551 [56, 57] · 560 [79, 83] · 565 [16, 17] · 567 [15] · 570 [209] · 585 [8, 32] · 586 [70] · 605 [64] · 610 [113] · 620 [79] · 625 [59] · 630 [121, 124, 127, 132, 136] · 635 [83] · 646 [123, 124, 125, 126] · 647 [23, 24, 25] · 650 [4] · 655 [50] · 665 [205, 207, 208, 213, 217] · 670 [151] · 685 [62, 63, 64] · 687 [26, 27] · 695 [159, 161, 167, 172, 175, 181, 182, 187] · 705 [271, 272] · 716 [0, 1, 2] · 750 [53] · 790 [132, 135] · 791 [1] · 795 [49, 169, 170] · 953 [64] · 955 [8] · 1180 [0, 15] · 1181 [16] · 1182 [36] · 1183 [71] · 1184 [73] · 1185 [61] · 1186 [55] · 1187 [53] · 3000 [10] · 3001 [10] · 3002 [10] · 3003 [10] · 3004 [10] · 3005 [10] · 3006 [10] · 3007 [10] · 3008 [10] · 3009 [10] · 3010 [10] · 3011 [10] · 3012 [10] · 3013 [10] · 3014 [10] · 3015 [10] · 3016 [10] · 3017 [10] · 3018 [10] · 3019 [10] · 3020 [10] · 3021 [10] · 3022 [10] · 3023 [10] · 3024 [10] · 3025 [10] · 3026 [10] · 3027 [10] · 3028 [10] · 3029 [10] · 3030 [10] · 3031 [10] · 3032 [10] · 3033 [10] · 3034 [10] · 3035 [10] · 3036 [10] · 3037 [10] · 3038 [10] · 3039 [10] · 3040 [10] · 3041 [10] · 3042 [10] · 3043 [10] · 3044 [10] · 3045 [10] · 3046 [10] · 3047 [10] · 3048 [10] · 3049 [10] · 3050 [10] · 3051 [10] · 3052 [10] · 3053 [10] · 3054 [10] · 3055 [10] · 3056 [10] · 3057 [10] · 3058 [10] · 3059 [10] · 3060 [8] · 3061 [8] · 3062 [8] · 3063 [8] · 3064 [8] · 3065 [8] · 3066 [8] · 3067 [8] · 3068 [8] · 3069 [8] · 3070 [8] · 3071 [8] · 3080 [8] · 3081 [8] · 3082 [8] · 3083 [8] · 3084 [8] · 3085 [8] · 3086 [8] · 3087 [8] · 3088 [8] · 3089 [8] · 3100 [17] · 3101 [17] · 3102 [17] · 3103 [17] · 3104 [17] · 3105 [17] · 3106 [17] · 3107 [17] · 3108 [17] · 3109 [17] · 3110 [17] · 3111 [17] · 3112 [17] · 3113 [17] · 3114 [17] · 3115 [17] · 3116 [17] · 3117 [17] · 3120 [17] · 3121 [17] · 3122 [17] · 3123 [17] · 3124 [17] · 3125 [17] · 3126 [17] · 3127 [17] · 3128 [17] · 3129 [17] · 3130 [17] · 3131 [17] · 3132 [17] · 3133 [17] · 3134 [17] · 3135 [17] · 3136 [17] · 3137 [17] · 3138 [17] · 3139 [17] · 3140 [17] · 3141 [17] · 3142 [17] · 3143 [17] · 3144 [17] · 3145 [17] · 3146 [17] · 3147 [17] · 3148 [17] · 3149 [17] · 4355 [30] · 4356 [60] · 4357 [120] · 4364 [8] · 4533 [9] · 4563 [4] · 4564 [4] · 4565 [5] · 4567 [5] · 4568 [5] · 4569 [5] · 4571 [10] · 4572 [10] · 4573 [10] · 6001 [1] · 6013 [9] · 6071 [9] · 6104 [28] · 6300 [28] · 6301 [28] · 6302 [28] · 6303 [28] · 6304 [28] · 6305 [28] · 6306 [28] · 7018 [0] · 7019 [0] · 7020 [0]

* **224406** — 4677 [3, 4] · 4680 [3, 4] · 4681 [3, 4] · 4683 [3, 4] · 4686 [3, 4] · 4687 [3, 4] · 4690 [3, 4] · 4691 [3, 4] · 4694 [3, 4] · 4695 [3, 4] · 4697 [3, 4] · 4699 [3, 4]

* **227387** — 4676 [3] · 4678 [2] · 4679 [3] · 4682 [2] · 4684 [2] · 4685 [3] · 4688 [2] · 4689 [3] · 4692 [2] · 4693 [3] · 4696 [2] · 4698 [3]

</details>

## Verification boundaries

**Controlled protocol tests.** ZoneMessageCodec writes the real frame. BankFrameConformanceTests reads the bytes independently with big-endian offsets, including transport length, subtype, actor, count, each entry and final cursor. Empty, sparse out-of-order insertion, 101 alone, 97 entries and 102 entries all lost exactly 12 surplus bytes. Count 50,000 survives unsigned interpretation. The final per-item word remains present. A second session receives nothing. No server deserializer is used as the framing oracle.

| Legal rows | Old body | Correct body | Correct packet |
|---:|---:|---:|---:|
| 0 | 29 | 17 | 33 |
| 1 | 61 | 49 | 65 |
| 3 | 125 | 113 | 129 |
| 97 | 3,133 | 3,121 | 3,137 |
| 102 | 3,293 | 3,281 | 3,297 |

**Production paths with controlled inputs.** BankOpenerConformanceTests exercises the request router, handler, inventory and static use queue, source locks, admission, distance, despawn and lifecycle. Letter of Love 207035 does not open a bank. BankStorageConformanceTests drives the actual lazy loader, bank builder, split/join/delete services and move handlers with in-memory rows and a transactional test double. It covers every occupancy from 0 through 102 while both protected rows are present, conflicting and unresolved input, retry, commit failure, and reopen on the same and a fresh player. The fresh session is reconstructed from retained input rows, without a MySQL round trip. No test replays a captured payload. CharacterAction split and join are exercised at their service methods. Captured traffic, a validated server reply and visible official-client UI are distinct levels of evidence.

**Remaining limits.** No live client or deployment was used. The invalid frame is proven. The exact visible symptom on any particular client remains unverified. The snapshot fix does not create a new server bank session protocol. Client close action 106, distance-driven invalidation, dynamic temporary-item eligibility, exact disconnect settlement and organization storage are separate from this frame and placement repair. A hydrated server page by itself cannot establish that the original bank UI is currently open. No recovery was attempted on a player's saved data. The loading guard refuses an unresolved snapshot as a whole, which can block a bank until its data is corrected. All original rows remain in storage. If the bank cannot hydrate, the existing Player.FindOwnedItem path returns false for a bank-only lookup. Resolving malformed data therefore matters for ownership checks too. There is no new periodic, stacking-buff, expiry or XP/SK/faction behavior.

## Validation

| Gate | Measured outcome |
|---|---|
| Baseline production with new tests | First run 20 passed, 15 failed. An early Briefcase test advanced only one second and attempted to write a derived opponent count. Corrected the fixture to use the authored delay and an actual attacker. The expanded baseline then had **25 passed and 15 failed of 40**, including five independent framing failures, prior surplus-slot behavior, failed deposits, stale-handle and mismatched-session checks. |
| Catalog and focused regression | Initial corrected selection 144/144. Adding the all-placement and all-occupancy sweeps and an invalid endpoint case exposed the generic builder's placeholder in the bank snapshot (145/146). Bank loads now resolve both endpoints before item creation. Final **146 passed, 0 failed, 0 skipped**. Includes 42 bank tests plus the selected backpack, overflow, Task 007 modifier, absorption, Task 008 resistance and pulse coverage. |
| Expanded Task 008 selection plus bank cases | **979 passed, 40 failed, 14 skipped of 1,033.** Against 937/40/14 of 991, all 42 new cases passed. All 40 inherited names with parameters, first 310 diagnostic characters and first Zone frame without line numbers matched. No new, changed or resolved failure signatures. The broad suite is still red. The focused run overlaps this selection. |
| Architecture | Guard build passed, 43/43 mutation cases. PASS_PROPOSED_CHANGES with 216 inherited open findings, zero introduced or resolved. The catalog check ran separately. |
| Windows four-engine development build | Passed with warnings, including NU1902 for MySqlConnector 2.4.0. NewZoneEngineBuild verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs. Development only. |
| Governance | AGENTS.md, BUILD_RELEASE_CONTRACT.md and test_patch_mode_governance.py match the three policy SHA-256 values in the [original audit receipt](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). Inherited line 147 discrepancy unchanged. The storage paragraph at BUILD_RELEASE_CONTRACT.md lines 202–205 is missing from the local AGENTS.md block. No policy changes or repeat of that unrelated failure. |
| Git | Checked the exact parent, scoped index and corresponding working files, staged and unstaged whitespace, commit diff and repository connectivity. The 170 pre-existing changed paths remain, including the pre-existing edits within ItemUseFunctions.cs. |

**Existing blockers.** Ten failures first reach Playfield.QueueRebase, nine GetRequiredService and four FightModeOf. Seventeen others include delayed and team/area effects, friendly target handling, inventory deletion and use, feedback, weapon selection and teleport admission. See [Task 008](AOR_CONFORMANCE_008.md#validation-and-remaining-limits). InventoryActionTests.DeleteRetiresCorrectInstanceBeforeAcknowledgingAndDuplicateIsNoOp and UnsupportedOnUseAloneDoesNotCountAsExecuted remain inherited failures. The bank storage checks do not establish correctness of those independent flows.

### Reproduction

Host storage preflight passed at 78.64 GiB free on C and 232.71 GiB on D with 2/8 GiB projected growth. Used the monitored checkout runner for each operation, 300 seconds for read-only Ghidra, 180 seconds for the corpus join and 720 seconds per feature command. The guard build and self-test each had a 180-second limit, enforcement 390 seconds. No product publishing, live client control or service connection. Scratch was released through the monitored runner.

The tested items.dat SHA-256 was `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b`, identical to the parent. The placement join used records from `original_economic_systems/vendors.json` and the Dynels.dat size, identity and template offsets used by `Tools/build_shadowlands_portal_acceptance_matrix.py`. The permanent tests cover the matching templates and world placements without a dependency on private evidence.

Use an owning-checkout PowerShell process for each feature command. The selected runtime catalog applies only to the second command. Substitute the actual checkout for `<root>`. The first selection was also run before production edits with the tests available at that point.

```powershell
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~BankFrameConformanceTests|FullyQualifiedName~BankOpenerConformanceTests|FullyQualifiedName~BankStorageConformanceTests"'
$env:AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT=(Resolve-Path -LiteralPath 'GameData').Path;cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~BankFrameConformanceTests|FullyQualifiedName~BankOpenerConformanceTests|FullyQualifiedName~BankStorageConformanceTests|FullyQualifiedName~BackpackNamePublicationTests|FullyQualifiedName~PlayerInventoryOverflowTests|FullyQualifiedName~TrainedResistanceTests|FullyQualifiedName~TrainedPulseTests|FullyQualifiedName~TrainedEffectCatalogTests|FullyQualifiedName~ModifierConformanceTests|FullyQualifiedName~ModifierPoolTests|FullyQualifiedName~ModifierLifecycleOrderTests|FullyQualifiedName~ModifierEquipmentTests|FullyQualifiedName~ModifierTerminationTests|FullyQualifiedName~HighSkillAimedShotAppliesItsExistingCapBeforeAbsorb"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~BankFrameConformanceTests|FullyQualifiedName~BankOpenerConformanceTests|FullyQualifiedName~BankStorageConformanceTests|FullyQualifiedName~TrainedResistanceTests|FullyQualifiedName~TrainedPulseTests|FullyQualifiedName~TrainedEffectCatalogTests|FullyQualifiedName~ModifierConformanceTests|FullyQualifiedName~ModifierPoolTests|FullyQualifiedName~ModifierLifecycleOrderTests|FullyQualifiedName~ModifierEquipmentTests|FullyQualifiedName~ModifierTerminationTests|FullyQualifiedName~Absorb|FullyQualifiedName~OverEquip|FullyQualifiedName~TrainingConformance|FullyQualifiedName~SkillTrainingTests|FullyQualifiedName~StatCollectionTests|FullyQualifiedName~PassiveRegenCalculatorTests|FullyQualifiedName~Requirement|FullyQualifiedName~NanoLine|FullyQualifiedName~WorldKillXpPlanTests|FullyQualifiedName~ShopStockTests|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<root>\NewZoneEngineBuild\build.cmd"'
```

The local validation runner used these guard commands. Git checks are shown separately from the development build.

```text
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <root>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <root> 2661bfc42623b84af9c71b3b6bc10df441845b46
git diff --cached --check
git diff --check
git diff --check HEAD^ HEAD
git fsck --connectivity-only --no-dangling
git status --short --branch --untracked-files=all
```

### Files changed

* `AORebirth/Libraries/Source/AOtomation/AOtomation.Messaging/src/SmokeLounge.AOtomation.Messaging/Messages/N3Messages/BankMessage.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Inventory/PlayerInventory.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Inventory/InventoryMoveService.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemUseFunctions.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Inventory/InventoryActionService.cs`
* `AORebirth/Server/ZoneEngine_New.Tests/BankFrameConformanceTests.cs`
* `AORebirth/Server/ZoneEngine_New.Tests/BankOpenerConformanceTests.cs`
* `AORebirth/Server/ZoneEngine_New.Tests/BankStorageConformanceTests.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemBuilder.cs`
* `docs/reports/AOR_CONFORMANCE_009.md`

## Next roadmap milestone

[Task 010](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md#L20) concerns login sequence and character-list endings. Its objectives are to compare the first sequence value before sending, verify the ending words of empty and populated rosters and expansion flags with independent readers, then check character selection and handoff into play. No Task 010 implementation or validation was started.
