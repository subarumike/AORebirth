# AOR-CONFORMANCE-005 · Running nano line requirements

[Roadmap rank 5](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) and [REQ-STRAIN](../Audits/GhidraConformance/AOREBIRTH_COMPATIBILITY_BACKLOG.md). This continues [004](AOR_CONFORMANCE_004.md) at `184c94e7893411d2001ff528827d866e8238f2fb`. The fetched public master tip was `ada65912f91be2d3741f601e208c311fc486d92c`. All results are for local feature validation, including the existing working changes. No release or public parity claim.

## Gameplay results

**PROVEN in the server harness.** The patch lets Guardian run with a qualifying mirror shield, lets Hostile Hatchling replace an alternate-line morph under the tested conditions and restores line checks for 90 equipment casts exercised on NPCs. It rejects both tested patient coil uses and all 684 tested shielded control-point uses at the requirement gate. Effect selection also changes in Malpractice, the race checkpoint and the termination loop below.

**OBSERVED in controlled comparisons.** Of 861 line checks on 560 templates, 344 checks on 288 templates can see a line solely through an additional stat. There were 1,494 wrong leaf results in the live-character evaluator and the same 1,494 in a frozen XP projection. Both now have zero across 7,069,671 comparisons each. Those are the same input cases. The 90 wear programs had a separate missing actor binding even though none queries an alternate-only match in this dataset.

**UNVERIFIED in live play.** Tests use real decoded GameData, production Zone objects and services, controlled participants, in-memory inventories, stub persistence and recording sessions. The tests enter at the service, executor or lifecycle method specified below. Packet ingress was traced in source. There was no connected login, database mutation, network transmission, client rendering, capture session or deployment. No estimate of player frequency or number of ordinarily obtainable actions follows from the replay.

### Before and after

The first two rows cover the roadmap cases. Preconditions isolate the predicate. A supplied buff or test equipment placement establishes the input, without asserting a legal means to obtain it in play.

| Content and path | Observed before | Measured after |
|---|---|---|
| Hostile Hatchling 25994 with Pumpkin Head Transformation 292863, cast start and finish | RequirementsNotMet with MonsterData held at 30356. Pumpkin supplies primary 15 and stat 547 = 223. Pumpkin alone does not set that MonsterData value. | The line arm of the OR admits the cast. 1,423 nano spent, source replaced once, 53 NCU, four hours, recharge and a ten-second 223 lock. Both sessions recorded cast, finish, source removal and duration in order. Without a provider the request still fails without cost, lock or cast. Calia's Form: Sabretooth 85050, primary 223, still works. |
| Weak Coil of Health 218351 on a patient with Weak Coil of Health 218320, inventory use | Use started despite primary 595 plus 546 = 596 on the patient. | Rejected before queueing, item lock, skill lock or effect. After patient removal, the same provider on the user permits use. Child 276079 lands on the patient, HP 50 → 68–71. Only the user gets the 15-second Treatment lock. |
| Weak Coil of Nano Energy 218822 with Minor Regeneration of Health and Nano 291081 | Started with patient primary 596 plus 546 = 595. | Rejected with patient state and item intact. With the provider on the user instead, 276109 lands, patient nano 40 → 58 and user SpaceTime locks for 15 seconds. For both reusable coils, the slot, count, patient identity and SpecialUsed and TemplateAction.Use notices are checked. |
| Coil of Health 276096 with 218320, direct nano path | NOT of 92 on 596 allowed an invalid cast. | Rejected without health, nano, NCU or recharge changes. After stripping the blocker outside its continuation state and restoring the same gates, the cast heals 9,900 → 10,000 and adds line 596. |
| Guardian 227338, action ARDI, perk 739, Total Mirror Shield Mk X 70300 | Even a trained, unlocked performer with 70300 could not start. Neither 669 nor 823 exists as a primary in this catalog. | A shield only on the target fails with no queue, lock or action notice. A shield on the performer starts the action. Queue value 500, Guardian 227337 on performer, Affected by Guardian 209953 and Guardian 211374 on target. Only the performer locks 739 for 300 seconds. PerkUnavailable and PerkAction identify lock and participants. Both nano pools unchanged. |
| Malpractice 275701 with Chill of Death 230439 applied during windup | Conditional row selection at completion chose the 1,000–2,000 Hit band. Only the row selection was observed before correction. | Chill has primary 186, alternate 582. The selected Hit is 2,000–3,000. Without Chill the low band remains. One actual self-target health loss within the selected band and matching HealthDamage in each case. Cost 2,265, line 1041 lock and recharge. No assertion about hostile PvP admission. |
| Primary and Secondary Control Point, 38 ToUse templates including 263897 and 266771 | All 38 × 18 alternate 669 providers passed StaticDynel.CanBeginUse. | All 684 refused, all 38 open again after drain. For 266771 from PF4380, ItemUseService rejects with shield and preserves NCU, buff, queue and locks. After expiry, use finishes. Controlled equal sides plus the correct secondary identity produce the authored “already owns” FormatFeedback. Missing secondary produces no such message. |
| Phasefront Race 284386, First Checkpoint 284388 with Sparrow Flight 82835 | No successful entry event despite the alternate flight line. | Executing the actual OnEnter and OnEndCollide lists with race alone has no effect. With 223 + 914 the player receives one Checkpoint! text then PF Racing Nano First 284389 on exit. Repetition is suppressed. This starts at the event executor. |
| Event Loop Remove Root, Snare, Stun, Mezz 294123 with Mezz 223444 | After the loop cleared, no 294122 cast on line 147 carried behind primary 1048. | After clear, the first OnTerminate row sees line 147 and LastRnd zero. Root, Snare, Stun, and Mezz Resistance 294122 casts once, installs 100% resistance for 147 and Mezz clears. Without Mezz no child casts. The unconditional final row restarts 294123 in both cases. |
| Corrupted Shadowleet (CRSA, level 120), Leet Grow Item 229022, NPC equipment and wear | Stat-only evaluation suppressed both controllers. O_maze_O and O_Boss6O 240905 also produced no 240901. | Actual mob equipment fill then ApplyContainer creates Glow 229025 and wait 229035 with NPC source. Rebase preserves the wait. Repeating 240905 preserves the same 782 controller. Across all 54 line-gated items the 90 expected child IDs are present with the correct NPC source on separate unbuffed wearers. |
| Startup Coil of Health 215423 and Treatment Transfer 211387, controls | Primary 595 already rejects the consumable with 218320. A live primary 947 already rejects a refresh. | Still reject. The first consumes exactly one charge only on successful completion and cannot be repeated under the new buff. The second allows recast at expiry, retaining the same one-NCU instance on the rejected attempt. |

### Timing and remaining limits

- **PROVEN** in the cast test, Pumpkin drains between admission and completion. The second requirement check interrupts Hatchling with feedback and no landing, recharge or lock. The existing start debit of 1,423 remains. An admission refusal leaves nano intact. No refund rule was inferred. A due cast is processed before the expiry drain in the same NanoRuntime.Tick. This test supplies a separate expiry tick.
- **PROVEN** in the wear test, 229027 from another character suppresses Glow on the wearer. Without suppression, hostile Glow lands, breaks Spider VenomWait for attack 230533 (stat 386 = 100) and clears 616 before the second condition runs. The session receives 229025, the old wait clear, then 229035 in order. With both lines present the original wait survives until its own expiry. Rows must read the current list each time.
- **PROVEN** for the Mezz fixture, 53236 through ItemUseFunctions.RemoveNanoStrain and NanoRuntime.TryStripStrain compares primary strain only. That comparison cannot match 1048 to 147. The hostile 294122 also invokes OnDebuffLanded → Character.RollBuffBreaks. Mezz has 100% break on debuff. The observed clear after the child cast does not establish general alternate-line removal or resistance against an incoming spell whose primary differs. Stacking, direct removal, cooldown and resist policy are outside REQ-STRAIN.
- **OBSERVED** across 630 canonical Dynels.dat files (12,627 placements, record +56 template lookup with size and blob checks), 36 control points use 16 of the 38 templates in PF4380–4388. There are also 12 Unredeemed Catcher of Souls 224360 and 12 Redeemed Tree of Life 227385 placements with primary-only 598 checks. No matching static 284388 placement. The PF4380 fixture joins the real identity, template and placement effects at the player's position. It supplies side and secondary identity explicitly. A clicked object alone does not bind role 4. No ordinary capture, Capturing Control Point 265805 completion, side transition, dynamic race placement or race reward was established.
- **OBSERVED** in equipment data, 47 of the 54 wear owners (75 rows) have exact low/high references across 4,413 NPC equipment entries. Static spawn candidates account for 44 owners and 68 rows. Three more have an indirect tower pet association through 231309. CRSA has an authored PF4880 spawn. References alone do not prove a live spawn, combat progression or player acquisition. The player wear controls use a placed NPC item.
- **UNRESOLVED** from [002B](AOR_CONFORMANCE_002B.md), 21 line-bearing programs also use 127 (15 candidates, including Twinking Nano Cans and Nano Can: Insurance Agent). Generic recipient and NCU policy remain unproved. Thirteen programs on five owners also use 117 (all candidates, including Playfield Nano Start Phasefront Race 284385 and Racing Player Counter 285473). Generic journal binding remains unknown. Nineteen use the partial allied-combat check 136. No override was added. Viral Combination 215724 asks for unavailable role 14. That selection still aborts. No provider was found for 761 or 823 and no production Get execution was established for Receptacle of Ergo 234074. These constraints can mask a correct leaf.

