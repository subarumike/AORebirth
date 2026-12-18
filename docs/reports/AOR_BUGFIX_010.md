# AOR-BUGFIX-010 — Albtraum encounter progression

This change continues from Bugfix 009 at `c8b5dc70bffcda2621d607b5ab418f3bc49b5b42` in the existing integration worktree. The tester's direct original-AO observations establish the requested transition, repeat rule, two replacement coordinates and Wings size. [Original AORebirth mission implementation](AOR_BUGFIX_007.md) · [Boss and final-reward implementation](AOR_BUGFIX_007B.md)

## Ordinary population and instance ownership

**Reproduced.** Completing the sample exchange and accepting the next inside Yutto stage started the component actors while normal hunt actors stayed alive. A conversation encounter owned only its own spawned actors. The ordinary hash placements had no phase retirement policy.

The inside Yutto completes `4D58` and the existing mission owner opens `R0A7`. A following dialogue line uses that active quest to admit the component encounter. The encounter data names four ordinary placement hashes. The first successful component group retires those points through the owning instance's hash spawn service. It detaches living occupants through the ordinary NPC despawn path, without recording a kill. It discards held wake records and retires both pending and never-activated placements. A confirmed death that is still waiting for its corpse finishes its normal callback. Its point stays retired.

| Retired placement hash | Ordinary NPC | Authored PF4337 placements |
| --- | --- | ---: |
| SKEE | Shadow Eremite | 7 |
| KGBP | Soul Stealer | 15 |
| SHWN | Shadowy Wings | 22 |
| VAHO | Voracious Horror | 25 |
| Total | | 69 |

The retirement policy applies to that live private team world. Independent allocations continue the initial hunt. The inside Yutto, existing corpses, spawned Vengeful Spirit and Vengeful Anima and authored bosses are outside the ordinary placement policy. Bugfix 006's equipment-death timers remain the owners of those spirit encounters. The mission journal still persists individually when the team leaves or the instance expires.

## Repeat activations

**Reproduced.** The spawn service stored one actor array per encounter key. Once present, that key returned the result of the existing encounter, including the permitted no-op after defeat. No additional NPCs were constructed.

The validated component encounter marks `R0A7` as repeatable. Each accepted answer from a currently eligible character appends one group to the existing instance list. Each actor owns an independent identity, health, casting state, death, corpse and drop. Dead actors leave the combat scheduler. A stage with the ordinary one-time policy, including the Keeper, still uses its original per-instance ledger. The content reader validates the quest membership and the four ordinary placement references before publishing dialogue.

| First group killed before requesting again | Living when the request starts | Bugfix 009 living after request | Bugfix 010 living after request |
| ---: | ---: | ---: | ---: |
| 0 | 3 | 3 | 6 |
| 1 | 2 | 2 | 5 |
| 2 | 1 | 1 | 4 |
| 3 | 0 | 0 | 3 |

Knubot consumes the current set of offered replies once under the player's gate. Replayed answer packets for that offer are ignored. Deliberate reopening creates a new offer. Independent requests still run on the owning playfield tick. The native wire answer carries an index and NPC identity. It supplies no request generation with which to distinguish an old index from the same index in a legitimately reopened conversation.

Completing the outside component hand-in ends the repeat privilege. The existing replacement-bomb stage `B7BR` keeps its original non-repeatable encounter policy and independent reward exchange. The service checks the active server quest journal, a current inside Yutto session and present membership of that private instance.

## Placement and appearance

The tester's coordinate order is X/Z/Y. The GameData vector uses X/Y/Z. The existing collision and terrain path determines the standing height after the exact authored coordinate is loaded. Baseline runtime heights were 37.06 for Wings of Despair and 31.35 for Overwhelming Horror at their old placements.

| Actor | Hash | Old authored X/Y/Z | Corrected authored X/Y/Z | Runtime floor validation |
| --- | --- | --- | --- | --- |
| Mutant Shadow Eremite | ABME | 452, 37, 295 | 452, 37, 295 | 452, 37.70, 295 |
| Wings of Despair | ABWD | 368, 37, 429 | 335.6, 30.0, 434.2 | 335.60, 30.00, 434.20 |
| Overwhelming Horror | ABOH | 232, 33, 247 | 204.6, 37.7, 286.0 | 204.60, 37.73, 286 |

Wings of Despair's canonical Scale stat changes from 115 to 230. The existing character and corpse publishers consume the same stat. The production spawn and corpse serializers both publish 230. Server tests passed collision, floor, line-of-sight and combat eligibility checks at the authored locations.

