# Mission Phase 5B retail trap recovery

**Starting master** `9764c0811cee8d6543ab900caf3fa7f663cd8343`

**Starting feature** `77a783bc246075ba622758243af2c7afbf6adb7c`

**Ending source under validation** `6a2659205273bf6ae32a7974ee9320fda960476c` on `codex/mission-traps-locked-containers`

## Results

Phase 5B recovers more of the retail client protocol and the explosive trap effect. The available evidence still leaves the retail server rules for detection, disarming and production selection undetermined. The runtime change fixes an activation recovery defect in the existing opt-in Smoke Bomb path and retains the existing DAO and chest seal.

## Retail evidence

Recovery reviewed the retained Recovery 001–003 Ghidra exports, the Phase 5 packet fixtures, the October 27–28 Gameplay Recorder corpus and the older AOTools corpus. A structural scan covered 25 October recordings (261,606 rows) and 126 historical recordings (390,660 rows). The historical folders include repeat or non-mission recordings. Counts represent recorded deliveries.

Raw reconstruction used the N3 message key and typed payload fields, with exact full trap, parent and actor identities within a capture. Affected players and pets were identified through same-capture, same-playfield memory records. Relevant retained evidence is indexed under `trap_interaction_mechanics.json`, `trap_mine_event_dispatch.json`, `captured_lock_disarm_sequences.json`, `disarm_tool_native_path.json`, `trap_state_lifecycle.json`, `trap-packets.decoded.json` and `historical-trap-fixtures.json`. Item and nano conclusions use the retained export checked against the canonical `items.dat` input. The raw recordings and export stay private.

| Area | Confidence and evidence | Missing retail contract |
| --- | --- | --- |
| Detection classifier | **PROVEN client path.** `Gamecode+0x99716` reads enabled state at `+0x1E4`, Perception `136` and TrapDifficulty `289` and remembers success through virtual `+0x10C`. | Server cadence, automatic versus player-initiated checks, distance and visibility, skill equation, mission QL, individual versus shared state, and reconnect behavior. |
| Detection messages | **PROVEN client path.** CharacterAction `190` resolves the second identity as a SimpleItem and emits detection feedback plus effect `11507` (`+0x72959`, `+0x5D61F`, `+0x5EC2C`). ActionIIR `112` is a separate reveal/presentation helper (`+0x99536`, `+0x996C1`). | Exact server send order, eligibility and recipient scope. Neither corpus contained either delivery. |
| Disarm input | **PROVEN client path.** RDB tool `95576` is QL 1, type `51005`, with DisarmTraps capability `0x80000`. The authored tool has BreakingEntry `165=10`, ItemDelay `294=10` and no requirements or event programs. GenericCmd `5` forwards its held-source and supplied target identities. Disarm Trap is skill `135`. | The tool values establish neither a character threshold nor a server cadence. Target eligibility, detection prerequisite, success/failure tests and tool consumption remain unverified. |
| Disarm result | **PROVEN client path.** ActionIIR `108` changes the attached parent association, with a distinct Mine flag path. The separate empty-tail `TrapDisarmed` key `0x2A253F5F` clears enabled via virtual `+0x104(0)` (`+0xA270A`, `+0xA272B`). | Neither corpus contained `108`, `TrapDisarmed`, a GenericCmd `5` joined to the exact trap as target, or a decoded inventory row for template `95576`. Eight of nine parent-target tool candidates were exact lockpicks. The remaining case has no held-tool identity bridge. Sequence, failed activation, consumption and durable disarming remain unverified. |
| Attached and parentless objects | **OBSERVED.** October contains 48 attached TrapItem frame deliveries (45 chest and three door), representing 13 distinct trap identities by capture, and 173 Mine frames for 40 distinct capture/identity pairs. The historical corpus includes 137 attached and 59 Mine frames. The two full scans found 13 October and 20 historical ActionIIR `109` deliveries with exact trap identity joins. | Counts contain republished objects and repeated observers. They establish neither generation rates nor server activation or persistence rules for loose mines. |

### Lock and trap selection

The October scan joined 1,749 positioned parentless chest frames to same-session and same-playfield object memory, covering 246 distinct objects across 14 sessions. Forty-seven were locked when first observed. The locked/unlocked split for the observed original templates was 15/23 for Treasure `162447`, 18/23 for Treasure `162448`, and 14/40 for Barrel `23163`. A first observation can occur after an interaction. The cohort establishes eligible examples, while original rates, exclusions, QL formulas and slider effects remain unverified. None of those positioned frames serialize stats `289` or `299`. Ten retained October mission-roll telemetry rows omit server mission QL.

