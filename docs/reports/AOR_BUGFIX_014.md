# AOR-BUGFIX-014 — Pandemonium Zodiac encounters

Baseline `29bab884a5fb5c20d6e43ff7cab90a89bcf70565` on `codex/aor-bugfix-012`. The implementation changes Pandemonium spawn and loot authoring and extends the existing server test fixtures.

## Observed defects and evidence

- **Observed in the baseline.** West selected only Aries or Virgo. The retained item-side hash graph lists `PNZO → CHHJ, LEOR, JDDI`, but the NPC catalog omitted `LEOR` from the family and had no spawnable Leo definition. AO Universe and AOWiki independently place Leo with Aries and Virgo at West. The hash graph is structural evidence, and the documented grouping corroborates the identity rather than deriving it from the spelling of the hash alone. [AO Universe raid guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2) · [AOWiki placement matrix](https://wiki.aodb.us/wiki/Pandemonium#The_Zodiac_bosses)
- **Observed in the baseline.** North yielded Capricorn 340 times, Sagittarius 346 times and Scorpio 314 times over 1,000 actual allocation-and-spawn paths. A consecutive North repetition occurred 304 times in 999 comparisons. The reported live Capricorn-only outcome did not reproduce on the specified source and content. The last specifically authorized public deployment source (18ff3a72a5b915cd509686a992bebccb9249cf29) and the starting revision have identical Zodiac content, catalog choice, and raid registry. Their intervening hash-spawn edit only generalizes the point lookup for dynel callers. A live trace would need the running source and GameData identity, assigned runtime IDs, placement and selected template for each reported reset.
- **Observed in the baseline.** In two simultaneous private raids, a player-credited North kill set the correct raid lock. The first instance produced a replacement after its 21,600-second spawn timer. The four Zodiac points lacked the existing progression suppression annotation applied to the 209 ordinary points. Surviving West held its selected identity across cell sleep and wake. The test moved the clock beyond the six-hour timer while retaining the loaded instance.
- **Observed in the baseline.** Pisces had an empty loot table. Taurus had Patience and existing unrelated rolls, with the other three documented rewards absent. Aries had one of its two sleeve variants. Scorpio had three of its four documented named items and no Punters binding. The original client records confirm the missing item IDs and the published drops guide establishes their encounter sources. The source does not specify exact retail drop rates. [AO Universe Zodiac loot](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2) · [Aries sleeve variant](https://www.aogalaxy.com/_items/item.php?aoid=244541) · [Punters of the Scorpio](https://www.aogalaxy.com/_items/item.php?aoid=244650)

## Location matrix

Coordinates are server X/Y/Z in metres. The original 18.8.62 resource type 1000014 files for PF4328 and PF4389 establish all eight anchors, level 240, encoded heading, zero placement radius and 21,600-second native respawn. Investigation 057 supplies these ACG placement identities and leaves every actor bridge unresolved. The AO Universe route and AOWiki membership agree with the canonical siblings. No placement moved.

| Location | Group / native word | Original district and record | PF4389 point, heading | PF4328 point, heading | Members |
| --- | --- | --- | --- | --- | --- |
| West | `PNZO / 0x504E5A4F` | District 4, record 0 | 150.62894 / 14.11485 / 281.90094, 241° | 150.62894 / 14.11485 / 281.90094, 241° | Aries `CHHJ`, Leo `LEOR`, Virgo `JDDI` |
| East | `PAZO / 0x50415A4F` | District 3, record 0 | 480.12268 / 25.281576 / 147.24449, 241° | 480.12268 / 25.281576 / 147.24449, 241° | Aquarius `BLKJ`, Cancer `MBSB`, Gemini `PSYO` |
| Middle | `PNZD / 0x504E5A44` | District 4, record 2 | 390.01727 / 25.199997 / 254.59062, 325° | 390.01727 / 25.9 / 254.59062, 325° | Libra `VBDQ`, Pisces `WQYF`, Taurus `RTRF` |
| North | `PAZD / 0x50415A44` | District 4, record 1 | 400.91153 / 25.9 / 385.57516, 343° | 400.91153 / 25.26636 / 385.57516, 343° | Capricorn `TRWK`, Sagittarius `AGIT`, Scorpio `VGTX` |

## Leo reconstruction and loot

The evidence establishes the name, location, level of the spawn group and four dedicated QL250 rewards. The capture indexes supplied no matching name or Pandemonium actor profile. The original MonsterData inventory has unrelated string hits `sl_leon-suir` (208870) and `leona` (254460). Their identity and appearance records do not name the Zodiac. Neither is assigned to Leo.

Leo uses provisional level-matched Aquarius `BLKJ` combat and appearance values. It is a same-encounter stationary Zodiac of the common family 174. The eleven existing leaves divide across four body profiles with counts 3, 3, 3 and 2. The Aquarius/Sagittarius profile is the body with two existing instances. That distribution is supporting rationale for donor choice and does not identify Leo's retail model. The restored actor uses MonsterData 213208 (mesh 213124), scale 100, 2,285,454 maximum HP, 19,045 base Heal Delta, five existing boss melee equippers 238572/238575/238578/238581/238584, and raid marker 275628. Runtime uses the donor's existing attack and defense rules. Leo has no invented bespoke cast or proc. The previously corrected Xan-Len and Night Heart records do not participate in the donor profile.

| Actor | Restored QL250 rewards | Authored tuning |
| --- | --- | --- |
| Leo | Grandiose Gold Armband 244573, Faithful Boots 244574, Enthusiastic Spirit Helper 244575, Mellow Gold Pad 244578 | `LEOD` one guaranteed random named piece and a 50% second opportunity. Standard Zodiac donor shared rolls. |
| Pisces | Soul Mark 244638, Octopus Contraption 244639, Mystery 244640, Cosmic Guide 244641 | `EQUC` one guaranteed random named piece and a 50% second opportunity. Standard Zodiac donor shared rolls. |
| Taurus | Spirit of Reflection 244658, Swordmaster Spirit 244660, Ring of the Heart 244661 | One guaranteed pick among the three restored pieces. All original rolls retained, including Spirit of Patience 244659 at 55%. |
| Aries | Multi Ranged Dynamic Sleeve 244541 | One additional 25% direct roll. The existing 55% Multi Melee sleeve 244542 keeps its own path. |
| Scorpio | Punters 244650 | One additional 25% direct roll independent of the existing dedicated pool. |

Exact retail rates remain open. Leo and Pisces reuse the common nearby boss loot pattern, whose independent rolls can repeat the same item. The three other fixes preserve existing ticket weights and add only the missing documented item routes.

## Selection and progression

The eight anchors use the existing explicit NPC binding and validate all named branches before admission. The old implicit path used a trial random draw during the initialization check, then discarded that result. Actual creation still uses the production family selector. All three level-240 siblings are equally eligible, so the existing selector draws one uniform ticket per location on first activation. It has no per-raid fixed seed, table order override or shared selected identity. Cell sleep retains the materialized identity and equipment for a living actor in its own point. Leader changes and character transfers retain the owning instance.

The private PF4389 points now participate in encounter respawn suppression. The first qualifying kill triggers the existing lock and ordinary respawn retirement. The defeated Zodiac is retired at corpse swap and surviving or untouched Zodiac points remain eligible on their own anchors. Leo uses the same four-hour progression rule. A fresh private instance has separate points and draws. Public PF4328 still uses its six-hour respawn. Pandemonium's in-memory lock and restart recovery behavior follow Bugfix 003.

The global census covered 160 authored NPC families, including 591 explicit family placements across 69 keys and 14,454 district-generated family slots across 66 keys. It replayed the existing child-range priority and closest-range tie behavior at each authored level. 579 explicit and 10,645 district slots had multiple viable candidates. The other 12 explicit and 3,809 district slots selected one level-appropriate candidate. The explicit cases were `LEET`, `BRON` and `NANO`. The level filter preserves these intended distinctions. No unrelated authored family was found to permanently collapse multiple eligible candidates or contain a missing or invalid reachable branch.

## Measured selection and gameplay verification

| Location | Zodiac | Baseline seeded / 100,000 | Candidate seeded / 100,000 | Baseline raids / 1,000 | Candidate raids / 1,000 |
| --- | --- | ---: | ---: | ---: | ---: |
| West | Aries | 49,885 | 33,193 | 516 | 353 |
| West | Leo | 0 | 33,458 | 0 | 319 |
| West | Virgo | 50,115 | 33,349 | 484 | 328 |
| East | Aquarius | 33,350 | 33,350 | 330 | 316 |
| East | Cancer | 33,231 | 33,231 | 321 | 349 |
| East | Gemini | 33,419 | 33,419 | 349 | 335 |
| Middle | Libra | 33,401 | 33,401 | 348 | 342 |
| Middle | Pisces | 33,377 | 33,377 | 329 | 322 |
| Middle | Taurus | 33,222 | 33,222 | 323 | 336 |
| North | Capricorn | 33,408 | 33,408 | 340 | 334 |
| North | Sagittarius | 33,080 | 33,080 | 346 | 306 |
| North | Scorpio | 33,512 | 33,512 | 314 | 360 |

Each revision ran 100,000 seeded calls to the production NPC catalog selector per point using seed 1404389. Each also allocated 1,000 distinct raid owners through the production registry and evaluated the four real spawn points using their assigned runtime IDs and the normal runtime RNG. The test releases retired slots between batches to respect the 128-instance capacity of one resource. The candidate column records the focused run. Consecutive North identities matched 349 times in 999 comparisons on the candidate, confirming that legitimate repeats remain possible.

The candidate two-raid test held West's selected encounter through cell sleep and awakening, changed the raid leader, verified saved reentry, rejected cross-raid admission and kept the second raid's North encounter independent. Killing the first raid's North retired its point and produced no replacement after the clock passed the former six-hour deadline. Each of the twelve profiles separately spawned, remained anchored, admitted nearby combat, accepted player-credited damage, died and published a corpse with its own named loot. A seeded pass reached all 49 documented dedicated items using the production loot generator. The adjoining gameplay fixtures cover actual raid team zoning, saved reconnect, four native vicinity routes, portal deaths, and Night Heart recovery and Xan-Len healing.

All eight edited placements preserve the raw record coordinates, heading, level and spawn timer. The only current NPC data differences are the West family, the Leo leaf and the four previously incomplete loot tables. The new loot aliases reuse known item templates. Existing item hashes, other NPC data, packed navigation inputs, and the retained dungeon catalog compare equal.

| Gate | Measured result |
| --- | --- |
| Focused gameplay | 37 passed. The compared candidate tables above come from this run. The existing Corrupted Xan-Len heal, Night Heart 1,400 HP per tick, portal and raid tests passed. |
| Baseline-matched regression | 1,244 passed, 37 inherited failures and 11 inherited skips. Five new tests passed. Failure names, messages and first stack frames match Bugfix 017, and skip names match. The five Zodiac cases again passed with identical seeded distributions, a separate 1,000-raid runtime sample, all twelve corpse witnesses and no replacement after progression. |
| Architecture and catalog | Content-boundary, catalog contract, local governance and runtime catalog fixtures passed with zero introduced findings. |
| Four-engine Windows development build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New passed. |
| Canonical GameData | The final build and regression receipts bind the same manifest `bd71f477336be7af6c5952122f21df2157345ee6448512c9a22e8fdbdf2ca3f8`. Canonical verification checked 480 restored navigation meshes and 9,725,113,168 bytes. |
| Git | Whitespace, connectivity and exact authored GameData delta checks passed. The packed mesh tree, original checkout's status fingerprint and separate Effect Conformance and Progression branch heads were preserved. |

The final gates ran on revision `724f6306d98820f53ad4c2b35719d891d160c60e`. The final amendment updates the report. Monitored validation used the existing Windows feature runner and storage reservation. Declared subprocess limits were 600 seconds for focused tests, 1,050 seconds for matched regression, 1,000 seconds for the build, 780 seconds for architecture, and 850 seconds for canonical verification. Compact evidence is retained under `.local/bugfix-014/` in the owning worktree.

~~~powershell
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter '<recorded selectors>'
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning checkout>\NewZoneEngineBuild\build.cmd'
python -B Tools/validate_local.py --base 29bab884a5fb5c20d6e43ff7cab90a89bcf70565 --receipt '<owned receipt>'
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
~~~

The server-side fixtures run production allocation, spawn, movement eligibility, credited death, corpse and lock code with recorded sessions. Live client presentation and the reported Capricorn-only resets remain unverified. Leo's retail appearance, exact stats and any unique capabilities remain unknown. The operational limits for lock persistence are documented in [Bugfix 003](AOR_BUGFIX_003.md).
