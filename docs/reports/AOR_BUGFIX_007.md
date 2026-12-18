# AOR-BUGFIX-007 — Albtraum missions and team instances

The integration worktree started at Bugfix 006 commit b31af3cc4b314cfa102b39e4c332214ffdf63e98. The initial hunt, sample turn-in and first inside continuation have production routes. The scripted boss encounters still block the final stages of ordinary gameplay.

## Original evidence and root causes

- **PROVEN** Inferno statel 51005:C0010FA5, template 95351, uses vicinity opcode 53083 to reach resource 4337 at destination line 1. With no private policy, the move resolved the shared public resource even for a solo player. Exit statel 51005:C00010F1 uses opcode 53059 and Inferno line 7. Its production landing is approximately (1132.93213, 20.64628, 746.00247). See the Stripdown shadowlands_portals/portal_placements.json and type 1000026:4337 in original_gameplay_effects/environment.json.
- **PROVEN** The One Who Sees Dead People is THOH, one level-200 actor at (1176.3922, 19.000769, 671.7299) in Inferno. One Whose Courage Fails His Heart is TWOO, one level-200 actor at (371.69046, 39.606586, 104.48089) in Albtraum. Both canonical NPCs and placements existed. Neither resolved a production Knubot script. On the Bugfix 006 baseline, the two actor checks and the solo portal check all failed as expected.
- **OBSERVED** The original quest exports preserve individual journal assignments for team kill objectives, the four item rewards, and QAS 101305 with bit 146. Five converted QAS 101305 records each name Dark Tooth. The guide describes a single return of the four samples. The AORebirth hand-in uses QJ6Q for the four-item bundle. See Stripdown original_quest_system/quest_identity_relationships.json and quest_rewards.json. [AO Universe Albtraum guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum)
- **UNVERIFIED** The original Knubot wording and the exact server-side script graph. The native investigation in Docs/AO_ORIGINAL_KNUBOT_DIALOGUE_029.md identifies the client callbacks and their wire fields. The 36-row evidence index, 358-row AOSharp capture inventory, and combat inventory of 383 sessions and 34,306 metadata generations supplied no identity-linked Albtraum dialogue or activation sequence. Two numeric hits were SCFU sequence counters belonging to Dawo's Hund and an Omni-Pol Elite Guard. The new Knubot text consists of AORebirth navigation and objective prompts.

## Mission stages

| Stage | Content and result |
| --- | --- |
| Acquisition and entry | The outside Yutto offers the four missions to ordinary teams. A member with an eligible active stage opens the instance. Other members can follow without acquiring the missions. The walkthrough targets levels 200–220. The native entry program supplies no hard minimum level. |
| Shadow Eremites | VRXD / SKEE, 4 kills, Morphing Eremite Spinal Section 260654. Seven placements. |
| Soul Stealers | AQSN / KGBP, 12 kills, Crystallized Residue 260653. Fifteen placements. |
| Shadowy Wings | 6WZE / SHWN, 15 kills, Dark Tooth 260652. Twenty-two placements. |
| Voracious Horrors | ACSQ / VAHO, 20 kills, Transparent Muscle Strands 260655. Twenty-five placements. |
| Finding answers turn-in | QJ6Q accepts one of each sample after all four objectives. Each character owns their journal, progress and reward. The existing nearby-team kill-credit route provides the qualifying residents. The trade commits exact parked inventory items with the earned marker and completes bit 146, then reveals the first inside contact 4D58. |
| Preparing for the final battle | TWOO completes the inside conversation and opens R0A7. Mutant Shadow Eremite, Wings of Despair and Overwhelming Horror still need encounter activation and authoritative reward bindings. |
| Bomb exchange | The outside Yutto requires Perennium Casing 260525, Novictum Fuel 260526 and Specialized Detonator 260527 while R0A7 is active. The reward table selects the QL1 Novictum Bomb 260523 alongside the recorded 400,000 XP and 400,000 credits. The next stage is FPIA. The boss drops that supply the three items remain blocked. |
| Keeper of Tortured Souls | The second inside objective FPIA remains open. The Keeper, his summoned level-205 Soul Stealers, their bomb interaction, and the Keeper's loot need an actor and encounter binding. Original bomb item 260523 invokes nano 260521 and carries a resource-4337 requirement. |
| Final hand-in | Four trade recipes map five Phobia Beads 260661 through necklaces 260662, 260663 and 260664 to the QL205 Necklace of Phobia 260660. The native descriptions count the beads. NVMW requires the five-bead necklace and retains 750,000 XP and 500,000 credits. ONVH selects one QL205 Wen-Wen for each of the 14 professions, checked against the item criteria. The Keeper route to NVMW is outstanding. Exact original tradeskill minimums and full-chain repeatability remain unverified. [AO Universe Albtraum guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum) |

## Private instance lifecycle

The existing private playfield registry accepts ordinary-team ownership with a list of entry quests. The owner is the stable team ID, so transferring leadership retains the same world. Clients see resource 4337. The server uses the private identity for admission, locality, combat, corpse access and redirects. The lease persists while a registered resident or in-flight transfer remains. A vacated lease stops admitting characters and the existing sweeper disposes the world. Retired saved routes resolve to the authored Inferno exit. The character quest store retains the mission across world resets.

