# Mission Phase 6A team acceptance and shared dungeons

## Release status

Starting public master was `d8903e5a5e3924ac6b696b7f3b6f94bf5ef9d34b`. The validated implementation commit is `3ba18f5b6162ebeaa3bb770215ca13b2209a5a72` on `codex/team-mission-acceptance-shared-entry`. The final publication adds this report to that implementation. The pull request records the branch head for publication.

Phase 6A supports acceptance when the accepting Zone process owns the active participants' inventories. Another Zone can host the shared dungeon through the existing World handoff path. A two-Zone native acceptance and entry run remains outstanding. Companion payout and separate peer-only objective completion remain gated. This candidate is for staged review and testing.

## Retail evidence

The private capture index contains 22 folders, 23 accepted runs, 13 two-player dungeon observations and 19 completion reward sequences from the recording client. The two priority raw streams were checked by global ordinal, N3 type, mission instance, roster and item-owner records. The public changes contain source and tests. Raw recordings, private GameData, production settings and release receipts remain private.

| Recording | Verified packet anchors and observations |
| --- | --- |
| `gameplay-20261028-033816-ebf17d86` | Roll 58/62, accept 96, repair tool 97/98, local key 99/100, distinct peer key owner 101, accepted journal 102 and mission 1445621490. World layouts 388/719 identify model 14737563 and peer updates 510/728. Local reward 6232, journal deletion 6237 and key retirement 6278/6283/6285. |
| `mission-20261011-062013-e3af7cc7` | Roll 51/54, accept 79, tool 80/81, four distinct owned key updates 82/84/85/86, accepted journal 87 and mission 1443820557. Layout 244 identifies model 14678904. Repair request 1068/1069, local item reward feedback 1076, accomplishment 1077, deletion 1078. The final-room actor remained alive at 1081. |
| `gameplay-20261028-072707-a74c4ecd` | Find Person journal 16160, reward 29880 and deletion 29885, followed by combat and the final-room actor's corpse 30460. The rolled objective can complete while that actor is alive. |

The team terminal used request and response byte 41 value 2, five offers, and offer flag 0x100. Accepted journals used the team flag with the two same ordered participant lists and the same model identity as dungeon entry. Both priority captures sent the accepting character's owned tool before their key, then peer key definitions and the journal update. The raw streams preserve the accepting client perspective. Roster order or the accept packet alone does not establish team leadership.

## Source and persistence

- [GeneratedMissionWire](../../AORebirth/Server/ZoneEngine_New/Core/Missions/GeneratedMissionWire.cs), [roll service](../../AORebirth/Server/ZoneEngine_New/Core/Missions/GeneratedMissionRollService.cs) and [roll projection](../../AORebirth/Server/ZoneEngine_New/Core/Missions/GeneratedMissionRollProjection.cs) bind mode and advertised reward choices to the existing hashed offer body. Selection follows the terminal packet, independently of current party membership. The source preserves existing solo wire output, slider and QL logic, and exact durable offer identities.
- [MissionTeamAcceptanceModule](../../AORebirth/Server/ZoneEngine_New/Core/Quests/MissionTeamAcceptanceModule.cs) uses the existing TeamService roster and level-sharing policy. Its World-backed projection is the roster authority when World is enabled. It validates active player sessions, available hydrated inventories, and the same roster immediately before commit. The module requires each participating inventory on the accepting host because the existing World protocol provides handoff routing and team state but has no cross-host inventory reservation transaction. A missing member leaves the offer available.
- [AcceptedMissionTeamRoster](../../AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/AcceptedMissionTeamRoster.cs) stores the version, team identity, accepting character, ordered participants and corresponding key instances inside the shared generated quest's frozen parameters. Separate character quest rows bind each participant to that mission. The accepting character remains the existing DAO writer identity for dungeon resources, which preserves the established chest, door, trap and objective transaction owners.
- [Team acceptance](../../AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/QuestDungeonService.TeamAcceptance.cs) plans the correctly owned item placements under the existing persistence gates. [MySqlCharacterQuestDao](../../AORebirth/Libraries/Source/AORebirth.Database/Domain/Quests/MySqlCharacterQuestDao.cs) claims the exact unexpired offer, inserts one generated quest, each member's assignment and distinct key, and the accepting character's repair tool where applicable, in one transaction. A lost acknowledgement is reconciled by comparing the durable offer, quest, assignments and item rows. Ambiguous state quarantines the participating live inventories for authoritative reload. There is no schema change.
- [QuestJournal](../../AORebirth/Server/ZoneEngine_New/Core/Quests/QuestJournal.cs) builds per-recipient updates from the frozen roster, model and item identities. Publication follows the captured acceptance ordering and uses the existing original mission key template. Actual original-client key placement and usability require Mike's playtest.
- [Dungeon generation](../../AORebirth/Server/ZoneEngine_New/Core/Quests/Dungeons/DungeonLayoutGenerator.cs) retains the existing generator, validated style resources and saved layout inputs. Each team run has its own typed model identity even when missions share an entrance. Individual keys resolve the same quest and one hosted playfield, which owns doors, NPCs, objective objects and chest contents. The existing named linked-key copy behavior remains available. A delayed team entrance handoff rechecks the current session, a linked carried key and durable mission state. A fresh login returns to the entrance when a still-hosted team dungeon has ended.
- [Mission objectives](../../AORebirth/Server/ZoneEngine_New/Core/Quests/MissionObjectiveModule.cs) retain Kill Person, Find Person, Find Item, Return Item and Repair Machine, with the original objective bindings. A frozen participant can persist a shared NPC death. When the accepting character has no observed objective credit, the death is recorded separately and the reward or termination path remains gated. Exact item pickup, tool use, NPC inspection and return retain accepting-character custody. There is no mandatory boss-kill step, new boss population or boss loot.
- [Completion and retirement](../../AORebirth/Libraries/Source/AORebirth.Database/Domain/Missions/MySqlMissionDao.CharacterQuests.cs) preserve the existing reward transaction for the accepting character and retire linked keys with the terminal team state. Abandonment by the accepting character and expiry use the existing DAO and key cleanup. Shared membership stays frozen when the party changes. World broadcasts committed terminal state and exact retired instances. The ordinary login cleanup path covers closed missions after restart.
- The accepting character can earn the existing supported reward while still in the same authoritative team. Once earned, the existing transaction retains it across delivery retries. The original client text (category 506, 13590638) describes a random item from the advertised choices for eligible characters. Phase 6A freezes an equal draw among the advertised entries for the accepting character and uses the existing reward ledger. Exact retail weights, companion item/XP/credit/token award, and disconnect, exit or late-join reward outcomes remain unverified. A companion sees an explicit testing message when automatic payout is gated. Team token grants are gated. The solo reward path retains its established behavior.