## Original behavior and root causes

**PROVEN** from read-only evidence revision `8ad87fab7106cacd4942e741a982482c5183d6c3`, 18.8.62_EP1 Gamecode.dll SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. References below are RVAs in that image. Additional Ghidra 12.2_DEV inspection used the existing analysis in read-only, no-analysis mode. Ten selected functions decompiled, including the switch, actor-list lookup, template constructor, comparison and ID-only control. No extraction or capture is a runtime dependency.

1. `Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md` line 83 and `AO_REQUIREMENT_OPERATORS_051.md` lines 148–150 agree with +65d8. Branches +8605 and +86b2 both test the selected actor first. Missing actor takes +72de. Otherwise actor+1c0 and B go to +4f7ed at +8618 and +86c5. The branches to true are JNZ for 92, JZ for 102. Invert only the completed membership result. An unresolved binding cannot authorize a negative test, including under NOT.
2. +4f7ed walks manager list +20, resolves each running ID through +a4b10 and skips an unresolved template. Virtual slot +3c mode 2 reads 75 and 546–550. +51e9e compares B for exact 32-bit equality with any of the six. No mask, positivity filter, stacking exclusion or 551 comparison. 91/101 use the separate +4f0d7 ID check. Learned formulas and perk state remain separate.
3. `AO_GAMEPLAY_NANO_LIFECYCLE_024.md` lines 13–17 and +866ee → +86142 initialize 75 from the template instance, then apply authored data. The additional words default to zero. Of 10,965 original envelopes, 5,989 have explicit 75 (seven zero), 4,976 omit it and 272 have at least one extra line. No missing-primary ID equals a queried B here. Both that default and explicit zero remain observable in boundary tests.
4. `AO_GAMEPLAY_TARGETS_024.md` lines 12–28 and `AO_REQUIREMENT_CONTEXTS_051.md` line 48 distinguish effect destination from criterion subject. ItemTemplate.EvaluateProgram keeps the initial actor, user, target and caster separate. All A words here are zero. B supplies the line. A missing selector still aborts before the leaf.

**PROVEN implementation defects and changes.** Paths here are under `AORebirth/Server/ZoneEngine_New/Core`.

| Production file | Defect and correction |
|---|---|
| Nanos/NanoSpell.cs | NanoStrain alone loses alternate words and reads an omitted primary as zero. StackingLines intentionally filters zero, negatives, duplicates and exclusions. Materialize the six requirement words when reading the spell, also inherited by Buff. Keep stacking untouched. |
| Entities/Character.cs | Both live predicates used only NanoStrain. ResolveNanoLineRequirement now checks each current entry and returns the correct polarity for hit or exhausted list. It returns unknown for unrelated operators. Player and NPC callers use the same code. |
| Entities/Player.WorldKillXp.cs | CaptureWorldKillXpInputs previously froze primary strains only. The snapshot now copies the union of the same six-word sets. Previously captured state remains stable after live membership changes. No measured change to XP payout is claimed. |
| Inventory/WearCastNano.cs | The one-shot cast path formerly passed only a stat reader. Unknown under NOT aborted all 90 OnWear CastNano conditions on 54 items (603 × 36, 616 × 27, 782 × 27). Bind the wearer's line-only resolver to the existing interpreter at each row. This avoids enabling unrelated unbound predicates or duplicating the expression evaluator. No data correction. |

### Call paths inspected

- CharacterActionMessageHandler (232, 297) → NanoRuntime.TryStartCast or ItemUseService.TryBeginPerkAction. NpcNanoCaster also calls TryStartCast. Cast admission and completion use the selected actors. NanoRuntime handles costs, line locks, recharge, effect selection and session sends. Buff expiration uses DrainExpiredBuffs then removal notification and OnTerminate. PlayerHydrator (111–121) resolves templates for restored entries.
- GenericCmdMessageHandler (349, 419) → inventory use or StaticDynel.TryUse → ItemUseService, then completion and ItemTemplate.ExecuteSpells or AreaTriggerService. StaticDynel.CanBeginUse gates at admission. Its delayed completion checks continued presence, without a second ToUse evaluation. No new revalidation or charge semantics were assumed. PlayfieldWorldSimulation dispatches contact exit at 1419. Selected roles are tested on two characters and with the required target missing.
- SpawnService (224) and InventoryMoveService (876, 885) feed WearCastNano. Player perk pulses already have actor evaluation. Normal equip legality, pulsing summon scheduling and passive rebase are separate. No new engine, movement, storage, data, capture or cross-service dependency. The library AORebirth.Core/Requirements/RequirementLambdaCreator.cs has no 92/102 implementation or authoritative active-template view. It does not own these Zone decisions.

### Conditional effects

These are downstream function IDs reached through line-bearing programs. Counts measure line criteria, with multiple criteria possible on one effect. The [action audit](../Audits/GhidraConformance/AOREBIRTH_ACTION_OPCODE_MATRIX.csv) classifies 53030 and 53229 as missing and the other 13 as partial. No action handler was changed.

| Function | Zone name | Line criteria | Alternate candidates | Example owner |
|---:|---|---:|---:|---|
| 53002 | Hit | 44 | 18 | 125760 Chill Spear |
| 53026 | Set | 8 | 4 | 287784 Power Up |
| 53030 | GfxEffect | 22 | 18 | 284388 First Checkpoint |
| 53044 | SystemText | 3 | 1 | 281116 Sanity Check |
| 53051 | CastNano | 299 | 23 | 28901 Spiritual Harmony |
| 53063 | SpawnMonster2 | 1 | 1 | 285473 Racing Player Counter |
| 53064 | SpawnItem | 2 | 1 | 289398 Power Up |
| 53066 | TeamCastNano | 7 | 0 | 82046 Greater Team Restore Essence |
| 53089 | CastChance | 1 | 0 | 223786 Bonfire |
| 53134 | Text | 14 | 14 | 284388 First Checkpoint |
| 53164 | SaveHere | 2 | 0 | 224360 Unredeemed Catcher of Souls |
| 53177 | ReduceNanoStrainDuration | 11 | 0 | 230687 Wriggle out of Snare BasicAINanoBurst of Speed of the Predator_plc_ 1_ 3 |
| 53196 | SpecialHit | 12 | 0 | 226225 Night Killer |
| 53228 | PlayfieldNano | 2 | 1 | 287789 Finish Line |
| 53229 | SolveQuest | 1 | 0 | 285442 Phasefront Race Game Over |

**PROVEN source limit.** In the First Checkpoint entry test, a successful text row suffices for ExecuteSpells to return true. ItemTemplate combines row results with OR. The adjacent 53030 GfxEffect has no ordinary ItemUseFunctions.TryExecute case. That default logs and returns false. A general client effect on item-use announcement does not establish the visual result on contact. Phasefront Race Game Over 285442 also has an unhandled 53229 SolveQuest behind primary-only 913. The race test proves neither visual playback nor quest completion.

## Coverage and comparison method

The independent 051 replay matched the 131,807-template census (120,842 items, 10,965 nanos), 566,242 criteria, 23,602 operand combinations and 131,445 nonempty programs. The two operators occur in 738 programs on 280 item and 280 nano owners. There are 432 action and 429 effect rows. Supplemental original_gameplay_effects/environment.json had 3,967 spell records with 2,655 criteria and no 92/102. The 406 programs in requirements/portal_requirements.json also had none.

