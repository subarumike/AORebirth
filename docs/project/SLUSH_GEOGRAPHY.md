# Slush to Slush • PF8070

## Proven placement evidence

The two Christmas2018 wearable endpoints 304350 and 304351 in `GameData/items.dat` contain the same 22 ordered OnTerminate actions (53220). Each pair shares the text hash and XYZ. The level operands are 1 and 300 respectively. The original [static spawn catalog](../../GameData/Playfields/8070/Spawns.json) independently supplies one level-1 LE75, “Monsters Spawned”, at 287.86978 / 1.4096003 / 99.59031 in a disconnected room. It remains separate from the mission.

The [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/slush-to-slush-3) establishes the three bosses in order, their attacks, two Dust Brigade guards by Afreet, and examples of the cave population. The retail run links all 22 actors to their original action coordinates within 0.011 m on each horizontal axis. Each actor also has a matching first update and corpse identity. The original keys remain source labels. The S7 keys are private-instance definitions. Each zero-based slot below identifies the original action in both items and remains stable across saves. [H03B](../../GameData/Quests.json) groups these by section. The next section opens through the previous boss’s vortex.

| Slot | Hash | Original X / Y / Z | Section | Local actor | Observed actor |
| ---: | --- | --- | ---: | --- | --- |
| 0 | AFDE | 127 / 8 / 183 | 3 | S7AD | Afreet Deavello |
| 1 | DOBP | 222 / 6 / 102 | 1 | S7DO | Dust Brigade Trooper |
| 2 | DOBP | 130 / 6 / 115 | 3 | S7DO | Dust Brigade Trooper |
| 3 | DOBP | 140 / 7 / 170 | 3 | S7DO | Dust Brigade Trooper, final guard |
| 4 | DOBP | 199 / 6 / 87 | 1 | S7DO | Dust Brigade Trooper |
| 5 | DTBX | 204 / 6 / 72 | 1 | S7DB | Dust Brigade Excavator |
| 6 | DTBX | 212 / 6 / 96 | 1 | S7DB | Dust Brigade Excavator |
| 7 | DTBX | 230 / 6 / 123 | 1 | S7DB | Dust Brigade Excavator |
| 8 | DTBX | 113 / 6 / 148 | 3 | S7DB | Dust Brigade Excavator |
| 9 | DTBX | 110 / 8 / 186 | 3 | S7DB | Dust Brigade Excavator, final guard |
| 10 | EFEW | 286 / 14 / 255 | 2 | S7ME | Malah-Efewel |
| 11 | EFEW | 255 / 6 / 246 | 2 | S7ME | Malah-Efewel |
| 12 | EFEW | 137 / 6 / 149 | 3 | S7ME | Malah-Efewel |
| 13 | EFEW | 225 / 6 / 90 | 1 | S7ME | Malah-Efewel |
| 14 | GDSE | 234 / 5 / 141 | 1 | S7GS | Gelid Spinetooth |
| 15 | GDSE | 216 / 5 / 142 | 1 | S7GS | Gelid Spinetooth |
| 16 | GDSE | 127 / 7 / 142 | 3 | S7GS | Gelid Spinetooth |
| 17 | IEGL | 284 / 24 / 302 | 2 | S7IG | Ice Golem |
| 18 | LHSI | 225 / 7 / 177 | 1 | S7LS | Lethargic Spinetooth |
| 19 | RXXB | 233 / 6 / 244 | 2 | S7IS | Bleeding Shadow |
| 20 | RXXB | 224 / 6 / 255 | 2 | S7IS | Bleeding Shadow |
| 21 | RXXB | 285 / 21 / 273 | 2 | S7IS | Bleeding Shadow |

**Observed.** Nine, six and seven combatants belong to the respective sections. The player was level 220. All 22 actors were level 231. The guard pair is a Trooper at slot 3 and an Excavator at slot 9. The first four EFEW positions carry Malah-Efewel. The three RXXB positions carry Bleeding Shadow. The exact actor properties are in [SLUSH_ACTORS.md](SLUSH_ACTORS.md).

## Travel and terrain

**Observed.** PF665 Dynels.dat contains 304175 at 903.74054 / 18.28613 / 1698.6011. Its active-mission predicate uses H03B and its destination is PF8070 line 73606. The line runs from 198.04353 / 6.02135 / 55.68567 to 203.49843 / 6.32710 / 55.91306. The early exit 304176 at 200.79849 / 6.0202 / 52.95699 returns to 915 / 22 / 1690 in PF665. The Energy Vortex templates share model 226855.

