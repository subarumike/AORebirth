# AOR-XMAS-002A | Outdoor acceptance and evidence limits

The [original 29-key matrix](AOR-XMAS-002.md#complete-matrix) remains the inventory. The local validation target is 11 eligible points with explicit opt-in and zero by default. Of 799 held placements, 35 have ambiguous item families, GFLE has identity only and the following 16 keys account for 763 without bindings. No additional identity is established here.

## Source coverage by unresolved key

Each row below shares the following checks from XMAS-002. A token match can repeat across copies or refer to unrelated data. Counts measure search exposure only.

* Compared official Playfields/*/Spawns.json and extracted ACG placement/target inventories with NpcTemplates, MonsterData, MonsterCombatRules, ItemTemplates, the item database decode (131,807 records), and local source and content references. Examined the original and fork dump records including Raw/NPCDump/errors.log, failed_hashes.txt and Computed/UndefinedSpawnHashes.txt. A failed lookup does not establish the type of object.
* Searched selected text and data blobs in the two content histories and the public source history, including supported text formats for templates, loot, dialogue, quests, tradeskills and scripts. The fork's Bmscopel stock-points.tsv column below records a literal key hit. The paired numbers in the last column count nearest and second-nearest references in npc-sightings-per-instance.tsv. Only six keys appear in those sightings. Empty evidence cells mean no such token in that result, with no claim about actor absence.
* Searched loose captures, memory files, extracted hints, spawn reconstruction and replay outputs and content dumps for whole tokens, including forward, reversed, both decimal orders and uppercase hex. The loose count below is the exact forward token only. Compared raw byte hits in 24 client resource segments in both orders. The 644 EIC2 hits agree with the placement count. The two forward hits had no readable binding. Unstructured binary hits include accidental matches.
* All 16 appear in the archived ACG atlas expanded placement CSV. Searched selected ZIP members and decompressed GZip streams including historical source, old development material and playfield reexports. The archive pass covered 117,550 entries/streams. It did not decode every nested format.

| Key | Points | Loose hits | RDB forward/reversed | Stock | Sighting references and remaining limit |
|---|---:|---:|---:|---|---|
| 2CIE | 644 | 19820 | 2/644 | yes | 21/57. Nearest Leet at 1.4 m, L1, MonsterData 17655. ICEL, EINL, VTHS and the pet branches lack an outdoor selector. |
| STGI | 1 | 65 | 22/23 | – | Stolen Gift, tree door. No one-to-one mapping to the seven decoded items. |
| SLGT | 1 | 65 | 33/48 | – | Stolen Gift, sign wall. The reversed TGLS is shirt 289378. No one-to-one mapping to the seven decoded items. |
| STGF | 1 | 65 | 48/51 | – | Stolen Gift, antique corner. No one-to-one mapping to the seven decoded items. |
| SOGF | 1 | 65 | 119/119 | – | Stolen Gift, agency sign. No one-to-one mapping to the seven decoded items. |
| SEGI | 1 | 65 | 35/41 | – | Stolen Gift, armor roof. No one-to-one mapping to the seven decoded items. |
| SOGT | 1 | 65 | 34/41 | – | Stolen Gift, south roof. No one-to-one mapping to the seven decoded items. |
| PFPO | 1 | 76 | 15/44 | yes | Phantom group. No display actor link. |
| PSSW | 1 | 76 | 219/195 | yes | Snow Speeder item 294471. No display actor link. |
| PFSL | 1 | 76 | 7/20 | yes | 0/1. OSPR at 11.2 m. No actor link to Sleigh item 296669. |
| SWLR | 36 | 1149 | 46/90 | yes | 5/22. Peacekeeper proximity at 7.5 m. RLWS is an implant. |
| RXKL | 36 | 1227 | 43/75 | yes | 2/27. Nearest at 9.1 m. ARXKLJ is a ring. |
| QPZR | 19 | 664 | 59/85 | yes | 0/3. Second neighbor at 5.6 m. |
| SMIG | 10 | 366 | 189/188 | yes | GIMS is a mission and ARSMIG an implant. |
| SNDC | 5 | 205 | 57/66 | yes | 2/0. Ordinary Leet at 2 m. |
| GIYO | 4 | 174 | 38/49 | yes | Quest cluster. GIYT has a different key. |

## Remaining offline work in order

1. Prioritize 2CIE across PF540/545/655/730/800 (168/79/66/83/248). Retain the 1–15 band and 900-second interval. Resolve the five reversed memory-dump token hits to their enclosing records before treating them as anything beyond placement evidence. Compare site, time, identity, full character appearance and equipment across retained event-on and event-off traffic. Reconcile the level-one ordinary Leets near SNDC as controls. Establish whether sites share a template or a selector before considering any weights. No probabilities follow from these counts.
2. Inventory-only review found four RARs, a 7z database archive and six files with bundle suffixes outside the previous extension filters. Check archive identities, Git object overlap, then only previously unseen records. Three classic PCAP files are 0, 24 and 2,704 bytes. Eight ETL files are outside the previous packet search. Prioritize sessions with independently dated winter coverage. No claim of usable gameplay traffic in these files.
3. Earlier regular expression scans timed out and were superseded by fixed-token scans. Binary word boundaries, split frames, UTF-16 strings, packed data, unindexed records and files with unsupported suffixes remain limitations. AOS4.zip contained HTML. The missing central directory in source-714972aa-full.zip allowed only local header recovery of 21 checked entries. A valid original is needed to establish completeness.
4. For STGI through SOGT, compare event-on static updates and template/mesh IDs with the seven candidate items and observed quest-state transitions. For PFPO, PSSW and PFSL, distinguish actor, vehicle item and scene display using showroom updates. For the six decoration keys, check both static and character updates, scene effects and use results at each anchor. See the [per-family capture requirements](AOR-XMAS-002.md#recovery-decisions-and-next-evidence) for fields and conditions. No changes to runtime gates follow from name similarity.

## Connected observations

The disposable database originally lacked the organizations table referenced by the vote migration. Creating it from the existing baseline SQL allowed the original migration sequence and schema checks to complete. The inherited GameData path selected a different checkout. The accepted run used the feature worktree and its packaged mission reward catalogs. The observed despawn frame carries a full N3 identity. The default ToClientQuit decoder shares that key and discards the identity, so the wire fixture observes the full 29-byte form only when requested.

The acceptance session observed GTBX, GBBO and SALE on each of 540, 655 and 710, GERL on 790 and PNCM on 9041. The first Zone process recorded ten successful reloads and the restarted process recorded one. Only the five eligible hashes appeared in seasonal spawn log records. The fixture checked inactive tags on 798 rows and visited the identity-only GFLE location. It did not inspect 799 separate locations visually.

At PF710 a repeated activation kept the same three identities. Quest shutdown removed SALE while the boxes stayed. Picking up GTBX created a carried item and the replacement appeared 1,122 ms after the request. Master shutdown removed both boxes while a Halloween prop and an ordinary NPC remained. The automatic December-to-February window included January. Reconnection after a Zone process restart restored the enabled population. Shutdown and logout preserved the carried item instance. These are observations of local behavior. The retail pickup and repeat policy is unknown, so keep decor disabled outside isolated testing. No durable outdoor cooldown or retail selection policy was added.

## Reproducing the automated check

Use the monitored development feature workflow on the isolated checkout with AO_REBIRTH_GAMEDATA_PATH pointing to its own GameData and no override. Set AO_REBIRTH_CONNECTED_CHRISTMAS=1 for the existing connected chest command with that checkout's Zone, World and Login outputs. The supplemental check uses the disposable schema, separate test accounts and a private Zone application directory for config reloads. The regular chest assertions still run. Keep production and local defaults off. The annual schedule is tested with controlled timestamps in ChristmasActivationTests and with the actual UTC date over the wire. Automated wire evidence cannot establish retail appearance, rewards policy or official-client acceptance.
