# AOR-BUGFIX-005 — Inferno and Adonis loot corrections

Baseline `bdd954adfcd7c8cd0eb339983f6b995d865abd43`. The existing integration worktree retains Bugfixes 004, 001 and 002. All gameplay measurements below use production server code and canonical GameData in controlled local fixtures. No live client or production service was used.

## Tester reports

| Report | Proven baseline behavior | Correction and local gameplay result |
| --- | --- | --- |
| Razor and Xark quest loot | The only guaranteed boss-specific roll chose one quest item or one mortar part. Each component had a 7-of-16 ticket share (43.75%) and could appear only once. The two rewards could never appear together. Baseline player-earned corpses on the positive ticket each carried one component. | Razor now publishes exactly three Razor's Fangs and one Bacam-Xum Barrel. Xark publishes exactly three Xark's Whiskers and one Bacam-Xum Ignition Chamber. Player-earned corpses verified all four slots together, including runs with optional loot. NPC-only credit yielded no quest components. |
| Merlin armor | The two actual Isham corpse packets contained mixed equal-QL template pairs. The original client uses the second template on a tie, so the wire pair exposed the genuine NoDrop version even though the server selected the tradable first template. | Both loot bindings now use only the tradable template. The production loot move, backpack move, trade commit, owner transfer and relog fixtures verified the identities. Both standalone NoDrop templates remain restricted. |
| Vicious Novictum Continuity | Loot rolled across the whole NPC quality window, then clamped to the item span. On the sampled level-250 Bigot, QL189 accounted for 98.44% of valid Vicious drops. | All six refinable Novictum families roll inside the intersection of the item and NPC ranges. A real Bigot corpse published QL188. The placed Adonis Corrupt Spirit rolled every QL160–189. |
| Nippy John Stiletto | One 20% pool roll with two eligible Stiletto tickets among seven yielded a theoretical 5.7143%. No second positive ordinary NPC loot route or duplicate yield was found. | A corpse-only acceptance draw on the two Stiletto tickets achieves a theoretical 0.5%. Seeded production rolls measured 0.5036%. A player-earned corpse published the Stiletto on acceptance and retained its pattern on a rejected Stiletto ticket. |
| Adonis Eremites | The named Whiterings spawns shared a loot ticket for direct Syndicate Shades. The separate SpawnItem and DestroyItem effects could acknowledge failed delivery or replay against a stale source. | The ticket now selects an original Light Perennium Container. Three exact container variants mint from each of the two live placements. Item use enforces the original requirements and commits consumption and delivery together. |

## Razor and Xark

The PF4605 spawn records at indices 528 and 726 resolve to level-255 Razor the Battletoad (`RATE`, MonsterData 226557) and Xark the Battletoad (`XATH`, MonsterData 233173). Native item investigation 024 exports the exact identities from `original_gameplay_effects/index.jsonl` at ordinals 98,363, 98,367, 99,252 and 99,253. The original Knubot export identifies both NPCs by packed hashes 1380013125 and 1480676424. The Hold Hell at Bay guide documents quantities of three and the separate guaranteed mortar parts. [Hold Hell at Bay Ring quest](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/hold-hell-at-bay-ring-quest)

| NPC | Quest drop | Mortar drop |
| --- | --- | --- |
| Razor | `RAFA`, Razor's Fang 245117, QL1 ×3 | `BAOX`, Barrel of Bacam-Xum 246874, QL250 ×1 |
| Xark | `XAWH`, Xark's Whisker 245121, QL1 ×3 | `IICH`, Ignition Chamber of Bacam-Xum 246875, QL250 ×1 |

Each boss uses a 100% row repeated three times for the quest component and a separate 100% mortar row. Both retain the old row's LevelMod 100. The trailing random rows and their order are unchanged. The four tested player-earned corpses preserve both optional-roll outcomes with the four guaranteed items. Separate instances move into inventory through the real client loot request handler. The original Unique flag admits one quest copy per owner and leaves the remaining copies on the corpse. Razor's death portal is outside this task.

## Merlin armor