This policy has no personal raid lock or progression rule. Current roster membership controls admission and in-place reconnect. A full logout removes the character from the existing roster and can relocate the next login to Inferno. The behavior for a character who voluntarily drops the team while standing inside remains unverified on retail.

The production quest fixture ran the actual Knubot message handlers and kill-credit evaluator against canonical objectives with a transactional test store. The zoning fixture invoked the decoded statel functions through the production item-effect and transfer code. It decoded the teleport and redirect frames and completed the receiving Zone session. The combat fixtures separately executed the original parent and secondary NPC death, corpse and loot paths.

## Encounter audit

The complete canonical spawn census found 71 PF4337 records. Sixty-nine are the hunt's four mob types, one is TWOO, and one is unresolved AOOU at (405.44305, 30.84176, 595.10718), district 0 ordinal 70. The original AOOU level range is 1–200. There is no resolved actor attached to that placement. The three minibosses and the Keeper have no matching authored NPC template and placement in the inspected catalogs. The original items and nanos identify some attacks and quest parts. The exports do not provide the linkage from Yutto answer to encounter activation.

The guide describes four corresponding bomb parts per miniboss, six Keeper beads and optional loot. Boss activation, the partial clear/despawn step, boss corpse rewards, the final assignment trigger and statue Pocket Boss activation remain open. Identity-linked retail activation and death/loot captures would supply the missing actor, placement, progression and reward bindings.

Bugfix 006's death-event bindings remain byte-identical. The production death fixtures cover Vengeful Spirit from Soul Stealer and Vengeful Anima from Voracious Horror, including combat, corpses, item transfers, simultaneous deaths and playfield shutdown. The initial mission objectives match the parent hashes. No mission credit for the two children was established.

## Validation

| Check | Result |
| --- | --- |
| Baseline reproduction | Three failures on Bugfix 006, covering the shared solo destination and both missing Yutto scripts. |
| Focused production-path and regression fixtures | 57 passed. The real Knubot handlers granted all four objectives, delivered the items on the verified counts, and rejected incomplete and failed trades without consuming samples. A successful hand-in consumed all four samples once, set bit 146 and continued at the inside Yutto. |
| Bomb exchange with seeded original items | Filled main inventory and overflow held the earned reward through journal reload. Clearing one slot delivered one QL1 bomb, paid the recorded 400,000 credits once and opened FPIA. The fixture supplied the pieces to isolate the exchange from the absent bosses. |
| Team zoning | Two ordinary teams took the native entrance into distinct private IDs. A non-assigned teammate followed the owner's first entrant. Leadership transfer, a late invite, death and reentry, the native return portal and a new lease immediately after vacancy all passed. Old saved routes resolved to Inferno line 7. Teleport frames exposed resource 4337 to the client. |
| Canonical corpus review | Seven of 3,022 quest definitions changed. Two exact reward tables and four tradeskill recipes were added. The four terminal item IDs, nine entry quest references, spawn counts and unchanged native portals and equipment-death bindings were independently checked. |
| Established gameplay regression suite | 1,085 passed, 37 inherited failures and 11 skipped. The final combined run covered all 57 focused cases and recorded 1,141 passed, 37 inherited failures and 11 skipped. All 37 failure names, messages and first stack frames and all 11 skip names matched the Bugfix 006 baseline. |
| Architecture and runtime catalog | Passed. The first gate rejected a direct objective-earning call. The amended runtime uses the existing completion owner. The rerun passed 45 architecture mutation checks, 19 catalog contract tests, seven intake and source tests and 15 runtime fixtures. It recorded zero new findings and 206 inherited open findings. |
| Four-engine Windows build | Passed. The governed development wrapper verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New and verified 480 restored navigation meshes. The build and combined suite selected GameData manifest 4f86e7bf3583c05f8cf65ac469f573128be45a64b18a3a501a0e1fb9444f3d71. |
| Git integrity | Candidate passed Git connectivity and whitespace checks. The original checkout retained all 103 status entries with the same normalized digest as Bugfix 006. |

The monitored test command was the checkout's development-only `tools\windows_release_contract.cmd run-feature-validation` wrapping `dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1` with the established 60-term regression filter, the six focused selectors and `-p:UseSharedCompilation=false`. The architecture command was `Tools\validate_local.cmd --base b31af3cc4b314cfa102b39e4c332214ffdf63e98`. The same development-only wrapper ran `NewZoneEngineBuild\build.cmd`. Git verification used `git diff --check` and `git fsck --connectivity-only --no-dangling`.

Final runtime validation used commit 91f43468ec24d284360683b18ff3acd6e3c456f0. The final local amendment records results in this report. The 14 scoped validation files total 148,957 bytes and are retained in the integration worktree's ignored `.local/aor-bugfix-007/` directory.

The first baseline run hit a Roslyn CLR crash with shared compilation. A bounded retry disabled shared compilation and capped the process CPU count at four. The baseline tests then reproduced the three gameplay failures. Validation used the monitored runner, subprocess bounds, and 50 GiB free-space reserves.

Official-client validation and a production Keeper-to-final-reward playthrough remain outstanding.
