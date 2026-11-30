# Mission Phase 5 retail completion

**Starting master** `9764c0811cee8d6543ab900caf3fa7f663cd8343`

**Starting feature** `067b1f1c6014d197bca07876125d5739b0adb682`

**Validated source** `396cfbe4205fc54e08543f7287a1830617d66a50` on `codex/mission-traps-locked-containers`

Phase 5C recovers native detection and disarm checks, joins retained retail trap observations to accepted mission quality, and verifies new NPC spawn outcomes. The runtime change preserves an already completed authoritative read when its read-only commit reply is lost. Original server checks, production selection and recovery for unimplemented variants still need evidence. [Phase 5](MISSION_TRAPS_LOCKED_CONTAINERS_PHASE5.md) · [Phase 5B](MISSION_TRAP_RETAIL_RECOVERY_PHASE5B.md)

## Reproducible evidence collection

The existing mission capture analyzer now accepts `recover_chest_loot.py --mode trap-evidence --captures <completed-recordings> --work <private-output> --native <retained-mechanics.json>`. It writes `trap-evidence.json` with whole-file SHA-256 fingerprints, source records, full identities, frame direction, time and observed world. Repeat `--native` to attach recovered JSON mechanics or transition exports. The source captures are read-only. Keep the output outside the capture root and outside public Git because it contains retained observation metadata.

The analyzer validates network frame lengths and recovered payload structures. It retains genuine outgoing zero-length GenericCmd recorder headers as a distinct case. It correlates parent state, lock results, tool candidates, detection and reveal when visible, exact ActionIIR triggers, health damage and nano duration. It drops duplicate records with the same scope, direction, recorded sequence/time and packet bytes. The object history collapses identical state republishes. Independent observers without a shared event identifier remain separate evidence records. The two-second matching window filters candidate precursor and follow-up packets in the analyzer. It establishes no gameplay timing.

World joins require a full identity and exact playfield. An early spawn captured before the recorder learns its context can contribute its wire playfield. An ambiguous reused identity remains unjoined. Observed actor and victim positions and categories come from the nearest same-context memory sample, with its offset recorded. Mission context joins a `CreateQuest` target to one exact offer, matches the accepted journal signature and verifies the dungeon model identity and dynamic playfield. A world observation without that model can join only within an observed matching dungeon interval. The tool keeps unsupported raw frames and missing evidence explicit. Its input includes native claims as evidence, never as runtime policy.

| Retained corpus | Sessions | Packet rows | Attached TrapItem | Mine | Joined trap triggers | Accepted offers |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| October 27–28 mission recorder | 25 | 261,606 | 48 | 173 | 13 | 3 |
| Historical AOTools recordings | 126 | 390,660 | 137 | 59 | 20 | 29 |
| November 5 dyna control | 10 | 100,944 | 0 | 0 | 0 | 0 |

Across 753,210 rows, the retained inputs contain zero malformed selected frames, one row without raw bytes, 33 exact trigger joins and no direct disarm tool result chain. The November folder naming alone did not identify a mission. It contained parented containers, no mission-roll or journal observations and no trap packets. The monthly totals count recorded packet deliveries. The lock analysis below deduplicates objects separately.

## Detection and disarming

