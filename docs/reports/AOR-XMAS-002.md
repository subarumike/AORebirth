# AOR-XMAS-002 | Christmas population foundation

Public baseline `d5875e73a333d9e35a0a1f7d3a850ff1a8b60036`. Scope covers the outdoor population only. No changes to missions, shop transactions, rewards, chest exclusions, loot tables, inventory or production configuration.

## Operating the local event

Edit the effective `Config/Gameplay.json` at `events.seasonal.christmas_all`. All four category switches ship false. The master mode ships `off`. A missing group or category also closes the gate. In `manual` mode set each wanted category true. In `automatic` mode supply annual UTC `startUtc` and `endUtc` strings. The following **example for isolated validation** is unrelated to any particular retail year's dates.

```json
{
  "mode": "automatic",
  "startUtc": "12-12 12:00",
  "endUtc": "01-05 10:00",
  "categories": {
    "christmas_leets": false,
    "christmas_decor": false,
    "christmas_quests": true,
    "christmas_fc_shop": true
  }
}
```

The start minute is inclusive. The end minute is exclusive. An earlier end wraps through January. Equal endpoints, invalid times and February 29 are rejected. For shutdown set the mode to `off` or disable individual categories. Use an atomic file replacement with an updated modification time. The server polls the file timestamp every five seconds. It validates the whole file and replaces only the seasonal map. A rejected edit retains the last good map, so verify the reload log after a shutdown request. Invalid startup configuration fails validation. Halloween remains a startup option.

The original playfield reader supplies the two tags. An approved row needs both active, an explicit NPC or static binding and a matching `extensions.seasonalMaster`. Exact master and category names come from data. Identity-only entries never enter the spawn queues. All unresolved original rows remain inactive. A newly loaded field uses the current map and UTC time. Already loaded fields reconcile at initialization and on the owning tick whenever the minute or map changes. The cell heat scheduler and normal spawn budget still control materialization. Empty cold cells need no forced population. Shutdown removes only registered members of the affected points, using normal despawn hooks without simulating kills. Confirmed deaths finish through the existing corpse path. A running field preserves its death cooldown through a switch cycle. A process restart reconstructs ordinary outdoor points from the current gates. There is no new durable timer store for these points.

## Coverage

The 630 original spawn files contain 810 Christmas placements. Each has one master and one category. The master never adds another placement. Counts by playfield are 540 × 200, 545 × 79, 655 × 104, 710 × 61, 730 × 83, 790 × 6, 800 × 273 and 9041 × 4. The original coordinates, rotations, radii, levels, chances, timers and category assignments are unchanged. Every row has 100% configured respawn chance. Apart from the 900-second leet population, the configured interval is one second.

| Measure | Baseline | Candidate |
|---|---:|---:|
| Existing directly resolvable hash families | 12/29 | 12/29 |
| Placements with a direct family | 46/810 (5.68%) | 46/810 (5.68%) |
| Direct family or separate verified identity record | 46/810 | 47/810 (5.80%) |
| Explicitly eligible to spawn with matching switches | 0/810 | 11/810 (1.36%) |
| Spawnable by default | 0 | 0 |
| Originally unresolved with new spawnable bindings | — | 0/17 |
| Originally unresolved with new identity-only binding | — | 1/17 |

Eligible counts are 0/644 leets, 6/151 decor, 4/11 quest placements and 1/4 showroom displays. Eleven placements represent five distinct hashes. Another 35 retain only ambiguous direct item families. Of the 764 originally unresolved placements, one has a pending identity and 763 across 16 hashes still lack a catalog binding. The 799 unavailable points include these three groups. Group-level retail identification has a lower evidence threshold than executable item or actor selection.

## Complete matrix

**Direct** means the baseline had a catalog family. **Open** means it lacked one. Baseline activation was off for all rows. **Eligible** means opt-in through the configured gates. **Pending** means identity-only. **Held** means no spawn. Confidence applies only to the stated identification. An inferred role carries no template authority.

