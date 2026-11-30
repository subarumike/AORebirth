# Mission Phase 5 locked containers and traps

## Phase 5B follow-up

Phase 5B recovered additional retail client and packet evidence. It also added an exact operation marker to new version 2 trap snapshots so a surviving request can finish its own committed activation after a lost reply. The existing DAO persists the marker and the spent bit together. Fresh processes restore the spent state without replaying an effect missed before application. Legacy version 1 rows retain their original behavior.

The retail detection and disarm server rules and production selection remain unresolved. The single supported runtime variant remains the opt-in chest Smoke Bomb. The [Phase 5B report](MISSION_TRAP_RETAIL_RECOVERY_PHASE5B.md) records the new explosive effect evidence, restoration metrics and separate validation. The rest of this report records the Phase 5 baseline.

**Starting master** `9764c0811cee8d6543ab900caf3fa7f663cd8343`

**Earlier verified ordinary-door, chest-process and DAO input** `d4237b0d50dae0c84dcbdd0c9263aa2b6d0d4eca`

**Final tested source** `26ae4c23a25a5af56c384becec232d20a0abf1db` on `codex/mission-traps-locked-containers`

## Retail evidence and boundaries

| Rule | Confidence | Evidence and implementation boundary |
| --- | --- | --- |
| Some placed mission Treasure chests and Barrels can be locked | PROVEN | Exact retail chest identity joins and FullUpdate flags. The retained Treasure at 004128 ordinal 480 has the lock bit, and its ordinal 1867 republish clears only that bit in the stat array. The locked Barrel appears at 031432 ordinal 6225. |
| Retail lockpick result and container publication | PROVEN | Exact client request and reply, ActionIIR `0x73` on success or `0x65` on failure. The successful controls show ordinary contents after the action, and the failed control supplies no contents. The two-identity reply preserves the inventory-slot and chest targets. |
| Chest wire lock projection | PROVEN | Same-object before and after FullUpdates preserve the positioned prefix, appearance stats and neutral lock tail. The common stat array has no stat 299. The server-side threshold is not inserted into that array. |
| Lock eligibility, rates and mission QL formula | UNVERIFIED | A few locked examples, differing raw tails and calculated roll expectations cannot establish a selection rule or formula. The opt-in exact-QL table is a validation input only. The current policies have no new lock entries. |
| Attached TrapItem and action bytes | PROVEN | The recovered TrapItem FullUpdate parent binds the actual chest or door. The 48 retained updates cover 45 chest-parent and three door-parent packets. The chest's scaled lockable list holds authorization. The 13 retained positive Action 109 deliveries bind exact trap and actor identities. |
| Parentless Mine family | OBSERVED wire family, UNVERIFIED gameplay | Earlier recovery decoded 173 parentless Mine updates. This phase leaves mine placement, collision callbacks, proximity and activation outside the runtime. |
| Parent-open Smoke Bomb | PROVEN for captured controls | An accepted ordinary chest open publishes contents and a reply before the captured CastNano, Action 109 and nano updates. The original resource program establishes the passive negative AMS effect. This implementation validates that program and uses the existing environmental buff path. |
| Trap subtype or endpoint selection | UNVERIFIED | The original bound resource endpoints and some casts are known. No verified server rule selects low or high from QL or distinguishes candidates by frequency. |
| Physical placement | INFERRED, explicit authored model | An attached trap uses the exact frozen eligible parent placement. Current scene geometry and parent-first visibility are reused. No loose traps, collision-generated mines, doorway volumes or replacement placements are inferred from the captures. |
| Detection | OBSERVED client inputs, UNVERIFIED server rule | Native notification handling and Perception/TrapDifficulty inputs are known. Evidence does not establish server scheduling, threshold, range or the transition from detection to reveal. |
| Disarming | OBSERVED resources, UNVERIFIED interaction | Original Disarm Trap skill and tool resources, action distinctions and enabled-state semantics are retained in research. No verified successful and failed original tool-use sequence establishes engine eligibility, consumption, damage or durable state. |
| Trigger durability | INFERRED, explicit authored model | The captured trigger message alone does not establish universal one-shot policy. The scoped test contract verifies an exact sealed attachment and a monotonic claim before the transient effect. No generated production attachment is enabled. |

The retained detector resources include Perception 136, TrapDifficulty 289 and the client notification action 190. The disarm resources establish Disarm Trap 135 and tool template 95576. The verified resources and packet readers do not establish server detection cadence, skill-check equations, success and failure sequences, or tool consumption. Detection and disarming were withheld.

The supported trap effect is the captured parent-open Smoke Bomb passive AMS reduction. The original low and high endpoints and their nano programs were resolved from authoritative item data. Mine behavior, variants without verified effect dispatch, original neutral identity generation and universal one-shot behavior remain unverified. No production trap selection or lock probabilities were added.

## Implementation