## Validation

The production fixture uses the canonical recorded placement rows, real PF4337 collision, authored dialogue, the normal handlers and a transactional test store. Players accepted outside with empty journals and inventories, entered their private world, and earned the four samples from 51 normal kills. A pending ordinary corpse completed publication after retirement and its respawn timestamp stayed disabled. An existing corpse stayed registered. Later cell activation, departure, and link-dead reconnect in the still-occupied world did not wake a retired normal actor. A second team kept its ordinary actors and received none of the first team's bosses. Both eligible teammates independently completed the sample and inside Yutto hand-ins. Two simultaneous requests produced two full waves of six distinct identities after a clear. A replayed answer produced one wave. An injured survivor kept its existing health across a repeat request. Vacating the world closed the old route, and a fresh allocation populated ordinary mobs again.

Each boss variant appeared twice across two waves. Both corpses of each variant independently dropped four copies of the matching authored part (Perennium Casing 260525, Novictum Fuel 260526 and Specialized Detonator 260527). The end-to-end case used actually looted components for the bomb and replacement bomb, exercised the Keeper's Soul Stealer waves and bomb action, and looted and combined five beads into the necklace. Turning in the necklace with full storage preserved the earned reward, then reopening space and restoring the journal delivered a single Wen-Wen and the recorded final credits. The existing reward table resolved for all 14 professions. Combat regressions confirmed that Vengeful Spirit and Vengeful Anima still appear and produce loot during the hunt, the Pandemonium raid controls still pass, and Corrupted Xan-Len can still heal The Night Heart.

The canonical manifest contains 6,917 files and differs from Bugfix 009 in exactly the inside Yutto dialogue, the PF4337 encounter definition, and Wings of Despair's scale in the NPC templates. A structural comparison of all 6,248 template keys found only the Wings scale change. The two Albtraum equipment-death bindings and the Keeper definition match the baseline.

| Check | Measured result |
| --- | --- |
| Bugfix 009 production reproduction | All four rows reproduced the ordinary population, repeat, placement and scale defects. |
| Focused production regression | 36 passed. |
| Shared quest fixture regression | 50 passed, 2 inherited overflow failures and 5 skips that require retained private GameData. The dedicated Bugfix 009 rerun reproduced every supplemental failure and skip. |
| Combined regression | 1,217 passed, 37 inherited failures and 11 inherited skips. Failure names, messages and first stack frames, and skip names match the baseline. One prior scenario expanded to four rows. |
| Local architecture and catalog | Passed. 45 architecture mutation cases, 19 catalog cases, 7 admission and source cases, and 15 runtime fixtures passed. The architecture guard recorded 206 inherited findings and zero new violations. |
| Windows four-engine build | Passed. The governed wrapper verified the Chat, Login, World and Zone outputs against the same canonical GameData manifest. |
| GameData | Manifest `254cf07b0e44c783176e19f0b0a1fff46130f82e8638bddca1d4a72b7b2a9bd0`. Three paths changed. |
| Git integrity | `git diff --check` and `git fsck --connectivity-only --no-dangling` passed. |

The measured implementation revision is `d685e2794dfde1f37a885a3af72fa0f52b02b974`. The final commit adds this report. Focused and combined runtime checks used the owning checkout's `Tools/windows_release_contract.py run-feature-validation` with `dotnet test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj`. Catalog and architecture validation used `Tools/validate_local.py --base c8b5dc70bffcda2621d607b5ab418f3bc49b5b42`. The four-engine check used the governed feature wrapper with `NewZoneEngineBuild/build.cmd`. The storage monitor applied the existing C: and D: reserve, Job cleanup and per-stage timeouts. The runtime checks explicitly selected this checkout's GameData.

Windows MSBuild and Roslyn had transient host CLR faults before the test host started. Bounded retries completed the focused suite with tiered JIT disabled and the combined suite with a lower process-local logical CPU count. The committed code and validation safeguards were unchanged by those retries.

Official-client rendering and playthrough remain pending. The verified multiplayer and gameplay results use the production server classes with local test sessions and a test persistence store. A freshly allocated world has its own phase state. A retained private world keeps its retired points and encounter actors through reentry and reconnect as long as the lease remains active.

The validation retained 117,218 bytes of compressed logs and JSON evidence under the worktree’s ignored task directory, plus 14,818,165 bytes of standard feature receipts. The local Windows Debug outputs occupy 93,141,637 bytes and the existing pinned legacy dependencies occupy 71,325,063 bytes. The task reused 480 verified navigation meshes and retired its owned scratch.
