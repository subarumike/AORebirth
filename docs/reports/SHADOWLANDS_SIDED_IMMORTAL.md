# Shadowlands sided NPC spawn protection

Base `5f1df7e4e8a27f5d2d059eebf53363d80f898577`. These are server and packet checks. Original client rendering remains unverified.

## Scope and findings

**Proven.** The blue-name flag inferred permanent NoCombat for 31 of the 43 existing NPCs. The other 12 admitted incoming attacks from spawn. The existing fighting restriction on the wearer only stops outgoing combat. The policy selects the initial self-cast from equipment 242892, nano 242890. It lasts 38,000 centiseconds (380 seconds). Only selected templates gain the two-way gate. The active nano supplies the deadline and the client countdown.

**Proven.** Cell sleep during the corpse swap could save a dead actor as a living spawn before the respawn callback. A protected template now waits for the normal corpse swap before the cell takes its survivor snapshot.

No placement records, raw template equipment, quest definitions, suppression gas, respawn probabilities, faction or loot tables changed. The materialized equipment copy adds one pair only on bands missing it. No Inferno paths are selected. Lux-Wel resolves to Lux-Wei, Gill to Gil, and Prophet Yutt Thrak occurs once. The table uses canonical spelling and punctuation.

## Per-NPC results

Each location is playfield/zero-based row in Spawns.json. Blue means inferred NoCombat. Open means the base actor allowed incoming attacks subject to gas. Existing and Added describe the protection equipment on the resolved actor. All listed NPCs reject attacks at spawn, then allow combat when Immortal expires, subject to suppression gas.

| NPC | Hash | Level bands | Locations | Before | Pair | Lifecycle |
| --- | --- | --- | --- | --- | --- | --- |
| Ecclesiast Aban Fala | ECAB | 40 | 4312/356 | Blue | Added | Pass |
| Sipius Aban Lux-Wei | SUAA | 40 | 4676/8 | Open | Existing | Pass |
| Prophet Yutt Thrak | PRYU | 40 | 4311/182 | Blue | Added | Pass |
| Ecclesiast Enel Gil | ECEE | 85 | 4542/192, 4621/193 | Blue | Added | Pass |
| Devoted Enel Thar-Ilad | DEEE | 70 | 4542/193, 4621/99 | Blue | Existing | Pass |
| Diviner Enel Wei-Nuir | EWWN | 70 | 4542/195, 4621/192 | Blue | Existing | Pass |
| Sipius Enel Mara-Ilad | SIEM | 70 | 4542/203, 4621/191 | Blue | Added | Pass |
| Devoted Enel Cama-Lux | DOEL | 70 | 4505/253, 4540/478 | Blue | Existing | Pass |
| Diviner Enel Thar-Thar | DIEN | 70 | 4505/254, 4540/479 | Blue | Existing | Pass |
| Watcher Enel Ulma-Thar | WTEL | 70 | 4543/852 | Blue | Existing | Pass |
| Acolyte Enel Wei | ACEN | 70 | 4504/299, 4541/427 | Blue | Existing | Pass |
| Forrester Enel Aban | FOEN | 70 | 4678/6 | Blue | Added | Pass |
| Sipius Enel Lux-Mara | SUEL | 70 | 4543/851 | Open | Existing | Pass |
| Devoted Enel Ilad-Ulma | DVEI | 70 | 4543/850 | Open | Added | Pass |
| Watcher Enel Hume-Yeol | WAEL | 70 | 4505/256, 4540/481 | Open | Existing | Pass |
| Sipius Enel Gil-Gil | SIEE | 70 | 4505/255, 4540/480 | Open | Existing | Pass |
| Watcher Enel Mara-Cama | WTEE | 70 | 4542/314, 4621/154 | Open | Existing | Pass |
| Fortuitous Jorr-Fes Shere | FOJO | 70 | 4544/884 | Blue | Existing | Pass |
| Hypnagogic Wox-Xum Shere | HYWO | 70 | 4544/883 | Open | Existing | Pass |
| Follower Chi-Nar Shere | FOCH | 70 | 4544/882 | Open | Existing | Pass |
| Fortuitous Hes-Man Shere | FRHE | 70 | 4543/323, 4622/67 | Open | Existing | Pass |
| Hypnagogic Ixi-Bhotaar Shere | HYIX | 70 | 4543/1166, 4622/207 | Open | Existing | Pass |
| Visionist Dom-Xum Shere | VIDO | 70 | 4543/322, 4622/208, 4630/208 | Blue | Existing | Pass |
| Follower Yutt-Ixi Shere | FLYI | 70 | 4543/321 | Blue | Existing | Pass |
| Fortuitous Pi-Zul Shere | FOPI | 70 | 4544/512, 4622/177 | Open | Existing | Pass |
| Follower Man-Wox Shere | FL1M | 70 | 4544/508, 4622/85 | Blue | Existing | Pass |
| Prophet Nar Shere | PPNS | 85 | 4544/507, 4622/209 | Blue | Added | Pass |
| Visionist Jorr-Dom Shere | VIJO | 70 | 4544/511 | Blue | Existing | Pass |
| Hypnagogic Xum-Ixi Shere | XUSH | 70 | 4544/506 | Blue | Existing | Pass |
| Ardent Pi Shere | ADPI | 70 | 4504/89, 4541/147 | Blue | Existing | Pass |
| Ecclesiast Ocra Lux | ECOC | 130 | 4623/197 | Blue | Added | Pass |
| Diviner Ocra Bela-Ilad | DIOC | 120, 125, 130 | 4623/196 | Blue | Added | Pass |
| Sipius Ocra Nuir-Cama | SIOA | 100 | 4682/7 | Blue | Added | Pass |
| Prophet Eckel Roch | POEC | 130 | 4624/213 | Blue | Added | Pass |
| Hypnagogic Urga-Xum Roch | HYUA | 100 | 4683/3 | Blue | Existing | Pass |
| Prophet Man Dal | POMN | 160 | 4626/209 | Blue | Added | Pass |
| Visionist Bhotaar-Hes Dal | VIBT | 140 | 4686/1 | Blue | Existing | Pass |
| Ecclesiast Gil Jha | ECGI | 160 | 4625/192 | Blue | Existing | Pass |
| Sipius Gil Ilad-Ulma | SIGI | 150, 155, 160 | 4625/191 | Blue | Added | Pass |
| Diviner Gil Yeol-Ulma | DNGL | 140, 145, 150 | 4684/10 | Blue | Added | Pass |
| Devoted Cama Gil-Lux | DECA | 170, 175, 180 | 4627/98 | Blue | Existing | Pass |
| Patriarch Prophet Nar Van | SPPU | 185 | 4628/83 | Open | Added | Pass |
| Follower Yutt-Pi Van | FLYT | 170, 175, 180 | 4628/84 | Blue | Added | Pass |

