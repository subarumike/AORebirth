# Mission Phase 6A2 cross-Zone acceptance and dungeon routing

## Results

| Check | Result |
| --- | --- |
| CROSS_ZONE_TEAM_ACCEPTANCE | PASS |
| TWO_PLAYER_SPLIT_HOST | PASS |
| FOUR_PLAYER_SPLIT_HOST | PASS |
| REMOTE_INVENTORY_PREPARATION | PASS |
| INDIVIDUAL_MISSION_KEYS | PASS |
| TEAM_JOURNAL_PUBLICATION | PASS |
| ATOMIC_ACCEPTANCE | PASS |
| UNKNOWN_COMMIT_RECOVERY | PASS in disposable MySQL with commit-boundary fault injection |
| REMOTE_ZONE_FAILURE_RECOVERY | PASS |
| SHARED_DUNGEON_ENTRY | PASS |
| WORLD_ROUTING_RELEASE | PASS |
| STALE_ASSIGNMENT_PROTECTION | PASS |
| FORCED_ZONE_RESTART | PASS |
| FIVE_MISSION_OBJECTIVES | PASS |
| SOLO_MISSION_REGRESSIONS | PASS |
| EXISTING_DAO_PRESERVED | YES |
| DOA_ENFORCEMENT | PASS |
| NEW_REGRESSIONS | 0 confirmed. One reconnect behavior remains unclassified. |
| STARTUP_INSTABILITY | UNVERIFIED |
| PR119 | DRAFT |
| MASTER_INTEGRATION_READY | NO |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

## Source and scope

- Starting feature SHA `93ed76ff4a940a68b0659f99550df28ba2ddfa9d`. Exact master control `d8903e5a5e3924ac6b696b7f3b6f94bf5ef9d34b`. Final tested runtime SHA `1d7f456e4c81a47a8612a01c8f7d88e330c611ec`.
- Both feature and exact-master tests used the selected GameData manifest SHA-256 `2ae6d649454f13562fadc277daf2cda3426a9daed997a0c9ef6670817e7b5438`. Connected fixtures imported the approved empty schema with the existing item allocators into disposable MySQL. Development receipts are non-deployable.
- The two defects were in remote ownership and routing. Team acceptance previously needed every live inventory on the coordinator. Physical dungeon disposal sent one synchronous release. World could refuse it while protecting handoffs, and the Zone restored its local ownership assertion without retrying.

## Team acceptance and durable recovery

World opens a bounded operation tied to the authenticated accepting Zone, exact ordered team roster and revision, participant owner streams, and character lease tokens. Both local and remote participants in a split roster use the existing World registry request/reply transport. A participant checks that its player and session still own the character, flushes through existing persistence, and reserves the real first-free inventory locations through the inventory grant planner. The arm step rechecks the live level, exact reservation, frozen roster, and the participant's proposed durable rows. Ordinary inventory writes respect reserved slots through the existing commit gate.

World seals only after every participant acknowledges both stages. Seal rechecks roster and ownership and temporarily fences new ownership and transfer requests. The coordinator and recipient expiry use monotonic local time, so cross-host agreement on UTC is unnecessary for the acceptance fence. World and Zone await the cross-service calls outside gameplay locks. Inventory planning and client projection return to the owning playfield. A busy character persistence gate can refuse preparation.

The existing `MySqlCharacterQuestDao.TryAcceptTeamOfferQuest` transaction claims the exact offer, writes one frozen generated quest, writes one character quest and owned key per participant, and writes the acceptor's repair tool when applicable. Character rows serialize acceptance with recovery and login inventory hydration. The deadline is checked after acquiring character locks, after waiting for any offer update, and immediately before committing. Expiry after a write rolls back the entire transaction. No database migration was required.

When the commit acknowledgement is ambiguous, the coordinator reads back the original complete assignment plan. Each owner verifies its own durable key and assignment before publishing its own key, peer key definitions, and captured journal projection. An already-published peer may move a key without invalidating another recipient's reconciliation. A timed-out owner independently resolves the exact reservation. Inconsistent durable state uses the existing quarantine and session reload behavior. Successful recovery neither claims the offer again nor allocates a replacement key.

## World routing correction

