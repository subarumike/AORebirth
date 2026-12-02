# Mission Phase 6A1 multiplayer validation

Two and four authenticated players accepted shared missions and received individually owned keys. Four players crossed Zone processes into one dungeon. All five objectives were exercised over TCP. The real host-loss case reconstructed the same dungeon on a fresh Zone process with the roster, keys, and persisted door and chest state intact.

PR #119 remains draft. Split-host acceptance still requires all participating inventories on the accepting Zone. World also retained a routing reservation after a terminated dungeon was physically disposed.

| Required status | Result |
| --- | --- |
| TWO_ZONE_ENVIRONMENT | PASS |
| TWO_PLAYER_ACCEPTANCE | PASS |
| FOUR_PLAYER_ACCEPTANCE | PASS |
| CROSS_ZONE_ACCEPTANCE | FAIL |
| INDIVIDUAL_MISSION_KEYS | PASS |
| SHARED_DUNGEON_ENTRY | PASS |
| CROSS_ZONE_DUNGEON_ENTRY | PASS |
| TEAM_OBJECTIVES | PASS |
| TEAM_COMPLETION | PARTIAL |
| TEAM_KEY_CLEANUP | PASS |
| DISCONNECT_RECOVERY | PASS |
| RESTART_RECOVERY | PASS |
| SOLO_MISSION_REGRESSIONS | PASS |
| DAO_PRESERVED | YES |
| ARCHITECTURE_ENFORCEMENT | PASS |
| NEW_REGRESSIONS | 0 observed in the scoped suites |
| REAL_ZONE_PROCESSES | 2 simultaneous, 3 distinct PIDs in the successful restart run |
| AUTHENTICATED_TEST_CLIENTS | 5 distinct, 4 simultaneous |
| CONFIRMED_BUGS | 1 existing mission-routing defect |
| BUGS_FIXED | 0 product defects. The patch corrects the validation harness. |
| MASTER_INTEGRATION_READY | NO |
| ORIGINAL_CLIENT_TESTING | NOT_PERFORMED |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |

**Team completion coverage.** The acceptor earned rewards through each supported objective. Cleanup was observed with one companion on a different Zone and with a companion LinkDead. A deliberate crash in the middle of the cleanup transaction, a live roster replacement after acceptance, and simultaneous objective submissions from both clients were outside the connected case coverage. DAO fault tests cover transaction rollback, lost commit acknowledgement, and repeat cleanup separately.

## Scope and source

This validation exercises the real Windows World, Login, Chat and two ZoneEngine_New processes over loopback. The test accounts are independently authenticated protocol clients. Test data uses a disposable MySQL instance with an empty schema snapshot and fixture-only rows. The authoritative runtime reads the approved GameData manifest `2ae6d649454f13562fadc277daf2cda3426a9daed997a0c9ef6670817e7b5438`.

Phase 6A started at `f8b349b139c750086bd1a8c510f9d9193f215abf`. The public master at the start was `d8903e5a5e3924ac6b696b7f3b6f94bf5ef9d34b`. The existing feature's runtime implementation is documented in [Phase 6A](MISSION_TEAM_ACCEPTANCE_SHARED_DUNGEONS_PHASE6A.md).

## Original protocol evidence

| Retained capture | Observed packet sequence |
| --- | --- |
| October 28, two-player sample | Ordinals 58 and 62 are the request and five-offer response. Byte 41 is 2 in both; all five offers carry `0x100`. Ordinals 96 through 102 cover acceptance, accepting character's repair tool, owned key, peer key definition, and team journal. |
| October 11, four-player sample | Ordinals 51 and 54 are the team request and response. Ordinals 79 through 87 show accepting tool definition/add, the accepting-owned key definition/add, three peer key definitions, and journal. Repair request and response are 1068 and 1069, followed by reward feedback at 1076, accomplishment at 1077 and journal deletion at 1078. |

Byte 30 echoes the difficulty detent. Bytes 31–36 differ between the request and response in both original recordings. The connected harness checks the sent semantics against the persisted batch and the observed echo and mode on the wire. Both originals use distinct keys with the captured mission-key template `28577`, key identity type `51053` and player-owner identity type `50000`, and an accepted journal with flag `0x102` and two identical participant lists. The October 11 key definitions and participant arrays use different orders, so only their membership and the sequence boundaries are capture-backed.

## Cross-Zone acceptance constraint