| Operator | All | Items / nanos (rows) | Programs | Owners | Alternate rows / owners | Old errors per evaluator | New |
|---|---:|---:|---:|---:|---:|---:|---:|
| 92 HasRunningNanoLine | 573 | 208 / 365 | 542 | 378 | 226 / 175 | 583 false negatives | 0 |
| 102 HasNotRunningNanoLine | 288 | 254 / 34 | 202 | 195 | 118 / 115 | 911 false positives | 0 |

Owners and programs overlap. Dispatch was already 2/2 in the shared interpreter. The separate stat-only wear path had no usable line binding. For 92 the census subjects are 497 initial, 34 user, 11 target, 29 context 10 and two role 14. For 102 there are 221 initial and 67 target.

| Context | 92 | 102 | Candidate 92 | Candidate 102 |
|---|---:|---:|---:|---:|
| ToUse | 174 | 257 | 150 | 113 |
| Get | 1 | 0 | 0 | 0 |
| OnUse | 97 | 31 | 19 | 5 |
| OnTargetInVicinity | 7 | 0 | 0 | 0 |
| OnWear | 90 | 0 | 0 | 0 |
| OnEnter | 56 | 0 | 42 | 0 |
| OnTerminate | 134 | 0 | 1 | 0 |
| OnEndCollide | 14 | 0 | 14 | 0 |

**Controlled interpreter replay.** Scan every decoded template. Independently read raw numeric stat keys on each nano definition. TryRestoreBuff accepted 8,211 for individual running-state tests, with exactly one active at a time. All 2,754 rejections were non-buffs and none added a queried alternate. For each accepted template, evaluate every occurrence against the actual character and its captured XP inputs, drain at the deadline and check empty state. Of 7,069,671 pairs per evaluator, 30,446 primary hits were retained. Correct decisions rose from 7,068,177 (99.9789%) to 7,069,671 (100%). All 42 alternate providers, 13 distinct B values, 341 programs and 288 owners (134 items, 154 nanos) with such exposure are included. Separate controls exercise signed extremes, duplicate values, 551 exclusion, zero, missing 75 (The Gauntlet 290398), stacking exclusion (Shrug Off Hits 266820), the last field (Composite Teachings 220331), ID checks, negation, absent subject, overlapping sources, stripping, death, expiry and frozen state.

**INFERRED expression sensitivity.** Reconstruct the 738 original postfix lists from the 051 census and cross-check the multiset of owner, opcode and B against all 861 converted rows. For each program with a changed leaf, take each distinct alternate provider once. Hold that same single source on every selected line subject, assume selectors bind, and vary every other predicate independently over both truth values. Evaluate 3/4/42 as OR/AND/NOT before and after. This gives 36,629 assignments over 1,493 program/provider pairs. In 186 pairs the expression can newly pass and in 1,270 it can newly fail (314 programs on 279 owners combined). For the other 37 pairs it never changes under these assumptions. For example Brush with Insanity 281115 carries both 901 and 900. Sanity Check 281116 already passes its first OR via 901. Its separate 900 row changes. The analysis allows infeasible stat combinations and does not bypass unsupported checks in production.

| Input or ordered output | SHA-256 |
|---|---|
| GameData/items.dat, verified against parent | `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` |
| Gameplay evidence manifest | `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87` |
| 051 manifest | `3f21964714773851b59c7e4c070b300d81472cc0e2e84b8fcecfdc19be6732a2` |
| Ordered programs | `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511` |
| Inventory CSV | `8c01bcd6f0927acf2ed1e14677a76d8e6039a2bfe19d641402d0bb65a90423c1` |

## Validation

| Check | Observed result |
|---|---|
| Original production code | First NanoLine run 19 failed, five passed. Two failures assumed the loop ended instead of restarting. With that assertion corrected and the 684-pair test added, the pre-change NanoLineRequirementTests rerun had seven failures and two passes, including the wrong live and projected totals. These counts include fixture development. |
| Patched focused runs | Initially 24 passed and one failed on the breakable wait. Split the two ordering cases and measured both. Expanded to every wear owner and a placed control point. Final **29 passed, zero failed, zero skipped** in 11 s of test time. |
| Wider Zone suite | **778 passed, 40 failed, 13 skipped** of 831. Task 004 recorded 728/40/13 of 781. The wider selection adds checks including XP, stock and these new cases. All 40 failures matched the recorded case including parameters, first 310 diagnostic characters and first Zone frame without line numbers. No new or changed failure. The suite remains red. |
| Limits of that comparison | The same buff, casting, equipment, perk, use and other failures remain. Ten first frames at Playfield.QueueRebase, nine at GetRequiredService, four at FightModeOf and one at TryAcquireAdmission. These are failure locations. There is no claim that these paths are fully working. |
| Architecture | 43/43 mutation checks. Enforcement passed against the parent with 216 inherited findings, zero introduced and zero resolved. The guard reported no authoritative GameData argument. The separate census and runtime tests exercised the data. |
| Four-engine development build | Verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs. No release acceptance. |
| Inherited policy discrepancy | The three policy hashes still match [audit validation](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). The recorded test_patch_mode_governance.py line 147 failure concerns the storage paragraph in BUILD_RELEASE_CONTRACT.md lines 202–205 missing from the working AGENTS.md block. Reused the unchanged baseline without rerunning or weakening policy. |
| Tooling | Read-only Ghidra limit 300 s, finished in 16.33 s. An inline census helper indentation error was corrected before the successful 35.26 s lookup (110 s limit). The feature wrapper refused an optional extra console logger. All measured test runs used its supported default logging. No timeout extension or alternate build path. |

The four regression files under `AORebirth/Server/ZoneEngine_New.Tests` are NanoLineRequirementTests.cs, NanoLineCastTests.cs, NanoLineUseTests.cs and NanoLineWearTests.cs. The change set is limited to these, the four runtime files above and this report. Existing unrelated work, including pre-existing GameData changes, is excluded.

### How to reproduce

Use the repository storage preflight (C growth 2 GiB, D growth 8 GiB) and the documented monitored development runner in the owning checkout. Feature commands run on a `codex/` branch through the development contract, 2048 MiB with a 720 s limit per command. Run the CMD commands through `cmd /d /c`. The paths below are relative to the root. Expand `<checkout>` to its absolute path. The application and test code were exercised with the pre-existing working changes in place. Tests do not confer release acceptance.

```cmd
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~NanoLine"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~NanoLineRequirementTests"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~Requirement|FullyQualifiedName~NanoLine|FullyQualifiedName~WorldKillXpPlanTests|FullyQualifiedName~ShopStockTests|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"
```

The remaining read-only checks use the existing local runner and its monitored reservation. Substitute a read-only evidence root, new disposable CSV paths and the checkout path. Census timeout 265 s (240 s internal), guard build and self-test 180 s each and enforcement 390 s. The runner owns subprocess cleanup and temporary outputs.

```text
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root <evidence> --replay-051 --baseline-ref 184c94e7893411d2001ff528827d866e8238f2fb --inventory <scratch>/inventory.csv --operands <scratch>/operands.csv
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <checkout>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <checkout> 184c94e7893411d2001ff528827d866e8238f2fb
git diff --cached --check
git diff --check
git diff HEAD^ HEAD --check
git fsck --connectivity-only --no-dangling
git status --porcelain=v1 --untracked-files=all
```


## Operand inventory

Counts are occurrences. Primary counts include the entire nano catalog, even definitions that cannot run. Alternate counts exclude the same primary and are limited to the queried value. The last column multiplies alternate providers by occurrences to show individual wrong answers in each pre-change replay.