Attached traps expose exact parent and resource endpoint references. All 48 October TrapItem updates omit serialized TrapDifficulty `289`, even though canonical item resources record endpoint values such as `20/800` for multiple families. This supports the resource definition and its placement, with live interpolation and skill use still unverified. No evidence binds selection to the mission sliders or establishes a complete pool or its weights. Chest and door observations remain separate. The opt-in runtime keeps the Phase 5 authored attachment slot. The four retained archive revisions and current GameData keep the approved zero Phase 4 door-lock chance.

### Supported and observed variants

- **PROVEN, supported Chest Smoke Bomb.** The existing authored attachment exercises the passive AMS reduction from Shroud of Darkness `83957` (low endpoint `152936`, -88 for 14 s). Cornea Attack `83955` (high endpoint `152937`, -118 for 16 s) resolves as an explicitly authored passive effect. Its exact captured high-endpoint cast is door-parented, while the captured chest controls use the low endpoint. The original resource also has a TauntNPC instruction whose server behavior remains unverified. Three additional October casts pass exact source, actor and target joins. At `063020` ordinals `4006–4010`, `072707` ordinals `27366–27369`, and `081003` ordinals `3920–3923`, the sequence is CastNano, Action `109`, then victim CharacterAction `107` and `98`. The last case has a matching ordinary open at ordinal `3901`. Two observer-perspective cases follow exact lockpick and unlock messages and cannot resolve a hidden opener interaction. There is no new lockpick-to-trap or door trigger policy.
- **PROVEN observed effect, runtime withheld.** Charged Plastic Explosives `95548/95546` supply RDB AreaHit, target Hit and GfxEffect `43232`. AreaHit's radius operand is `10`, health stat is `27` and damage type is `93`. The exact six trigger locators are `085814:4033`, `034909:7241`, and `072707:1167,17164,21917,24108`. Twenty-seven immediately preceding health-damage deliveries use the same trap identity as source. They include 11 hits to triggering players, four to other players and 12 to pets. Five of six triggering players appear twice, first at an area-scale magnitude and again at a smaller direct-hit magnitude. One full sequence joins the outgoing open, contents and ack at `034909:7225,7228,7229` to damage at `7238–7240` and action `109` at `7241`. RDB low/high AreaHit ranges are `-13..-20` and `-1500..-2000`. Direct Hit ranges are `-10..-12` and `-300..-500`. Observed values are consistent with endpoint interpolation. They do not establish rounding, mitigation, the full target predicate or blast origin. The existing character-caster area damage path substitutes a player caster, applies attackability/PvP rules, and cannot preserve the observed environmental source and recipient semantics. There is also no supported atomic multi-recipient outcome for this trap.
- **OBSERVED resources only.** Frozen Rat `152935/152934`, Cache of Fleas `212959/212960` and Lair of Lizards `212966/212967` contain spawn instructions. Their exact spawned NPC outcomes, counts and persistence have no complete authoritative interaction join in the retained controls. Parentless Mines have authored hit and nano families. Their placement and activation rules remain unverified.

## Implementation and recovery

- `MissionContainerInteractionModule` uses `IMissionDao.Execute`, `ICharacterQuestCompletionTransaction.ReadCharacterQuest`, and the existing versioned `GetFlag`/`SaveFlag` transition. It still verifies owner, quest, assignment, expiry, frozen layout, chest ordinal and complete immutable snapshot.
- Newly authored opt-in snapshots use trap version 2. A fixed-width empty GUID slot in an armed row reserves the existing flag capacity. The durable claim replaces that slot with the attempt's GUID and sets the spent bit in one versioned write. Both fields are excluded from the immutable comparison only after the saved version and state are validated. Legacy version 1 snapshots preserve their prior shape and fail-closed uncertainty behavior.
- The same live invocation can deliver its effect after a lost acknowledgement when authoritative readback proves its own GUID won. A different stored GUID means another invocation won. An armed row means the write did not commit, and a failed read gives no permission to publish. No retry does a second successful state write. The existing contents and Use reply still precede the trap cast, Action `109` and passive effect publications. No shared packet serializer or generic item-use route changed.
- A real process death after the durable write and before application can still lose the transient effect. Active nanos use the ordinary asynchronous character persistence path after application. That separate path is neither atomic with the mission flag nor a record of the exact trap source. Fresh reconstruction uses the durable spent bit and never dispatches an arbitrary nano or replays client presentation. The failure-boundary test injects a lost commit reply and unavailable readback before application, then verifies a replay in an independent host. It does not forcibly terminate a production or test process.