The current [team acceptance module](../../AORebirth/Server/ZoneEngine_New/Core/Quests/MissionTeamAcceptanceModule.cs) reads World-owned team state, locates each live `Player` in the accepting process and acquires every inventory and persistence gate before it plans a grant. [CommitTeamOffer](../../AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.TeamAcceptance.cs) flushes the planned actors and hands one local atomic write to [MySqlCharacterQuestDao](../../AORebirth/Libraries/Source/AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs). World player leases and zone-to-zone transport have no remote inventory preparation and publication operation. Supporting split-host acceptance needs a mechanism to reserve eligible slots against the owning actors' current state, coordinate the existing DAO commit, then reconcile or publish only after commit on both hosts. An additional SQL transaction alone cannot reserve or synchronize those live inventories. Refusal leaves the offer available for a later same-host attempt.

## Regression evidence

- The focused run with the known chest fixture included executed 200 cases, with 199 passed, one previously recorded byte assertion and zero skipped. The assertion is `OrdinaryRetailChestUsePublishesContentsBeforeSuccessAndCloseBeforeSuccess` at `MissionChestProtocolTests.cs:185` (byte 16 expected 21, observed 20). This matches the Phase 6A fingerprint.
- The focused run with that one test excluded executed 199 cases, with zero failures and zero skipped. It covered all 78 deterministic solo responses with digest `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`.
- All five objective cases ran on the existing mission contract suite. The corresponding five retained-content reconstruction cases also passed, using the original and previously validated replacement archives. A matched the 47 original approved archive files. B reused the retained offline fixture, with four intentionally distinct style bindings. Each of the five cases reported completion and key cleanup applied within the automated objective fixture.
- Production-source disposable MySQL acceptance ran 200 checks, including 37 door persistence checks, team transaction contention, rollback, lost commit acknowledgement and authoritative readback, and repeated reward/key cleanup. The separate chest DAO run executed 71 checks.
- The data-oriented architecture mutation suite passed 38/38. The DAO mutation self-test passed. Proposed architecture checks show 216 inherited observations and zero introduced findings. The DAO diagnostic repeated its previously recorded nine baseline findings.

## Test-only corrections

- The team invite at a shared playfield uses the character-action form. Wait for World to publish the hydrated character card before inviting. Earlier fixture timeouts occurred before the invitee had an authoritative level in World.
- A LinkDead World lease still owns an online character. The reconnect path checks the exact existing lease and uses a new Login-issued ticket. The fresh-login-only condition `Online == 0` remains on the older fixture's cold paths.
- The development wrapper permits only owning-checkout binaries for this isolation mode. The tests keep the existing chest and release authorization checks and cover rejection of role swaps, outside-checkout engine paths, and malformed arguments.

## Evidence and safety

All native runs use independent temporary engine configurations and fixture-owned loopback listeners. The source gate allows development validation only. Its receipts carry `DEPLOYABLE=NO` and `WINDOWS_USER_ACCEPTED=NO`. Neither the original AO client nor production was used. The canonical Windows engine processes kept their original PIDs and startup times.

Raw captures, full transcripts, synthetic auth traffic, private input data, and receipt directories stay outside public Git. The report records the source and input digests, fixture run IDs, measured wire fingerprints, and underlying code paths. Snapshot loading checked that the fixture held zero player, item, generated-quest, character-quest, mission-flag and login rows before adding its synthetic accounts.

One cold start reported `items.dat` slice 2, compressed offset 884866 and decompressed offset 3871985. MsgPack reported an invalid null for `Header2`. The engine SHA and selected GameData manifest were identical on a successful subsequent start. [The startup reliability report](RETAIL_MISSION_STARTUP_AND_V1_COMPATIBILITY.md) documents another intermittent signature. The underlying trigger remains unverified.

## Native acceptance and transfer evidence

In the run that first completed the four-player Repair Machine case, World PID 31664, Login PID 41684, Chat PID 43108, Zone A PID 43916 and Zone B PID 43172 each listened on a separate loopback port. MySQL was another fixture-owned listener, on port 4289. Four players were authenticated at once. A fifth account was used separately to test a full inventory. Its refusal preserved every tested character's quests, items and the current offer.