The Zone marks physical disposal over its existing ordered registry stream and supplies the exact assignment generation again on a same-epoch reconnect if still needed. World records one pending marker for the authenticated owner and generation. The existing World sweep waits for the handoff guard, a fresh load snapshot, and protected admissions or live destination leases. Rehosting cancels the pending removal. A newer owner, epoch, or generation can never be removed by an old marker. The ordinary playfield release contract retains its existing behavior.

## Connected evidence

The harness launched independent checkout-built World, Login, Chat, and two Zone processes on loopback with disposable MySQL. Five fixture characters authenticated independently, with four playing at a time. Zone replacement used a new process and a fresh World assignment generation.

| Real fixture case | Measured result |
| --- | --- |
| Two players across both Zones | Mission `D2086990857`, one frozen roster, keys `2086990858` and `2086990859`, and two journal updates with flag `0x102`. Acceptance and readback took 2,123.164 ms. Key arrivals took 2,078.655 and 2,115.350 ms, and journal arrivals took 2,086.816 and 2,121.264 ms. |
| Four players split two per Zone | Mission `D2087011864`, four keys `2087011865` through `2087011868`, and four journals. Acceptance took 1,366.772 ms. Key arrivals ranged from 1,364.751 to 1,366.193 ms and journals from 1,365.378 to 1,366.751 ms. All four claimed genuine cross-Zone entrance tickets and reached the same playfield and generator payload in 6,839.557 ms. |
| Remote inventory preparation | On the remote Zone, the two-player reservation took 6.91 ms and the two four-player reservations took 0.21 and 0.05 ms. The first two-player write transaction took 29.43 ms in the connected server. |
| Early physical release and live incoming ticket | Generation 4 was disposed after 1,588.330 ms with a genuine incoming ticket still active. The valid claim reached the authorized exterior, the retired layout did not reappear, and World retained the exact pending generation until its removal at 90,192.884 ms. Former key holders were refused. |
| Forced dungeon-host loss | The replacement recovered both actors, the original keys, the same playfield and generator payload in 9,235.296 ms. World assigned a fresh generation 16 after 15. The restored population matched all 11 item rows across five chests. This generated instance had zero persisted door unlock flags. |
| Release after the guard | At assignment age 90,047 ms, generation 16 was physically disposed and then removed from World within 1,748.723 ms of observation. The existing sessions remained outdoors when they tried the retired entrance. |
| Commit before recipient publication | The commit became durable at 1,524.252 ms. The fixture observed the recipient's own production DAO read blocked behind the character lock at 1,525.037 ms, killed only that fixture Zone, and confirmed that neither its own key nor journal grant had appeared on the socket. A fresh login to the replacement recovered the exact owned key and journal in 20,581.801 ms. Durable keys, item rows and journals matched, and the mission terminated once. |

The connected fixture set the existing World handoff guard to 90 seconds to make both early and late disposal observable. The focused routing suite also passed the production-default 30-second boundary and exact stale-generation cases.

The suite exercised Find Item, Return Item, Find Person, Kill Person, and Repair Machine against the generated dungeon through TCP and verified durable results. A companion's kill changed shared NPC death state without earning the acceptor's reward. The accepting player completed the objective and got one payout. Repair completed without a boss attack. Companion rewards remained gated. Shared chest contents survived restart. Both native restart samples had zero durable door unlock flags. The focused door suite and 37 door MySQL checks exercised actual durable unlocking and reconstruction. A two-client locked-door interaction is outside the connected proof.

## Fault coverage

| Boundary | Evidence |
| --- | --- |
| Remote inventory full and roster change | The current roster included a full remote inventory. Acceptance was refused without an offer claim, journal, key, or generated quest. The same offer accepted after the roster became eligible. |
| Remote LinkDead and authentic Zone transfer | Both pre-acceptance states refused with unchanged DAO state. The same four-player offer accepted after the participant recovered. |
| Duplicate and simultaneous accept | A duplicate coordinator request and a companion's concurrent attempt at the same owner-bound offer were refused in the connected fixture. A separate MySQL same-offer race had one winning transaction and zero partial losing grants. |
| Late reservation and transaction rollback | Real character and offer row lock waits expired in disposable MySQL. Forced last-slot conflict rolled back every write and left the offer available. |
| Unknown commit acknowledgement | Real MySQL with the DAO fault decorator failed the acknowledgement before and after COMMIT and proved both exact readback outcomes. Durable recovery yielded a single set of grants. |
| Remote Zone crash | Actual recipient Zone loss after commit but before publication passed. The new session received the same owned key and journal, and no rows were duplicated. |
| World disconnect after Seal | The fixture observed the exact MySQL offer update waiting 2,230.302 ms after the accept request. It stopped its World process and held the row for 11,035.461 ms. Once the coordinator released its character lock, the exact offer remained available and the quest, journal, inventory and key-link snapshots matched. |

