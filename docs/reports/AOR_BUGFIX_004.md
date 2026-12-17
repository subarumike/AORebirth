# AOR-BUGFIX-004 — Nano execution, client synchronization and zoning persistence

The public master base and deployed regression reference are both `6192bee8a6fac8cd7616fc0ef873e5bcb7a9b55b`. Source history was also checked at the prior production revision `70cc85dd8fb7d9fb97243d47b8ef88044375ce2a`. The older tree does not track the same public `GameData/items.dat` archive. Its source was used for the regression comparison. Coverage counts and gameplay fixtures use the deployed archive with SHA-256 `3d497d4d87b8ceb91d76356eb6fa024644a2a00a2e0e5dfa82345a508f3d1070`. Original AO evidence was read from `E:\AO stripdown` at `8ad87fab7`.

## Incoming hostile nanos and Crusade 6

**Proven cause.** An immediate application told the receiving client to open a cast on the effect recipient. `FinishNanoCasting` named the actual source. The recipient's server cast state was already unchanged. In the original 024 client trace, `CastNanoSpell` reaches Gamecode `+51c98` on the subject and opens a waiting entry. CharacterAction `0x6b` reaches `+4f542` on its own subject. The pending entry blocks nano readiness at `+1675d`. An NCU update follows the separate `0x62` route through `+517f3`. See `AO_GAMEPLAY_NANO_LIFECYCLE_024.md`, `AO_NETWORK_GAMEPLAY_026.md` and `AO_NANO_RUNTIME_053.md`. The subject mismatch originated in `0365ff9063401060901d34d41cd7a4a4ac567b98` and exists at both production references.

Immediate effects on player recipients now publish the existing start and finish messages against the same source. The effect target and recipient duration remain separate fields. For a foreign player effect initiated by a player, both presentation messages go to visible observers while the performer receives the effect result and duration without starting a new local cast. The normal timed path still publishes the performer's cast. A timed NPC start retains its original no-caster field and finishes on the NPC. The immediate mob and self cases retain the observed Impale and Dance of Fools presentation. Admission, legitimate server recharge and interruption continue through their existing code.

| Production path | Deployed reference | Corrected behavior in the fixture |
| --- | --- | --- |
| NPC Tired Limbs 99578, immediate effect | Landed in NCU and falsely opened the target's client cast | Opens and finishes on the NPC for both the recipient and a visible observer. The target still receives the original duration and has the same nano points, recharge and pending cast state. |
| NPC Tired Limbs 99578, ordinary timed cast | Correct owner and duration | NPC cast, cost, recharge and initial notification remain correct. |
| Player grants Tired Limbs 99578 to another player | The immediate notification could assign a cast to the target even though the grant starts no server casting state. | The target receives a paired presentation and the buff duration. The grantor receives the duration without its own synthetic cast or finish, leaving the grantor's pending cast and recharge unchanged. |
| Crusade 6 activates Insight, `JGTG` 252324 | Team casts 252325 and Insight 252319. The teammate could receive an unpaired start. | The performer retains the 110-second perk lock and the teammate receives both entries without becoming the cast subject. A bystander receives neither entry. |

The static item and nano scan covered all 131,807 definitions. Ten dispatched child producer opcodes have 18,916 rows across 11,753 owners, including eight zero operands. The 18,908 positive rows have 8,416 distinct IDs. There are 16,727 resolved rows referencing 6,631 distinct typed nanos, including 9,473 rows referencing 4,209 distinct hostile nanos. One positive reference is an item and 2,180 do not resolve in this catalog. Linked perk action IDs cover 1,935 candidate rows across 509 action hashes. Of those, 1,183 rows across 213 hashes reference hostile-flagged nanos. Perk rank item definitions contribute 39 candidate rows across nine owners, with no hostile children. These counts identify candidate callers. Actual runtime reach still depends on admission, the executed event, target, line, cooldown and combat state. The direct C# callers also include GM grants and setup application, Knubot rewards, item effects, PvP flags and combat procs. They share the same notification methods when they use the immediate path. Ordinary NPC and player cast completion stays on its existing path. The fixtures independently read the actor, target, mode, nano ID and release packet from serialized bytes.

## Shadowlands maps after zoning or reconnecting