**PROVEN client behavior.** `Gamecode+0x99716` checks enabled at `+0x1E4`, accepts the remembered `+0x1E5` state, reads actor Perception `136` and trap difficulty `289`, and accepts a signed helper result greater than zero before calling `+0x10C`. The disarm classifier `+0x997AD` reads actor skill `135` and trap difficulty `289` and uses the same `+0x2D26C` helper and positive-result test. The disarm body contains no tool, distance, enabled or detected eligibility check. [Original disassembly, detector and disarm bodies](../../tools-temp/gamecode-disasm.txt#L209705)

**PROVEN helper structure.** The shared routine special-cases zero/zero, combines skill difference plus 75 with an indirect import at `0x10154AE0`, and returns one of `-2`, `-1`, `0`, `1`, `2`. Other uses of that import are consistent with a random source. Retained exports lack the numerical data constants, resolved import and vtable entries needed to identify the exact random distribution or callers. The listings contain no direct inbound calls to either classifier. Matching a virtual slot on an unresolved receiver establishes no caller. [Original disassembly, shared helper](../../tools-temp/gamecode-disasm.txt#L61073)

**PROVEN protocol, missing server promotion.** CharacterAction `190` uses the second identity for player feedback. ActionIIR `112` is a separate reveal helper. The held-source client route carries GenericCmd `5`; tool `95576` is a typed DisarmTraps resource whose authored BreakingEntry and ItemDelay values do not establish a server threshold. ActionIIR `108` changes association, and `TrapDisarmed` `0x2A253F5F` clears enabled through a separate reader. Retained native Recovery 001–003 exports and raw captures were checked across these paths. No capture binds an owned `95576` slot to a successful or failed exact trap disarm, notification/reveal chain, tool after-state or reconnect. Production detection and disarming stay disabled.

## Lock and trap selection

**PROVEN observed quality.** Raw offer data recovers 32 unique selected offers and accepted journal echoes, with 30 exact dungeon model matches. The matching journal preserves different offer and active quest identities and includes the accepted key. The observed offer qualities are QL 2 (22), QL 3 (1), QL 25 (3) and QL 220 (6). All six secondary sliders were zero. Difficulty detent 6 accounts for 31 samples, with one detent-11 QL 3 sample. The older telemetry still has no server mission QL. The wire join supplies the missing qualities for this cohort.

| Raw offer QL | Distinct positioned chest observations | Locked on first retained observation |
| ---: | ---: | ---: |
| 2 | 156 | 11 |
| 3 | 5 | 1 |
| 25 | 42 | 9 |
| 220 | 77 | 22 |

Each object is counted once per capture, accepted quest, typed dungeon and full identity, using the exact observed model/playfield bridge. The 43 locked objects use Treasure templates `162447` and `162448`, and Barrel `23163`. In 18 of 20 matched attached traps, stat `701` equals wire mission quality. The other two attach high-endpoint Explosives `95546` at stat `701=200` in QL 220 missions, with both ACG endpoints `95546`. Those observed caps establish examples. They cannot establish the general data-selection or interpolation rule. Position/availability before observation is censored, so visible unlocked and locked counts supply no production probability. No matched records expose serialized lock difficulty `299` or trap difficulty `289`. Four distinct quality values and a fixed secondary-slider vector cannot resolve the requested rules.

## Activation and effect evidence

- **Smoke Bomb, supported passive effect.** Automated correlation joins 11 exact cast/source/actor/duration deliveries across the recorded corpora. The existing chest-attached path continues to use the validated passive AMS program from the original RDB. The high endpoint remains an explicit authored resource, with other activation contexts and TauntNPC behavior unresolved.
- **Charged Plastic Explosives, observed damage.** The same six exact triggers reproduce 27 damage packets from the trap source, including 11 to the opener, four to other players and 12 to pets. Canonical `95548/95546` contains a radius operand of 10, area and direct health damage and type 93. The nearest valid position samples put all positive recipients within 10 units of both the parent and opener. Those controls cannot discriminate blast origin or the target predicate. Current character-caster damage uses caster-dependent attackability, shields and death ownership. Reusing it would misattribute the source or change eligibility. No exact environmental health or multi-recipient transaction contract has been established for this variant.
- **NPC traps, observed results.** The additional offline SCFU, SystemText, RDB and memory joins identify ten distinct outcomes after deduplicating by playfield, trap, actor and spawned identity. Four Frozen Rat outcomes spawned Frightened Rollerrat (`FRRO`, MonsterData `17687`), one Cache of Fleas outcome spawned Garbage Flea (`GRFL`), and five Lair of Lizards outcomes spawned Salamander (`GRSM`). Eight have exact actor-addressed authored feedback. All four Rat spawns match the actor's last received position at the wire bit level. Flea and Lizard resources also have Adventuring `137`-conditioned spawn instructions. Observed counts and thresholds remain insufficient to reproduce those branches. Current ephemeral SpawnMonster2 does not own a durable trap-spawn outcome. The supported deterministic dungeon NPC lifecycle requires an authoritative placement, level and persistence binding before use here.
- **Parentless Mines, wire and resource evidence only.** The corpora contain 232 Mine deliveries and no exact Mine trigger identity joined to ActionIIR `109`. The retained InstalledRun body checks AttackCount and several client-state conditions. The malfunction path and flag states remain separate. Server range, initial placement, trigger cadence, respawn and effect dispatch cannot be recovered from these observations.

Frozen Rat anchors include October `034909:6863–6865` (spawn, `A Rollerrat wakes up!`, trigger) and `072707:2923–2925` (actor movement, spawn, trigger). The distinct Flea sequence is historical `033010:5479–5482`. The Lair sequences include `004128:1132–1134`, `060635:1991–1993`, `215642:10128–10130` and `002607:3434–3436`. Two November observer captures in playfield `2154615` resolve to the same Lair outcome. No variants were enabled from these observations.

## Durable state and crash boundaries

`MissionContainerInteractionModule` keeps the existing exact assignment, sealed chest row and version 2 operation identity. On an uncertain activation, the existing owner-locked `IMissionDao.Execute` read validates the quest, frozen assignment, chest and exact winning operation. If that read completes and only its own transaction completion reply is lost, the surviving invocation may use the confirmed operation. The read makes no writes. Another operation, a failed query, an armed row or incomplete validation confers no delivery rights. The existing chest lock path retains its previous reconciliation behavior.

| Boundary | Verified behavior |
| --- | --- |
| Before durable claim | Competing or rolled-back writes cannot deliver the effect. The existing sealed row and loot are authoritative. |
| Claim committed, reply lost | The same request can use an exact successful read, including when the completed read's own commit reply is lost. No second claim write or duplicate publication occurs. |
| Claim committed, read fails before effect | Publish no effect. An independent host reconstructs the spent trap and original contents after the injected failure. |
| Effect applied, character persistence pending | Application queues the ordinary active-nano write separately. The process fixture verifies the dirty NCU snapshot and no synchronous character mutation. A crash can lose the unflushed transient effect. Reconstruction does not replay it. |
| Concurrent opener or restart | The existing sealed version and attempt identity admit at most one delivery. Other players retain ordinary chest interaction. The already spent trap has no replayable effect. |

The failure-boundary fixture is an injected fault followed by process-separated reconstruction. It provides evidence at the stated cut, distinct from physically terminating a test host. No exact-once presentation, damage, NPC spawn or character-wide nano persistence guarantee follows from the mission flag. All 47 original dungeon assets, existing DAO/schema, production GameData, accepted missions, loot and Phase 4 door behavior were preserved.

## Validation at the exact source

| Check | Result |
| --- | --- |
| Offline analyzer tests | 13 passed. Covers exact frame extent, captured request-size exception, duplicate delivery handling, uncertain location, and exact actor, world and accepted-assignment joins. |
| Focused locks and traps | 20 passed, including successful effect after both acknowledgements are lost, rollback, a differently identified winning claim, unchanged packet order and multiplayer behavior. |
| Fresh host replay | 2 trap captures / 2 trap replays and 1 unlocked-chest capture / 1 replay passed. Confirmed identical identities, original loot and spent projection after reconstruction with a different active GameData revision. |
| Existing missions | 319 passed. All five full objective lifecycles and 78 deterministic responses verified, with wire digest `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`. Covers mission acceptance, keys, original geometry and V2/V3, NPC kill persistence, RK loot and Phase 4 doors. |
| Disposable MySQL | 135 mission checks and 71 chest checks passed, including rollback, competing writes and durable marker/flag atomicity. |
| DOA | 37/37 mutation groups passed, 0 new findings, 216 inherited findings. |

The inherited ordinary unlocked-chest assertion remains byte 16 expected `21` versus actual `20`. Its fixture, unlocked-chest path and packet serialization are unchanged from the version that reproduced it in Phase 5. This run reuses the established single exclusion. Detection, disarm, Explosives, NPC traps and Mines could not be validated as retail gameplay. Offline fixtures and positive observations alone do not constitute runtime implementation.

## Exact additional evidence to unblock

| Open rule | Original-client recording or offline artifact needed |
| --- | --- |
| Detection timing, eligibility and visibility | Mike starts bidirectional capture before entering a fresh accepted mission, then records an untouched trap while idle far away, approaching at measured distances, stationary in view and behind an obstruction. Mark any deliberate search or interaction separately. Preserve effective Perception, exact trap difficulty only when actually read, both observers' identities/positions and timestamps, full updates, Action 190 second identity, reveal 112, first visibility and a reconnect in the same mission. Matched low/high perception controls isolate the client presentation path from the server check. Read-only PE IAT and data exports plus typed vtable callers would resolve the remaining native helper questions. |
| Disarm success, failure and persistence | Capture before/after ownership from the original inventory and held slot for `95576`, the outgoing GenericCmd5 source/target, precise success or failure replies, any 108/109 or TrapDisarmed, full update/tail and tool after-state. Include discovered and undiscovered controls, wrong tool or distance, known effective Disarm Trap, two simultaneous players, repeated use and re-entry/reconnect on the same assigned trap. An interrupted failure or no effect must be observed explicitly. |
| Lock and trap selection | Capture roll/offer/accept/journal/model/key before entry, then the first pre-interaction state in each room and floor, with original chest/template/endpoint/difficulty fields where actually exposed. Repeat new assigned dungeons at controlled QL boundaries and change one slider at a time while holding terminal, type and style fixed. Record censored rooms and unrevealed objects. Exact overall probabilities still require an authoritative eligible-object denominator or original generator code. |
| Explosive damage | Keep the opener stationary at known use range. Place bystanders and pets inside only one of the two candidate 10-unit circles, including outside-range and obstructed controls. Capture synchronized opener, parent and recipient positions, negatives, exact trap-source damage, shield/reflect/absorbs and AC, pre/post health, endpoint and action sequence. Repeat at fixed and boundary QLs before deriving mitigation or interpolation. |
| NPC spawn variants | Capture each trap with known opener Adventuring, position, QL and probability controls, then all new SCFUs and feedback, exact template/hash and level/coordinates. Record kill, reopen/re-entry, reconnect to the same dungeon, and lifetime/despawn/cleanup before expiration. Multiple observations must separate independent spawn outcomes from observers of one outcome. |
| Parentless Mine behavior | Start before first mine publication, preserve exact wire identity/tail and role, then record idle far/near, crossing, adjacent floors and obstruction, all targets/effect source/deltas, repeated triggering or exhaustion, malfunction and post-reconnect state. An unattributed nearby effect remains insufficient. |

Use completed raw packets, memory dynels, memory missions, roll telemetry and timestamped operator labels. Mike controls the original AO client. The observed evidence may unblock an individual protocol step even when it leaves the governing server formula unresolved.

| Required result | Status |
| --- | --- |
| RETAIL_TRAP_DETECTION | BLOCKED |
| RETAIL_TRAP_DISARMING | BLOCKED |
| CHEST_LOCK_SELECTION | PARTIAL |
| TRAP_SELECTION | PARTIAL |
| SMOKE_BOMB | PARTIAL |
| EXPLOSIVE_TRAPS | PARTIAL |
| NPC_SPAWNING_TRAPS | PARTIAL |
| PARENTLESS_MINES | BLOCKED |
| TRAP_PERSISTENCE | PARTIAL |
| CRASH_RECOVERY | PARTIAL |
| MULTIPLAYER | PASS |
| FIVE_MISSION_OBJECTIVES | PASS |
| DUNGEON_RECONSTRUCTION | PASS |
| DAO_PRESERVED | YES |
| DOA_ENFORCEMENT | PASS |
| NEW_REGRESSIONS | 0 |
| PHASE5_COMPLETION | PARTIAL |
| MASTER_INTEGRATION_READY | NO |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

Publication is limited to the existing feature branch. The [Runtime data architecture workflow](https://github.com/subarumike/AORebirth/actions/workflows/runtime-data-architecture.yml) records the hosted checks. No private GameData approval package is needed for the verified recovery and tooling changes.
