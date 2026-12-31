# AOR-NERKO-010 — Provenance and remaining evidence

Phase 9 closes the evidence review against `a90655acb`. It grants no new gameplay bindings. Original captures, individual identities, event references, byte comparisons and validation logs remain private.

## Recording provenance

**OBSERVED** Across 32 sessions, eight profile snapshots from five sessions report GM level 511. The other 50 snapshots from 27 comparison sessions report zero. Both available self-character records from the held group independently show 511. Character continuity connects the five recordings. Shared object identifiers also occur in different contexts, so an identifier by itself cannot establish a shared environment.

**UNVERIFIED** No independent record ties the five sessions to a particular server and build. GM level, account features, allocation patterns and packet shape do not establish origin. The 27 comparison sessions have no equivalent signature flag. This distinction does not authenticate their origin either.

| Recording | Decision | Required evidence |
| --- | --- | --- |
| Foundry | Hold all observations, including the eight-slot corpse | Recording-time environment and build, plus an independent ordinary-character observation |
| Serenity, first short visit | Hold controller interactions | Independent recording origin and owner state for that visit |
| Serenity, second short visit | Hold controller interactions | Independent recording origin and controller state across the interval |
| Serenity, first extended raid | Hold city and ship together | Independent recording origin, instance and ship handoff, including the missing end context |
| Serenity, second extended raid | Hold separately from the first raid | Independent recording origin and handoff with a new identity map for this run |

The five holds cover 15,292 packets including 207 NPC updates. None contributes a new retail rule. Privileged observations remain useful for structural comparisons.

## Packet recovery

**PROVEN** The overlapping transports agree on 1,317,870 packets. Another 21 appear only in the CSV and 31 only in the hex log. The union remains 1,317,922. Each of the 30 missing inbound sequence positions brackets a recorder out-of-memory error. Neither transport nor the companion records provide the missing bodies. A second recording of the same connection and interval could recover them. Repeated adjacent packets cannot.

The offline analyzer previously treated movement mode as a sufficient discriminator for FollowTarget type 2. The native reader and writer instead specify a target identity, a scalar at byte 39, a vector at 43 and a count at 55. That count governs 12-byte vectors starting at 56. The native reader has 30 slots. The offline reader validates the frame and count, rejects truncated or oversized paths, and keeps unexpected trailing bytes as partial evidence. The scalar's gameplay meaning is unknown. The runtime serializer remains unchanged.

| Inbound FollowTarget shape | Frames | Prior full | Revised full |
| --- | ---: | ---: | ---: |
| Type 1 | 2,665 | 2,665 | 2,665 |
| Type 2, empty path | 641 | 641 | 641 |
| Type 2, one point | 60 | 60 | 60 |
| Type 2, two to six points | 228 | 0 | 228 |
| Total | 3,594 | 3,366 | 3,594 |

All 567 newly read path points are in comparison sessions. The 228 frames include 216 companion observations, five recorder observations, four Left Hand of Insanity observations, two Corrupted Hiisi Berserker observations and one Breiflabb Blumbo observation. Neither a target field nor a path proves aggro. The companion observations remain associated with their own actors.

**PROVEN** The character-update formatter mislabeled mask `0x00200000`. The offline label now agrees with the messaging enum's `UnknownFlag2`. Preserve the numeric mask when comparing historical exports. The name `UnknownFlag7` is ambiguous across older exports and the messaging enum. No numeric flags, owner, equipment, health or list boundaries changed.

**UNVERIFIED** All 31 laser and two rift updates retain a verified prefix and a partial tail. One empty count can describe either of two lists. Clearing the material flag in a synthetic control allows full parsing, as does inserting a second empty list. Neither identifies what was sent. A matching writer trace or same-build independently populated lists are needed. No alternate protocol, active nano or absence of nanos is established.

## Remaining observations in priority order

1. Capture a direct Vortexx beacon Use while membership is unchanged, followed by the transfer and arrival. Capture each Watchful Spirit opening, replies and resulting state independently. Inspection alone supplies neither dialogue nor a return route.
2. Compare multiple participants before and after Elder Hall completion, through zoning and attempted reentry. Include ineligible and absent controls, active quest state, actual inventory grants, use, credit and lock expiry. The recorder retained effects after zoning. The observed quest bit stayed clear. A program reference cannot grant an item or establish raid-wide entitlement.
3. Retain three recurring Pyramid destination sequences. Four distinct Blumbo identities in three sessions share one ordered 11-point sequence, with one discontinuity. Obtain the placement's initial step, activation state, interruption and resume behavior. The Left Hand paths also need a triggering event before scripting.
4. Measure target acquisition from a known threat-free state with faction, concealment, visibility, distance and line of sight controlled. Pair approach and withdrawal controls with actual attack messages.
5. Observe uninterrupted spawn ownership through death, removal and replacement. Of 123 respawn reports, 109 have no candidate, seven reuse an identity, four have multiple candidates and three have one different identity. The last three lack an independently established controller. First visibility is insufficient for a timer.
6. Obtain the missing effect bodies, independent loot draw groups and multiplicities, city controller and wave authority, ship eligibility, and paired vendor stock and trade records. Preserve the earlier program, grouping and encounter restrictions until those joins are demonstrated.

No encounter, reward, spawn, movement policy, canonical content or service configuration changes follow from this review.
