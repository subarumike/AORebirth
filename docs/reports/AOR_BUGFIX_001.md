# AOR-BUGFIX-001 — NPC combat readiness and gray aggression

Baseline `5fc04a867324ad1ad94fa856177e5502b2003137`. Work used the existing integration worktree on `codex/aor-bugfix-001`. The baseline includes AOR-BUGFIX-004. The retail binary analysis and existing capture review were read-only.

## Reported NPC protection

**Observed.** The baseline spawns equipped item `242892` and published nano `242890` (Immortal) on all four reported combat templates. These are the exact template bands and authored points. The linked placement inventory gives every zero-based row in `Playfields/<id>/Spawns.json`, coordinates, level bounds, and respawn settings. [Placement inventory](AOR_BUGFIX_001_SPAWNS.csv)

| NPC | Template hash | MonsterData | NPCFamily | Template level bands | Playfield and placement count | Correction |
| --- | --- | ---: | ---: | --- | --- | --- |
| Corrupted Xan-Len | LDOT | 214072 | 174 | 220, 230, 240 | Caina 4328 ×46, Antenora 4329 ×21, Ptolemea 4330 ×7, Pandemonium Instance 4389 ×60 | Preserve finite grace and its original expiry when a surviving spawn wakes |
| Kuir-Aman | LYOD | 214087 | 201 | 196, 197 | Inferno 4605 ×6 | Remove the unintended spawn equipper |
| Kuir-Moor | YJEM | 214087 | 201 | 195 | Inferno 4605 ×7, Burning Marshes 4005 ×4 | Remove the same equipper from the shared template |
| Kuir-Afat, The Custodian | ELLF | 214087 | 201 | 205 | Inferno 4605 ×1 | Remove the equipper. Preserve the boss classification and kill objective UYRI |

**Proven.** `SpawnService.SpawnMob` materializes the exact `NpcTemplates.json` band and composes its stats, including MonsterData body overlays. `FillEquipment` equips `242892` directly from the band's ordered equipment slots. `WearCastNano` executes its unconditional OnWear CastNano row before rebase and registration. Original resource investigation 024 records event 14, function 53051 and target nano 242890. The nano's authored family check accepts positive NPCFamily values. Its duration is 38,000 centiseconds (380 seconds). Its restriction rows include ChangeActionRestriction (53067) and the fighting bit of RestrictAction (53068). `Character.RebaseStats` derives `CombatRestricted` and the first SimpleCharFullUpdate exposes the live nano and remaining time. `CombatRules.CanAttack` reads the server-side restriction on the actor attempting to fight. The baseline data and code prove a finite published combat restriction, while permanent server-side damage immunity and the exact live client's refusal sequence remain unverified.

**Proven.** Ordinary hash-spawn sleep held the selected template and roll but rebuilt the surviving NPC through the fresh equipment path. Every wake restarted its timed protection, even after the nano had expired. The raid guide describes a short grace period for instanced Corrupted Xan-Len and freshly spawned waves. The fix preserves the recorded deadline of each directly worn combat-restricting buff for a surviving hash spawn. Wake restores an active entry through the existing nano restoration path, or omits it after expiry or removal. Death starts a new spawn and evaluates the equipment afresh. This is a lifecycle correction across ordinary hash spawns. It preserves the existing buff duration and wear handling for other effects. [Pandemonium raid guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2)

**Proven.** The named Kuir's grants originate in their own equipment rows. Their NPCFamily is a nano eligibility input, independently of the MonsterData appearance and the runtime template's boss flag. Corrupted Xan-Kuir (RGGU, MonsterData 208753) and Inferno Ivok-Kuir (IVOK, 208739) have no equipper and no Immortal at spawn. ELLF is the level 205 Lord Mordeth sanctuary key kill target. The original goal includes the same Inferno coordinates. The reviewed GameData delta removes four occurrences of the pair `[242892, 242892]` across three hashes and 18 rows, including the four shared Burning Marshes placements. Parsed comparison against baseline verified that all other catalog fields and level bands match, including LDOT, quest and loot selections. [Lord Mordeth Sanctuary Key guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/lord-mordeth-sanctuary-key-quest)