| B | 92 | 102 | Primary definitions | Other providers | Wrong pairs |
|---:|---:|---:|---:|---:|---:|
| 6 | 5 | 4 | 57 | 0 | 0 |
| 7 | 5 | 4 | 20 | 0 | 0 |
| 15 | 0 | 13 | 16 | 0 | 0 |
| 145 | 15 | 0 | 99 | 0 | 0 |
| 146 | 4 | 0 | 109 | 0 | 0 |
| 147 | 1 | 0 | 159 | 1 | 1 |
| 151 | 0 | 5 | 33 | 2 | 10 |
| 156 | 0 | 4 | 11 | 4 | 16 |
| 190 | 0 | 2 | 12 | 0 | 0 |
| 192 | 0 | 2 | 2 | 3 | 6 |
| 195 | 0 | 2 | 9 | 4 | 8 |
| 202 | 9 | 0 | 52 | 0 | 0 |
| 218 | 1 | 0 | 35 | 0 | 0 |
| 221 | 5 | 5 | 7 | 0 | 0 |
| 223 | 23 | 0 | 110 | 5 | 115 |
| 239 | 6 | 0 | 7 | 0 | 0 |
| 495 | 25 | 0 | 4 | 0 | 0 |
| 565 | 1 | 0 | 1 | 0 | 0 |
| 566 | 1 | 0 | 1 | 0 | 0 |
| 576 | 0 | 2 | 6 | 0 | 0 |
| 582 | 14 | 4 | 23 | 1 | 18 |
| 595 | 62 | 30 | 61 | 5 | 460 |
| 596 | 62 | 30 | 65 | 1 | 92 |
| 598 | 8 | 0 | 22 | 0 | 0 |
| 603 | 57 | 0 | 25 | 0 | 0 |
| 604 | 12 | 0 | 14 | 0 | 0 |
| 605 | 6 | 0 | 8 | 0 | 0 |
| 606 | 2 | 0 | 4 | 0 | 0 |
| 607 | 1 | 0 | 3 | 0 | 0 |
| 608 | 1 | 0 | 1 | 0 | 0 |
| 609 | 1 | 0 | 1 | 0 | 0 |
| 611 | 27 | 0 | 160 | 0 | 0 |
| 616 | 27 | 0 | 27 | 0 | 0 |
| 617 | 27 | 0 | 27 | 0 | 0 |
| 669 | 1 | 38 | 0 | 18 | 702 |
| 761 | 1 | 0 | 0 | 0 | 0 |
| 762 | 0 | 2 | 6 | 0 | 0 |
| 763 | 0 | 2 | 5 | 1 | 2 |
| 782 | 27 | 0 | 27 | 0 | 0 |
| 783 | 27 | 0 | 27 | 0 | 0 |
| 796 | 0 | 5 | 5 | 0 | 0 |
| 806 | 0 | 2 | 20 | 0 | 0 |
| 823 | 1 | 38 | 0 | 0 | 0 |
| 824 | 0 | 38 | 2 | 0 | 0 |
| 837 | 0 | 32 | 4 | 0 | 0 |
| 868 | 6 | 6 | 2 | 0 | 0 |
| 898 | 0 | 2 | 2 | 0 | 0 |
| 899 | 0 | 2 | 2 | 0 | 0 |
| 900 | 2 | 1 | 1 | 1 | 3 |
| 901 | 2 | 1 | 2 | 0 | 0 |
| 913 | 18 | 0 | 21 | 0 | 0 |
| 914 | 61 | 0 | 37 | 1 | 61 |
| 947 | 0 | 6 | 2 | 0 | 0 |
| 963 | 0 | 1 | 9 | 0 | 0 |
| 1029 | 0 | 5 | 16 | 0 | 0 |
| 1058 | 19 | 0 | 1 | 0 | 0 |

## Alternate sources

All 42 sources with at least one queried alternate independent of the primary. A dash is an absent stat. A source need not itself have a line criterion.

| Nano | Name | 75 | 546 | 547 | 548 | 549 | 550 |
|---:|---|---:|---:|---:|---:|---:|---:|
| 25994 | Hostile Hatchling | 223 | 151 | 3 | – | – | – |
| 70300 | Total Mirror Shield Mk X | 2 | 669 | – | – | – | – |
| 70301 | Total Mirror Shield Mk VII | 2 | 669 | – | – | – | – |
| 70302 | Total Mirror Shield Mk VIII | 2 | 669 | – | – | – | – |
| 70303 | Total Mirror Shield Mk V | 2 | 669 | – | – | – | – |
| 70304 | Total Mirror Shield Mk VI | 2 | 669 | – | – | – | – |
| 70305 | Total Mirror Shield Mk IX | 2 | 669 | – | – | – | – |
| 70306 | Total Mirror Shield Mk III | 2 | 669 | – | – | – | – |
| 70307 | Total Mirror Shield Mk IV | 2 | 669 | – | – | – | – |
| 70308 | Total Mirror Shield Mk I | 2 | 669 | – | – | – | – |
| 70309 | Total Mirror Shield Mk II | 2 | 669 | – | – | – | – |
| 82835 | Sparrow Flight | 223 | 914 | – | – | – | – |
| 211158 | Transfuse Vigor | 539 | 156 | 195 | – | – | – |
| 211160 | A Keeper's Physique | 539 | 156 | 195 | – | – | – |
| 211162 | Guardian of Might | 539 | 156 | 195 | – | – | – |
| 217670 | Aggressive Reptile | 223 | 151 | 3 | – | – | – |
| 218320 | Weak Coil of Health | 595 | 596 | – | – | – | – |
| 223181 | Augmented Mirror Shield MK II | 2 | 669 | – | – | – | – |
| 223183 | Augmented Mirror Shield MK III | 2 | 669 | – | – | – | – |
| 223185 | Augmented Mirror Shield MK IV | 2 | 669 | – | – | – | – |
| 223229 | Augmented Mirror Shield MK I | 2 | 669 | – | – | – | – |
| 223444 | Mezz | 1048 | 147 | – | – | – | – |
| 230439 | Chill of Death | 186 | 582 | – | – | – | – |
| 263240 | Lesser Predator | 195 | 192 | – | – | – | – |
| 263243 | Greater Predator | 195 | 192 | – | – | – | – |
| 267016 | Fiddy Per Cent | 2 | 669 | – | – | – | – |
| 273365 | Improved Guardian of Might | 539 | 156 | 195 | 192 | – | – |
| 273400 | Augmented Mirror Shield MK V | 2 | 669 | – | – | – | – |
| 281115 | Brush with Insanity | 901 | 900 | – | – | – | – |
| 291081 | Minor Regeneration of Health and Nano | 596 | 595 | – | – | – | – |
| 292863 | Pumpkin Head Transformation | 15 | 550 | 223 | – | – | – |
| 293292 | Advanced Regeneration of Health and Nano | 596 | 595 | – | – | – | – |
| 293293 | Superior Regeneration of Health and Nano | 596 | 595 | – | – | – | – |
| 293294 | Elite Regeneration of Health and Nano | 596 | 595 | – | – | – | – |
| 293295 | Supreme Regeneration of Health and Nano | 596 | 595 | – | – | – | – |
| 300727 | Insurance Agent | 762 | 763 | – | – | – | – |
| 305270 | Deathless Bulwark | 2 | 669 | – | – | – | – |
| 305787 | Decaying Pattern | 1055 | 2 | 669 | – | – | – |
| 305861 | Curse-Rotted Curator | 582 | 223 | – | – | – | – |
| 305862 | Treacherous Parrot | 887 | 223 | – | – | – | – |
| 305863 | Decaying Pit Lizard | 186 | 223 | – | – | – | – |
| 305864 | Frenzied Wolf | 6 | 223 | – | – | – | – |

## Record index

All 560 owners. I denotes item and N nano. Each entry gives action or event[index]/function@ApplyOn and each line criterion as position/operator/subject/B. Indices and positions start at zero. A plus after B marks an alternate candidate. Subjects use the census labels i (initial), t (role 3, target), u (role 2, user), f (role 14, unavailable) and c (context 10). A selector and an effect destination are different fields. This index retains duplicates and excludes non-line words. The census command regenerates the entire ordered inventory including connectors.