## Validation and performance

| Gate | Measured result |
| --- | --- |
| Governed Windows developer builds | Zone, World, Login, and Chat compiled on `1d7f456e` under separate feature receipts. |
| Focused runtime suite | 241 passed, zero failed, zero skipped in 58 seconds after isolating the three independently verified baseline assertions. |
| Deterministic solo protocol | All 78 retained mission responses matched byte-for-byte inside the focused test. |
| Retained archive restoration | Five objective restoration cases passed against the approved original and replacement content. |
| Mission DAO | 205 checks passed, including 37 door checks, contested acceptance, exact lost COMMIT acknowledgement, both reservation expiry boundaries, retirement and payout. |
| Chest DAO | 71 checks passed against isolated production sources. |
| Architecture | 40 of 40 DOA mutation groups passed. Proposed changes reported zero introduced findings, with 216 unchanged inherited findings. DAO mutation checks passed, including 56 account and 74 character scenarios. The same nine existing DAO diagnostic findings remain visible. |
| Exact-master startup | Three cold lifecycle runs passed. Neither prior signature recurred. |

The two-member write median was 15.214 ms and maximum 15.722 ms across five measured MySQL samples. The four-member median was 18.720 ms and maximum 19.868 ms across five samples. The scoped DAO recovery test also verified that moving the already-published owner's key cannot invalidate the other participant's unpublished reservation.

Governed receipt SHA-256 values for the final runtime source were `d6ede5ae3bfcc7d1552c1f86ebc1b6105f1fdfd84e3bc0a963935fde77ee0a59` for the focused suite, `3312b1e859144851f2a3428a5f019f82a28f79f260dedac2f95a4e30bd3f2ceb` for mission DAO, and `ef0a63a7189ef78284e37ca73fb5a4915d2b02ef5e09cc89c7756cce129e6ab9` for chest DAO. These receipts pin a clean Git tree and the same GameData manifest.

The one inherited chest wire assertion retained its exact fingerprint in `MissionChestProtocolTests.OrdinaryRetailChestUsePublishesContentsBeforeSuccessAndCloseBeforeSuccess` at line 185, byte 16 expected 21 and actual 20. The broader inventory filter also reproduced the same two existing master failures at the same assertions. `DeleteRetiresCorrectInstanceBeforeAcknowledgingAndDuplicateIsNoOp` fails at line 188 and `UnsupportedOnUseAloneDoesNotCountAsExecuted` fails at line 373. Exact baseline replays are recorded as failures and excluded from the passing focused total.

The write transaction uses 10 commands for two members and 18 for four members without a repair tool. An owner-only repair tool adds its insert. Distributed verification reads are separate from those write counts. The connected client timing includes rolling fixtures' wire scheduling, acceptance, key and journal arrivals and the harness readbacks. The Zone coordinator measures its own protocol and acceptance interval separately. The changes add no movement-triggered SQL or acceptance RPC. The test did not sample every pre-existing movement path.

## Startup investigation

Unchanged master completed three isolated lifecycle runs. Each run loaded 131,807 item templates and started and stopped Zone, Login and World successfully. Neither intermittent signature recurred. The older item failure reported a null `Header2` at compressed slice offset 884,866 and inflated offset 3,871,985. Independent decoding of the exact approved item archive found integer zero at that field and zero nil values across the slice's 26,125 `Header2` fields. The older replacement Zone exited with Windows `0xC0000005` in DI reflection and logged no concrete failing service. The first item-loading path is source-equivalent between the feature base and master. The single-Zone master control leaves the replacement topology unverified. No separate startup correction was supported by the evidence.

## Main source and validation owners