- `IMissionContainerInteractionModule` updates the exact sealed chest snapshot through `IMissionDao.Execute`, the existing character-quest transaction and versioned mission flags. It validates the owner, quest, assignment, dungeon, frozen acceptance and exact container ordinal and metadata. Old snapshots without optional interaction state keep their existing behavior. The move and allocation of inventory, loot rows and original placement are unchanged.
- An opt-in configured lock blocks Use. A successful pick commits the flag before ack, `0x73` state update and ordinary contents. The failed pick emits `0x65` without granting contents. A definitive rollback leaves the live lock unchanged. An uncertain result rereads the same owned transaction state and reconciles without another success or duplicate grant. Phase 4 doors retain their existing behavior.
- `IMissionDungeonTrapModule` validates explicitly authored resource and wire inputs, freezes the attachment in the existing sealed chest row, and projects it after its exact parent. One explicit chest ordinal owns the authored attachment. The generator does not copy a neutral binding across chests. The actual ordinary Use path queues the verified passive effect after contents and acknowledgement. The durable claim precedes dispatch through the existing nano service. An uncertain claim emits no effect. A crash between consumption and delivery can omit the transient effect. Retries cannot duplicate it.
- The optional GameData policies change no existing release. The 47 archived files, original geometry and current zero Phase 4 door-lock probability remain intact. No schema, migration, private content commit, extra generator, runtime loot system or movement database path was introduced.

## Validation

| Scope | Verified result |
| --- | --- |
| Focused mission-lock and trap cases | 16 passed. Includes exact captured packet roundtrips, original resource validation, live generated-world CAS, failure and uncertainty, multiple players, empty or already-looted containers and reload. |
| Separate test hosts | One capture and one replay passed for picked chests, and one capture and one replay passed for a spent chest-attached trap. The restored states survived a change in the active retained GameData revision. The same container identities and item rows were verified. |
| Existing missions and doors | 319 passed, including all five objective lifecycles, V2/V3 reconstruction, NPC state, loot rules and Phase 4 door durability. The 78 deterministic responses matched `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`. |
| Ordinary door and packet regressions | 33 passed, including connected replay and contact behavior. |
| Disposable MySQL | 135 mission checks and 63 chest checks passed, including simultaneous write contention, stale version, rollback and commit acknowledgement loss. |
| Architecture | 37/37 mutation groups passed, with 0 new and 216 inherited findings. |

The ordinary unlocked-chest fixture was run separately because this change touches chest and dispatch source. It reproduced the prior assertion at byte 16, expected 21 and actual 20. The ordinary grant serializers and the fixture are unchanged. The broad suite excludes that single inherited assertion.

The final source reran the focused interactions, mission regressions, architecture checks and new trap process pair. The final explicit attachment selection changes only opt-in trap generation and its tests. The earlier ordinary-door, locked-chest process and disposable DAO checks bind the same packet, lock, sealed storage and GameData inputs.

## Performance

The in-memory successful-pick sample took 18.813 ms and allocated 85,712 bytes on the test thread. It performed one DAO transaction and one sealed-state write. Three generated-world rebuild samples measured 82.60–98.46 ms wall time, 31.25–93.75 ms process CPU time and 63,423,664–68,430,120 thread bytes. Movement, visibility and proximity retain zero database access. These fixture measurements are limited to the tested layouts and process environment.

The two-floor trap fixture measured 2028.29 ms wall, 2187.50 ms process CPU, and 399,635,312 allocated thread bytes for the first world. Reconstruction in the independent host measured 2680.49 ms wall, 2953.12 ms process CPU and 448,697,144 allocated thread bytes. The trap open and durable effect took 63.27 ms wall, 46.88 ms process CPU and 1,312 allocated bytes on the waiting test thread. It used one DAO transaction and zero character reads.

## Status

| Required status | Result |
| --- | --- |
| MISSION_CONTAINER_MODULE | PASS |
| LOCKED_CHEST_MECHANICS | PASS for the explicit opt-in contract |
| LOCKED_CHEST_PERSISTENCE | PASS |
| TRAP_MODULE | PARTIAL |
| TRAP_PLACEMENT | PARTIAL, proven parent attachment only |
| TRAP_DETECTION | FAIL, original server mechanic unverified |
| TRAP_DISARMING | FAIL, original server mechanic unverified |
| TRAP_ACTIVATION | PARTIAL, captured passive Smoke Bomb path |
| TRAP_PERSISTENCE | PARTIAL, triggered state only |
| RETAIL_EVIDENCE_COVERAGE | PARTIAL |
| FIVE_MISSION_OBJECTIVES | PASS |
| CHEST_LOOT_PRESERVED | YES |
| DUNGEON_RECONSTRUCTION | PASS |
| EXISTING_DAO_PRESERVED | YES |
| DOA_ENFORCEMENT | PASS |
| NEW_REGRESSIONS | 0 |
| MASTER_INTEGRATION_READY | NO for the full Phase 5 scope |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

Production, master, private GameData and the original AO client were outside the implementation scope. The repository's [Runtime data architecture workflow](https://github.com/subarumike/AORebirth/actions/workflows/runtime-data-architecture.yml) records hosted checks for the published feature branch.

The review worktree retains approximately 19.9 MiB of private phase-validation evidence.