Hybrid leaves `SUOS` and `OVOF` mixed the two same-name QL250 definitions. The canonical item decode and the original 024 export agree on flags `0xC0000021` for the seven regular pieces and `0xC4000021` for the two alternate instances. Native investigation 041 traces G+16b90/G+17b16 through G+7d26c and the strict-distance comparison at G+7d35b. The Flags stat is outside the interpolated set. The GUI checks NoDrop bit `0x04000000` at U+335df. The compiled item resource and flag checks already carried the correct values. [Merlin armor market record](https://arpa3.net/ao/mw1/pub/idx-merlin-armor.html)

| Original ID | Name | Trade flag |
| --- | --- | --- |
| 245854 | Vest of Torpid Sunrays | Tradable |
| 245855 | Armplates of Meteorite Assembly | Tradable |
| 245856 | Gauntlets of Star Confabulation | Tradable |
| 245857 | Boots of Stolen Comet Speed | Tradable |
| 245858 / 260685 | Shoulderpads of Asteroid Calling | Tradable / NoDrop |
| 245859 | Moon Watcher Helmet | Tradable |
| 245860 / 260684 | Overcoat of the Firmament | Tradable / NoDrop |

The two alias corrections flow through 34 authored bands across 14 placed PF4605 roots. They are Atakirh (`CPQI`), Sanatsimk' (`DHGC`), Isham (`GAHS`), Hawqana (`HAWQ`), Ishimk'imk' (`HIMK`), Tuq'usk (`INGL`), Salahpt (`IZKU`), Akshk'i (`KSHK`), Maychwaham (`MAYC`), Ushamaham (`NAFW`), Natsmaahpt (`NWHP`), Ushap'ing (`SHAP`), Waywaqa (`WAYW`) and Maychwyawi (`YCHW`). The two inactive aliases `OROH` and `ZZRH` share the malformed tuples beneath `IFQU` and have zero authored NPC loot rows. Four NPC equipment hashes already use regular same-ID pieces. Mission chest exclusions still apply.

`ItemBehavior.json` declares the two legacy pair repairs. The existing item catalog verifies the same name, type, equal QL and the exact flags relationship. Hydration applies the repair to only the ordered pair at the original QL with loot provenance. A repaired item publishes the tradable identity and retains its durable instance and stored pair for exact-row guards. No database rewrite is required. The separate ground-placement gate requires Carry and Stationary. All nine original definitions lack Stationary `0x1000`, so the production drop request still refuses ground placement and leaves ownership intact. The tests distinguish that refusal from NoDrop trading.

## Novictum quality and Nippy probability

The Vicious family uses 214974–229947, QL160–189. At level 250 with LevelMod 25 the NPC window is QL187–312. Clamping a uniform draw over that range sent 124 of the 126 possible qualities to QL189. The corrected range is 187–189. The runtime sampler is part of the existing corpse roll and minter. The Vicious alias has 369 positive authored rows in its ancestor graph, including 286 direct `UIFL` rows. The table counts ranges intersecting the nominal NPC template level. Actual spawns use their placed level. Two isolated fixed-QL leaves are outside the placed Novictum path. Ordinary loot, pattern fixed endpoints and other hash callers use their existing quality rules. The raw endpoints and NPC associations establish the bounded range. Original server roll weights remain unknown. [Vicious Novictum item data](https://ao-stonks.com/index.php/item/214974-vicious-novictum-continuity), [Pocket Boss recipes](https://www.ao-universe.com/guides/shadowlands/tradeskill-guides-5/general-crafting-4/pocket-boss-guide), [Adonis loot guide](https://aquarius.aodb.us/guides/adonis/index.htm)

| Refinable item | Alias and endpoint IDs | QL range | Nominal band intersections |
| --- | --- | ---: | ---: |
| Disturbed Sequence of Novictum | `DISE` 214940–229944 | 1–89 | 110 |
| Provoked Bond of Novictum | `POBD` 214941–229945 | 90–129 | 210 |
| Enraged Pith of Novictum | `ENPI` 214942–229946 | 130–159 | 239 |
| Vicious Novictum Continuity | `VINO` 214974–229947 | 160–189 | 238 |
| Furious Novictum Nexus | `FUNO` 214975–229948 | 190–219 | 179 |
| Cataclysmic Birth of Novictum | `CTBI` 214976–229949 | 220–300 | 129 |

Both positive Nippy Slither `NPSL` bands (192 and 195) use `NISL`. Its five Smuggler armor tickets and two Stiletto tickets remain in place. The Stiletto tickets are `NJJH` (245605–245606, QL140–159) and `NIJH` (245607, QL160). Each now has an 875-basis-point acceptance draw conditional on selection. Rejected tickets leave that roll empty. This keeps the other five ticket chances at their established values and preserves the separate 60% Shake/Shiver pool and its eight eligible pattern tickets. The final calculation is 20% × 2/7 × 8.75% = 0.5%. This is a tester-requested balance change. No retail rate was established.

| Production generator, fixed seeds | Sample size per run | Before | After |
| --- | ---: | ---: | ---: |
| Nippy Stiletto occurrence and copies | 250,000 | 14,564 (5.8256%) | 1,259 (0.5036%) |
| Nippy Smuggler armor | 250,000 | 35,772 | 35,911 |
| Nippy pattern fragments | 250,000 | 133,488 | 133,015 |
| Nippy empty rolls | 250,000 | 37,482 | 40,349 |
| Vicious, Bigot Helozabasael `BIHL` L250 PF4005 | 24,000 | 2,243 samples, 15/20/2,208 at QL187/188/189 | 2,317 samples, 748/802/767 at QL187/188/189 |
| Vicious, Corrupt Spirit `AXIS` L155 PF4872 | 24,000 | No valid placement-matched sample | 2,656 samples spanning every QL160–189 |

The Nippy simulations produced at most one Stiletto per kill. Counts can differ across the fixed-seed runs as the new scoped draws advance the streams. The exclusive ticket structure and the authored probabilities of the unaffected items are identical. The existing 20-slot cap is unchanged.

## Adonis Perennium Containers

Whiterings Tunnel Peristaltic Aversion `PIAE` (level 160, PF4873 row 145) and Peristaltic Abomination `PIAM` (level 170, row 146) share `PEAB` across six authored bands. The 20% parent selects among 11 eligible tickets. Ten armor siblings retain their order and their 20%/11 individual chances. The previous eleventh ticket was raw Syndicate Shades `SDSH`. It now selects one of three original container templates, each QL150 and independently mintable. Aggregate access retains the prior 20%/11 weight. Each variant has an authored one-third share of that ticket. The retail split is unknown. [Adonis geography and named sources](https://aquarius.aodb.us/guides/adonis/index.htm), [Community container source observations](https://www.aogalaxy.com/)

| Container item | Original requirement | Original reward |
| --- | --- | --- |
| 245594 | Shadowlands and Breaking & Entry at least 1,200 | Syndicate Shades 245593 |
| 245596 | Shadowlands and Breaking & Entry at least 1,000 | Doctor's Pill Pack 245595 |
| 245658 | Shadowlands and Breaking & Entry at least 1,000 | Blackpack 245657 |

Original investigation 024 `index.jsonl` lines 98,496, 98,498 and 98,527 retain the matching inventory SpawnItem and DestroyItem exactly. No original item rows were changed. The generic item-use path detects the matching immediate guarded self-use effects with one fixed reward. It validates the source slot, applies the original criteria and commits both rows before publishing item removal, award and use acknowledgement. Production persistence stages the retired source's location before reward insertion, so reusing the source slot obeys the unique location constraint. Full main inventory can reuse the released slot. A backpack source can use available overflow without eviction. A full destination or known failed commit keeps the source intact and allows retry. An uncertain commit quarantines the session under existing persistence rules. Box with Swim Wear (245456) has the same verified structure, requires 450 Breaking & Entry and awards Floating Bag of Jukes (245450). Other effect structures stay on their established handlers.

The nine container-use cases enforce minimum skill and expansion, exact item consumption, durable destination, successful GenericCmd use and denial of replay. Capacity, retained overflow, a failed commit with retry and unknown-commit quarantine are covered. The two named-spawn fixtures independently verify all six container-slot publications. Separate Wormhole spawns `PEAR` and `PIAO` have the same names and body data but different authored loot roots and no direct Shades ticket. Area guides group both neighborhoods, while no retained placement-specific loot observations establish their container odds. The repair targets the known direct reward path. The remaining 48 positive authored rows whose hash graphs include direct Shades were left intact. The separate summoned Pocket Bosses have different identities.

| Controlled production rolls per named spawn | Direct Shades | QL150 containers, Shades / Pill Pack / Blackpack | Armor items | Empty |
| --- | ---: | ---: | ---: | ---: |
| 100,000 before | 1,760 | 0 / 0 / 0 | 18,188 | 0 |
| 100,000 after | 0 | 632 / 636 / 688 | 17,992 | 0 |

The seed and eligible pools match for both tested NPC levels, producing the same aggregates separately. Baseline corpse replay published direct Shades in all six selected-ticket cases. The corrected corpse replay published the expected container identity in all six.

The baseline Eremite replay switched only the `PEAB` terminal child back to its exact baseline `SDSH` value and kept the remaining inputs identical.

## Local validation

| Check | Result |
| --- | --- |
| Focused gameplay and loot | 118 passed, zero failed or skipped. The run included all 588 Bugfix 002 corpse witnesses, placed Pocket Boss fixtures and assembly exercises, the scoped simulations, player-earned corpses, item transfers and item use. |
| Expanded regression | 1,085 passed, 37 inherited failures and 11 skipped. All failed test names, error signatures, first stack frames and skipped names matched Bugfix 002 after removing checkout paths and line numbers. The additional pass was Box with Swim Wear. |
| GameData | Semantic comparison verified exactly 15 hash records, two NPC loot bands and two typed legacy item repairs. The original item resource and all other GameData files match the baseline. The governed Windows feature wrappers checked all 480 canonical navigation files. |
| Architecture, governance and catalog | Passed on `eb2722367f6900f33480576070b703457e785773`. All 45 architecture mutations, 19 runtime catalog contract tests, seven catalog intake tests and 15 Windows runtime fixtures passed. The same 206 inherited architecture findings remain open. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New compiled and passed output verification. The development feature receipt exited with status 0. Existing build warnings remain. |
| Git integrity | `git diff --check` and `git fsck --connectivity-only --no-dangling` passed. The completed report is the only difference from the architecture and four-engine candidate. |

The focused test command used `tools\windows_release_contract.cmd run-feature-validation -- dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter <selection>` with the installed .NET executable. The focus selected `InfernoAdonisLootBalanceTests`, `RazorXarkQuestLootTests`, `MerlinArmorLootTests`, `PerenniumContainerUseTests`, `PocketBoss` and `EquipmentLootTests`. Expanded validation reused the Bugfix 002 selector and added the Box with Swim Wear case. Focused and expanded runs had declared timeouts of 1,200 and 1,260 seconds. Host storage preflight, monitored reservations and process-tree cleanup applied to all runs.

The architecture command was `Tools\validate_local.cmd --base bdd954adfcd7c8cd0eb339983f6b995d865abd43 --receipt .local\aor-bugfix-005\architecture-gate.json` (800 seconds). The four-engine command was `tools\windows_release_contract.cmd run-feature-validation -- "%ComSpec%" /d /c "<owning checkout>\NewZoneEngineBuild\build.cmd"` (1,320 seconds).

| Changed GameData file | SHA-256 |
| --- | --- |
| `ItemTemplates.json` | `22ba793e3f6e318601e3cfed0712e0fd40968b7a9569efa6db1bbd489a5bcf13` |
| `NpcTemplates.json` | `804bb1598c189889691ab2b0735a31e0e1b5818a1ccb2a92f8965ea529a3e629` |
| `ItemBehavior.json` | `db8d8a24ac363117707b4fa92bf387fbf310a27d964238843cbe73e02014be6d` |

The integration worktree retains 84,605 bytes of compact validation logs, the architecture receipt and read-only analysis in ignored `.local/aor-bugfix-005`.

No push or deployment took place. Live-client behavior, the exact historical Novictum distribution and retail container variant rates remain unverified.
