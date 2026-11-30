# Mission Phase 4 dungeon door persistence

**Starting master** `56ec68539316dbe9f0df7ba6e03d15ae7e545aa6`

**Validated implementation** `7c9b0f1a4d1e571f719db69650353bc7109d6052` on `codex/mission-dungeon-door-persistence`

**Hosted architecture** [Passed on the validated implementation](https://github.com/subarumike/AORebirth/actions/runs/46360832989)

[Changed source and tests](https://github.com/subarumike/AORebirth/compare/56ec68539316dbe9f0df7ba6e03d15ae7e545aa6...7c9b0f1a4d1e571f719db69650353bc7109d6052)

## Durable state

Generated dungeon doors previously used the accepted seed and layout to reproduce their initial locks. A successful player pick updated the live entity and its observers. Reconstruction had no saved unlock to apply.

`IMissionDungeonDoorModule` owns initial door construction, the accepted assignment's durable unlocks, and restoration. It creates the same `Door` entities from original room connections, templates and seeded state. The usual `Door`, `DoorOcclusion` and playfield simulation own Use, movement contact, collision and close-inhibit. Ordinary world doors retain their existing path.

| State | Behavior |
| --- | --- |
| Initial door and lock | Reconstructed using the accepted seed, retained door style and exact original placements. Client instance numbering and the exit sentinel remain unchanged. |
| Successful Break & Enter | Saves the unlocked bit. After a confirmed commit, the existing live action opens the door, invalidates line of sight and publishes the existing result to nearby observers. |
| Explicit Use and movement contact | The live door can open and close as before. These events perform zero DAO operations. No captured evidence establishes that their open state should survive reconstruction. |
| Reload and first spawn | The saved lock bits are applied before door registration, collision initialization and publication. A previously picked door can resume closed and unlocked. Missions without a snapshot use deterministic initial state. |

The version-1 snapshot is a single assignment-keyed `missionflags` row with a version, a SHA-256 binding and a bitmap of original locked placements that were unlocked. The binding covers owner, quest and assignment identity, dungeon playfield, frozen parameters including retained content identity, generated layout bytes and the ordered original door identities, room links, transforms and initial template/state. A mismatched or malformed snapshot fails restoration before admission. V2/V3 reconstruction remains covered. Historical V1 resource limits remain those of the current runtime.

## DAO and concurrency

The module uses `IMissionDao.Execute`, `ICharacterQuestCompletionTransaction.ReadCharacterQuest` and the existing transactional `GetFlag` and `SaveFlag` contract. The DAO verifies the owner, assignment, active state and expiry under the owner lock and retains optimistic flag versions. The key is reused for duplicate attempts. The playfield serializes publication around the same live door. A peer that already committed the same lock receives no second success action.

A failed write leaves the live door untouched. After a lost commit acknowledgement the module uses an authoritative read before permitting another durable mutation. It can publish the reconciled status to observers without reissuing a successful pick. The existing abandonment, expiry and completion rules end eligibility, and the existing generated-quest purge removes the exact owning assignment flag in its normal transaction. No table, schema, DAO implementation or transaction manager was added.

## Validation

| Scope | Result |
| --- | --- |
| Focused generated door tests | 10 passed. Includes locked Use, successful and failed picks, range, duplicate keys and shared state, queued simultaneous attempts, contact and close-inhibit, failed write, disconnect and lost acknowledgement, corrupted or foreign bindings, unload, reconnect and ended assignments. |
| Independent process reconstruction | 1 capture and 1 replay passed in distinct test hosts. Original style 341, two floors and 13 rooms. Two interior locks on generated floor index 0 restored before first spawn with unchanged geometry and exact door identity. One read and zero restore writes. |
| Ordinary doors and captured packet contracts | 33 passed, including connected TCP replay, collision, contact and authored latch behavior. Mission tests also compare existing spawn identities, state bits and success/status message ordering. |
| Mission regressions | 309 passed. All five cross-revision objective lifecycles and four fresh-process dungeon reconstructions passed. NPC population, durable NPC kill state, chest contents, keys and original geometry were exercised. All 78 deterministic mission responses matched digest `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`. |
| Disposable real MySQL | 135 mission acceptance checks, including 37 door-specific checks, and 50 chest checks passed. Includes owner isolation, concurrent writes to the same and different locks, precommit failure, lost commit acknowledgement, reload and exact cleanup. |
| Architecture | 34/34 mutation groups passed. Zero introduced findings and 216 inherited findings. The existing guard covers network dispatch, DAO ownership and movement boundaries. Phase 4 adds versioned door binding and hardcoded door policy checks. |

The previously reproduced mission chest packet assertion differs at byte 16, expected 21 and actual 20. The relevant test, packet source and fixture behavior are unchanged from the established baseline. The focused regression scope carries that single exception.

## Measured overhead

| Check | Measured result |
| --- | --- |
| Successful unlock on disposable MySQL | 13.321 ms mean and 18.647 ms max across 8 operations. 23,314 mean thread bytes. 4 SQL commands plus commit. |
| Restore read on disposable MySQL | 2.760 ms, 17,008 thread bytes and 3 SQL commands plus transaction commit in the measured read. |
| In-memory unlock and observer publication | 6.815 ms and 53,976 thread bytes, including the in-memory transaction and client message construction. |
| Warm generated fixture door initialization | 0.445 ms and 20,440 thread bytes with the snapshot. The same placement set's initial-only construction measured 0.077 ms and 12,488 bytes. |
| Full generated fixture reconstruction | 254.68 ms and 75,252,088 thread bytes. One snapshot transaction. This fixture uses the in-memory test DAO. |
| Movement contact and explicit Use | Zero DAO operations. |

The comparison measures the one-time restore cost in a single warm generated layout. The contact test verifies zero persistence operations.

## Remaining scope

- The reviewed authoritative door policies use a zero initial lock probability. Phase 4 leaves them intact. Tests explicitly introduce initially locked doors in generated fixtures.
- Completed retail evidence shows two doors closed and unlocked after returning to the exact same dungeon. The original server's restart boundary and durable explicit open state remain unverified.
- The observed successful retail pick uses an unlocked/closed status and action `0x73`. The existing AORebirth wire behavior uses the native-supported `0x64` action and unlocks and opens the live door. The existing packet contract was preserved. Exact retail successful-pick trace parity remains open.
- Replay exercised a fresh host and source/content reconstruction. A multi-zone production handoff and original-client play were outside the validation scope.

| Required status | Result |
| --- | --- |
| MISSION_DOOR_MODULE | PASS |
| DURABLE_LOCK_STATE | PASS |
| DURABLE_EXPLICIT_DOOR_STATE | PARTIAL |
| TRANSIENT_CONTACT_BEHAVIOR | PASS |
| DOOR_RECONSTRUCTION | PASS |
| MULTIPLAYER_CONSISTENCY | PASS |
| DOOR_PACKET_COMPATIBILITY | PASS for the existing server contract |
| MISSION_REGRESSIONS | PASS with the documented inherited chest assertion |
| EXISTING_DAO_PRESERVED | YES |
| GAMEDATA_AUTHORITY | PASS |
| DOA_ENFORCEMENT | PASS |
| PERFORMANCE_REGRESSION | NO observed in contact ticks. One-time reconstruction cost measured above. |
| MASTER_INTEGRATION_READY | YES for the validated durable-lock scope |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

The implementation is on the feature branch. Public master stays at the starting revision.

The isolated feature worktree is retained for review. The closeout inventory measured about 0.93 GiB in the worktree, including about 31 MiB of private validation evidence.