| Real scenario | Observed result |
| --- | --- |
| Pair accepted on Zone A | One generated quest `D2086990857`, two character assignments and distinct key instances `2086990858` and `2086990859`. Both clients received the same journal model `2089088009`. Time to both journals 2,985.0 ms. |
| Pair entered on Zone B | Both clients entered the same playfield with identical generator SHA-256 `a53ce49862529478830a581d47197eb68e0d63e958ce09df4df1c9e76ab75a47`. Time from entrance attempts to both layouts 8,315.1 ms. Both were already on B at the entrance. Reconnect used a fresh authenticated ticket and restored identical layout bytes and a silent journal. |
| Abandonment and re-entry | Both journals and keys retired. Both prior participants stayed outside on their existing TCP sessions after using the same entrance again. The exterior dynel acknowledged the click without admitting either player. |
| Four-player split acceptance | Zone A held three players and Zone B held the fourth. Sending the valid transfer ticket first to the incorrect fixture Zone was refused. The same ticket then worked on its assigned Zone. Team acceptance of offer `1431736335` was refused while split, with identical DAO snapshots before and after and the offer still available. |
| Four players reunited on Zone A | The same offer committed once with quest `D2086990866`, four durable assignments and distinct owned keys `2086990867` through `2086990870`. Both concurrent and duplicate requests were checked. Time to all four journals 2,067.2 ms. |
| Four physical A→B dungeon transfers | All four used the same entrance on Zone A port 62692, followed World-issued transfer to Zone B port 62703, and received the same model/playfield `2089088018` and generator SHA-256 `b7acde4c9c9e89109e036010b0abcfffdb72d7f4102d3f40fc201cb5a245719c`. Total entry 6,394.8 ms. |
| Repair Machine with a companion on another Zone | The exact mission target and provided owned tool were exercised over TCP action 5. A peer's use failed and left the durable objective uncredited. The acceptor repeated the action. The DAO recorded one payout of 5,786 credits and an XP delta of 2,340 for the acceptor, with no companion cash, XP or item award. All four journals and linked keys retired, including the fourth player on Zone A. The repair action acknowledgement SHA-256 was `ed3c6271192ed5fe62ee27a52a1312757254c3aded4f6086df70a45f44552b61`. There were zero boss attack requests. |

The pair allocated 213,200 bytes and the four-player case 450,920 bytes in the measuring harness across the TCP acceptance intervals. These values cover test-client serialization and readback, with separate DAO command counts. The 200-check DAO run measured five two-member samples (14.522 ms median, 17.395 ms maximum, 10 commands) and five four-member samples (17.944 ms median, 19.820 ms maximum, 18 commands). Runtime allocation counters and per-movement SQL sampling remain separate coverage.

## Forced Zone loss and reconstruction

A second pair run used real generated playfield `2089117544` and quest `D2087020392`. The harness checked both characters' durable dungeon locations before stopping its Zone A process (PID 28568). World observed that process disconnect. The fixture started a replacement with the same owned endpoint and a new PID, 41696, and verified registration. Fresh Login-issued handoffs placed both independently authenticated characters on that one replacement process.

Both clients received exactly the original generator bytes with SHA-256 `5faf89fe23d73dc3b1e869091210ab21017dbd26d33ea0c983450fb9cf14e777`. The frozen generated row, roster, per-character quest rows, individually owned keys `2087020393` and `2087020394`, linked keys, and persisted chest and door flags matched before and after. Recovery took 11,809.5 ms from deliberate host loss through authentication and persistence checks. Subsequent abandonment removed both keys and projected journal deletion. All five surviving isolated engines exited normally. Docker reported zero fixture container or network residue.

## Confirmed routing reservation issue

In the successful native run, Zone B released abandoned quest `D2086990857` and physically disposed its dungeon. World still showed the same playfield `2089088009` assignment, generation 3, at a routed age of 61.266 seconds, with zero character leases at that dungeon. The re-entry test independently proved that former holders remained outdoors on their same sessions. This is a stale World routing reservation, which can affect World load scoring.

[Quest dungeon teardown](../../AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.cs) removes the pending-release entry once [PlayfieldManager](../../AORebirth/Server/ZoneEngine_New/Core/Playfield/PlayfieldManager.cs) physically disposes the dungeon. [WorldLink](../../AORebirth/Server/ZoneEngine_New/Core/World/WorldLink.cs) sends one release request, restores its cached ownership if World refuses it, and does not retry that release. [WorldState](../../AORebirth/Server/WorldEngine/State/WorldState.cs) refuses release during the default 30-second handoff guard. Correlating World registration and Zone uptime places the local disposal about 7.6 seconds after assignment. The retained trace does not log the release RPC result. A safe correction needs to co-ordinate deferred release with World ownership generation, active transfers, reconnection and legitimate same-assignment reload. That shared routing change is outside this team mission validation patch and remains open.

### Layout performance