| ID | Kind | Name | Program and criteria |
|---:|:---:|---|---|
| 25994 | N | Hostile Hatchling | ToUse 8/92/i/223+ |
| 28901 | N | Spiritual Harmony | OnUse[1]/53051@3 1/92/c/1058 |
| 82030 | N | Enlightened Aura of Healing | OnUse[1]/53051@3 1/92/c/1058 |
| 82031 | N | Greater Restore Essence | OnUse[1]/53051@3 1/92/c/1058 |
| 82032 | N | Greater Healing Touch | OnUse[1]/53051@3 1/92/c/1058 |
| 82033 | N | Restore Essence | OnUse[1]/53051@3 1/92/c/1058 |
| 82034 | N | Lesser Healing Touch | OnUse[1]/53051@3 1/92/c/1058 |
| 82035 | N | Healing Touch | OnUse[1]/53051@3 1/92/c/1058 |
| 82036 | N | Healing Aura | OnUse[1]/53051@3 1/92/c/1058 |
| 82046 | N | Greater Team Restore Essence | OnUse[1]/53066@1 1/92/c/1058 |
| 82047 | N | Greater Team Healing Touch | OnUse[1]/53066@1 1/92/c/1058 |
| 82048 | N | Team Healing Aura | OnUse[1]/53066@1 1/92/c/1058 |
| 82049 | N | Team Healing Touch | OnUse[1]/53066@1 1/92/c/1058 |
| 82050 | N | Team Restore Essence | OnUse[1]/53066@1 1/92/c/1058 |
| 82834 | N | Pronouncement of Greatness | ToUse 8/92/i/223+ |
| 82835 | N | Sparrow Flight | ToUse 10/92/i/223+ |
| 85062 | N | Playful Cub | ToUse 8/92/i/223+ |
| 85070 | N | Grinning Hunter | ToUse 8/92/i/223+ |
| 100250 | N | Berserk Rage | ToUse 5/92/i/239 |
| 100251 | N | Incandescent Rage | ToUse 5/92/i/239 |
| 100252 | N | Fell Rage | ToUse 5/92/i/239 |
| 100253 | N | Burning Rage | ToUse 5/92/i/239 |
| 100254 | N | Infernal Rage | ToUse 5/92/i/239 |
| 125760 | N | Chill Spear | OnUse[0]/53002@3 0/102/i/221<br>OnUse[1]/53002@3 0/92/i/221 |
| 125763 | N | Glacial Lance | OnUse[0]/53002@3 0/92/i/221<br>OnUse[1]/53002@3 0/102/i/221 |
| 125764 | N | Frost Slivers | OnUse[0]/53002@3 0/102/i/221<br>OnUse[1]/53002@3 0/92/i/221 |
| 125765 | N | Frigid Blast | OnUse[0]/53002@3 0/102/i/221<br>OnUse[1]/53002@3 0/92/i/221 |
| 211387 | N | Treatment Transfer | ToUse 0/102/i/947 |
| 214120 | I | Treatment Transfer | ToUse 6/102/t/947 |
| 215391 | N | RINGEVENT_AnunBloodreaverInvasion_containernano | ToUse 1/92/i/565 |
| 215423 | I | Startup Coil of Health | ToUse 5/92/i/596+, 8/92/i/595+ |
| 215724 | I | Viral Combination | ToUse 4/92/f/6, 6/92/f/7 |
| 215725 | N | Viral Combination | OnUse[0]/53002@3 0/92/i/582+<br>OnUse[1]/53002@3 0/92/i/582+ |
| 215726 | N | Viral Combination | OnUse[0]/53002@3 0/92/i/582+<br>OnUse[1]/53002@3 0/92/i/582+ |
| 215727 | N | Viral Combination | OnUse[0]/53002@3 0/92/i/582+<br>OnUse[1]/53002@3 0/92/i/582+ |
| 215728 | N | Viral Combination | OnUse[0]/53002@3 0/92/i/582+<br>OnUse[1]/53002@3 0/92/i/582+ |
| 215729 | N | Viral Combination | OnUse[0]/53002@3 0/92/i/582+<br>OnUse[1]/53002@3 0/92/i/582+ |
| 217670 | N | Aggressive Reptile | ToUse 14/92/i/223+ |
| 217680 | N | Growling Predator | ToUse 12/92/i/223+ |
| 218306 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218307 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218308 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218309 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218310 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218311 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218312 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218313 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218314 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 218315 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218316 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218317 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218318 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218319 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218320 | N | Weak Coil of Health | ToUse 3/92/i/596+, 6/92/i/595+ |
| 218321 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218322 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218323 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218324 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218325 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218326 | N | Coil of Health | ToUse 3/92/i/596+ |
| 218327 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218328 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218329 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218330 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218331 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218332 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218333 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218334 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218335 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218336 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 218351 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218352 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218353 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218354 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218355 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218356 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218357 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218358 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218359 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218360 | I | Weak Coil of Health | ToUse 10/102/t/596+ |
| 218596 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218597 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218598 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218599 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218600 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218601 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218602 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218603 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218604 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218605 | I | Coil of Health | ToUse 10/102/t/596+ |
| 218614 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218615 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218616 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218617 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218618 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218619 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218620 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218621 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218622 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218623 | I | Enhanced Coil of Health | ToUse 10/102/t/596+ |
| 218784 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218785 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218786 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218787 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218788 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218789 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218790 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218791 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218792 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218793 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218794 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218795 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218796 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218797 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218798 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218799 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218800 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218801 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218802 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218803 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218804 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218805 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218806 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218807 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218808 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218809 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218810 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218811 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218812 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218813 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 218822 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218823 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218824 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218825 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218826 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218827 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218828 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218829 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218830 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218831 | I | Weak Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218832 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218833 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218834 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218835 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218836 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218837 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218838 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218839 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218840 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218841 | I | Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218842 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218843 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218844 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218845 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218846 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218847 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218848 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218849 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218850 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 218851 | I | Enhanced Coil of Nano Energy | ToUse 12/102/t/595+ |
| 223785 | N | The Warmth of a Bonfire | ToUse 3/92/i/598 |
| 223786 | I | Bonfire | OnTargetInVicinity[0]/53089@2 1/92/i/598 |
| 224360 | I | Unredeemed Catcher of Souls | OnTargetInVicinity[0]/53164@2 0/92/i/598<br>OnTargetInVicinity[1]/53051@2 0/92/i/598<br>OnTargetInVicinity[2]/53051@2 0/92/i/598 |
| 225281 | N | Symbiosis | OnUse[0]/53051@2 0/92/i/495 |
| 225317 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225318 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225319 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225320 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225321 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225322 | I | Ritual of Devotion | OnUse[4]/53051@2 1/92/u/495 |
| 225323 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225324 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225325 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225326 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225327 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225328 | I | Ritual of Zeal | OnUse[4]/53051@2 1/92/u/495 |
| 225329 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225330 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225331 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225332 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225333 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225334 | I | Ritual of Spirit | OnUse[4]/53051@2 1/92/u/495 |
| 225335 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 225336 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 225337 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 225338 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 225339 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 225340 | I | Ritual of Blood | OnUse[4]/53051@2 1/92/u/495 |
| 226225 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 226226 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 226227 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 226228 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 226229 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 226230 | I | Night Killer | OnUse[2]/53196@3 0/92/i/868<br>OnUse[3]/53196@3 0/102/i/868 |
| 227338 | I | Guardian | ToUse 3/92/i/669+, 4/92/i/823 |
| 227385 | I | Redeemed Tree of Life | OnTargetInVicinity[0]/53164@2 0/92/i/598<br>OnTargetInVicinity[1]/53051@2 0/92/i/598<br>OnTargetInVicinity[2]/53051@2 0/92/i/598 |
| 229022 | I | Leet Grow Item | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 229035 | N | Leet Grow ItemWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 229666 | N | Grove Curator | ToUse 14/92/i/223+ |
| 229884 | N | Grove Custodian | ToUse 14/92/i/223+ |
| 229887 | N | Grove Guardian | ToUse 14/92/i/223+ |
| 229889 | N | Grove Warden | ToUse 14/92/i/223+ |
| 230372 | N | Gallant Slave: The Enraged Slave | ToUse 14/92/t/202 |
| 230374 | N | Gallant Slave: The Infuriated Thrall | ToUse 14/92/t/202 |
| 230376 | N | Gallant Slave: The Aggravated Serf | ToUse 14/92/t/202 |
| 230378 | N | Gallant Slave: The Indignant Peon | ToUse 14/92/t/202 |
| 230380 | N | Gallant Slave: The Angry Drudge | ToUse 14/92/t/202 |
| 230382 | N | Gallant Slave: The Bitter Vassal | ToUse 14/92/t/202 |
| 230384 | N | Gallant Slave: The Irate Chattel | ToUse 14/92/t/202 |
| 230386 | N | Gallant Slave: The Incensed Subordinate | ToUse 14/92/t/202 |
| 230388 | N | Gallant Slave: The Vengeful Toiler | ToUse 14/92/t/202 |
| 230533 | N | Spider VenomWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 230537 | I | Spider Venom | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230576 | N | Crippling VenomWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 230580 | I | Crippling Venom | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/616 |
| 230621 | N | Pond Dryad AngerWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@3 0/92/i/606<br>OnTerminate[4]/53051@2 0/92/i/617 |
| 230625 | I | Pond Dryad Anger | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230631 | N | Sharp Point of the SilvertailWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@2 0/92/i/617 |
| 230635 | I | Sharp Point of the Silvertail | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230679 | N | Cowardice of the ChimeraWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@2 0/92/i/617 |
| 230683 | I | Cowardice of the Chimera | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230687 | N | Wriggle out of Snare BasicAINanoBurst of Speed of the Predator_plc_ 1_ 3 | OnUse[0]/53177@2 0/92/i/145 |
| 230688 | N | Wriggle out of snare lrg 75AINanoBurst of Speed of the Predator_plc_ 1_ 4 | OnUse[0]/53177@2 2/92/c/145 |
| 230689 | N | Wriggle lrg 125AINanoBurst of Speed of the Predator_plc_ 1_ 5 | OnUse[0]/53177@2 2/92/c/145 |
| 230690 | N | Wriggle lrg 200AINanoBurst of Speed of the Predator_plc_ 1_ 6 | OnUse[0]/53177@2 2/92/c/145 |
| 230691 | N | Wriggle lrg 220AINanoBurst of Speed of the Predator_plc_ 1_ 7 | OnUse[0]/53177@2 2/92/c/145 |
| 230692 | N | Wriggle out of Snare lrg 25AINanoBurst of Speed of the Predator_plc_ 2_ 3 | OnUse[0]/53177@2 2/92/c/145 |
| 230693 | N | Wriggle Snare lrg 100AINanoBurst of Speed of the Predator_plc_ 2_ 4 | OnUse[0]/53177@2 2/92/c/145 |
| 230694 | N | Wriggle Snare lrg 125_pl runAINanoBurst of Speed of the Predator_plc_ 2_ 5 | OnUse[0]/53177@2 4/92/c/145 |
| 230695 | N | Wriggle ouf of Snare lrg 50AINanoBurst of Speed of the Predator_plc_ 3_ 3 | OnUse[0]/53177@2 2/92/c/145 |
| 230696 | N | Wriggle Snare lrg 125_pl runAINanoBurst of Speed of the Predator_plc_ 3_ 4 | OnUse[0]/53177@2 4/92/c/145 |
| 230697 | N | Wriggle lrg 125AINanoBurst of Speed of the Predator_plc_ 3_ 5 | OnUse[0]/53177@2 2/92/c/145 |
| 230698 | N | Burst of Speed of the PredatorWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@3 0/92/i/606<br>OnTerminate[4]/53051@3 0/92/i/607<br>OnTerminate[5]/53051@3 0/92/i/608<br>OnTerminate[6]/53051@3 0/92/i/609<br>OnTerminate[7]/53051@2 0/92/i/617 |
| 230702 | I | Burst of Speed of the Predator | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230747 | N | Mortigs HatredWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@2 0/92/i/617 |
| 230751 | I | Mortigs Hatred | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 230785 | N | Hatred of the GolemWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@2 0/92/i/617 |
| 230789 | I | Hatred of the Golem | OnWear[0]/53051@2 0/92/i/616 |
| 231305 | N | Service Excavator Area HealerWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 231309 | I | Service Excavator Area Healer | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/616 |
| 234074 | I | Receptacle of Ergo | Get 0/92/i/761 |
| 234412 | N | Base Redeemed DefenseWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@2 0/92/i/617 |
| 234416 | I | Base Redeemed Defense | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234455 | N | Medusa EffectWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 234459 | I | Medusa Effect | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234494 | N | Spit of TarrasqueAINanoRed flames of Tarrasque_plc_ 1_ 1 | OnTerminate[1]/53051@2 3/92/i/604 |
| 234496 | N | Red flames of TarrasqueWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 234500 | I | Red flames of Tarrasque | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234721 | N | Shadowland Anvian EffectWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@2 0/92/i/617 |
| 234725 | I | Shadowland Anvian Effect | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234748 | N | Anger of the SomphosWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@2 0/92/i/617 |
| 234752 | I | Anger of the Somphos | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234759 | N | Atrox EnergyWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@3 0/92/i/605<br>OnTerminate[3]/53051@2 0/92/i/617 |
| 234763 | I | Atrox Energy | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 234963 | N | SwarmerWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@3 0/92/i/604<br>OnTerminate[2]/53051@2 0/92/i/617 |
| 234967 | I | Swarmer | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 237140 | N | RINGEVENT_HellionImp10_containernano | ToUse 1/92/i/566 |
| 239311 | N | Hai-Tempterus - GflowWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 239315 | I | Hai-Tempterus - Gflow | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 239333 | N | MinorMinion DarknessWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 239337 | I | MinorMinion Darkness | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 239872 | N | O_core_O and O_BossXOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 239876 | I | O_core_O and O_BossXO | OnWear[0]/53051@2 0/92/i/782 |
| 239930 | N | O_maze_O and O_ReghallsOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 239934 | I | O_maze_O and O_ReghallsO | OnWear[0]/53051@2 0/92/i/782 |
| 239962 | N | O_coreO and O_boss2OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 239966 | I | O_coreO and O_boss2O | OnWear[0]/53051@2 0/92/i/782 |
| 239992 | N | O_coreO and O_boss3OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 239996 | I | O_coreO and O_boss3O | OnWear[0]/53051@2 0/92/i/782 |
| 240035 | N | O_coreO and O_boss4OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240039 | I | O_coreO and O_boss4O | OnWear[0]/53051@2 0/92/i/782 |
| 240134 | N | O_coreO and O_boss5OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240138 | I | O_coreO and O_boss5O | OnWear[0]/53051@2 0/92/i/782 |
| 240151 | N | O_coreO and O_boss6OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240155 | I | O_coreO and O_boss6O | OnWear[0]/53051@2 0/92/i/782 |
| 240168 | N | OacgO and ObossOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240172 | I | OacgO and ObossO | OnWear[0]/53051@2 0/92/i/782 |
| 240265 | N | O_maze_O and O_RegbossrOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240269 | I | O_maze_O and O_RegbossrO | OnWear[0]/53051@2 0/92/i/782 |
| 240377 | N | O_sided_O and ObossO_side1Wait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240381 | I | O_sided_O and ObossO_side1 | OnWear[0]/53051@2 0/92/i/782 |
| 240456 | N | O_sided_O and ObossO_side2Wait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240460 | I | O_sided_O and ObossO_side2 | OnWear[0]/53051@2 0/92/i/782 |
| 240588 | N | O_coreO and O_boss7OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240592 | I | O_coreO and O_boss7O | OnWear[0]/53051@2 0/92/i/782 |
| 240607 | N | O_coreO and O_boss8OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240611 | I | O_coreO and O_boss8O | OnWear[0]/53051@2 0/92/i/782 |
| 240626 | N | O_coreO and O_boss9OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240630 | I | O_coreO and O_boss9O | OnWear[0]/53051@2 0/92/i/782 |
| 240645 | N | O_coreO and O_boss10OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240649 | I | O_coreO and O_boss10O | OnWear[0]/53051@2 0/92/i/782 |
| 240666 | N | O_maze_O and O_Boss1OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240670 | I | O_maze_O and O_Boss1O | OnWear[0]/53051@2 0/92/i/782 |
| 240740 | N | O_maze_O and O_Boss2OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240744 | I | O_maze_O and O_Boss2O | OnWear[0]/53051@2 0/92/i/782 |
| 240765 | N | O_maze_O and O_Boss3OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240769 | I | O_maze_O and O_Boss3O | OnWear[0]/53051@2 0/92/i/782 |
| 240790 | N | O_maze_O and O_Boss4OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240794 | I | O_maze_O and O_Boss4O | OnWear[0]/53051@2 0/92/i/782 |
| 240807 | N | O_maze_O and O_RegriverOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240811 | I | O_maze_O and O_RegriverO | OnWear[0]/53051@2 0/92/i/782 |
| 240824 | N | O_BPBossOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240828 | I | O_BPBossO | OnWear[0]/53051@2 0/92/i/782 |
| 240839 | N | Lord of the voidWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240841 | I | Lord of the void | OnWear[0]/53051@2 0/92/i/782 |
| 240882 | N | O_maze_O and O_Boss5OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240886 | I | O_maze_O and O_Boss5O | OnWear[0]/53051@2 0/92/i/782 |
| 240901 | N | O_maze_O and O_Boss6OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 240905 | I | O_maze_O and O_Boss6O | OnWear[0]/53051@2 0/92/i/782 |
| 240998 | N | OtopdogsO  and sort by NAMEWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 241002 | I | OtopdogsO  and sort by NAME | OnWear[0]/53051@2 0/92/i/782 |
| 241011 | N | O_maze_O and O_BigBossOWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 241015 | I | O_maze_O and O_BigBossO | OnWear[0]/53051@2 0/92/i/782 |
| 241027 | N | O_core_O and O_Boss1OWait for attack | OnTerminate[0]/53051@3 0/92/i/611<br>OnTerminate[1]/53051@2 0/92/i/783 |
| 241031 | I | O_core_O and O_Boss1O | OnWear[0]/53051@2 0/92/i/782 |
| 242269 | N | Redeemed Grunt WearWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 242273 | I | Redeemed Grunt Wear | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/616 |
| 242286 | N | Redeemed Grunt Fire EffectWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 242290 | I | Redeemed Grunt Fire Effect | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/603<br>OnWear[3]/53051@2 0/92/i/603<br>OnWear[4]/53051@2 0/92/i/616 |
| 242299 | N | Redeemed Grunt ForestWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 242303 | I | Redeemed Grunt Forest | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/603<br>OnWear[3]/53051@2 0/92/i/603<br>OnWear[4]/53051@2 0/92/i/616 |
| 247152 | N | Alien Battlesuit Centaur_wearitemWait for attack | OnTerminate[0]/53051@3 0/92/i/603<br>OnTerminate[1]/53051@2 0/92/i/617 |
| 247156 | I | Alien Battlesuit Centaur_wearitem | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 247223 | N | Kennys Maineffects_testWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 247227 | I | Kennys Maineffects_test | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 251920 | N | Tome_AI-spawnWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 251924 | I | Tome_AI-spawn | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 252052 | N | Flourishing Heal | OnUse[1]/53051@3 1/92/c/1058 |
| 252054 | N | Soul of Rubi | OnUse[1]/53051@3 1/92/c/1058 |
| 252287 | N | Swamp Witch CloudWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 252291 | I | Swamp Witch Cloud | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/603<br>OnWear[2]/53051@2 0/92/i/616 |
| 252411 | N | Tome_AI-spawn-BossWait for attack | OnTerminate[0]/53051@2 0/92/i/617 |
| 252415 | I | Tome_AI-spawn-Boss | OnWear[0]/53051@2 0/92/i/603<br>OnWear[1]/53051@2 0/92/i/616 |
| 254876 | N | Pronouncement of Grandeur | ToUse 8/102/t/796 |
| 254878 | N | Pronouncement of Virtue | ToUse 8/102/t/796 |
| 254880 | N | Pronouncement of Prestige | ToUse 8/102/t/796 |
| 254882 | N | Pronouncement of Decency | ToUse 8/102/t/796 |
| 254884 | N | Pronouncement of Character | ToUse 8/102/t/796 |
| 260753 | N | Damaged Armor | OnUse[18]/53051@3 0/102/i/806 |
| 260754 | N | Damaged Armor | OnUse[19]/53051@3 0/102/i/806 |
| 263278 | N | Pr0n0wnzm3nt 0f H4xx | ToUse 10/92/i/223+ |
| 263897 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 263898 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266770 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266771 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266772 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266773 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266774 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266775 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266776 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266777 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266778 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266779 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266780 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266781 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266782 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266783 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266784 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 266785 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 267878 | N | Metaing's Improved Glacial Lance | OnUse[0]/53002@3 0/102/i/221<br>OnUse[1]/53002@3 0/92/i/221 |
| 270353 | N | Enlightened Healing Touch | OnUse[1]/53051@3 1/92/c/1058 |
| 270778 | N | True Profession | ToUse 7/92/i/218 |
| 272536 | I | OFAB Melee Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272537 | I | OFAB Melee Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272661 | I | OFAB Ranged Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272662 | I | OFAB Ranged Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272663 | I | OFAB Special Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272664 | I | OFAB Special Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272667 | I | OFAB Mixed Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272668 | I | OFAB Mixed Debuff Bracer - type 1 | ToUse 7/102/i/837 |
| 272669 | I | OFAB Melee Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272670 | I | OFAB Melee Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272671 | I | OFAB Ranged Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272672 | I | OFAB Ranged Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272673 | I | OFAB Special Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272674 | I | OFAB Special Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272677 | I | OFAB Mixed Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272678 | I | OFAB Mixed Debuff Bracer - type 2 | ToUse 7/102/i/837 |
| 272679 | I | OFAB Melee Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272680 | I | OFAB Melee Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272681 | I | OFAB Ranged Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272682 | I | OFAB Ranged Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272683 | I | OFAB Special Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272684 | I | OFAB Special Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272687 | I | OFAB Mixed Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 272688 | I | OFAB Mixed Debuff Bracer - type 3 | ToUse 7/102/i/837 |
| 273367 | N | Team Matrix of Ka | OnUse[1]/53066@1 1/92/c/1058 |
| 273737 | I | OFAB Melee Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273738 | I | OFAB Melee Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273739 | I | OFAB Ranged Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273740 | I | OFAB Ranged Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273741 | I | OFAB Special Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273742 | I | OFAB Special Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273745 | I | OFAB Mixed Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 273746 | I | OFAB Mixed Debuff Bracer - type 4 | ToUse 9/102/i/837 |
| 275005 | N | Form of Cerberus | ToUse 10/92/i/223+ |
| 275376 | I | Experience Construct (Anniversary Boost) | ToUse 0/102/i/15 |
| 275377 | I | Experience Construct (Superior Anniversary Boost) | ToUse 0/102/i/15 |
| 275698 | N | Matrix of Ka | OnUse[1]/53051@3 1/92/c/1058 |
| 275701 | N | Malpractice | OnUse[0]/53002@3 0/102/i/6, 1/102/i/7, 3/102/i/582+<br>OnUse[1]/53002@3 0/92/i/6, 1/102/i/7, 3/102/i/582+<br>OnUse[2]/53002@3 0/92/i/7, 1/102/i/6, 3/102/i/582+<br>OnUse[3]/53002@3 0/92/i/582+, 1/102/i/6, 3/102/i/7<br>OnUse[4]/53002@3 0/92/i/6, 1/92/i/7, 3/102/i/582+<br>OnUse[5]/53002@3 0/92/i/6, 1/92/i/582+, 3/102/i/7<br>OnUse[6]/53002@3 0/92/i/7, 1/92/i/582+, 3/102/i/6<br>OnUse[7]/53002@3 0/92/i/6, 1/92/i/7, 3/92/i/582+ |
| 275830 | N | Hellish Rage | ToUse 5/92/i/239 |
| 276079 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276080 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276081 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276082 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276083 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276084 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276085 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276086 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276087 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276088 | N | Weak Coil of Health | ToUse 3/92/i/596+ |
| 276089 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276090 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276091 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276092 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276093 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276094 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276095 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276096 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276097 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276098 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276099 | N | Coil of Health | ToUse 3/92/i/596+ |
| 276100 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276101 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276102 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276103 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276104 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276105 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276106 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276107 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276108 | N | Enhanced Coil of Health | ToUse 3/92/i/596+ |
| 276109 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276110 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276111 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276112 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276113 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276114 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276115 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276116 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276117 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276118 | N | Weak Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276119 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276120 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276121 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276122 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276123 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276124 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276125 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276126 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276127 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276128 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276129 | N | Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276130 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276131 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276132 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276133 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276134 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276135 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276136 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276137 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 276138 | N | Enhanced Coil of Nano Energy | ToUse 3/92/i/595+ |
| 281090 | N | Control Hate List | OnUse[0]/53051@3 0/102/i/898, 1/102/i/899<br>OnUse[1]/53051@3 0/102/i/898, 1/102/i/899 |
| 281116 | N | Sanity Check | OnUse[0]/53044@2 0/92/i/901, 1/92/i/900+<br>OnUse[1]/53051@2 0/102/i/901, 1/102/i/900+<br>OnUse[2]/53051@2 0/92/i/901<br>OnUse[3]/53051@2 0/92/i/900+ |
| 284385 | N | Playfield Nano Start Phasefront Race | OnUse[0]/53051@2 0/92/i/914+<br>OnUse[1]/53051@2 0/92/i/914+ |
| 284388 | I | First Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284390 | I | Second Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284392 | I | Third Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284394 | I | Fourth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284396 | I | Fifth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284398 | I | Sixth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284400 | I | Seventh Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284402 | I | Eigth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 284404 | I | Ninth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 285442 | N | Phasefront Race Game Over | OnUse[0]/53044@2 0/92/i/913<br>OnUse[1]/53229@2 0/92/i/913 |
| 285473 | N | Racing Player Counter | OnUse[0]/53063@2 1/92/i/914+ |
| 287784 | I | Power Up | OnEnter[0]/53030@2 0/92/i/913, 1/92/i/914+<br>OnEnter[1]/53051@2 0/92/i/913, 1/92/i/914+<br>OnEnter[3]/53026@1 1/92/u/913, 2/92/u/914+ |
| 287786 | I | Waterballoon | ToUse 1/92/u/914+, 2/92/u/913, 7/92/t/914+, 8/92/t/913 |
| 287789 | I | Finish Line | OnEnter[0]/53051@2 5/92/i/914+, 7/92/i/913<br>OnEnter[1]/53228@2 1/92/i/914+, 3/92/i/913<br>OnEnter[2]/53030@2 1/92/i/914+, 3/92/i/913<br>OnEnter[3]/53026@1 2/92/u/914+, 4/92/u/913 |
| 287791 | I | Tenth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 287793 | I | Eleventh Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 287795 | I | Twelvth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 287797 | I | Thirteenth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 287828 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287829 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287830 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287831 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287832 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287833 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287834 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287835 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287836 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287837 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287883 | I | Obstacle | OnEnter[0]/53030@2 0/92/i/913, 1/92/i/914+<br>OnEnter[1]/53051@2 0/92/i/913, 1/92/i/914+<br>OnEnter[2]/53051@2 0/92/i/913, 1/92/i/914+<br>OnEnter[3]/53026@1 1/92/u/913, 2/92/u/914+ |
| 287889 | I | Fourteenth Checkpoint | OnEnter[0]/53030@2 3/92/i/914+<br>OnEnter[1]/53134@2 3/92/i/914+<br>OnEndCollide[0]/53051@2 3/92/i/914+ |
| 287911 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287912 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287913 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287914 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287915 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287916 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287917 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 287918 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 288769 | I | Combat Nano Can: Premium Experience Boost | ToUse 0/102/i/15 |
| 288771 | I | Combat Nano Can: Premium Experience Boost | ToUse 0/102/i/15 |
| 288772 | I | Combat Nano Can: Premium Experience Boost | ToUse 0/102/i/15 |
| 288786 | I | Combat Nano Can: Greater Experience Boost | ToUse 0/102/i/15 |
| 288787 | I | Combat Nano Can: Greater Experience Boost | ToUse 0/102/i/15 |
| 288788 | I | Combat Nano Can: Greater Experience Boost | ToUse 0/102/i/15 |
| 288790 | I | Combat Nano Can: Lesser Experience Boost | ToUse 0/102/i/15 |
| 288791 | I | Combat Nano Can: Lesser Experience Boost | ToUse 0/102/i/15 |
| 288792 | I | Combat Nano Can: Lesser Experience Boost | ToUse 0/102/i/15 |
| 288836 | I | Twinking Nano Can: Enhanced Senses | ToUse 9/102/i/192+ |
| 288839 | I | Twinking Nano Can: Feline Grace | ToUse 9/102/i/195+ |
| 288849 | I | Twinking Nano Can: Iron Circle | ToUse 9/102/i/156+ |
| 288852 | I | Twinking Nano Can: Superior First Aid | ToUse 9/102/i/190 |
| 288861 | I | Twinking Nano Can: Essence of Behemoth | ToUse 9/102/i/151+ |
| 288862 | I | Twinking Nano Can: Improved Essence of Behemoth | ToUse 9/102/i/151+ |
| 288876 | I | Twinking Nano Can: Prodigious Strength | ToUse 9/102/i/156+ |
| 288933 | I | Twinking Nano Can: Neuronal Stimulator | ToUse 9/102/i/576 |
| 289398 | I | Power Up | OnEnter[0]/53030@2 0/92/i/913, 1/92/i/914+<br>OnEnter[1]/53064@2 0/92/i/913, 1/92/i/914+<br>OnEnter[2]/53026@1 1/92/u/913, 2/92/u/914+ |
| 289663 | I | Primary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 289664 | I | Secondary Control Point | ToUse 0/102/i/669+, 1/102/i/823, 3/102/i/824 |
| 291197 | N | Burned From Within | ToUse 0/102/i/963 |
| 291249 | N | Event Loop Technological Officer Darwelsi | OnTerminate[2]/53051@2 3/92/i/146, 5/92/i/145 |
| 292601 | N | Event Loop Remove Root and Snare | OnTerminate[0]/53051@2 0/92/i/146, 1/92/i/145 |
| 292602 | N | Event Loop Technological Officer Darwelsi | OnTerminate[2]/53051@2 0/92/i/146, 1/92/i/145 |
| 294123 | N | Event Loop Remove Root, Snare, Stun, Mezz | OnTerminate[0]/53051@2 0/92/i/147+<br>OnTerminate[1]/53051@2 0/92/i/146, 1/92/i/145 |
| 295329 | N | TESTLIVEITEM: Treatment Transfer | ToUse 12/102/t/947 |
| 296320 | I | Combat Nano Can: Blood of the Broods | ToUse 1/102/i/1029 |
| 296322 | I | Combat Nano Can: Chill of the Ice Golem | ToUse 1/102/i/1029 |
| 296328 | I | Combat Nano Can: Blessing of the Xan | ToUse 1/102/i/1029 |
| 296333 | I | Combat Nano Can: Charged by the Machine | ToUse 1/102/i/1029 |
| 296334 | I | Combat Nano Can: The Awakening | ToUse 1/102/i/1029 |
| 300554 | N | Nano Can Buff: Treatment Transfer | ToUse 0/102/i/947 |
| 300555 | I | Twinking Nano Can: Treatment Transfer | ToUse 9/102/i/947 |
| 300728 | I | Nano Can: Insurance Agent | ToUse 1/102/i/762, 3/102/i/763+ |
| 301493 | N | Team Flourishing Heal | OnUse[1]/53066@1 1/92/c/1058 |
| 302214 | N | Dragon Scales | ToUse 6/92/i/223+ |
| 302217 | N | Kin of the Tarasque | ToUse 8/92/i/223+ |
| 302220 | N | Gift of the Twig | ToUse 8/92/i/223+ |
| 302223 | N | Boon of the Enigma | ToUse 8/92/i/223+ |
| 302226 | N | Furry Precision | ToUse 8/92/i/223+ |
| 302229 | N | Squeaking from the Darkness | ToUse 10/92/i/223+ |
| 302232 | N | Lupine Agility | ToUse 6/92/i/223+ |
| 302235 | N | Lycanthropic Dexterity | ToUse 8/92/i/223+ |
| 302240 | N | Feline Ferocity | ToUse 8/92/i/223+ |
| 302243 | N | Claws of the Magal | ToUse 10/92/i/223+ |
| 303227 | I | ICC Recruit Experience Stimulant | ToUse 0/102/i/15 |
| 303376 | I | Combat Nano Can: Premium Experience Boost | ToUse 0/102/i/15 |
| 303389 | I | Nano Can: Insurance Agent | ToUse 1/102/i/762, 3/102/i/763+ |
| 303391 | I | Twinking Nano Can: Treatment Transfer | ToUse 9/102/i/947 |
| 303394 | I | Twinking Nano Can: Enhanced Senses | ToUse 9/102/i/192+ |
| 303395 | I | Twinking Nano Can: Improved Essence of Behemoth | ToUse 9/102/i/151+ |
| 303396 | I | Twinking Nano Can: Essence of Behemoth | ToUse 9/102/i/151+ |
| 303397 | I | Twinking Nano Can: Improved Essence of Behemoth | ToUse 9/102/i/151+ |
| 303398 | I | Twinking Nano Can: Feline Grace | ToUse 9/102/i/195+ |
| 303399 | I | Twinking Nano Can: Iron Circle | ToUse 9/102/i/156+ |
| 303400 | I | Twinking Nano Can: Neuronal Stimulator | ToUse 9/102/i/576 |
| 303401 | I | Twinking Nano Can: Prodigious Strength | ToUse 9/102/i/156+ |
| 303402 | I | Twinking Nano Can: Superior First Aid | ToUse 9/102/i/190 |