## Validation boundaries

- The 43 placement tests cover all 61 rows in 24 playfields. They use the real hash spawn system, item reader and nano clock. The test advances time to just before and at expiry, checks the spawn packet and outgoing Flags update, and exercises rebase, sleep, wake, combat in both directions, player damage, death, corpse opening, cooldown and fresh protection. A corpse can legitimately have no items. For the 14 probabilistic placements the respawn case supplies a successful roll after testing the deadline.
- PF4676, PF4678, PF4682, PF4683, PF4684 and PF4686 have 100% suppression gas. Tests assert continued rejection there after expiry. Only the isolated fixture then supplies normal gas to exercise combat and the corpse lifecycle. The separate band test resolves and expires protection on all 53 bands.
- The protected Watcher Enel Ulma-Thar advances the existing Follow the Trail target objective (3UGW). No new dialogue was authored. This does not establish completion of missing garden quest scripts.
- The ordinary blue-named DVCM and the unselected Prophet PRUR stay outside this policy. The tests also check malformed policy references, a hostile nano, an owned pet, expiry while asleep and sleep during the death animation.

The final focused run passed all 52 cases. Two observer checks (ECAB and SUEL) received the changed Flags stat through a registered session without a replacement spawn packet. Architecture enforcement found zero new issues and 206 inherited findings.

The wider regression run passed 131 of 132 cases, including the first 50 new cases. The same isolated failure, `NpcEquipmentTests.MonsterWeaponsAttackWhileFirstVisualWeaponSendsRightHandInstance` at line 123, reproduced on a clean checkout of the base revision. Its second weapon assertion conflicts with the existing first-weapon-only visual binding. That path and fixture remain unchanged.

## Separate missing encounter content — Acolyte Cama Hume

**Observed.** The retained hash index associates AOCA with Acolyte Cama Hume at level 140. [AO Universe's Cama Garden Key guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/penumbra/cama-garden-key-quest) describes its appearance on the right wall after the Patriarch dies. [The Penumbra guide](https://aquarius.aodb.us/guides/penumbra/index.htm) independently lists the level. The Patriarch is SPPU at PF4628 row 83, level 185.

**Proven gap.** Equipment 240385 on SPPU references nano 240386 on wear. The child is absent in the original nano index and canonical content. PRUR also wears this item. The PMGR group references AOCA, but there is no spawnable AOCA leaf and no PF4628 death-spawn definition. An item name or group reference cannot supply the missing spawn instructions.

**Unverified.** The exact successor event, room transform, delay, lifetime, encounter reset and NPC profile still need a native definition or a capture linking the credited death to the new actor. No replacement, permanent placement or speculative trigger is included.
