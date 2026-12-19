# AOR-BUGFIX-015 — Adonis Slither loot and Albtraum miniboss devices

## Outcome

Four ordinary Slither placements in Adonis Abyss no longer drop Sheet of Perennium, Perennium Bolts, or the Nano Crystal for Boon of Ergo – Enel-Xum. Their remaining utility rewards and both Shiver and Shake fragment pools retain their original chances. The six named Slithers retain their existing tables, including Nippy John Stiletto at 0.5% per eligible Nippy Slither kill.

Mutant Shadow Eremite now drops one of the four requested QL250 devices on an 8% roll with four equal tickets. Each device therefore has a 2% chance per kill. Wings of Despair and Overwhelming Horror each retain one 1% roll over five equal device tickets, including Dormant Ancient Circuit. Their 0.2% chances for each requested device remain available. The Eremite allocation is provisional AORebirth tuning.

## Adonis Abyss census and root cause

**Proven.** Ten canonical district 13 placements in PF4873 resolve directly to seven NPC hashes. Each uses MonsterData 224425. The read-only original AO Stripdown 18.8.62_EP1 type 1000014 placement export corroborated all ten hashes, positions and level intervals. Each spawn uses its direct leaf’s authored loot band. These seven actor hashes account for every placed use of MonsterData 224425 in PF4873. Ten Jagged Slithers in PF4320 and two Tenebrous Slithers in PF4121 are outside the reported Adonis population. Adonis City PF4872 and the Adonis temples, gardens and hallway have no placed Slither hashes in this census.

| Original record / canonical index | NPC | Hash | Placed level | Position (X, height, Z) | Authored bands | Loot edited |
| --- | --- | --- | --- | --- | --- | --- |
| 0 / 115 | Slither | SLIT | 190 | 1447.7607, 1.2702783, 3394.8748 | 190 | Yes |
| 1 / 116 | Slither | SLIT | 190 | 1591.4233, 4.700873, 3195.889 | 190 | Yes |
| 2 / 117 | Nippy Slither | NPSL | 195 | 1376.0343, 18.4, 3471.6487 | 190, 192, 195 | No |
| 3 / 118 | Iced Slither | IDSL | 195 | 1399.8419, 17.501184, 3471.2217 | 190, 192, 195 | No |
| 4 / 119 | Brumal Slither | BMSL | 195 | 1439.0017, 12.800041, 3415.4124 | 190, 192, 195 | No |
| 5 / 120 | Chilly Slither | CYST | 195 | 1467.1262, 1, 3370.8408 | 190, 192, 195 | No |
| 6 / 121 | Algid Slither | UNXE | 195 | 1511.614, 1, 3322.7014 | 190, 192, 195 | No |
| 7 / 122 | Cold Slither | MXJJ | 195 | 1539.9998, 0.99998736, 3276.701 | 190, 192, 195 | No |
| 8 / 123 | Slither | SLIT | 190 | 1529.5223, 1.0000027, 3275.8184 | 190 | Yes |
| 9 / 124 | Slither | SLIT | 190 | 1579.4666, 3.8851566, 3217.9282 | 190 | Yes |

The 19 authored Slither bands include inactive entries. The named bands use separate patterns and named-item rolls, or no loot in the pre-existing empty Nippy L190, Chilly L190 and Algid L192 entries. Algid L190 has a materially different nonempty table. The seeded census covers all seven placed families, the alternate Nippy L192 and Algid L190 bands, and the retained Adonis Heckler control.

The ordinary level-190 band used the shared utility pool ARFLWV on a 25% roll. Three of its twelve eligible children were ARDCTK (Nano Crystal (Boon of Ergo – Enel-Xum), item 229943, QL200), SOOI (Sheet of Perennium 226018/226019, QL1–300), and PNBO (Perennium Bolts 226020/226021, QL1–300). Each item family therefore had a 25% × 1/12 = 2.0833% baseline chance. The crystal uploads nano 229942. The original definition archive independently verified the item records.