| Hash | Count | Original | Identity and evidence | Confidence | Candidate |
|---|---:|---|---|---|---|
| 2CIE | 644 | Open | Winter hunt population. Five playfields share the same 1–15 band and timer. Variant selection is unknown. | High role, unknown composition | Held |
| SALE | 3 | Direct | Santa Leet, level 30, MonsterData 157180. NPC dump, three guide locations and NPC family outrank the same-named item key. | High | Eligible NPC |
| GERL | 1 | Direct | Gingerleet, level 1, MonsterData 279518. Original NPC dump, PF790 at 1190/2834 and client name. | High | Eligible NPC |
| GFLE | 1 | Open | Gift-Wrapped Leet, level 35. PF800 at 647.49/543.96 beside JRES and the six gifts. Client hint 289492 resolves to mesh 289485. | High identity, incomplete profile | Pending NPC |
| STGI | 1 | Open | Stolen Gift above the door behind the tree, PF800 636.62/556.00. | High interaction, unknown ID | Held |
| SLGT | 1 | Open | Stolen Gift behind the Borealis sign wall, 691.00/491.00. | High interaction, unknown ID | Held |
| STGF | 1 | Open | Stolen Gift at the antique building corner, 682.38/575.25. | High interaction, unknown ID | Held |
| SOGF | 1 | Open | Stolen Gift behind the Mission Agencies sign, 685.02/578.10. | High interaction, unknown ID | Held |
| SEGI | 1 | Open | Stolen Gift on the armor shop roof, 763.75/689.04. | High interaction, unknown ID | Held |
| SOGT | 1 | Open | Stolen Gift on the southern roof east of the waterfall, 610.66/490.33. | High interaction, unknown ID | Held |
| PNCM | 1 | Direct | Phasefront Chimera – Mistletoe Master, level 1, MonsterData 285053. NPC dump at three levels. PF9041 showroom at 290/82. | High | Eligible NPC |
| PFPO | 1 | Open | PF9041 246/88.5 in the Phantom display group. Candy Cane Flyer is a candidate. | Medium family, unknown actor | Held |
| PSSW | 1 | Open | PF9041 195/102. Snow Speeder is a candidate from the name, display line and client vehicle. | Medium role, unknown actor | Held |
| PFSL | 1 | Open | PF9041 195/95.98. Sleigh is a candidate from the name, display line and client vehicle. | Medium role, unknown actor | Held |
| GTBX | 3 | Direct | Gift Box QL1, sole catalog ID 259914 and matching original hash dump. PF540, 655 and 710. | High binding, pickup unverified | Eligible static |
| GBBO | 3 | Direct | Gift Box QL1, same sole ID 259914 on three distinct companion points. | High binding, pickup unverified | Eligible static |
| JRES | 14 | Direct | Christmas Tree. 245611 emits a greeting, 259901 has a use action for HAMI. Both QL1. | High family, unknown variant | Held |
| CMGF | 4 | Direct | Christmas Gift, PF540/655/710/800. Same 44-candidate catalog as the five rows below. | High family, unknown ID | Held |
| CMGI | 4 | Direct | Christmas Gift, PF540/655/710/800. QL1 cannot disambiguate. | High family, unknown ID | Held |
| CAGF | 4 | Direct | Christmas Gift, PF540/655/710/800. Also used by a loot group. | High family, unknown ID | Held |
| CIGI | 3 | Direct | Christmas Gift, PF540/655/710. No placement-specific action proven. | High family, unknown ID | Held |
| CSGI | 3 | Direct | Christmas Gift, PF540/655/710. No placement-specific action proven. | High family, unknown ID | Held |
| CMGT | 3 | Direct | Christmas Gift, PF540/655/710. No placement-specific action proven. | High family, unknown ID | Held |
| SWLR | 36 | Open | Decor distributed 5/16/11/1/3 in PF540/655/710/790/800. Snowball Lantern has its own SBLT key. | High category, unknown resource | Held |
| RXKL | 36 | Open | Decor distributed 6/6/20/4 in PF540/655/710/800. Nearby trees and actors do not identify this object. | High category, unknown resource | Held |
| QPZR | 19 | Open | Decor distributed 3/2/10/1/3 in PF540/655/710/790/800. Frequently near SWLR. | High category, unknown resource | Held |
| SMIG | 10 | Open | Decor distributed 2/1/4/1/2 in PF540/655/710/790/800. Reversed GIMS is an unrelated mission. | High category, unknown resource | Held |
| SNDC | 5 | Open | Decor distributed 2/2/1 in PF540/655/800. Nearby ordinary leets also occur at these anchors. | High category, unknown resource | Held |
| GIYO | 4 | Open | Near all three Santa Leets and Gingerleet. Gingerbread Yutto Tent has its own GIYT key. | High cluster, unknown resource | Held |

## Recovery decisions and next evidence

