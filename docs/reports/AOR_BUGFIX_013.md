# AOR-BUGFIX-013 — The Night Heart symbiant rewards

## Gameplay result

The Night Heart now drops exactly ten different symbiants on every player-earned kill, plus its existing primary reward and any incidental rewards. Its 323-item pool spans Living QL 210 through Intelligent QL 300. Both Pandemonium placements resolve to the same level-285 THNI NPC template (MonsterData 216869). Antenora PF4329 places it at (340.06528, 36.47416, 591.9695), and private Pandemonium PF4389 places it at (340.6, 36.6, 584.9). Combat behavior and corpse ownership follow the existing encounter and loot rules. [Bugfix 009](AOR_BUGFIX_009.md)

## Root cause and source evidence

**Proven.** The level-285 loot band had one 60% roll on ARCFBG, a normal choose-one hash, and one 5% roll on AROTAE, a SpawnAll bundle. The two rows reached the same ten exact item IDs, with repeated paths through the bundle. Only 10 of the 323 eligible templates were reachable. Raising the old row's repeat count would have drawn from the same small pool with replacement. The production hash-to-item path already supports repeated rolls and multi-item bundles for other authored policies.

**Observed.** AO Universe describes ten symbiants starting at QL 200 and reaching QL 300 Intelligent, and AODB lists high-level symbiants and the belts for The Night Heart. The requested Living minimum independently sets this AORebirth pool's floor at QL 210. The eligible names match the original Unit Aban symbiant families Artillery, Control, Extermination, Infantry and Support. The selection excludes Enduring and Growing symbiants, the Xan and Alpha upgrade families, and all unrelated reward definitions. Xan upgrades have their own tradeskill progression. [AO Universe Pandemonium](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2) · [AODB Pandemonium](https://wiki.aodb.us/wiki/Pandemonium#Midway_Boss_-_The_Night_Heart) · [AO Universe Alpha Symbiants](https://www.ao-universe.com/guides/legacy-of-the-xan/tradeskill-guides-2/general-crafting/alpha-symbiants-3)