The ordinary Slither row now uses ADSLUT, an ordered copy of ARFLWV with zero-acceptance corpse tickets in the same three positions. A draw on one of those tickets ends without a reward. Keeping the positions and their existing QL spans preserves the chances of the other nine utility tickets. ARFLWV, its original children, named Slither loot, shops, and all unrelated gameplay data were preserved. Heckler of Dreams in Adonis City still draws all three items through its 40% ARFLWV row. The documented Heckler source and documented underwater Slither patterns and quest rewards agree with the scope. [AO Universe Perennium Weapons](https://www.ao-universe.com/guides/shadowlands/tradeskill-guides-5/weapon-3/perennium-weapons) · [Aquarius Adonis guide](https://aquarius.aodb.us/guides/adonis/index.htm) · [AO Universe underwater Slither quest drops](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/adonis/hyper-radiation-protection-skin-and-glasses) · [Nano crystal and uploaded nano](https://www.aogalaxy.com/_items/item.php?aoid=229942)

## Albtraum evidence and loot assignments

**Proven.** Wings of Despair and Overwhelming Horror could already mint all four devices from 6Y0Q at 0.2% per item per kill. The baseline reproduced those rare rewards. Its Eremite table had zero routes to the four devices. The PF4337 encounter definitions identify Eremite ABME at level 280, Wings ABWD at level 285, and Horror ABOH at level 290. ABMEDV gives Eremite a single independent four-item roll, appended after its existing loot. It reuses the same four exact QL250 item aliases, with one eligible route per requested item on each of the three bosses. Dormant Ancient Circuit keeps its existing Wings and Horror source and rate. Production tests detect duplicate copies of any requested item. Vengeful Anima and Vengeful Spirit, ordinary enemies, and all encounter and quest logic retain their authored bindings. [Bugfix 017](AOR_BUGFIX_017.md)

The original AO Stripdown type 1000020 definitions and canonical item catalog agree on all four complete names and QLs. AO Galaxy confirms the Engineering and Empty Device item records. AO Universe and the contemporary Albtraum guide document the tier and the damage and medical device tradeskills. AODB calls Empty Ancient Device an uncommon Albtraum drop and lists the Engineering Device component at QL250. None of the sources isolates a retail boss-specific rate. The archive and index were read-only and passed their recorded integrity checks. [AO Galaxy Engineering Device](https://www.aogalaxy.com/_items/item.php?aoid=267748) · [AO Galaxy Empty Device](https://www.aogalaxy.com/_items/item.php?aoid=267709) · [AO Universe Albtraum](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum) · [Contemporary Albtraum tradeskills](https://athenpaladins.org/forums/viewtopic.php?t=2655) · [AODB Ancient Engineering Device](https://wiki.aodb.us/wiki/Ancient_Engineering_Device) · [AODB Ancient Medical Device](https://wiki.aodb.us/wiki/Ancient_Medical_Device) · [AODB Ancient Combat Tuner](https://wiki.aodb.us/wiki/Ancient_Combat_Tuner)

**Unverified.** The 358-row retained capture inventory and 34,306-record combat metadata index produced no matching PF4873/PF4337 capture or applicable named actor entry. The original client placement and item resources do not establish retail server loot probabilities. The Eremite rate uses the same 2% per-item scale as its existing Inert Knowledge Crystal reward and stays below its established 4% Memory rates. Across one kill of each miniboss, each requested item's chance of appearing at least once now rises from 0.3996% to 2.3916%. The calculation assumes independent corpse rolls.

## Measured production distributions

Each configuration ran 250,000 rolls per case using the production corpse loot resolver, a placed actor or an explicitly identified alternate authored band, and fixed seeds. Adonis used seeds 154873 and 154874 for loot and hash selection. Albtraum used 170250 and 170251. Counts are corpses containing the reward. The same source and sampling setup were used for the baseline and correction.

### Adonis

| NPC band | Sheet before → after | Bolts before → after | Boon crystal before → after | Shiver A before → after | Shake A before → after | Stiletto before → after | Empty corpses before → after |
| --- | --- | --- | --- | --- | --- | --- | --- |
| SLIT/190 | 2.0768% → 0.0000% | 2.1168% → 0.0000% | 2.0116% → 0.0000% | 0.7668% → 0.7808% | 0.7744% → 0.7940% | 0.0000% → 0.0000% | 41.0648% → 44.5472% |
| NPSL/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6456% → 6.6456% | 6.6940% → 6.6940% | 0.5092% → 0.5092% | 16.0320% → 16.0320% |
| IDSL/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6100% → 6.6100% | 6.6704% → 6.6704% | 0.0000% → 0.0000% | 14.9920% → 14.9920% |
| BMSL/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6100% → 6.6100% | 6.6704% → 6.6704% | 0.0000% → 0.0000% | 14.9920% → 14.9920% |
| CYST/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6100% → 6.6100% | 6.6704% → 6.6704% | 0.0000% → 0.0000% | 14.9920% → 14.9920% |
| UNXE/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 7.5328% → 7.5328% | 7.5252% → 7.5252% | 0.0000% → 0.0000% | 13.2464% → 13.2464% |
| MXJJ/195 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6100% → 6.6100% | 6.6704% → 6.6704% | 0.0000% → 0.0000% | 14.9920% → 14.9920% |
| NPSL/192 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6456% → 6.6456% | 6.6940% → 6.6940% | 0.5092% → 0.5092% | 16.0320% → 16.0320% |
| UNXE/190 | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 6.6100% → 6.6100% | 6.6704% → 6.6704% | 0.0000% → 0.0000% | 14.9920% → 14.9920% |
| MSOD/210 | 3.3000% → 3.3000% | 3.3380% → 3.3380% | 3.2892% → 3.2892% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 0.0000% → 0.0000% | 33.2872% → 33.2872% |

Named Slither and Heckler controls repeated every item count, copy count, QL extent and corpse-size count exactly. Both Nippy bands yielded 0.5092% in the seeded sample, consistent with the unchanged 0.5% authored rate. Ordinary Slither retains all eight Shiver/Shake fragments. Its higher empty rate is the intended outcome when a removed reward would have been the only drop. All retained ordinary Slither item rates remained within the six-standard-deviation comparison bound.

| Ordinary Slither reward | Rolled low AOID | Before corpses | After corpses | Measured rate |
| --- | --- | --- | --- | --- |
| Monster Parts | 42640 | 95,285 | 94,805 | 38.1140% → 37.9220% |
| Canister of Pure Liquid Notum | 223445 | 5,264 | 5,367 | 2.1056% → 2.1468% |
| Half Digested Human Torso | 223566 | 2,427 | 2,428 | 0.9708% → 0.9712% |
| Half Digested Human Head | 223568 | 2,476 | 2,555 | 0.9904% → 1.0220% |
| Half Digested Human Hands and Wrists | 223570 | 2,530 | 2,579 | 1.0120% → 1.0316% |
| Half Digested Human Legs and Feet | 223572 | 2,374 | 2,392 | 0.9496% → 0.9568% |
| Half Digested Human Arms | 223575 | 2,537 | 2,533 | 1.0148% → 1.0132% |
| Head of an Immortal | 226012 | 5,254 | 5,170 | 2.1016% → 2.0680% |
| Potion of Yesterday's Thoughts | 226014 | 5,226 | 5,243 | 2.0904% → 2.0972% |
| Xan Funeral Urn | 226016 | 5,295 | 5,313 | 2.1180% → 2.1252% |
| Sheet of Perennium | 226018 | 5,192 | 0 | 2.0768% → 0.0000% |
| Perennium Bolts | 226020 | 5,292 | 0 | 2.1168% → 0.0000% |
| Nano Crystal (Boon of Ergo - Enel-Xum) | 229943 | 5,029 | 0 | 2.0116% → 0.0000% |
| Bhotaar Pattern 'Shiver' | 232198 | 1,939 | 2,016 | 0.7756% → 0.8064% |
| Chi Pattern of  'Shiver' | 232199 | 1,926 | 1,934 | 0.7704% → 0.7736% |
| Dom Pattern of 'Shiver' | 232200 | 1,964 | 1,953 | 0.7856% → 0.7812% |
| Bhotaar Pattern 'Shake' | 232207 | 1,974 | 2,013 | 0.7896% → 0.8052% |
| Chi Pattern of  'Shake' | 232208 | 1,944 | 1,892 | 0.7776% → 0.7568% |
| Dom Pattern of 'Shake' | 232209 | 1,933 | 1,909 | 0.7732% → 0.7636% |
| Diamond | 232726 | 481 | 478 | 0.1924% → 0.1912% |
| Diamond | 232727 | 2,725 | 2,691 | 1.0900% → 1.0764% |
| Diamond | 232729 | 1,946 | 1,971 | 0.7784% → 0.7884% |
| Emerald | 232732 | 507 | 501 | 0.2028% → 0.2004% |
| Emerald | 232733 | 2,709 | 2,681 | 1.0836% → 1.0724% |
| Emerald | 232735 | 1,962 | 1,996 | 0.7848% → 0.7984% |
| Star Ruby | 232738 | 479 | 526 | 0.1916% → 0.2104% |
| Star Ruby | 232739 | 2,695 | 2,646 | 1.0780% → 1.0584% |
| Star Ruby | 232741 | 2,016 | 2,068 | 0.8064% → 0.8272% |
| Sapphire | 232744 | 538 | 498 | 0.2152% → 0.1992% |
| Sapphire | 232745 | 2,652 | 2,731 | 1.0608% → 1.0924% |
| Sapphire | 232747 | 2,001 | 1,988 | 0.8004% → 0.7952% |
| Aquamarine | 232750 | 515 | 487 | 0.2060% → 0.1948% |
| Aquamarine | 232751 | 2,617 | 2,683 | 1.0468% → 1.0732% |
| Aquamarine | 232753 | 2,031 | 1,941 | 0.8124% → 0.7764% |
| Psudocoelomatic Membrane from a Molock | 234899 | 1,949 | 1,950 | 0.7796% → 0.7800% |
| Abhan Pattern 'Shiver' | 242761 | 1,917 | 1,952 | 0.7668% → 0.7808% |
| Abhan Pattern 'Shake' | 242762 | 1,936 | 1,985 | 0.7744% → 0.7940% |

### Albtraum

| Reward | AOID / original ordinal | Eremite before → after | Wings before → after | Horror before → after |
| --- | --- | --- | --- | --- |
| Inactive Ancient Engineering Device | 267748 / 108377 | 0.0000% → 2.0540% | 0.2044% → 0.2044% | 0.1948% → 0.1948% |
| Ancient Damage Generation Device | 267725 / 108354 | 0.0000% → 1.9948% | 0.2004% → 0.2004% | 0.2032% → 0.2032% |
| Inactive Ancient Medical Device | 267735 / 108364 | 0.0000% → 2.0328% | 0.2100% → 0.2100% | 0.2092% → 0.2092% |
| Empty Ancient Device | 267709 / 108343 | 0.0000% → 1.9928% | 0.2028% → 0.2028% | 0.1816% → 0.1816% |

| NPC band | Guaranteed component copies | Any crystal before → after | Empty corpses before → after | Total items before → after |
| --- | --- | --- | --- | --- |
| ABME | 4 × 260525 | 16.2500% → 16.2948% | 0.0000% → 0.0000% | 1,329,827 → 1,349,245 |
| ABWD | 4 × 260526 | 16.2252% → 16.2252% | 0.0000% → 0.0000% | 1,326,893 → 1,326,893 |
| ABOH | 4 × 260527 | 18.2040% → 18.2040% | 0.0000% → 0.0000% | 1,322,069 → 1,322,069 |
| VOHR | — | 0.0000% → 0.0000% | 9.8740% → 9.8740% | 361,179 → 361,179 |
| VNSI | — | 1.0128% → 1.0128% | 24.7268% → 24.7268% | 190,109 → 190,109 |

Wings, Horror and both Vengeful variants repeated every item, quantity, and corpse-size count exactly. Eremite kept exactly four Perennium Casings on all 250,000 kills. Its existing reward rates stayed within the six-standard-deviation comparison bound. Each requested device appeared at most once on any simulated corpse. The four added Eremite outcomes sum to 20,186 device drops.

## Production corpse and inventory verification

**Proven on the production server path.** The controlled fight and corpse harness used a private team instance in PF4337. All 12 device/boss combinations reached player-earned corpses. The inventory update was decoded and checked at opening, then the normal inventory-move handler committed each QL250 device to the eligible winner through the transaction service. Each of the 12 test kills also produced the boss’s four bomb components. Existing Albtraum reward transfer and all five loot-to-crystal-summon tests passed. These tests used in-memory persistence and controlled loot draws. Official-client play and live persistence remain unverified.

## Validation and release readiness

| Gate | Result |
| --- | --- |
| Bug reproduction | Baseline ran 15 cases. The two expected assertions reproduced the ordinary Slither’s three drops and the absence of all four Eremite device routes. The other cases passed. |
| Focused gameplay | 18 passed. The seed comparison covered 3,750,000 loot rolls on each revision. Production corpse and inventory verification passed for all 12 device/boss combinations. |
| Matched regression | 1,266 passed, 37 inherited failures and 11 inherited skips. The failure signatures, first stack frames and skip names matched Bugfix 013. The matched run repeated the new distributions and corpse witnesses. Night Heart reward outputs and Zodiac selection witnesses also matched exactly. |
| Adjacent loot and item catalog regression | 60 passed, zero failed or skipped. All 32 logged Pocket Boss, Eremite, Novictum and Nippy witnesses matched Bugfix 013 exactly. |
| Architecture and catalog | Passed the runtime content guard, local governance, catalog contract and focused runtime readers with zero introduced findings. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New compiled and passed the output checks. |
| Canonical GameData | Build and regression receipts bind `eeb92b6ba6ff575288a1f1b8b583e46b83142800906ee80a9bd68895aad30650`. Canonical verification checked 480 navigation meshes and 9,725,113,168 bytes. The packed mesh tree is unchanged. |
| Git integrity | Scoped diff, whitespace, connectivity, branch isolation and the original checkout’s 170 unrelated changes verified. |

The clean candidate for the final gates was `a38cfd3985a316562d2b8a9796f073019e00f6ba`. The final amendment updates this report only. The monitored project runner used declared limits of 900 seconds for the baseline, focused and adjacent tests, 1,050 seconds for matched regression, 780 seconds for architecture, 850 seconds for canonical verification, and 1,000 seconds for the build. Compact evidence remains under `.local/bugfix-015/`. The accumulated integration branch is ready for Deployment 005 release validation. Official-client acceptance, publishing and deployment remain separate steps.

~~~powershell
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter '<recorded selectors>'
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning checkout>\NewZoneEngineBuild\build.cmd'
python -B Tools/validate_local.py --base 7080f840f59c1b72e05a4b5ae1d815a7ce904da7 --receipt '<owned receipt>'
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
~~~