| Observed trigger | Proven OnUse item | Destination X / Y / Z | Target |
| --- | ---: | --- | --- |
| Lethargic Spinetooth dies | 304343 | 226 / 7 / 218 | Ice Golem section |
| Ice Golem dies | 304344 | 127 / 7 / 106 | Afreet section |
| Afreet Deavello dies | 304345 | 418 / 15 / 2225 | Broken Shores, PF665 |

The destination positions and progression order support this assignment. Holiday Nightmare 304337–339 reference EVVR, EOVR and EOVT. The association between those raw codes and individual portal models remains unverified.

**Observed on the navigation mesh.** Floor heights near the three bosses are about 6.32, 23.40 and 8.02. Sampling X/Z alone can select an overhead surface. Slots 2 and 20 fall just outside the lower polygons. Nearby on-floor points are 130 / 6.60 / 114.6 and 223.9 / 6.06 / 255. Narrow mesh breaks occur around 201 / 6 / 92, 264 / 6 / 257 and 127 / 6 / 164. Slot 13 lies in a shallow pocket beside a further break near 220 / 6 / 93. These are short local crossings, distinct from travel between sections.

## Admission, progression and recovery

**Observed.** H03B presents QAS 105435, a 24-hour non-deletable kill task targeting AFDE, with a PF665 journal marker at 904 / 0 / 1693. The separate physical entrance stays at its native coordinates. The assignment was already active at the beginning of the run. The final kill closes the assignment before exit and starts the 20-minute non-deletable QAS 105436. The timer remains after the return vortex. There is no separate observed hand-in or prize.

**Inferred.** The local repeat policy blocks the Santa dialogue and assignment until the timer expires. Both timer and completion timestamp are checked. If the timer was interrupted during publication, login restores the remaining time from the completed quest. The timer itself never grants entry.

The normal character quest row stores one bit per credited slot. Preserve these slot numbers across content edits. The separate terminal count is 2 raised to the number of sites. The journal projects the final kill target and waypoint. The server uses the instance entrance predicate and slot mask internally. The kill participant and exact actor must match the private playfield before the quest service saves the bit. A pending research award defers the credited kill until the persistence gate reopens. A failure to record the kill withholds spoils and permits recovery by reentry. The ordinary mission completion transaction handles the final state.

An existing instance keeps its simulation through a link interruption. A fresh entry starts at the original landing. Cleared sections reopen with their vortex. In an unfinished section only the uncredited actors spawn. The provisional actor level rounds 1.05 times the owner level at stage entry to nearest, ties up, bounded to 1–300. Active fights, transient terrain and unlooted corpses last only as long as the live instance. The original entrance exit, death recovery and seasonal evacuation use the nearby exterior landing. The final vortex uses its own destination.

## Hazard placement and capture gaps

**Proven in client data.** Cryo Blast 304323 calls 304324 within 10 metres. Freezing Wind equipment 304353 references 304354, which applies 304355 and 304356 within 5 metres. The latter reduces Run Speed by 2,000 for three seconds. Devo, Rocky and Spyro loops 304347–349 have 10, 13 and 15 second durations and health predicates. Their signals do not encode individual hazard positions.

**Observed.** The Ice Golem released four simultaneous Unnatural Ice actors and Afreet released two sets of five about ten seconds apart. Their respective visible intervals were approximately ten and eight seconds. Cold damage and slows persisted after the Ice Golem died. Afreet's second group also persisted. One wave of eight Frostburn markers was followed by fifteen more, with three short-lived Frostfire initiators in total. The twenty-three corresponding ground objects used Punishment 304335. Its native OnEnter Hit subtracts 15% health. The direct Cryo Blast 304324 is a separate 8% cold attack seen from Excavators and Afreet.

**Inferred.** Spinetooth rotates the existing four directions every fifteen seconds with a four-second warning. The first room's specific warning geometry remains provisional. The Ice Golem interval is thirteen seconds. The first pulse occurs two seconds after spawning and the next two are four seconds apart. Afreet's five-point group repeats every ten seconds with three pulses beginning immediately and repeating every four seconds. In both rooms one eligible point in a group applies one damage and slow attempt per pulse. Existing independent emitters finish after boss death. No subsequent waves start. Moving to the next section, death, eviction, evasion and teardown clear remaining entities and owned effects.

**Inferred.** Afreet's central and side warning groups start 1.25 and 3.25 seconds into each ten-second cycle. Each produces short-lived origins, level-300 Frostburn indicators, then a separate 1.65-second ground contact after 2.1 seconds. The radius is 2.5 metres. Contact requires entry, overlapping points do not stack and continuous occupancy does not retrigger the hit. The visual lifetime is 4.35 seconds. All intervals, coordinates and radii are editable in H03B. The separate pull within 30 metres and stun 128221 remain provisional. The recording did not show a separate mid-fight teleport. The pull still requires separation and cannot chain-stun a stationary target already touching the boss.
