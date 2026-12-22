# Arete combat and corpse sources

AOR-ARETE-001 covers 180 PF6553 placements. The two original populations overlap at 95 points. Their union is 155, plus 16 Zix, eight Malfunctioning Cleaning Robots and Gnarl. All gameplay values live in GameData. The CSV beside `AretePhaseOneTests.cs` holds regression expectations only.

## Combat provenance

Use the first one or two hidden weapon enablers on each named donor. The regular equipment path expands these into monster weapons. No donor clothing, mesh, health, name, movement speed, XP bonus or loot is inherited. Each established actor keeps its own supplied stats. No new mission-specific abilities are implied.

| Placement | Count | Levels | Donor and adjustment | Combat weapon tags |
|---|---:|---|---|---|
| WTSO | 33 | 8–13 | MB01 Minibull Calf, local slope from 11–12 below 11, direct at 11–13 | MIW6 MIW7 |
| WSSC | 33 | 5–6 | LLER Rollerrat, 5–10 | ROW1 ROW2 |
| JUCO | 23 | 1 | AD01 34-I Helper, 1. No equipped body 297023 donor | ANW1 ANW2 |
| MLCE | 8 | 1 | AD01 1, same cleaning robot archetype as JUCO | ANW1 ANW2 |
| PRC2 | 1 | 2 | AD01 2, same cleaning robot archetype as JUCO | ANW1 ANW2 |
| 32DO | 9 | 3 | AD01 1–2, same android body | ANW1 ANW2 |
| JNME | 16 | 2 | WTCO Waste collector 3–4 | WAW6 WAW7 |
| FMII | 1 | 4 | WC01 Waste Collector 4 | WAW6 WAW7 |
| DERT | 23 | 5–6 | RT02 4 to RT03 7, same Reet body and attack pair | REW1 REW2 |
| REPT | 1 | 10 | RT03 Chiffchaff Reet 7–8 | REW1 REW2 |
| VUFL | 14 | 1–2, 5–6 | GRFL Garbage Flea 1, then FL01 4–5 for ordinary skills. GRFL weapons and hostility throughout | TVYL XFDT |
| UNAF | 1 | 4 | H205 Fresh Bandit 4, human combat archetype, single hidden weapon | SIW1 |
| ZIXI | 16 | 7–10 | Original ZIXI 3–4 extended on PF6553 only | CKHC VZCX |
| YBSH | 1 | 7 | Existing Gnarl profile preserved, reward changes only | ROW1 ROW2 |

The donor slope applies only to missing ordinary attributes, armor classes and combat skills (IDs 16–21, 90–97, 100–116, 121–148, 150–151, 153–155, 157–168, 214 and 221 where present). Round linearly to the nearest integer with a floor of zero. Aggression and range use the donor's first available values for 201–204, 454 and 484. For levels outside a pair this is a local extrapolation. The same-level donor takes precedence. Initiative stats 118–120 and 149 use observed attack messages where available. The ordinary level curve supplies missing observations including Minibull 11 and Zix. Bosses use their individual observed splits. AggDef varied and was not pinned to a single observation.

Arete Zix carry the observed 60, 67, 74 and 80 health and 121, 122, 123 and 123 scale. Their movement speed extends the existing ZIXI slope. The original leaf stays available to PF4582. The other 18 broad-range placements have fixed identities with matching observed levels.

## Rewards

The level XP catalog already supplies ordinary kill awards. Importing a donor's stat 52 would add to that amount. Equal-level solo tests check the actual XP increase including configured modifiers. Base cash follows the observed ordinary sequence, with measured overrides at levels 12 and 13, for the Docker, Cleanmeister, Supreme Collector and Gnarl. Gaps use six times level minus one.

Linked corpse observations identify the common materials, additional items and named boss pools. Rates are reconstructed from small samples and analogous ordinary drops. Rare drops have provisional chances. They are independent of quest acceptance in these tables. Retail weighting, mission hand-ins and special quest eligibility remain separate evidence questions. No new loot is assumed for MLCE, REPT or Zix.

Fixed-QL parts use the actual item quality. A level-relative window excludes ordinary QL 1 items such as Blue Corundum at higher levels. Special items such as Rollerrat Intestines already bypass the window. Rollerrat armor keeps all 13 original low IDs and uses their scaling families. The other Rollerrat hashes, probabilities and repeat counts are retained. One additional ring roll offers the two observed power rings at a combined provisional 8% chance (two sightings among 26 linked corpses). The engine still grants corpse access by kill contribution and pays the first opener once.

## Automated coverage

Run the focused `AretePhaseOneTests` in the ZoneEngine_New test project. The tests load the checkout's catalogs, actual item templates and gameplay settings. A separate in-memory registry, stub persistence, simulated player and recording session isolate each fight. The tests hold the requested level and advance the respawn window without sleeping. They do not require a client or database. The loot check forces chance boundaries and separately exercises normal corpse creation. This checks eligibility and item construction without using a frequency test to claim retail probabilities.