| Area | Paths |
| --- | --- |
| Team acceptance, participant projection, and reservations | `AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.CrossZoneAcceptance.cs`, `QuestDungeonService.cs`, `Core/Inventory/InventoryGrantPlan.cs`, `Core/Inventory/InventoryActionService.cs`, `Core/Trade/TradeService.cs` |
| World transport and ownership | `AORebirth/Server/WorldEngine/Teams/TeamRegistry.MissionAcceptance.cs`, `State/WorldState.MissionAcceptance.cs`, `AORebirth/Server/ZoneEngine_New/Core/World/WorldLink.MissionAcceptance.cs`, `AORebirth/Libraries/Source/AORebirth.World.Contracts/Protos/world.proto` |
| World routing release | `AORebirth/Server/WorldEngine/State/WorldState.cs`, `AORebirth/Server/ZoneEngine_New/Core/World/WorldLink.cs`, `Core/Playfield/PlayfieldManager.cs` |
| Existing persistence | `AORebirth/Libraries/Source/AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs`, `Domain/Characters/MySqlCharacterPersistenceDao.Inventory.cs`, `AORebirth/Server/ZoneEngine_New/Core/Data/CharacterQuestStore.cs` |
| Validation | `Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionScenarios.cs`, `ConnectedTeamMissionRouting.cs`, `Tools/MissionDaoValidation/TeamMissionAcceptanceChecks.cs`, `AORebirth/Server/ZoneEngine_New.Tests/MissionDungeonRoutingReleaseTests.cs` and the existing architecture guard |

## Remaining gates and evidence

The full native run at `1d7f456e4c81a47a8612a01c8f7d88e330c611ec` passed. In a later full repeat at test-only commit `7c341a1787658264aef05aa686d02dc84006e87f`, the replacement Zone restored both participants and the same layout, but the second participant entered the outdoor handoff immediately. Its Zone log records the player at `(2.5, 133.01, 115)` on login, a collision step to `(-0.007, 133.010, 115)` with no floor below, and the subsequent real transfer to playfield 760. The automated client waiting for a stable inside lease did not claim that transfer. This ended the repeat before the World-loss scenario. The dungeon walk-out registration and movement sources are unchanged from the feature baseline. Reproduction on unchanged master and the exact cause of the collision correction remain unverified. The validated runtime was preserved.

The World-loss case then passed in its explicit scoped replay at test-only commit `f888f2176686fcfe8e03f2a528e3cc8686869534` using the byte-identical four runtime binaries. The scoped tool waits long enough for a cold layout and matches the exact disposable blocker, table and waiting SQL operation independently of the optimizer's chosen index. The full connected wrapper remains the default. Its targeted World-loss scope uses the same launcher, authentication, schema and engines.

The existing suite verifies roster edits, disconnect and transfer before preparation starts, reservation expiry, failed transactions, lost COMMIT acknowledgement at the DAO boundary, and Zone crashes before publication. It does not deterministically inject a roster edit, a disconnect, or a cross-Zone move between a participant's Prepare acknowledgement and World Seal. It also does not inject an acknowledgement loss in the live World transport or verify a World restart during that interval. Those timing cases and the reconnect observation keep the PR draft.

| Evidence | SHA-256 |
| --- | --- |
| Full native receipt `c1f38d3e565c4a4285ccbc70c22e72e6` | `ae5e91f546f7785e840db5e26972531cf4f404bb590ba0435af5f3e22a30d8b3` |
| Full native scenarios JSONL, isolated fixture `9ca8b1dd49484c11b97d38b8d5a20fc7` | `7f9e22b6b9b10b6da7dd3dc707508f37ba73758f1c14b4e23166f62a2d239afb` |
| Scoped World-loss receipt `7758a83123d34ad8bf8fdfccf46d2356` | `5f92ddece1ab07e9865843b86e9170842f2712b3ed0a75e0f27a365fdb242cf8` |
| Scoped World-loss scenarios JSONL, isolated fixture `f06acdcae3674f7a9a86808fd8dfd7a3` | `0c5b4ae6662ca503e8dc6e503593e5091382f6807fd555cbca0571c03a0884de` |

The passing fixtures recorded zero disposable Docker containers or networks left behind. Approximately 30 MiB of phase logs and retained diagnostics remain in ignored local evidence directories, plus the governed receipts. The disposable exact-master control checkout was removed after retaining its hashed evidence.

Publication is confined to `codex/team-mission-acceptance-shared-entry`. The push and pull request checks attach to the exact published head. [PR #119](https://github.com/subarumike/AORebirth/pull/119).

The original AO client, the canonical Windows services and configuration, and live player data were outside these tests. Private GameData, topology logs, MySQL records, and capture evidence remain excluded from Git. The report commit changes documentation only.