**Proven cause.** The persisted nano and its temporary `SetFlag` grants restored. `FullCharacter` published the old base map words and a change confined to the bonus layer never scheduled an owner stat update. Both production references have that behavior. Base stat publication predates Task 005 and can be traced back to the current ZoneEngine implementation at `ea059dc58`. Task 005 changes nano-line predicates. Task 007 changes modifier ownership and hydration order. Task 008 changes resistance and positive periodic recovery. None introduced this publication omission.

The owner snapshot now sends the effective words for MapsC and MapsD, with base words still available to persistence. The normal dirty-stat path sends changes in those two words to the owner and leaves other stat traffic on the existing path. Rebuilding an identical grant emits no second update. The native map query gates use mode 2 on stat 585 or 586 at `+581ec` and `+5823c…+5827d`. The v26 FullCharacter stat vectors load through `+73dca` and `+74007…+7410b`. See `AO_MAP_UPGRADES_032.md` and `AO_NETWORK_ACTORS_026.md`. Both fields appear in all 236 original snapshots in that study. The study did not capture a live map-word stat delta. AORebirth uses the existing owner Stat message.

| Nano | MapsC mask | MapsD mask |
| --- | ---: | ---: |
| 223767 Overview of Nascence and Jobe | 180f807f | 0 |
| 227508 Overview of Elysium | e0001f80 | 1 |
| 227509 A Clear Sense of Scheol | 01800000 | 48006 |
| 227510 A Clear View of Adonis | 06000000 | 78 |
| 227511 A Clear View of Penumbra | 00700000 | 780 |
| 227512 Knowledge of Inferno | 6000 | 7800 |
| 227514 Knowledge of The End | 0 | 80000 |
| 268610 Insight into the Shadowlands | ffffffff | cffff |

The baseline failed all eight transfer and relog snapshot cases and the live owner-update case. The tests exercise active-nano snapshots, hydration and the owner packet builder for all eight, and actual `SpawnService` cross-instance arrival and retained reconnect for Overview of Elysium. An independent reader verifies the v26 FullCharacter wire values. Cast eligibility still checks expansion, level where authored and Cartographer rank. Cast refusal preserves nano and NCU. Cancellation and expiration clear the temporary contribution. The corpus has 150 SetFlag occurrences on these words, with 50 each from Cartographer ranks, the seven regional nanos and Insight into the Shadowlands. The two other gameplay writes are the permanent `Map - Coast of Peace` 256534 and `Map - Coast of Tranquility` 256535 Hit operands, which are preserved alongside and after a temporary nano. MapOptions uses its original field and rules.

## Fixer Shadowlands run-speed aura

**Proven cause.** Restoring an aura restarted the team-cast timer at the time of hydration plus one full interval. The teammate child retained its original deadline. A transfer after 590 seconds therefore moved a 600-second pulse to approximately 1190 seconds. Unrefreshed child state expired at 650 seconds. The holder has a separate flat +156 run-speed modifier on a strain order one higher than its own child. The resumed holder bonus hides the timing problem on the Fixer. The original timer reset predates deployment. The distinction is visible in `8cda754ba`, which preserved phase for recurring positive vital hits only. The task review found the same team-cast restore behavior in both production references.

| Anchor nano | Aura holder | Child | Recipient run speed and minimum level |
| --- | ---: | ---: | --- |
| 223127 Shadow Step | 272412 | 215717 | +250, level 40 |
| 215718 Shadow Trail | 272413 | 215719 | +400, level 90 |
| 223129 Path of Shadow | 272414 | 215720 | +640, level 155 |
| 223131 Touched With Shadow | 272415 | 215721 | +725, level 201 |
| 223125 Blessed By Shadow | 272416 | 215722 | +820, level 201 |

All five original descriptions specify a ten-minute refresh. Each four-hour holder has distinct immediate and repeated 53066 rows. The repeated row has count 24 and interval 60000 centiseconds. The child lasts 65000 centiseconds. The original source evidence at Gamecode `+165ac` proves the Team Cast classification. The elapsed-time scheduler at `+a5f4b` preserves the authored interval. The evidence does not establish an extra pulse as part of a zone transfer. See `AO_GAMEPLAY_TRIGGERS_024.md`, `AO_NANO_ACTIONS_053.md` and `AO_NANO_RUNTIME_053.md`.