The governed `MissionDungeonPerformanceTests` ran on the retained real layouts. The table shows elapsed milliseconds and current-thread managed bytes from the production layout and population mechanics in the test host. This suite used in-memory persistence and is separate from the connected MySQL timings.

| Style / floors | Cold acceptance ms / bytes | First entry ms / bytes | Fresh reconstruction ms / bytes |
| --- | ---: | ---: | ---: |
| 321 / 1 | 762.015 / 347,625,928 | 925.309 / 387,875,496 | 786.269 / 401,843,688 |
| 324 / 1 | 1,454.471 / 420,711,392 | 1,707.319 / 398,887,744 | 939.059 / 407,899,408 |
| 341 / 2 | 808.607 / 348,712,744 | 1,020.763 / 386,479,048 | 860.824 / 402,838,360 |
| 351 / 1 | 1,236.264 / 355,421,424 | 1,666.498 / 396,490,384 | 1,298.722 / 409,966,704 |

All four cases passed with no skips. The focused suite measures cold work and reuse of validated layouts. Per-movement SQL and heap allocation inside the two native Zone processes were outside its scope.

## Additional native objective and eligibility checks

The extended run verified the exact accepted journal flag `0x102` on each independent client. It rolled a team offer with two players, then invited the full-inventory player before acceptance. Acceptance rejected the current larger roster without consuming the offer or writing quest or item rows. A separate four-player offer refused while a participant was LinkDead, again with unchanged DAO state. The same offer remained available through reconnect and the split-host refusal, then accepted once all four live inventories were owned by the accepting Zone.

| Real objective | Independent client observations | Committed owner reward |
| --- | --- | --- |
| Find Item | Peer could neither collect the bound item nor advance the quest. The acceptor picked up the exact generated item and completed once. | 13,980 credits, 1,859 XP |
| Return Item | Peer could not collect it. The acceptor's pickup persisted progress 1 without paying. At the issuing terminal, the owner used the exact item, which was consumed on completion. | 13,007 credits, 1,988 XP |
| Find Person | Both could inspect the exact visible generated NPC. Only the accepting character's inspection completed and paid the mission. | 5,917 credits, 2,202 XP |

For all three, the committed XP matched the XP stat sent over TCP. The advertised base XP values were 1,690, 1,808 and 2,002, respectively. The gameplay XP plan applies the active modifiers before persistence. Both journals and unique linked keys closed in each case. Companion XP, credits and item inventories were unchanged apart from their retired key.

The expiration case set only the disposable generated row's expiry to the past after two clients entered its real shared dungeon. The existing periodic sweep expired both character rows, deleted both journals and retired both keys, `2087032309` and `2087032310`, in 55,401.0 ms. It ran on quest `D2087032308`. No player database or production migration was used for this deadline injection.

Kill Person ran twice with actual combat traffic. In `D2087106303`, the companion killed the bound NPC while the acceptor was outside. The shared NPC death marker persisted, the accepting-character credit marker stayed absent, and the mission remained active with no mission payment. In `D2087120730`, the acceptor killed the bound NPC while the companion was LinkDead outside. The acceptor earned the mission reward, both quest rows closed, and both keys retired. The companion reauthenticated without the completed journal or retired key. The fixture set melee damage through the existing GM stat command and used ordinary attack packets for attribution. The objective NPC and its data were unchanged.

The extended run also repeated the two-player deadline injection on `D2087105723`. Both keys retired and both character rows expired in 48,696.9 ms.

A later extended run reached every objective, expiration, and the deliberate host termination. Its replacement Zone exited before sending readiness with Windows `0xC0000005` during managed dependency injection activation, after the GameData-ready banner. That startup failure and the earlier MsgPack field diagnostic are distinct observations. The separate successful host-loss run above is the evidence for durable reconstruction.

## Provenance and receipts

The final connected replay passed from clean source `4fe3fd7f8f10aa1fb9a2d1ea7e96e496870baa04`, on branch `codex/team-mission-acceptance-shared-entry`. The initial harness commit is `f691e21f48e0b614fb58ef25dc6ac9fe4909c1ec`. The final replay used the approved manifest above and Docker's pinned disposable MySQL image `mysql@sha256:c592c15aaf4a1961e15d82eb31ea5987dda862d1c4b1e93424438c0e91dc1f8d`. The imported schema and migration ledger were already current.

