# AOR-BUGFIX-006 — Death-triggered encounters and return portals

Starting revision `044b1f4c23f37d860ee3fee5d3b63fba8070a642` on `codex/aor-bugfix-003`. The existing integration worktree was clean at intake. Bugfix 006 uses the same worktree on `codex/aor-bugfix-006`.

## Reported defects

| Report | Deployed production-path reproduction | Correction |
| --- | --- | --- |
| Razor's Lair return portal | Player-credited death and corpse swap published no vortex. | Razor publishes one clickable Vortex at his death position plus the original offset. It returns players to the upper road in Inferno. |
| Albtraum Soul Stealer | 24 player-credited deaths and a spawn tick after 8.2 seconds produced zero secondary NPCs. | The 15 level-260 Soul Stealer placements can now produce level-260 Vengeful Spirit eight seconds after death. |
| Albtraum Voracious Horror | 24 player-credited deaths and a spawn tick after 8.2 seconds produced zero secondary NPCs. | The 25 level-260 Voracious Horror placements can now produce level-260 Vengeful Anima on the same delay. |

AO Universe describes an occasional spirit after either Albtraum parent dies. The exact retail percentage is unverified. Each repaired parent uses the requested provisional AORebirth rate of 25%. [AO Universe Albtraum guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum)

## Inferno return vortices

Both dragons already equipped original Vortex Spawner items. Their decoded event-20 world item actions had no execution route on NPC equipment death. The two item hash aliases also each contained both exit templates. The intended item is now unique per link.

| Encounter at level 255 | Source hash and wearable | Vortex hash and template | Native PF4605 destination |
| --- | --- | --- | --- |
| Razor the Battletoad | RATE, 262160 | JIBK, 262159 | (1898, 122, 2605) |
| Xark the Battletoad | XATH, 256637 | DTJV, 256636 | (2866, 97, 2003) |

Both are QL1 Vortex objects with mesh 206808, Use enabled, and a native relative placement of (+1, +1, −3). The world item lifetime is 61,200 seconds. The use actions carry no criterion, destination heading or consumed-item operand. A nearby second player can use the same vortex. A successful use keeps that player's facing through the existing same-playfield teleport. The authored vertical coordinate snaps to the nearby upper-road collision surface. It measured about 121.26 at Razor's destination and 96.73 at Xark's. The base terrain under those coordinates lies below the road.

The read-only original 024 export `rebuild/exports/original_gameplay_effects/` contains object/wearable rows 106037/106038 for Razor and 103907/103908 for Xark. The movement and spawn actions are at body byte 148 in those records. The source matches one placed canonical dragon per hash. The guide independently documents Xark's return portal and both dragon quest drops. [Hold Hell at Bay Ring guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/hold-hell-at-bay-ring-quest)

## Albtraum native programs and loot

| Parent and source | Wearable endpoints, low to high QL | Child | Canonical model |
| --- | --- | --- | ---: |
| Soul Stealer, KGBP | 260529 / 260528 | Vengeful Spirit, VNSI | 260524 |
| Voracious Horror, VAHO | 260520 / 260519 | Vengeful Anima, VOHR | 260513 |

The native 53220 rows are at decoded byte 189 for the Soul Stealer and byte 187 for the Horror. The source wearable levels are 1 and 300, with the native effect level interpolated from the actual equipped quality. Both use a zero offset and 8 in the delay operand. The raw TimeExist operand is 2000. Scope checks across all canonical placements found these two parent hashes only in PF4337 and no independent placement for either child. The distinct spirit models and scales come from the canonical child data. Official-client transparency remains unverified.

Both spirits use their own active NPC combat and corpse loot tables. Vengeful Spirit's table includes Xan Essence Crystal - Gruesome Misery and Fire Gland Sample. Vengeful Anima's table includes Inactive Ancient Medical Device, Fire Gland Sample and Crystalised Memories of a Warrior. Parent kills still publish their own corpses and rewards.

## Additional encounter restoration

Xark's return vortex is restored through the same native death path as Razor's. Both dragon corpses retain the three quest components, guaranteed mortar part and existing random loot.

Lord Ghasap (`LRGS`) in Camelot PF120 wears `255557/255558`. Original body offsets 183, 251, 319 and 387 schedule four level-150 `LRGP` elites after ten seconds, in relative X/Z order (+1,−1), (−1,+1), (−1,−1), (+1,+1). Offset 455 schedules level-200 `RBLO` Reborn Lord Ghasap after fifteen seconds at the death position. The guide corroborates four elites and the reborn boss. The original placement sets the ordinary parent's timer to 7,000 seconds. That placement supplies the reset timer. Reborn uses the existing Pattern of Inevitable Death and Pattern of Imminent Death loot alias. The elites have an empty source loot table. [Camelot encounter guide](https://wiki.aodb.us/wiki/Camelot_Castle)

## Runtime and corpus audit

The existing durable hash-spawn replacement path is still used by Dreadloch PF620 and PF665. Its exact placed, persistent phase transitions differ from these ordinary parent deaths and independent secondary actors. The new binding lives in the existing per-playfield NPC catalog. It names the exact source leaf and its equipped native wearable. The owning SpawnService claims the accepted combat death once, checks the complete supported program, makes one chance draw, and dispatches world items and ordered relative NPC spawns. A secondary actor uses a separate spawn source, goes through normal combat, visibility and corpse creation, and cannot activate another equipment death program. Pending entries are owned by the runtime playfield and retired when it shuts down.