### Population and source inventory

The baseline inventory covers 6,083 spawnable leaves, 16,021 level bands, 160 family keys, 33,018 authored Spawn rows in 630 playfields, and their Districts spawn declarations. It joins the distinct wear source, role evidence, exact placement totals and referenced quest objectives. Hashes in this table are unique. District counts are declared points, which can be gated by their normal activation rules. [Per-hash baseline inventory](AOR_BUGFIX_001_IMMORTAL_INVENTORY.csv)

| Baseline role evidence for 242892 | Hashes | Level bands | Declared points | Disposition |
| --- | ---: | ---: | ---: | --- |
| Blue-name NoCombat | 20 | 22 | 30 | Cannot receive the wear nano in the normal combat-nano path. |
| Shop | 64 | 158 | 188 | Role confirmed by shop flags and stock selectors. Retail timing for each holder is unverified. |
| TalkTo CTTC | 1 | 1 | 1 | Preserve the timed worn grant. Quest AI5W independently identifies Celeth-El, the Crystal Guardian. |
| Reported combat templates | 4 | 7 | 152 | Three content corrections and one retained legitimate grace case. |
| Other placed kill objectives | 27 | See inventory | 215 | A kill objective establishes killability. It does not establish whether a grace interval applies. |
| Other placed roles with uncertain intent | 156 | See inventory | 1,593 | Retail equipment ownership and the intended interval are unverified. |
| No authored point (INDM) | 1 | See inventory | 0 | Template retained in the inventory. |
| **Total** | **273** | **528** | **2,179** | 272 placed hashes across 55 playfields, including 72 declared District points. |

Independent original investigation 029 matches the placement hash and count corpus. Its tag-to-MonsterData and NPC equipment ownership links are unresolved. The retained procedural mission catalog contains the same original holder set. Its style metadata supplies no matching direct creature placements. The 358 retained capture index has no matching Pandemonium or Inferno coverage for these spawns. The public catalog first introduced the rows at `b36cf6b29`. A pre-public version does not establish when each original association was made.

The baseline exact-name item inventory includes 11 nano programs named Immortal and item 205609. The latter appears on Khalum (KHAL) and uses a separate terminate/spawn sequence. Beyond 242890 the named nanos include 205607 and 301455, 304058, 304594, 304932–304936 and 306203. Their data associates separate mechanics with encounters including Tarasque, Hollow Reaper, Loren Warr, Zaal, Abmouth, Cerubin, T.A.M., Atma and Father Time. No other exact-name protection producer is directly equipped by the current NPC template catalog. The baseline catalog classifies 336 leaves as NoCombat through blue names, explicit rules, or the unresolved placeholder. World NPC definitions have independent attackability and encounter scripts retain their own sources.

## Gray proximity aggression

**Observed.** Anansi Dreamkeeper (AADE), Saltworm (SW04), Archaic War Drone (ACWD) and Cyborg Major General (CY17) acquired nearby players on the gray side of the boundary in baseline server tests using their canonical definitions. A non-gray caller also pressured a gray helper into an unprovoked fight through chained social calls.