**2CIE.** Old Athen 168, West Athens 79, Andromeda/ICC 66, Rome Park 83 and Borealis 248. The client database contains 644 little-endian EIC2 occurrences, consistent with the distributed placement records. Two forward 2CIE byte matches provided no readable binding. The hash dump reports ICEL Iceleet 1–200, EINL Antleet 1–300 and VTHS Antleet 1–200. None supplies a parent, an outdoor level mapping or equipment. MKRE is a 1–10 Leet sharing Santa's MonsterData, with unrelated loot. The pet nano 285056 creates the three-branch 4P1D family. MXZE, XMXW and VUXF are pet-band Antleet, Iceleet and Santa Leet records. CR27 contains escaped toys. SALE has its own ARAOXL drop reference. None establishes the population under 2CIE. A historical comparison table reports 21 nearest-stock matches to 2CIE. The nearest level-one Leets have MonsterData 17655. Similar Leets appear near SNDC. Neither proximity nor an overlapping MonsterData establishes the winter variants.

[Funcom's 2013 announcement](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2762&table=CONTENT&template=content) and [2018 event](https://forums.funcom.com/t/winter-event-2018-free-login-week-more/48047/) support hunting winter leets. Obtain timestamped event-on and event-off sweeps across all five fields. Record playfield and instance, position, name, level, identity, MonsterData, scale, model and texture overrides, equipment, flags, side and combat behavior. Follow matched sites across multiple deaths and at least a full 900-second interval, with corpse contents and new identities. Separate persistent ordinary Leets and timer uncertainty caused by movement or streaming. Establish per-site alternatives, simultaneous counts and level ranges before authoring. Exact selector weights or loot probabilities require an authoritative table. Finite observations only support estimates.

**Quest NPCs.** [AO Universe's Santa locations](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/slush-to-slush-3) support the three existing points. [AOWiki](https://wiki.aodb.us/wiki/Leet) describes the holiday Santaleet as unattackable. [Funcom's winter announcements](https://store.steampowered.com/oldnews/?appgroupname=Anarchy+Online&appids=396280&enddate=1641024000&feed=steam_community_announcements) place Gingerleet in Stret West Bank and also describe a historical Borealis Santa. No extra Santa point was created. NoCombat protects SALE, GERL and PNCM against accidental combat and loot. This is an explicit local safeguard for the latter two, pending retail targeting evidence. Confirm all three NPCs' flags, attack refusal and interaction, especially because SALE carries loot data. For GFLE, collect the level-35 full character update at PF800 and interaction start, dialogue options, mission offer, acceptance, return, reward, cooldown and refusal. Client record 1040023/289492 and the nearby tree establish a strong identity. The generated enemy associations are only family-level. No donor profile was substituted.

**Stolen Gifts.** The six positions independently match the [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/return-the-stolen-gifts---holiday-2). The seven decoded world items map as follows. The last column describes the decoded operator 117 argument.

| ID | Mesh | Reward hash | NB35 condition |
|---:|---:|---|---|
| 289573 | 289543 | LEFZ | Yes |
| 289574 | 289546 | BXHA | Yes |
| 289575 | 289547 | FEVV | Yes |
| 289576 | 289545 | HIHR | Yes |
| 289577 | 273722 | CPCN | No |
| 289584 | 273717 | FLWN | Yes |
| 289586 | 273721 | FLWN | Yes |

Six conditioned entries give only five distinct output hashes. The six outputs lack usable item bindings. Do not assign by list order. Capture each exact SimpleItemFullUpdate with placement and low/high ID, QL, mesh, flags, use request, objective before/after, received item IDs and repeat handling. Repeat with no mission and with completed objectives. Validate NB35 against the real mission identity. See also the [Auno entry for 289573](https://auno.org/ao/db.php?id=289573).

**Decor.** For each missing decoration compare an event-on and event-off pass at the original coordinates. Record static item or NPC updates, model/mesh/effect, use flags, heading, scale, nearby triggers, screenshots and use results. If no dynel appears, check scene resources and effect activation before choosing any spawn kind. RLWS is an implant, GIMS a mission, ARXKLJ a ring and ARSMIG an implant. None binds the shorter or reversed seasonal hash. Other possible visual families include NOWM, CHLI and ICIC. For JRES and the six 44-entry gift families match each individual placement to its QL1 variant and action. The normal quality selector cannot establish that identity. For GTBX/GBBO the direct dump and single template agree, but 259914 has Carry and no decoded OnUse action. Existing WorldItemTransfers creates a distinct inventory instance and removes the world member on successful pickup. The configured one-second return could permit repeat collection. **Keep decor disabled outside isolated testing until pickup, actual mesh, use and repeat behavior are verified.** No fabricated present pool or anti-farm rule was added.

**Showroom.** Match PF9041 through the instance map and compare the three positions with PNCM and the known Phantom display ring. A retained showroom pass identified neighboring vehicles, including OSPR 11.2 m from PFSL, without an event actor at those slots. Candy Cane Flyer items 274272/3 and 288808/9, Snow Speeder 294471/2 and Sleigh 296669/70 are vehicle candidates. PAPM/PFPA and client transforms do not establish display actors. Obtain character or static spawn packets, name, MonsterData, display mesh/equipment, attack flags and interaction at each point. Confirm any shop action separately.

## Evidence boundaries and sequencing

The comparison covered original and forked content data, historical blobs and the former and current server trees, NPC and item families, overlays, failed hash logs, quest, dialogue, tradeskill and loot references, client placement and model data, all 131,807 decoded items, retained observation tables, archived extractions and capture searches. All 17 original hashes occur in failed NPC lookups. An unsuccessful NPC lookup establishes no content type. Text and binary matches, including reversed or numeric tokens, were treated as search leads. The initial regex scans reached their individual timeouts. Fixed-token passes completed across the loose evidence and archive inventory. The archive pass covered 117,550 entries/streams from a survey of 38 ZIP candidates and 38 gzip streams. One ZIP lacked a central directory and was checked separately through readable local headers. One ZIP-labelled input was HTML. The search covered available records. Full protocol replay of every binary remains unverified. No private packet payloads accompany this report.

1. **Foundation** — Keep manual and calendar controls off by default. Validate the five actor and six static placements locally. Gating and removal are independent of missions, store access and loot.
2. **XMAS-003** — Prioritize the 644-point evidence gap and the six position-to-item bridges. The engine can use ordinary NPC families or static IDs once those selections are proven. Establish whether any selector needs capabilities beyond the current family reader before designing one.
3. **XMAS-004** — Bind interactions, reward and repeat restrictions only after the corresponding mission, reward and display evidence. Include a shutdown pass with active quests, player-owned gifts and summoned pets. Confirm that ordinary and Halloween spawns retain their members.

## Implementation and verification map

| Owner | Paths and duties |
|---|---|
| Operator configuration | `AORebirth/Config/Gameplay.json` and `AORebirth/Schemas/Gameplay.schema.json` define the disabled group and its settings. |
| Zone configuration | `AORebirth/Server/ZoneEngine_New/Program.cs`, `Core/Configuration/GameplaySettings.cs` and `Core/Configuration/SeasonalEvent.cs` validate startup and refresh the process-wide seasonal settings. |
| Placement reader | `AORebirth/Libraries/Source/AORebirth.Core/GameData/PlayfieldSpawnsData.cs` carries the optional master. The existing provider and GameDataStore still read the same files. |
| Zone population | `Core/Playfield/SpawnContentValidation.cs`, `Playfield.cs` and `HashSpawnSystem.cs` validate bindings, reconcile the gates, suppress closed spawns, skip closed location hints and release tracked members through SpawnService. |
| Runtime catalogs | `GameData/NpcTemplates.json`, `GameData/MonsterCombatRules.json` and `GameData/Playfields/{540,655,710,790,800,9041}/Spawns.json` contain the identity, safeguards and approved rows. No edits to PF545 or PF730. |
| Tests | `AORebirth/Server/ZoneEngine_New.Tests/ChristmasActivationTests.cs` exercises all category masks, master states, same-year and cross-year windows, rejected reloads, duplicate prevention, sleep, shutdown, cooldown, reinitialization and real catalog materialization. `HalloweenActivationTests.cs`, `HalloweenDecorationTests.cs` and `TestDoubles.cs` provide shared world fixtures, spawn diagnostics and checks matching the public Halloween inventory. |

Public master already has 95 enabled PPOA bindings to 301392 and independent Halloween buttons in PF800. The older tests expected the prop family inactive and counted every static as a member of six decoration families. The revised assertions retain all 221 decorations in those families, check the 95 separate bindings and use the real catalog for PF665, which also contains a death successor. Production Halloween definitions and its switch remain unchanged.

The source comparison removed only the new binding fields and activation flags from the candidate in memory, then compared every spawn file to the baseline. Existing combat rules and NPC templates also compared equal by key. The gameplay tests use real HashSpawnSystem, cells and spawn services in an isolated test world. A fresh world simulates reinitialization. Connected chest coverage, when available, exercises ordinary login, transfer, reconnect and process restart. It does not toggle Christmas over the network. Neither retail visual parity nor live-client behavior is established here.