## Verification

- Governed Windows runtime validation on the exact implementation passed 181 tests. Five cross-revision retained-objective cases were skipped because both staged private GameData revisions were unavailable to that run. The 78 deterministic solo responses matched SHA-256 `3d1aa7e35baa65d7669390c439d75311e12d249385c9e9e2eb304ea2fe834604`. The focused run also checked all five rolled objectives, original item-key ownership, same-host two- and four-player admission, membership changes, full inventory, lost acknowledgement, shared NPC death, shared model reconstruction, door persistence, chest persistence and fresh-login rejection after team completion. Its receipt SHA-256 is `17f8ddfa8e9edb10cd9494fb5b327ddce9bbf34b667f1b199bc1b5222b30e924`.
- The preceding inclusive run reproduced the exact inherited chest packet assertion `OrdinaryRetailChestUsePublishesContentsBeforeSuccessAndCloseBeforeSuccess`. Byte 16 expected 21 and produced 20 at test line 185. The fixture, serializer, container and interaction inputs are unchanged from the base. The passing governed run excluded only that named assertion. Existing stale default-suite compilation errors affect unrelated fixtures, including retired handoff test types. The focused project configuration kept those untouched.
- Governed disposable MySQL on the exact implementation passed 200 checks, including 37 door checks. It covered two- and four-player acceptance, races, insufficient inventory and exact transaction rollback, unknown-commit readback, owner-only completion, key retirement, abandonment and expiry. The separate chest persistence suite passed 71 checks on `842a517c20bfa1347903ee99cce200c3c52ff6fb`. The DAO, persistence interfaces and MySQL test implementation are byte-identical between that SHA and the validated implementation. Acceptance receipt SHA-256 is `c787d5148d46bafe08fa03065d40ae5e571e0d79c940a18f63e08aef42d04e38`. No disposable database resources remained.
- The current architecture enforcement passed for proposed changes and all 38 mutation checks passed. The separate legacy mission-persistence scan still reports nine entries against byte-identical baseline paths. The new guard requires the existing quest store, the accepting and peer persistence gates, and a versioned roster. The tested network entry handlers retain their narrow dispatcher contracts.
- Five isolated MySQL acceptance samples per roster size measured median/max 12.567/15.190 ms and 10 SQL commands for two members, and 16.375/16.671 ms and 18 commands for four. Those timings include the DAO transaction with plans already prepared. The style 341 fixture generated its 30-room team layout in 2.94 ms and reconstructed it in 2.89 ms. Both figures describe local fixtures.
- Both final governed receipts selected complete GameData manifest SHA-256 `2ae6d649454f13562fadc277daf2cda3426a9daed997a0c9ef6670817e7b5438`. The isolated worktree is retained for follow-up testing. It contains about 0.65 GiB of source, 0.26 GiB of build outputs and roughly 20 MiB of ignored validation evidence.

The original Windows testing services and canonical configuration stayed in place. Validation used an isolated feature checkout and ignored, checkout-owned configuration binding to read-only approved GameData. The MySQL tools launched labeled disposable loopback fixtures. No original AO client control, production deployment, master merge, database migration or protected content publication was performed.

## Status

| Check | Result |
| --- | --- |
| TEAM_MISSION_ROLL | PASS |
| TEAM_ACCEPTANCE | PARTIAL |
| ACCEPTED_ROSTER_PERSISTENCE | PASS |
| INDIVIDUAL_TEAM_KEYS | PASS |
| SHARED_DUNGEON | PASS |
| CROSS_ZONE_ENTRY | FAIL, verification incomplete |
| SHARED_OBJECTIVES | PARTIAL |
| BOSS_KILL_OPTIONAL_WHEN_OBJECTIVE_ALLOWS | PASS |
| TEAM_COMPLETION | PARTIAL |
| TEAM_REWARD_ELIGIBILITY | PARTIAL |
| TEAM_KEY_CLEANUP | PASS for durable retirement, multi-Zone delivery unverified |
| RECONNECT_RECONSTRUCTION | PASS for focused same-process reconstruction and fresh login, cross-Zone unverified |
| SOLO_MISSION_REGRESSIONS | PASS within focused execution, with the recorded unchanged chest fixture exception |
| EXISTING_DAO_PRESERVED | YES |
| DOA_ENFORCEMENT | PASS for proposed changes |
| NEW_REGRESSIONS | 0 in the completed focused checks |
| MASTER_INTEGRATION_READY | NO |
| PRODUCTION_DEPLOYMENT | NOT_PERFORMED |