The final run started World PID 40008, Login PID 43280, Chat PID 11484, and Zones 43968 and 41236. It killed only its Zone A PID 43968, then registered replacement PID 44004 and reconstructed quest `D2087100496` on that process. Both participants retained key instances `2087100497` and `2087100498`. The shared layout digest was `9f578c0177140072aa9a70fff8689545944f58ddff7b23d51a10874eda9d1434`. The total observed recovery interval was 11,588.7 ms. All five surviving test processes stopped with exit code zero and released the disposable container and network.

| Check | Result | Receipt SHA-256 |
| --- | --- | --- |
| Clean committed two-Zone replay with all five objectives, expiry and deliberate host loss | PASS | `13ff37ff99eefa93e696bb871004ae88b419f141c7f91d38349dfb021efd5ebb` |
| Focused runtime suite with the one proven chest baseline exception isolated | 199 PASS, 0 skipped | `6c563f38cf1d6107a922e7783bb0ce5c23699a2aca6bb3e1bc226b317ed74a2e` |
| Source-pinned disposable MySQL mission and door validation | 200 PASS, including 37 door checks | `8754b0cf12217766e7b697437ee8e8d6e1a851b28de6b24fa065ad2d1e4e07ae` |
| Source-pinned disposable MySQL chest validation | 71 PASS | `fd3eca364cdf28a1df4c9679a95f75a5f9ab200d17860e70e057708267e84b4f` |
| Governed retained-layout performance checks | 4 PASS, including style 341's two-floor layout | `fb3bc94bc838df6aa1cbece7e798f00cbb34cc37387c9dba5d9a12c198aa8c08` |

The final private fixture evidence is under `connected-team-aorebirth-zone-schema-28ce0bc13872449eb8a39db23fdc236d`. The scenario JSONL SHA-256 is `215276c3a598394a5c54b976368cdc169b720902777d48a15da37eb1f30f8d68`. The topology and restart JSON hashes are `375d3c3f7b3bfa07940aa6b8f5e4fac95c941b8f88069aeb5722083c2004734b` and `4aa008693fc783a4193f91fbf139fa454610125ae1ae7c8431114c3be85cc546`. The comparisons use the retained October 28 recording `gameplay-20261028-033816-ebf17d86` and October 11 recording `mission-20261011-062013-e3af7cc7`. Their raw packet CSV hashes are `8706292cc90276aecae41b4e2bea94f1269acd0bd9f0d3ad175e87eaf4e62260` and `1f6bb2975629051050c4196c8a48e19ee18d8d187768ee57e77ee0efb00244df`.

The fixture report and underlying runtime coverage are available on [draft PR #119](https://github.com/subarumike/AORebirth/pull/119).

## Validation entry points and file scope

- [Team topology](../../Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionTopology.cs) starts the five checkout-owned engines, verifies their separate endpoints and records controlled host replacement. [Team scenarios](../../Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionScenarios.cs) exercise roll, accept, keys, entry, refusal, reconnect, expiry and termination through the TCP harness. [Repair](../../Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionObjectives.cs), [secondary objectives](../../Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionSecondaryObjectives.cs) and [Kill Person](../../Tools/ZoneEngineSchemaValidation/ConnectedTeamMissionKills.cs) use actual game messages and authoritative DAO readback.
- [Connected engine process](../../Tools/ZoneEngineSchemaValidation/ConnectedEngineProcess.cs), [disposable schema runner](../../Tools/ZoneEngineSchemaValidation/Program.cs), [wire capture](../../Tools/ZoneEngineSchemaValidation/ConnectedWireClient.cs), [login helper](../../Tools/ZoneEngineSchemaValidation/ConnectedAcceptanceSmoke.cs) and [shared chest fixture helpers](../../Tools/ZoneEngineSchemaValidation/ConnectedMissionChestAcceptance.cs) provide the existing infrastructure. Log capture keeps a bounded beginning and recent tail.
- [Connected acceptance wrapper](../../Tools/run_newengine_connected_acceptance.cmd) exposes the isolated team mode. [Windows feature validation](../../tools/windows_release_contract.py) checks the owning checkout, required engine roles and permitted command shape. The [release contract test](../../Tools/tests/test_windows_release_contract.py) covers the accepted and rejected argument variants.

Production files under `AORebirth/` are byte-identical at the Git tree level to the Phase 6A starting point. All successful runs above exercised the existing DAO and World team authority. Door and chest flags were compared across host loss. The focused reconstruction and production-source MySQL checks covered door and chest state, item ownership, and NPC death persistence. Connected door and chest state changes by two players in the same room, runtime allocation counters during movement, and per-movement SQL tracing remain unverified.