No new GameData or approval package was required. The existing 47 dungeon assets, production lock/attachment policy, chest loot rules, DAO schema, original geometry and persistent doors remain unchanged. The mission module owns the recovery path and uses the existing DAO. Detection, proximity and visibility execute no new database operations.

## Validation

| Scope | Exact run result |
| --- | --- |
| Focused locks and traps | 19 passed. Covers confirmed lost acknowledgement through the actual generated chest, a rollback without a winning receipt, a different receipt winning, duplicate suppression, authored content validation, packet order and snapshot compatibility. |
| Independent test hosts | 2 capture and 2 replay passed for ordinary spent and committed-before-effect trap states. 1 chest-lock capture and 1 chest-lock replay passed. The restored layout and item rows match the committed snapshots across GameData revisions. |
| Existing missions | 319 passed, including all five objective lifecycles, acceptance, keys, Phase 4 door persistence, chest contents and RK exclusions, durable NPC kills, V2/V3 reconstruction, completion and cleanup. All 78 deterministic responses matched `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`. |
| Disposable MySQL | 135 mission checks and 71 chest checks passed. The new storage probes distinguish commit-before and commit-after outcomes and verify that the operation identifier and spent flag change together without altering loot or accepting a second writer. |
| DOA | 37/37 mutation groups passed, 0 new findings and 216 inherited findings. The additional checks cover hardcoded detection/disarm calculations and the typed versioned trigger marker. |

The inherited ordinary unlocked-chest packet assertion remains at byte 16, expected `21`, actual `20`, per Phase 5 validation. The unlocked-chest dispatch, grant serializers and its fixture are byte-identical to the Phase 5 input. The mission suite retains the single known exclusion. The test receipts are feature validation, separate from product and original-client acceptance.

### Performance on the retained two-floor dungeon

| Fixture stage | Wall ms | Process CPU ms | Allocated bytes on measuring thread | Interaction DAO operations |
| --- | ---: | ---: | ---: | ---: |
| Initial world | 2118.88 | 2453.12 | 399,683,056 | Included in construction |
| Ordinary open and effect | 81.27 | 46.88 | 1,248 | One claim, zero character reads |
| Lost reply with unavailable readback | 39.68 | 15.62 | 1,072 | One claim, one readback, zero character reads |
| Fresh reconstruction of spent state | 2027.53 | 2218.75 | 448,658,776 | One initialization transaction, two character reads |
| Fresh reconstruction after unpublished effect | 1373.06 | 1843.75 | 405,802,888 | One initialization transaction, two character reads |

These are gross fixture costs. Opening includes the existing inventory and packet work. The thread allocation column measures the test's waiting thread where stages run on the world thread. Detection and disarm have no enabled evaluation paths to benchmark.

## Remaining evidence and integration readiness

To enable detection, the missing bridge is an original pre-detect/detect/reveal attempt with known actor Perception, trap difficulty, distance and visibility context, plus separate observers and a reconnect. To enable disarming, completed original recordings must bind the owned `95576` item to the actual held slot, exact request/target, success and failure replies, the enabled-state change, tool after-state and reopen/reconnect. Generation needs original authoritative selection logic or a denominator-qualified dataset with QL, sliders and stable pre-interaction visibility. A damage trap also needs the original recipient and damage rules and a supported transaction or a documented transient-only effect delivery guarantee.

| Required result | Status |
| --- | --- |
| RETAIL_DETECTION_RULES | PARTIAL |
| TRAP_DETECTION | BLOCKED |
| RETAIL_DISARM_RULES | PARTIAL |
| TRAP_DISARMING | BLOCKED |
| CHEST_LOCK_SELECTION | PARTIAL |
| TRAP_SELECTION | PARTIAL |
| SUPPORTED_TRAP_VARIANTS | 1 |
| TRAP_ACTIVATION | PARTIAL |
| TRAP_CRASH_RECOVERY | PARTIAL |
| CHEST_LOCK_PERSISTENCE | PASS |
| TRAP_PERSISTENCE | PARTIAL |
| FIVE_MISSION_OBJECTIVES | PASS |
| EXISTING_DAO_PRESERVED | YES |
| GAMEDATA_AUTHORITY | PASS |
| DOA_ENFORCEMENT | PASS |
| NEW_REGRESSIONS | 0 |
| MASTER_INTEGRATION_READY | NO |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

Full retail Phase 5 remains short of master integration. Publication is limited to the existing feature branch. The [Runtime data architecture workflow](https://github.com/subarumike/AORebirth/actions/workflows/runtime-data-architecture.yml) records hosted checks for the resulting branch head.