The retained 024 corpus covers 131,807 definitions. Joining event-20 rows to canonical worn item endpoints found the following candidate inventory. A wearable link alone does not establish a complete production activation route.

| Native effect | All event-20 rows | Rows on canonical NPC equipment |
| --- | ---: | ---: |
| 53063 SpawnMonster2 | 1,194 | 145 |
| 53064 SpawnItem | 163 | 10 |
| 53192 SpawnMonsterRot | 55 | Outside the supported relative delayed shape |
| 53220 DelayedSpawnNpc | 1,524 | 880 |
| 53231 InstanceLock | 3 | Existing Pandemonium evidence and progression path |

The 880 linked delayed rows span 156 wearable endpoints and 213 source leaves. The ten direct world-item rows span nine wearables. The broader placed join found these evidence gaps.

| Candidate | Remaining dependency |
| --- | --- |
| Ground Chief Mikkelsen and Ground Chief Aune | The world beacon is coupled to playfield buff actions. The encounter completion and recipient rules are needed before activating the complete program. |
| Technomaster Sinuh and Ground Chief Vortexx | Original exit and Watchful Spirit identities are resolved. The paired spirit action uses absolute placement and unresolved operands, and the encounter dialogue route needs support. |
| Awakened Mezzorash, Deranged Xan and Security Sergeant 'Uri | Multiple portal or reward targets, relative versus absolute placement, and actor/instance admission require separate proof. |
| Biomare containment units | The trigger is part of the SD Power Core trade and droid sequence. Ordinary NPC death is insufficient admission for this transformation. |
| Chatty OT Bartender, Advance Sentry, Ruins Guardian, Tarasque, Dust Brigade barriers, Sister Botanicus and Collected Essence | The authored outputs involve absolute positions, missing actors, quest state or multi-stage scripts. |
| Other wearable rows, including alien ship encounters | Many are wave-control or resupply programs. Activation requires exact source placement, conditions and operation support. |

The retained capture inventory linked none of the required source or child identities to these death sequences. Some generic monster profiles occur on unrelated actors. The original resources and placed canonical identities therefore establish the supported bindings. [Biomare quest guide](https://www.ao-universe.com/guides/classic-ao/quests-guides-3/biomare-quests-foremans), [Ground Chief Vortexx guide](https://www.ao-universe.com/guides/legacy-of-the-xan/encounter-guides-2/lox-ground-chief-vortexx)

## Verification

| Measurement | Result |
| --- | --- |
| Soul Stealer production chance function | 25,124 spawns in 100,000 draws, 25.124%, seed 68105 |
| Voracious Horror production chance function | 24,953 spawns in 100,000 draws, 24.953%, seed 79607 |
| Final focused death, loot and progression suite | 58 passed. All 12 new cases passed. |
| Supplementary server fixtures | The expanded focused run had 101 passes and six vendor fixture failures. The prior commit reproduced all six names, error messages and first stack frames. |
| Established gameplay regression suite | 1,085 passed, 37 inherited failures and 11 skips. Every failure name, message and first stack frame matched Bugfix 003. The skipped case names also matched. |
| Architecture and runtime catalog | Passed the final committed product inputs, with 45 architecture mutations, 19 catalog contract tests, seven catalog intake and source tests, and 15 focused runtime fixtures. There were zero introduced findings and 206 inherited open findings. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New compiled and verified in the governed Windows development build. The wrapper verified 480 restored navigation meshes. |
| Git and canonical scope | One scoped commit, clean integration worktree, and successful whitespace and Git connectivity checks. The canonical delta contains only the two changed item alias keys and three new NPC policy documents. The original checkout retained all 103 pre-existing status entries. |

The production fixture killed actual parent definitions, checked both characters' NPC visibility updates, then resolved real combat against the child. It verified expected loot on the child's corpse and moved the item into player inventory through the normal loot handler. Repeating the request did not consume another item or commit another inventory mutation. Other cases covered simultaneous parent kills, chance misses, repeated death calls, administrative removal, NPC-credited combat without player loot, no player remaining, cell sleep and reactivation, and shutdown with a pending spawn. The earlier Pandemonium, durable hash-spawn successor and Razor/Xark loot cases also ran.

The portal fixtures published each vortex from a real player kill, decoded the two players' soft N3 teleport messages after actual use, verified independent facing and road-surface landings, and expired each vortex on the production lifetime sweep.

Validation used the governed `tools\windows_release_contract.cmd run-feature-validation` test and build entrypoints, `Tools\validate_local.cmd --base 044b1f4c23f37d860ee3fee5d3b63fba8070a642`, and bounded Git checks. The final focused, expanded, architecture and build stages had declared bounds of 970, 1,160, 820 and 1,320 seconds. They used existing monitored reservations, process-tree cleanup and the 50 GiB free-space policy. Evidence is in the integration worktree's ignored `.local/aor-bugfix-006/` directory.

Native delayed NPC `TimeExist` units remain unverified. The authored value is 2000 for both Albtraum spirits and 3000 for Ghasap’s successors. The secondary NPCs die through the standard corpse path and retire with the owning playfield. The official-client appearance and click interaction still require live observation. Albtraum's existing entrance sends eligible players to resource 4337 without a team-specific allocation. The new death-event queue isolates distinct hosting playfields. This fix leaves Albtraum team leasing outside its scope.