**Proven item identities.** The original AO Stripdown type 1000020 definition archive supplied all 323 item IDs, full names and stat 54 quality values. The archive and index matched their recorded hashes, and each decoded name and QL equaled the canonical items.dat definition. The final table records the original export ordinal. For example, the original records include QL 300 Intelligent Ear Symbiant, Infantry Unit Aban (235663), QL 300 Intelligent Waist Symbiant, Support Unit Aban (236200), and QL 290 Conscious Right Wrist Symbiant, Infantry Unit Aban (235728). Only 11 of the eligible definitions had direct hash aliases. The fixed pool binds all 323 IDs through the existing item catalog. [235663](https://www.aoindex.com/item/235663) · [236200](https://aoguide.org/db/236200) · [235728](https://www.aoindex.com/item/235728)

**Unverified.** The retained capture inventory has 358 capture rows and the combat metadata index has 34,306 records. The first has no PF4329, PF4389 or Night Heart match, and the second has no named Night Heart match. The boss snapshots consulted in Bugfix 009 establish combat stats and do not supply a retail corpse loot series. No independent record establishes the retail identity-by-identity drop pool or weights. Equal per-identity weighting within the confirmed item and grade range is the provisional AORebirth policy. AO Universe describes a belt or both seeds. The existing AORebirth reward table produces exactly one of three belts or two seeds and this patch preserves that behavior. [AO Universe Pandemonium](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2)

## Implementation and scope

- The existing NPC loot band supports a guaranteed quantity drawn proportionally by positive weight from exact item template IDs. Each selected candidate is removed before the next draw. Item construction uses the selected template's own QL.
- The catalog rejects non-guaranteed or mixed selection policies, impossible quantities, invalid weights, duplicate or overlapping template IDs, and allocations that exceed corpse capacity. Startup and NPC catalog reload check each item ID against the active item catalog. A rejected reload keeps the current NPC catalog.
- The production corpse resolver and GM simulation use the same roll path. Guaranteed allocations reserve slots before legacy loot. An alias or carried copy resolving to an already selected exact identity cannot add a duplicate. Legacy rows on opted-in tables roll in their established relative order, so the three independent Night Heart rows retain their hashes, chances, QL policies and repeat counts. NPC-only kills still forfeit the NPC reward table.
- The baseline census covered 6,249 NPC catalog entries, 16,027 level bands, 11,068 bands with loot and 39,735 rows. It found 39,121 single-roll rows and 614 repeated rows, including 439 at two, 138 at three, 36 at four and one at six. There were 55 references from 51 NPC leaves to 17 root groups with reachable SpawnAll behavior. The repeated and bundle policies already have separate production execution. The audit found no second evidence-supported one-roll defect. The only canonical edit is the THNI loot band. The old shared hash definitions and unrelated encounters, including Zodiac rewards, Albtraum, Razor, Xark and Pocket Boss patterns, retain their authored data.

## Seeded production results

Both revisions ran 250,000 player-earned reward rolls against the live production loot code and the private Pandemonium placement's resolved loadout. Loot rolls used seed 1304389 and hash selection used seed 1304329. The simulation used the same default QL variance as the corpse path.

| Symbiants per corpse | Baseline corpses | Corrected corpses |
| --- | --- | --- |
| 0 | 95,386 | 0 |
| 1 | 142,058 | 0 |
| 9 | 5,027 | 0 |
| 10 | 7,529 | 250,000 |
| Mean | 1.050364 | 10.000000 |
| Identical occurrences beyond the first | 41,012 | 0 |
| Highest total occupied loot slots | 13 | 13 |

The per-corpse inclusion probability for an equally weighted candidate is 10/323, approximately 3.096%. All 323 candidates were observed. Individual candidates appeared 7,447–8,010 times each. The complete matrix includes baseline counts for the ten reachable templates and zeroes for the other 313. Category percentages below are shares of the 2,500,000 corrected symbiant drops.

| Grade and QL | Eligible items | Baseline drops | Corrected drops | Share |
| --- | --- | --- | --- | --- |
| Living (210) | 28 | 0 | 216,158 | 8.646% |
| Persisting (220) | 35 | 0 | 270,381 | 10.815% |
| Vigorous (230) | 23 | 0 | 177,773 | 7.111% |
| Effective (240) | 27 | 26,310 | 209,021 | 8.361% |
| Excited (250) | 31 | 26,226 | 240,104 | 9.604% |
| Vital (260) | 29 | 26,406 | 224,603 | 8.984% |
| Cognizant (270) | 33 | 78,696 | 255,328 | 10.213% |
| Alert (280) | 20 | 26,228 | 155,619 | 6.225% |
| Conscious (290) | 32 | 26,050 | 248,011 | 9.920% |
| Intelligent (300) | 65 | 52,675 | 503,002 | 20.120% |

| Unit family | Eligible items | Baseline drops | Corrected drops | Share |
| --- | --- | --- | --- | --- |
| Artillery | 65 | 78,913 | 503,027 | 20.121% |
| Control | 66 | 0 | 510,817 | 20.433% |
| Extermination | 65 | 78,845 | 502,658 | 20.106% |
| Infantry | 66 | 26,050 | 512,201 | 20.488% |
| Support | 61 | 78,783 | 471,297 | 18.852% |

| Body slot | Eligible items | Baseline drops | Corrected drops | Share |
| --- | --- | --- | --- | --- |
| Brain | 23 | 0 | 177,964 | 7.119% |
| Chest | 25 | 0 | 193,049 | 7.722% |
| Ear | 20 | 26,235 | 154,963 | 6.199% |
| Feet | 26 | 78,766 | 200,583 | 8.023% |
| Left Arm | 27 | 0 | 209,212 | 8.368% |
| Left Hand | 23 | 52,526 | 178,371 | 7.135% |
| Left Wrist | 25 | 0 | 194,463 | 7.779% |
| Ocular | 26 | 0 | 201,422 | 8.057% |
| Right Arm | 26 | 0 | 200,916 | 8.037% |
| Right Hand | 24 | 52,456 | 186,019 | 7.441% |
| Right Wrist | 26 | 26,226 | 201,092 | 8.044% |
| Thigh | 27 | 26,382 | 208,435 | 8.337% |
| Waist | 25 | 0 | 193,511 | 7.740% |

The primary reward appeared exactly once on all 250,000 corpses in each revision. Each configured outcome remains 20% per eligible kill. Counts for the independent incidental rolls are within seeded variation.

| Independent reward | Authored chance | Baseline drops | Corrected drops |
| --- | --- | --- | --- |
| Maar's Red Belt of Double Power (244988) | 20% | 50,160 | 50,169 |
| Maar's Blue Belt of Double Prudence (244989) | 20% | 50,092 | 50,164 |
| Maar's Yellow Belt of Double Speed (244990) | 20% | 49,970 | 50,017 |
| Novictum Seed (246817) | 20% | 49,886 | 49,887 |
| Notum Seed (246818) | 20% | 49,892 | 49,763 |
| The Unknown Path (THUN, 215443) | 25% | 62,263 | 62,911 |
| ARFLWV utility | 5% | 12,476 | 12,627 |

## Production combat and multiplayer validation

**Proven on the production server path.** A player earned the kill on the canonical level-285 boss in PF4329. The normal delayed death callback created the corpse, assigned loot rights and published it to nearby players. Opening the corpse through the GenericCmd handler produced a decoded InventoryUpdate whose slots, IDs and QLs matched all 11 items. Two eligible teammates transferred all ten symbiants and the primary reward through the production item-move handler and inventory transaction service.

An outsider could not open the reserved corpse, and a teammate could not take over while the eligible opener was active. A full destination inventory and an injected pre-commit persistence exception each left the corpse slot and persisted ownership unchanged. Two competing requests against the same item produced one committed transfer. A request against the closed corpse handle failed, and a teammate reopened the corpse and took the remaining items. The test uses the production services and an in-memory persistence stand-in. Official-client gameplay and a live database transaction were outside this local verification.

## Validation commands and results

| Gate | Measured result |
| --- | --- |
| Focused loot, catalog and production corpse tests | 52 passed and one inherited private Rubi-Ka catalog skip. All 11 new test cases passed. |
| Matched regression | 1,255 passed, 37 inherited failures and 11 inherited skips. Failure names, assertion messages, first stack frames and skip names match the baseline. All 323 seeded item counts matched the focused run. |
| Adjacent loot and item catalog regression | 60 passed and 0 skipped. All 32 logged Pocket Boss, Eremite, Novictum and Nippy witnesses matched the retained seeded results exactly. |
| Architecture and catalog | Passed. Runtime content guard, catalog contract, runtime catalog checks and local governance reported zero introduced findings. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New passed. |
| Canonical GameData | Build and regression receipts bind manifest `feba62377d5e20cdbe17a98a204244173e7e52ef18d0837cd3f731ddea9316e1`. The canonical verifier checked 480 meshes and 9,725,113,168 bytes. The packed mesh tree is byte-for-byte unchanged in Git. |
| Git integrity | Whitespace, commit connectivity and the exact one-band GameData change passed. The original checkout retained its 170 unrelated changes. The Effect Conformance and Progression branch tips were preserved. |

The final build, matched comparison and architecture gate ran on `0eb90e7df6f15effb1f485bb76a4fd1f488bd8ba`. The local amendment updates this report only. The existing monitored Windows runner used declared limits of 600 seconds for focused and adjacent tests, 1,050 seconds for matched regression, 780 seconds for architecture, 1,000 seconds for the build, and 850 seconds for canonical verification. Compact evidence is retained under `.local/bugfix-013/` in the integration worktree. No push or deployment was performed.

~~~powershell
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter '<recorded selectors>'
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning checkout>\NewZoneEngineBuild\build.cmd'
python -B Tools/validate_local.py --base 3de6b79d5e18df16941b0e85f32fcc98c4ac66b2 --receipt '<owned receipt>'
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
~~~

## Complete eligible pool

A count is one occurrence on a generated corpse. Grade and body slot are the original template name components. Distinct eligibility is by exact item ID, across all five families.

| Item ID | QL | Grade | Slot | Unit family | Original ordinal | Baseline drops | Corrected drops |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 235610 | 210 | Living | Feet | Artillery | 93916 | 0 | 7,745 |
| 235590 | 210 | Living | Left Hand | Artillery | 93896 | 0 | 7,821 |
| 235539 | 210 | Living | Left Wrist | Artillery | 93845 | 0 | 7,739 |
| 235557 | 210 | Living | Right Hand | Artillery | 93863 | 0 | 7,670 |
| 235504 | 210 | Living | Right Wrist | Artillery | 93810 | 0 | 7,695 |
| 235573 | 210 | Living | Thigh | Artillery | 93879 | 0 | 7,698 |
| 235523 | 210 | Living | Waist | Artillery | 93829 | 0 | 7,561 |
| 236430 | 210 | Living | Left Wrist | Control | 94733 | 0 | 7,812 |
| 236294 | 210 | Living | Ocular | Control | 94598 | 0 | 7,811 |
| 236396 | 210 | Living | Right Wrist | Control | 94699 | 0 | 7,790 |
| 236469 | 210 | Living | Thigh | Control | 94772 | 0 | 7,789 |
| 235879 | 210 | Living | Ear | Extermination | 94184 | 0 | 7,821 |
| 236001 | 210 | Living | Right Hand | Extermination | 94306 | 0 | 7,704 |
| 235692 | 210 | Living | Chest | Infantry | 93998 | 0 | 7,763 |
| 235659 | 210 | Living | Ear | Infantry | 93965 | 0 | 7,780 |
| 235709 | 210 | Living | Left Arm | Infantry | 94015 | 0 | 7,762 |
| 235625 | 210 | Living | Ocular | Infantry | 93931 | 0 | 7,791 |
| 235675 | 210 | Living | Right Arm | Infantry | 93981 | 0 | 7,563 |
| 235776 | 210 | Living | Right Hand | Infantry | 94081 | 0 | 7,672 |
| 235724 | 210 | Living | Right Wrist | Infantry | 94030 | 0 | 7,541 |
| 235741 | 210 | Living | Waist | Infantry | 94047 | 0 | 7,710 |
| 236085 | 210 | Living | Brain | Support | 94389 | 0 | 7,746 |
| 236279 | 210 | Living | Feet | Support | 94583 | 0 | 7,709 |
| 236158 | 210 | Living | Left Arm | Support | 94462 | 0 | 7,768 |
| 236266 | 210 | Living | Left Hand | Support | 94570 | 0 | 7,692 |
| 236071 | 210 | Living | Ocular | Support | 94376 | 0 | 7,788 |
| 236119 | 210 | Living | Right Arm | Support | 94423 | 0 | 7,614 |
| 236247 | 210 | Living | Thigh | Support | 94551 | 0 | 7,603 |
| 235418 | 220 | Persisting | Brain | Artillery | 93724 | 0 | 7,724 |
| 235488 | 220 | Persisting | Left Arm | Artillery | 93794 | 0 | 7,773 |
| 235591 | 220 | Persisting | Left Hand | Artillery | 93897 | 0 | 7,844 |
| 219140 | 220 | Persisting | Ocular | Artillery | 86192 | 0 | 7,825 |
| 235456 | 220 | Persisting | Right Arm | Artillery | 93762 | 0 | 7,605 |
| 235558 | 220 | Persisting | Right Hand | Artillery | 93864 | 0 | 7,891 |
| 236328 | 220 | Persisting | Ear | Control | 94631 | 0 | 7,705 |
| 236502 | 220 | Persisting | Feet | Control | 94805 | 0 | 7,763 |
| 236378 | 220 | Persisting | Left Arm | Control | 94681 | 0 | 7,840 |
| 236431 | 220 | Persisting | Left Wrist | Control | 94734 | 0 | 7,774 |
| 236295 | 220 | Persisting | Ocular | Control | 94599 | 0 | 7,622 |
| 236344 | 220 | Persisting | Right Arm | Control | 94647 | 0 | 7,764 |
| 236453 | 220 | Persisting | Right Hand | Control | 94756 | 0 | 7,682 |
| 236397 | 220 | Persisting | Right Wrist | Control | 94700 | 0 | 7,741 |
| 236470 | 220 | Persisting | Thigh | Control | 94773 | 0 | 7,593 |
| 236417 | 220 | Persisting | Waist | Control | 94720 | 0 | 7,780 |
| 235862 | 220 | Persisting | Brain | Extermination | 94167 | 0 | 7,570 |
| 235914 | 220 | Persisting | Chest | Extermination | 94219 | 0 | 7,583 |
| 236052 | 220 | Persisting | Feet | Extermination | 94357 | 0 | 7,707 |
| 236036 | 220 | Persisting | Left Hand | Extermination | 94341 | 0 | 7,722 |
| 235983 | 220 | Persisting | Left Wrist | Extermination | 94288 | 0 | 7,685 |
| 236002 | 220 | Persisting | Right Hand | Extermination | 94307 | 0 | 7,842 |
| 235693 | 220 | Persisting | Chest | Infantry | 93999 | 0 | 7,582 |
| 235710 | 220 | Persisting | Left Arm | Infantry | 94016 | 0 | 7,822 |
| 235626 | 220 | Persisting | Ocular | Infantry | 93932 | 0 | 7,771 |
| 235676 | 220 | Persisting | Right Arm | Infantry | 93982 | 0 | 7,808 |
| 235777 | 220 | Persisting | Right Hand | Infantry | 94082 | 0 | 7,706 |
| 235794 | 220 | Persisting | Thigh | Infantry | 94099 | 0 | 7,687 |
| 235742 | 220 | Persisting | Waist | Infantry | 94048 | 0 | 7,702 |
| 236086 | 220 | Persisting | Brain | Support | 94390 | 0 | 7,660 |
| 236106 | 220 | Persisting | Ear | Support | 94410 | 0 | 7,785 |
| 236267 | 220 | Persisting | Left Hand | Support | 94571 | 0 | 7,678 |
| 236216 | 220 | Persisting | Left Wrist | Support | 94520 | 0 | 7,730 |
| 236180 | 220 | Persisting | Right Wrist | Support | 94484 | 0 | 7,698 |
| 236198 | 220 | Persisting | Waist | Support | 94502 | 0 | 7,717 |
| 235489 | 230 | Vigorous | Left Arm | Artillery | 93795 | 0 | 7,707 |
| 235540 | 230 | Vigorous | Left Wrist | Artillery | 93846 | 0 | 7,892 |
| 219137 | 230 | Vigorous | Ocular | Artillery | 86189 | 0 | 7,631 |
| 235559 | 230 | Vigorous | Right Hand | Artillery | 93865 | 0 | 7,714 |
| 235505 | 230 | Vigorous | Right Wrist | Artillery | 93811 | 0 | 7,744 |
| 235574 | 230 | Vigorous | Thigh | Artillery | 93880 | 0 | 7,668 |
| 236379 | 230 | Vigorous | Left Arm | Control | 94682 | 0 | 7,713 |
| 236432 | 230 | Vigorous | Left Wrist | Control | 94735 | 0 | 7,604 |
| 236345 | 230 | Vigorous | Right Arm | Control | 94648 | 0 | 7,840 |
| 236398 | 230 | Vigorous | Right Wrist | Control | 94701 | 0 | 7,642 |
| 235863 | 230 | Vigorous | Brain | Extermination | 94168 | 0 | 7,695 |
| 235880 | 230 | Vigorous | Ear | Extermination | 94185 | 0 | 7,745 |
| 236003 | 230 | Vigorous | Right Hand | Extermination | 94308 | 0 | 7,719 |
| 235950 | 230 | Vigorous | Right Wrist | Extermination | 94255 | 0 | 7,637 |
| 235963 | 230 | Vigorous | Waist | Extermination | 94268 | 0 | 7,692 |
| 235812 | 230 | Vigorous | Left Hand | Infantry | 94117 | 0 | 7,661 |
| 235627 | 230 | Vigorous | Ocular | Infantry | 93933 | 0 | 7,650 |
| 235677 | 230 | Vigorous | Right Arm | Infantry | 93983 | 0 | 7,751 |
| 235743 | 230 | Vigorous | Waist | Infantry | 94049 | 0 | 7,881 |
| 236087 | 230 | Vigorous | Brain | Support | 94391 | 0 | 7,912 |
| 236232 | 230 | Vigorous | Right Hand | Support | 94536 | 0 | 7,774 |
| 236181 | 230 | Vigorous | Right Wrist | Support | 94485 | 0 | 7,757 |
| 236248 | 230 | Vigorous | Thigh | Support | 94552 | 0 | 7,744 |
| 235611 | 240 | Effective | Feet | Artillery | 93917 | 26,310 | 7,741 |
| 235490 | 240 | Effective | Left Arm | Artillery | 93796 | 0 | 7,878 |
| 235592 | 240 | Effective | Left Hand | Artillery | 93898 | 0 | 7,586 |
| 235560 | 240 | Effective | Right Hand | Artillery | 93866 | 0 | 7,680 |
| 235506 | 240 | Effective | Right Wrist | Artillery | 93812 | 0 | 7,833 |
| 236362 | 240 | Effective | Chest | Control | 94665 | 0 | 7,705 |
| 236380 | 240 | Effective | Left Arm | Control | 94683 | 0 | 7,828 |
| 236486 | 240 | Effective | Left Hand | Control | 94789 | 0 | 7,792 |
| 236433 | 240 | Effective | Left Wrist | Control | 94736 | 0 | 7,634 |
| 236296 | 240 | Effective | Ocular | Control | 94600 | 0 | 7,760 |
| 236346 | 240 | Effective | Right Arm | Control | 94649 | 0 | 7,678 |
| 236053 | 240 | Effective | Feet | Extermination | 94358 | 0 | 7,713 |
| 236037 | 240 | Effective | Left Hand | Extermination | 94342 | 0 | 7,835 |
| 235845 | 240 | Effective | Ocular | Extermination | 94150 | 0 | 7,716 |
| 235896 | 240 | Effective | Right Arm | Extermination | 94201 | 0 | 7,730 |
| 236020 | 240 | Effective | Thigh | Extermination | 94325 | 0 | 7,731 |
| 235964 | 240 | Effective | Waist | Extermination | 94269 | 0 | 7,683 |
| 235829 | 240 | Effective | Feet | Infantry | 94134 | 0 | 7,749 |
| 235761 | 240 | Effective | Left Wrist | Infantry | 94066 | 0 | 7,699 |
| 235678 | 240 | Effective | Right Arm | Infantry | 93984 | 0 | 7,873 |
| 235744 | 240 | Effective | Waist | Infantry | 94050 | 0 | 7,767 |
| 236137 | 240 | Effective | Chest | Support | 94441 | 0 | 7,743 |
| 236107 | 240 | Effective | Ear | Support | 94411 | 0 | 7,734 |
| 236280 | 240 | Effective | Feet | Support | 94584 | 0 | 7,742 |
| 236159 | 240 | Effective | Left Arm | Support | 94463 | 0 | 7,761 |
| 236120 | 240 | Effective | Right Arm | Support | 94424 | 0 | 7,696 |
| 236249 | 240 | Effective | Thigh | Support | 94553 | 0 | 7,734 |
| 235419 | 250 | Excited | Brain | Artillery | 93725 | 0 | 7,731 |
| 235472 | 250 | Excited | Chest | Artillery | 93778 | 0 | 7,762 |
| 235612 | 250 | Excited | Feet | Artillery | 93918 | 0 | 7,737 |
| 235593 | 250 | Excited | Left Hand | Artillery | 93899 | 0 | 7,775 |
| 235507 | 250 | Excited | Right Wrist | Artillery | 93813 | 26,226 | 7,645 |
| 235575 | 250 | Excited | Thigh | Artillery | 93881 | 0 | 7,806 |
| 236312 | 250 | Excited | Brain | Control | 94615 | 0 | 7,736 |
| 236363 | 250 | Excited | Chest | Control | 94666 | 0 | 7,823 |
| 236503 | 250 | Excited | Feet | Control | 94806 | 0 | 7,618 |
| 236381 | 250 | Excited | Left Arm | Control | 94684 | 0 | 7,638 |
| 236487 | 250 | Excited | Left Hand | Control | 94790 | 0 | 7,707 |
| 236434 | 250 | Excited | Left Wrist | Control | 94737 | 0 | 7,763 |
| 236454 | 250 | Excited | Right Hand | Control | 94757 | 0 | 7,625 |
| 236471 | 250 | Excited | Thigh | Control | 94774 | 0 | 7,807 |
| 235864 | 250 | Excited | Brain | Extermination | 94169 | 0 | 7,815 |
| 235915 | 250 | Excited | Chest | Extermination | 94220 | 0 | 7,654 |
| 235881 | 250 | Excited | Ear | Extermination | 94186 | 0 | 7,664 |
| 235932 | 250 | Excited | Left Arm | Extermination | 94237 | 0 | 7,723 |
| 235984 | 250 | Excited | Left Wrist | Extermination | 94289 | 0 | 7,790 |
| 235897 | 250 | Excited | Right Arm | Extermination | 94202 | 0 | 7,625 |
| 235965 | 250 | Excited | Waist | Extermination | 94270 | 0 | 7,849 |
| 235660 | 250 | Excited | Ear | Infantry | 93966 | 0 | 7,856 |
| 235628 | 250 | Excited | Ocular | Infantry | 93934 | 0 | 7,758 |
| 235679 | 250 | Excited | Right Arm | Infantry | 93985 | 0 | 7,881 |
| 235778 | 250 | Excited | Right Hand | Infantry | 94083 | 0 | 7,756 |
| 235725 | 250 | Excited | Right Wrist | Infantry | 94031 | 0 | 7,838 |
| 235795 | 250 | Excited | Thigh | Infantry | 94100 | 0 | 7,851 |
| 236088 | 250 | Excited | Brain | Support | 94392 | 0 | 7,683 |
| 236139 | 250 | Excited | Chest | Support | 94443 | 0 | 7,682 |
| 236072 | 250 | Excited | Ocular | Support | 94377 | 0 | 7,733 |
| 236250 | 250 | Excited | Thigh | Support | 94554 | 0 | 7,773 |
| 235420 | 260 | Vital | Brain | Artillery | 93726 | 0 | 7,785 |
| 235473 | 260 | Vital | Chest | Artillery | 93779 | 0 | 7,691 |
| 235438 | 260 | Vital | Ear | Artillery | 93744 | 0 | 7,704 |
| 235594 | 260 | Vital | Left Hand | Artillery | 93900 | 0 | 7,695 |
| 235524 | 260 | Vital | Waist | Artillery | 93830 | 0 | 7,783 |
| 236329 | 260 | Vital | Ear | Control | 94632 | 0 | 7,659 |
| 236382 | 260 | Vital | Left Arm | Control | 94685 | 0 | 7,764 |
| 236435 | 260 | Vital | Left Wrist | Control | 94738 | 0 | 7,822 |
| 236347 | 260 | Vital | Right Arm | Control | 94650 | 0 | 7,663 |
| 236399 | 260 | Vital | Right Wrist | Control | 94702 | 0 | 7,891 |
| 236418 | 260 | Vital | Waist | Control | 94721 | 0 | 7,784 |
| 235916 | 260 | Vital | Chest | Extermination | 94221 | 0 | 7,704 |
| 236054 | 260 | Vital | Feet | Extermination | 94359 | 0 | 7,717 |
| 235898 | 260 | Vital | Right Arm | Extermination | 94203 | 0 | 7,624 |
| 235966 | 260 | Vital | Waist | Extermination | 94271 | 0 | 7,801 |
| 235694 | 260 | Vital | Chest | Infantry | 94000 | 0 | 7,651 |
| 235830 | 260 | Vital | Feet | Infantry | 94135 | 0 | 7,833 |
| 235711 | 260 | Vital | Left Arm | Infantry | 94017 | 0 | 7,767 |
| 235629 | 260 | Vital | Ocular | Infantry | 93935 | 0 | 7,780 |
| 235779 | 260 | Vital | Right Hand | Infantry | 94084 | 0 | 7,891 |
| 235726 | 260 | Vital | Right Wrist | Infantry | 94032 | 0 | 7,743 |
| 235796 | 260 | Vital | Thigh | Infantry | 94101 | 0 | 7,736 |
| 236089 | 260 | Vital | Brain | Support | 94393 | 0 | 7,596 |
| 236140 | 260 | Vital | Chest | Support | 94444 | 0 | 7,653 |
| 236161 | 260 | Vital | Left Arm | Support | 94465 | 0 | 7,923 |
| 236073 | 260 | Vital | Ocular | Support | 94378 | 0 | 7,807 |
| 236121 | 260 | Vital | Right Arm | Support | 94425 | 0 | 7,711 |
| 236233 | 260 | Vital | Right Hand | Support | 94537 | 26,406 | 7,819 |
| 236182 | 260 | Vital | Right Wrist | Support | 94486 | 0 | 7,606 |
| 235439 | 270 | Cognizant | Ear | Artillery | 93745 | 0 | 7,719 |
| 235595 | 270 | Cognizant | Left Hand | Artillery | 93901 | 0 | 7,892 |
| 235541 | 270 | Cognizant | Left Wrist | Artillery | 93847 | 0 | 7,720 |
| 235508 | 270 | Cognizant | Right Wrist | Artillery | 93814 | 0 | 7,785 |
| 235576 | 270 | Cognizant | Thigh | Artillery | 93882 | 0 | 7,702 |
| 236313 | 270 | Cognizant | Brain | Control | 94616 | 0 | 7,893 |
| 236364 | 270 | Cognizant | Chest | Control | 94667 | 0 | 7,760 |
| 236330 | 270 | Cognizant | Ear | Control | 94633 | 0 | 7,838 |
| 236504 | 270 | Cognizant | Feet | Control | 94807 | 0 | 7,810 |
| 236383 | 270 | Cognizant | Left Arm | Control | 94686 | 0 | 7,701 |
| 236297 | 270 | Cognizant | Ocular | Control | 94601 | 0 | 7,717 |
| 236348 | 270 | Cognizant | Right Arm | Control | 94651 | 0 | 7,780 |
| 236400 | 270 | Cognizant | Right Wrist | Control | 94703 | 0 | 7,775 |
| 236419 | 270 | Cognizant | Waist | Control | 94722 | 0 | 7,741 |
| 235865 | 270 | Cognizant | Brain | Extermination | 94170 | 0 | 7,745 |
| 235882 | 270 | Cognizant | Ear | Extermination | 94187 | 26,235 | 7,819 |
| 236055 | 270 | Cognizant | Feet | Extermination | 94360 | 0 | 7,640 |
| 235933 | 270 | Cognizant | Left Arm | Extermination | 94238 | 0 | 7,826 |
| 235985 | 270 | Cognizant | Left Wrist | Extermination | 94290 | 0 | 7,781 |
| 235846 | 270 | Cognizant | Ocular | Extermination | 94151 | 0 | 7,780 |
| 236021 | 270 | Cognizant | Thigh | Extermination | 94326 | 26,382 | 7,518 |
| 235695 | 270 | Cognizant | Chest | Infantry | 94001 | 0 | 7,800 |
| 235661 | 270 | Cognizant | Ear | Infantry | 93967 | 0 | 7,781 |
| 235831 | 270 | Cognizant | Feet | Infantry | 94136 | 0 | 7,621 |
| 235712 | 270 | Cognizant | Left Arm | Infantry | 94018 | 0 | 7,687 |
| 235813 | 270 | Cognizant | Left Hand | Infantry | 94118 | 0 | 7,648 |
| 235797 | 270 | Cognizant | Thigh | Infantry | 94102 | 0 | 7,885 |
| 236141 | 270 | Cognizant | Chest | Support | 94445 | 0 | 7,600 |
| 236281 | 270 | Cognizant | Feet | Support | 94585 | 26,079 | 7,593 |
| 236162 | 270 | Cognizant | Left Arm | Support | 94466 | 0 | 7,573 |
| 236217 | 270 | Cognizant | Left Wrist | Support | 94521 | 0 | 7,823 |
| 236122 | 270 | Cognizant | Right Arm | Support | 94426 | 0 | 7,708 |
| 236234 | 270 | Cognizant | Right Hand | Support | 94538 | 0 | 7,667 |
| 235542 | 280 | Alert | Left Wrist | Artillery | 93848 | 0 | 7,840 |
| 235561 | 280 | Alert | Right Hand | Artillery | 93867 | 0 | 7,865 |
| 235577 | 280 | Alert | Thigh | Artillery | 93883 | 0 | 7,758 |
| 235525 | 280 | Alert | Waist | Artillery | 93831 | 0 | 7,702 |
| 236365 | 280 | Alert | Chest | Control | 94668 | 0 | 7,683 |
| 236488 | 280 | Alert | Left Hand | Control | 94791 | 0 | 7,689 |
| 236298 | 280 | Alert | Ocular | Control | 94602 | 0 | 7,690 |
| 235934 | 280 | Alert | Left Arm | Extermination | 94239 | 0 | 7,868 |
| 236038 | 280 | Alert | Left Hand | Extermination | 94343 | 26,228 | 7,725 |
| 235986 | 280 | Alert | Left Wrist | Extermination | 94291 | 0 | 7,854 |
| 235847 | 280 | Alert | Ocular | Extermination | 94152 | 0 | 7,806 |
| 235899 | 280 | Alert | Right Arm | Extermination | 94204 | 0 | 7,827 |
| 235967 | 280 | Alert | Waist | Extermination | 94272 | 0 | 7,719 |
| 235644 | 280 | Alert | Brain | Infantry | 93950 | 0 | 7,814 |
| 235662 | 280 | Alert | Ear | Infantry | 93968 | 0 | 7,824 |
| 235630 | 280 | Alert | Ocular | Infantry | 93936 | 0 | 7,828 |
| 235727 | 280 | Alert | Right Wrist | Infantry | 94033 | 0 | 7,694 |
| 236090 | 280 | Alert | Brain | Support | 94394 | 0 | 7,889 |
| 236282 | 280 | Alert | Feet | Support | 94586 | 0 | 7,703 |
| 236199 | 280 | Alert | Waist | Support | 94503 | 0 | 7,841 |
| 235421 | 290 | Conscious | Brain | Artillery | 93727 | 0 | 7,699 |
| 235474 | 290 | Conscious | Chest | Artillery | 93780 | 0 | 7,673 |
| 235613 | 290 | Conscious | Feet | Artillery | 93919 | 0 | 7,697 |
| 235491 | 290 | Conscious | Left Arm | Artillery | 93797 | 0 | 7,715 |
| 235543 | 290 | Conscious | Left Wrist | Artillery | 93849 | 0 | 7,856 |
| 219138 | 290 | Conscious | Ocular | Artillery | 86190 | 0 | 7,802 |
| 235578 | 290 | Conscious | Thigh | Artillery | 93884 | 0 | 7,865 |
| 235526 | 290 | Conscious | Waist | Artillery | 93832 | 0 | 7,698 |
| 236436 | 290 | Conscious | Left Wrist | Control | 94739 | 0 | 7,752 |
| 236401 | 290 | Conscious | Right Wrist | Control | 94704 | 0 | 7,697 |
| 236472 | 290 | Conscious | Thigh | Control | 94775 | 0 | 7,564 |
| 235917 | 290 | Conscious | Chest | Extermination | 94222 | 0 | 7,818 |
| 236056 | 290 | Conscious | Feet | Extermination | 94361 | 0 | 7,708 |
| 236039 | 290 | Conscious | Left Hand | Extermination | 94344 | 0 | 7,740 |
| 235848 | 290 | Conscious | Ocular | Extermination | 94153 | 0 | 7,714 |
| 235900 | 290 | Conscious | Right Arm | Extermination | 94205 | 0 | 7,585 |
| 236004 | 290 | Conscious | Right Hand | Extermination | 94309 | 0 | 7,813 |
| 235951 | 290 | Conscious | Right Wrist | Extermination | 94256 | 0 | 7,821 |
| 236022 | 290 | Conscious | Thigh | Extermination | 94327 | 0 | 7,691 |
| 235968 | 290 | Conscious | Waist | Extermination | 94273 | 0 | 7,747 |
| 235645 | 290 | Conscious | Brain | Infantry | 93951 | 0 | 7,804 |
| 235832 | 290 | Conscious | Feet | Infantry | 94137 | 0 | 7,790 |
| 235814 | 290 | Conscious | Left Hand | Infantry | 94119 | 0 | 7,637 |
| 235762 | 290 | Conscious | Left Wrist | Infantry | 94067 | 0 | 7,929 |
| 235780 | 290 | Conscious | Right Hand | Infantry | 94085 | 26,050 | 7,928 |
| 235728 | 290 | Conscious | Right Wrist | Infantry | 94034 | 0 | 7,844 |
| 235745 | 290 | Conscious | Waist | Infantry | 94051 | 0 | 7,782 |
| 236142 | 290 | Conscious | Chest | Support | 94446 | 0 | 7,838 |
| 236283 | 290 | Conscious | Feet | Support | 94587 | 0 | 7,693 |
| 236163 | 290 | Conscious | Left Arm | Support | 94467 | 0 | 7,713 |
| 236123 | 290 | Conscious | Right Arm | Support | 94427 | 0 | 7,623 |
| 236251 | 290 | Conscious | Thigh | Support | 94555 | 0 | 7,775 |
| 235422 | 300 | Intelligent | Brain | Artillery | 93728 | 0 | 7,492 |
| 235475 | 300 | Intelligent | Chest | Artillery | 93781 | 0 | 7,795 |
| 235440 | 300 | Intelligent | Ear | Artillery | 93746 | 0 | 7,447 |
| 235614 | 300 | Intelligent | Feet | Artillery | 93920 | 26,377 | 7,719 |
| 235492 | 300 | Intelligent | Left Arm | Artillery | 93798 | 0 | 7,666 |
| 235596 | 300 | Intelligent | Left Hand | Artillery | 93902 | 0 | 8,010 |
| 235544 | 300 | Intelligent | Left Wrist | Artillery | 93850 | 0 | 7,937 |
| 219139 | 300 | Intelligent | Ocular | Artillery | 86191 | 0 | 7,633 |
| 235457 | 300 | Intelligent | Right Arm | Artillery | 93763 | 0 | 7,830 |
| 235562 | 300 | Intelligent | Right Hand | Artillery | 93868 | 0 | 7,692 |
| 235509 | 300 | Intelligent | Right Wrist | Artillery | 93815 | 0 | 7,629 |
| 235579 | 300 | Intelligent | Thigh | Artillery | 93885 | 0 | 7,695 |
| 235527 | 300 | Intelligent | Waist | Artillery | 93833 | 0 | 7,715 |
| 236314 | 300 | Intelligent | Brain | Control | 94617 | 0 | 7,628 |
| 236366 | 300 | Intelligent | Chest | Control | 94669 | 0 | 7,812 |
| 236331 | 300 | Intelligent | Ear | Control | 94634 | 0 | 7,674 |
| 236505 | 300 | Intelligent | Feet | Control | 94808 | 0 | 7,678 |
| 236384 | 300 | Intelligent | Left Arm | Control | 94687 | 0 | 7,780 |
| 236489 | 300 | Intelligent | Left Hand | Control | 94792 | 0 | 7,862 |
| 236437 | 300 | Intelligent | Left Wrist | Control | 94740 | 0 | 7,569 |
| 236299 | 300 | Intelligent | Ocular | Control | 94603 | 0 | 7,808 |
| 236349 | 300 | Intelligent | Right Arm | Control | 94652 | 0 | 7,759 |
| 236455 | 300 | Intelligent | Right Hand | Control | 94758 | 0 | 7,802 |
| 236402 | 300 | Intelligent | Right Wrist | Control | 94705 | 0 | 7,869 |
| 236473 | 300 | Intelligent | Thigh | Control | 94776 | 0 | 7,818 |
| 236420 | 300 | Intelligent | Waist | Control | 94723 | 0 | 7,706 |
| 235866 | 300 | Intelligent | Brain | Extermination | 94171 | 0 | 7,786 |
| 235918 | 300 | Intelligent | Chest | Extermination | 94223 | 0 | 7,722 |
| 235883 | 300 | Intelligent | Ear | Extermination | 94188 | 0 | 7,873 |
| 236057 | 300 | Intelligent | Feet | Extermination | 94362 | 0 | 7,675 |
| 235935 | 300 | Intelligent | Left Arm | Extermination | 94240 | 0 | 7,693 |
| 236040 | 300 | Intelligent | Left Hand | Extermination | 94345 | 0 | 7,813 |
| 235987 | 300 | Intelligent | Left Wrist | Extermination | 94292 | 0 | 7,783 |
| 235849 | 300 | Intelligent | Ocular | Extermination | 94154 | 0 | 7,743 |
| 235901 | 300 | Intelligent | Right Arm | Extermination | 94206 | 0 | 7,778 |
| 236005 | 300 | Intelligent | Right Hand | Extermination | 94310 | 0 | 7,648 |
| 235952 | 300 | Intelligent | Right Wrist | Extermination | 94257 | 0 | 7,655 |
| 236023 | 300 | Intelligent | Thigh | Extermination | 94328 | 0 | 7,656 |
| 235969 | 300 | Intelligent | Waist | Extermination | 94274 | 0 | 7,792 |
| 235646 | 300 | Intelligent | Brain | Infantry | 93952 | 0 | 7,665 |
| 235696 | 300 | Intelligent | Chest | Infantry | 94002 | 0 | 7,752 |
| 235663 | 300 | Intelligent | Ear | Infantry | 93969 | 0 | 7,838 |
| 235833 | 300 | Intelligent | Feet | Infantry | 94138 | 0 | 7,720 |
| 235713 | 300 | Intelligent | Left Arm | Infantry | 94019 | 0 | 7,729 |
| 235815 | 300 | Intelligent | Left Hand | Infantry | 94120 | 0 | 7,799 |
| 235763 | 300 | Intelligent | Left Wrist | Infantry | 94068 | 0 | 7,874 |
| 235631 | 300 | Intelligent | Ocular | Infantry | 93937 | 0 | 7,704 |
| 235680 | 300 | Intelligent | Right Arm | Infantry | 93986 | 0 | 7,852 |
| 235781 | 300 | Intelligent | Right Hand | Infantry | 94086 | 0 | 7,710 |
| 235729 | 300 | Intelligent | Right Wrist | Infantry | 94035 | 0 | 7,770 |
| 235798 | 300 | Intelligent | Thigh | Infantry | 94103 | 0 | 7,747 |
| 235746 | 300 | Intelligent | Waist | Infantry | 94052 | 0 | 7,713 |
| 236091 | 300 | Intelligent | Brain | Support | 94395 | 0 | 7,896 |
| 236143 | 300 | Intelligent | Chest | Support | 94447 | 0 | 7,800 |
| 236108 | 300 | Intelligent | Ear | Support | 94412 | 0 | 7,697 |
| 236284 | 300 | Intelligent | Feet | Support | 94588 | 0 | 7,762 |
| 236164 | 300 | Intelligent | Left Arm | Support | 94468 | 0 | 7,594 |
| 236268 | 300 | Intelligent | Left Hand | Support | 94572 | 26,298 | 7,748 |
| 236218 | 300 | Intelligent | Left Wrist | Support | 94522 | 0 | 7,801 |
| 236074 | 300 | Intelligent | Ocular | Support | 94379 | 0 | 7,754 |
| 236124 | 300 | Intelligent | Right Arm | Support | 94428 | 0 | 7,748 |
| 236235 | 300 | Intelligent | Right Hand | Support | 94539 | 0 | 7,749 |
| 236183 | 300 | Intelligent | Right Wrist | Support | 94487 | 0 | 7,752 |
| 236252 | 300 | Intelligent | Thigh | Support | 94556 | 0 | 7,541 |
| 236200 | 300 | Intelligent | Waist | Support | 94504 | 0 | 7,645 |