Periodic team casts now retain their expiry-derived cadence and remaining count on restoration. Already elapsed attempts are skipped. Child deadlines on a pulse use that tick's execution time. The recipient lookup still runs against the current team or raid subgroup and current playfield visibility, under the existing child requirements and NCU/stacking rules. A teammate arriving after a pulse receives a child at the next eligible pulse. No extra cast is inserted at arrival. Existing eligible children keep their persistence behavior. The five timers use the same generic mechanism as 179 timed Team Cast rows across 146 nano parents. All 179 are recurring rows.

The three inherited team tests were already failing at the old reference. Visibility admission was added in `092e668d7`. The fixtures invited the teammates without registering them in the locality, so no teammate was eligible. The fixtures now perform the same registration as the other existing team cases. The related direct-child tests in `BuffRepairIntegrationTests` include inherited uninitialized playfield locks and delayed-effect expectations. Their failures do not isolate a team recipient defect.

The cross-instance exercises use `SpawnService.CompletePendingSpawn`, hydrate real aura and child templates, apply World team state via `TeamService`, and run the normal character nano tick. They check holder-first and teammate-first arrivals, a teammate that remains in a separate instance through the first pulse, the level boundary, a visible bystander, one child application and duration packet, cancellation, death and child expiry. The fixture does not run the World transport or a production database. Hydrated rows do not persist the previous caster identity. The first subsequent pulse records the actual caster on the refreshed child. Reconstruction uses the stored deadline and authored duration. Independently changing an aura deadline without preserving its original phase is outside the available persistence model.

## Validation

All tests and compilation used the isolated release checkout on `codex/aor-bugfix-004`. Runner logs and receipts below are private. The expanded regression filter reuses the deployed 1,097-test selection and adds the affected arrival and notification fixtures. It includes real GameData and the existing production C# handlers with controlled sessions, clocks, locality and persistence doubles.

| Check | Result |
| --- | --- |
| Original map fixture | 9 expected failures, including eight zero map snapshots and a missing dirty update. |
| Original hostile fixture | NPC immediate and Crusade 6 recipient queue checks failed. The timed NPC control already passed. |
| Aura with only the phase correction removed | 6 expected failures in the final recipient and arrival fixture. Restoring the single phase predicate returned all six cases to passing. |
| Targeted arrival and notification pass | 21 passed, including the serialized duration and cast subject checks and actual SpawnService map initialization. |
| Expanded regression | 1,080 passed, 37 failed, 11 skipped of 1,128. All 37 remaining failure names and signatures match the deployed baseline. The three corrected team fixtures passed. |
| Four Windows engine build | Chat, Login, World and Zone passed. The separate connected check started Login, World and Zone, verified readiness and stopped all three with exit code 0. Disposable schema and network cleanup passed. |
| Architecture, governance and catalog gate | PASS on implementation tree `f1278d5cb71aa6d4ea6ade4738510718f31f7708`. Architecture mutation checks 45/45, 206 inherited findings, zero introduced, both governance checks and 15 focused fixtures passed. The final report is the sole addition after that gate. |
| Git integrity | `git diff --check`, scoped status review and unchanged canonical GameData trees. |

The test command was `tools\windows_release_contract.cmd run-feature-validation -- dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter <selection>` with the installed .NET executable, checkout GameData and tiered compilation disabled. The individual subprocess limits were 680–1,250 seconds. `run-feature-validation` invoked the checkout's `NewZoneEngineBuild\build.cmd` for all four engines with a 1,320-second limit. `Tools\validate_local.cmd --base 6192bee8a6fac8cd7616fc0ef873e5bcb7a9b55b` runs the architecture and catalog gate on the committed checkout. Each operation used the existing storage preflight, monitored runner, bounded logs and process-tree cleanup.

Automated validation proves server behavior and the checked packet fields. AO client icon readiness, map rendering and multiplayer behavior on the live server remain unverified. The isolated checkout and compressed logs are retained with the local commit.

The build, connected lifecycle and expanded suite selected the deployed GameData manifest `265875887a29bcb5078b731321a5e4d6f9d0368d9b4e787f1cf64ac3138e1c20`. The existing isolated checkout was reused to preserve the original tree and avoid a second copy of the assets. Its logical size is about 12.3 GiB including GameData. All 170 unrelated entries remain on the original local checkout. The local branch holds the scoped changes and report.