**Proven.** `NpcBrain.TryProximityAggro` compared the two levels using `TeamLevelEligibility`. The original client considers its current player level (stat 54), the server-published XPKillRange (275) and the target's effective level (54). Signed `targetLevel < playerLevel - range` yields the gray score. The exact cutoff is green. The recorded 32-bit float color rule applies no extra percentage, rounding or Shadowlevel normalization. Unset range produces gray. With explicit zero the native strict comparison still applies below the viewer's level. Direct and chained proximity now use the same test for each prospective target and helper. Explicit attacks, hostile area effects, taunts and NPC-versus-NPC combat continue through the existing threat path. A helper that initially joined by proximity can call for help on first damage. XP, SK and faction calculations are outside this decision. [AO-Universe color guide](https://www.ao-universe.com/guides/classic-ao/gameplay-guides-6/basic-gui-guide), [original player guide](https://www.az-net.at/wp-content/uploads/2014/05/gameguide.pdf#page=63)

| Player level | Published range | Highest gray | First green | Baseline team minimum |
| ---: | ---: | ---: | ---: | ---: |
| 6 | 4 | 1 | 2 | 1 |
| 200 | 51 | 148 | 149 | 145 |
| 201 | 40 | 160 | 161 | 146 |
| 214 | 20 | 193 | 194 | 154 |
| 220 | 25 | 194 | 195 | 159 |

Original `Gamecode.dll` image SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`, RVAs `+174FE–+17595` for Consider, `+7946B–+79490` and `+782AB–+782C1` for extended SCFU level. `GUI.dll` SHA-256 `e485384721e2fe13972e840dfb6a9fe29b1ba4eb71b42cc049e5097a570b6de1`, Consider call sites `+25660–+25695` and `+737B8–+737F9`. Investigation 041 `AO_INSPECTION_ACTORS_041.md` identifies the same native Consider handler. The production client publication uses stat 275 sourced from `GameData/Xp.json`. NPC SCFU carries levels above 255 in its extended field.

The independent Python evidence sweep classified all **88,000** pairs using the canonical 220 player levels and NPC levels 1–400. The old gate admitted **1,135** gray pairs across **203** player levels. It incorrectly rejected zero colored pairs. Of 18,361 native-gray pairs, the baseline rejected 17,226. The sweep through the full positive server SCFU field (NPC levels 1–32,767) classified **7,208,740** pairs with the same 1,135 discrepancies. The checked-in exhaustive regression compares the corrected comparator against the native color math for that extended domain. Retail encounter-specific AI exceptions are unverified. The runtime change applies the project's established gray exclusion only to unprovoked hostility.

## Production-path verification

The pre-change tests used canonical NPC definitions, original placement rows and actual server entry points. No original or AORebirth graphical client was launched.

| Scenario | Baseline evidence | Corrected server behavior |
| --- | --- | --- |
| Inferno and shared Burning Marshes Kuir | All five tested Kuir band/placement combinations wore 242892 and published 242890 at spawn | All five spawn without Immortal. Damage reduces health, lethal damage creates a corpse, and a fresh actor stays clear of the buff. |
| Corrupted Xan-Len's finite grace | Five band/placement samples in four playfields received 242890 | Each sample retains the timed initial grant and loses it on expiry. The expired buff leaves the spawn update. |
| Living Corrupted Xan-Len sleep and wake | Three cases extended, restored, or regranted the previous protection | A still-active buff retains its deadline and self ownership. A removed or overdue buff stays absent across wake. |
| Real death and respawn timer | The direct spawn tests reproduced both grants. The timer fixture needed actual playfield metadata and district fight modes to exercise damage. | The real hash-spawn dead path disposes of the actor, registers its corpse, waits the configured deadline and spawns a new identity. Xan-Len gets fresh grace after actual death. Kuir-Moor remains attackable. |
| Protected controls | Celeth-El retained protection. IVOK and RGGU lacked the equipper. | Same results. The timed Celeth-El grant expires normally. |
| Direct gray aggression | Four gray canonical templates added hate. The four exact-green controls added hate. | All four gray cases leave the hate list empty. All four exact-green controls retain initial hate. |
| Same NPC with two nearby players | The level 194 Cyborg Major General could add initial hate at player level 220. | The level 214 player receives initial hate and the level 220 player does not. A hit by the level 220 player still deals damage and adds retaliation threat. |
| Chained proximity social help | A green caller could recruit a gray helper before a player acted. | The gray helper stays idle on an unprovoked chain and assists after the player damages a participating NPC. |
| Mongo Slam! | Existing area cast and taunt pipeline accepts provoked targets. | Canonical parent 100198 and child 100194 add threat to an in-range gray NPC. An out-of-range NPC stays idle. |
| Undefined range and large levels | Team eligibility ignores the published range's unset state. | Absent range blocks the proximity attempt. Explicit zero and the extended signed NPC level domain follow the native boundary. |

The canonical item scan covered 131,807 records, 8,300 distinct NPC-equipment endpoints and the on-wear/on-wield cast families. The only direct cast edge to a nano with RestrictAction fighting bit was 242892 → 242890. The 6,552 separate weapon endpoints reachable through MonsterWeapons expansion added zero wear casts or direct fighting restrictions. The retained population is 270 holders across 524 bands and 2,161 declared points. Vendors, blue names and scripted actors retain their existing admission and cell-lifetime rules.

## Local validation

Development validation was performed in the existing isolated integration worktree. Host preflight used projections of 4 GiB growth on C: and 5 GiB on D:. The monitored project runner enforced its shared storage budget, subprocess timeouts and owned process-tree cleanup. Local validation receipts are development-only.

| Check | Result |
| --- | --- |
| Targeted before-fix AI | Four gray boundary cases falsely acquired hate, alongside the per-player, social-chain and unset-range regressions. |
| Targeted before-fix spawn | Canonical wear casts reproduced the reports on all four identities. Three independent Xan-Len wake checks reproduced the improper timer reset. |
| Focused gameplay and lifecycle | 112 passed, 13 inherited NPC-brain failures with matching names, assertions and first frames, and 15 Adonis cases awaiting an explicit catalog selection. All added repair tests passed. |
| Adonis lifecycle and cell heat | All 15 initially skipped cases passed when rerun with verified canonical GameData explicitly selected. |
| Expanded regression | 1,084 passed, 37 failed, 11 skipped of 1,132. Baseline 1,080 passed, 37 failed, 11 skipped of 1,128. Every inherited failure has the same name, assertion or exception, and first frame. All 11 skip names match. |
| GameData | Parsed comparison accounted for exactly four equipment removals. The resulting NPC catalog SHA-256 is `e851ffbef545c9aa63c9b85391a304f9a329381e8416d5e85d862d0ff577baa0`. Runtime validation verified the 480 tracked navigation meshes through the existing canonical manifest path. |
| Architecture, governance and catalog | Passed on `5eec7c8eb79705463c4dbd2f71c9e9defc0fd693`. All 45 architecture mutation checks passed, with 206 inherited findings and zero introduced. Both governance checks and all 15 catalog fixtures passed. |
| Windows four-engine build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New compiled and output checks passed. The monitored feature receipt recorded about 57 seconds and exit code 0. Existing dependency and compiler warnings remain. |
| Git integrity | `git diff --check` and `git fsck --connectivity-only --no-dangling` passed. |

The focused, expanded and Adonis commands used `tools\windows_release_contract.cmd run-feature-validation -- dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter <selection>` with the installed .NET executable and canonical GameData. The expanded command reused the exact 59-term selector from AOR-BUGFIX-004's expanded receipt. The focused selector covered `CorruptedXanProtectionTests`, `MedusaProximityAggroTests`, `NpcBrainTests`, `MongoSlamTauntsGrayNpcsInRange` and the selected corpse, spawn-successor, Halloween and cell-heat tests. The separate run used `TestCategory=AdonisSpawnLifecycle` and pointed `AO_REBIRTH_ADONIS_ACCEPTANCE_GAMEDATA` to the owning checkout's `GameData`. Individual test timeouts were 700–1,250 seconds.

The architecture command was `Tools\validate_local.cmd --base 5fc04a867324ad1ad94fa856177e5502b2003137 --receipt .local\aor-bugfix-001\architecture-gate.json`. The four-engine command was `tools\windows_release_contract.cmd run-feature-validation -- "%ComSpec%" /d /c "<owning checkout>\NewZoneEngineBuild\build.cmd"`, with the resolved cmd.exe path on the successful invocation and a 1,320-second outer timeout. The first invocation returned before producing a build receipt. One rerun completed through the same wrapper. The final commit adds only these results to the validated tree. Compact diagnostics and the exhaustive comparison are retained under the owning checkout's ignored `.local/aor-bugfix-001` directory (125,170 bytes at completion).

**Unverified.** Live AO client acceptance, permanent damage immunity on the original reported sessions, exact retail grace timing outside the documented encounters and the individual retail intent of other audited holders remain unverified. The repaired behavior is proven on production server code with controlled playfields. No push, production deploy or client session took place.
