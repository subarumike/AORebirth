# AOR-BUGFIX-002 — Shadowlands Pocket Boss pattern drops

Baseline `9c7cc01aa7db7ae4fb9802f0d6d3b5655c703fca`. The existing integration worktree retains AOR-BUGFIX-004 and AOR-BUGFIX-001. No client, production service or deployment workflow was used.

## Tester reports

| Report | Proven failure at baseline | Correction and server verification |
| --- | --- | --- |
| Inferno Spetses | `RBUU`, MonsterData 214973, PF4605 row 191, selects the level-250 template band at both placed levels 249 and 250. Its sole loot row was a 27% roll for Aesma Daeva Abhan `242781` via `ARNOCQ`. It had no path to the other fragments or the Scimitar. | Restore the five established rows from the same NPC's level-245 band. The Aesma family pool and the Scimitar now mint on player-earned corpses. |
| Inferno Arch Bigot Lohel | `AHBL` pointed its Lohel A slot at `RQVN` → missing item `232448`. Correct Lohel B/C/D shared the pool with four valid Exsequiae entries. | `RQVN` now references original Abhan `242786`, QL255. The named Fanatic Spirit Hunter, Torrid Spirit, Bigot Helozabasael and Bigot Laniheanheh reach all four Lohel pieces at their supported levels. Existing Exsequiae tickets and per-NPC chances are retained. |
| Inferno Asase Ya | `AACH` pointed `KCVO` at missing item `232457`. The live high band of Asase's Child and an intermediate Asase's Guardian band also had empty tables. | `KCVO` now references original Abhan `242787`, QL255. Anansi's Abettor, Asase's Drudge and Nyame's Abettor keep their pool. Restore the sourced empty add bands at the existing 7% add-pool rate. |
| Adonis Shiver and Shake | In PF4873 district 13, five named level-195 Slithers shared `ARONEV` with missing A endpoints. Algid Slither's active band selected only Shiver Chi from its pattern roll. Shake's Slither pool also mixed the named Golem's QL195 endpoints with the QL192 Slither endpoints. | Shiver A `242761` and Shake Slither A `242762` now drop in the QL192 Slither pools. Keep the QL195 Golem A `242750` with the separate Golem pools. Algid's 60% row uses the existing two Slither fragment sets under a pattern-only parent. The ordinary Algid rows remain as authored. |

RBUU's original five wear gear items invoke the equipped-weapon hash function. Its remaining equipped item casts a nano. Neither route supplies the missing corpse loot. The historical guide independently places Scimitar of Spetses on Spetses, and the AOPocket-derived index identifies Spetses and Ithaki as Aesma Daeva sources. The restored weights are the existing AORebirth same-NPC weights. Retail probabilities remain unverified. [Spetses item source](https://athenpaladins.org/forums/viewtopic.php?p=7123), [Aesma Daeva source index](https://www.aoindex.com/item/235711)

The Adonis Slither points are Nippy (`NPSL`), Iced (`IDSL`), Brumal (`BMSL`), Chilly (`CYST`), Algid (`UNXE`) and Cold (`MXJJ`), authored spawn rows 117–122 in PF4873. Four named PF4872 Golems (`CYGL`, `CBGL`, `FHZR`, `KHJM`) keep their own Shake tier and existing 84% or 100% pattern rolls. Both Shake tiers use exact and different assembly chains. [Aquarius Adonis guide](https://aquarius.aodb.us/guides/adonis/index.htm), [Shake Golem source index](https://www.aoindex.com/item/236159)

## Root causes and repairs

**Obsolete item references.** A read-only decode of all 131,807 canonical `items.dat` records found that the older A IDs were absent. The original AO 024 item/event exports retain the current Abhan records and B/C/D items. Canonical Tradeskills exact pairs and result IDs establish the family and quality for the replacements. For the 42 rebindings, ordered sibling evidence establishes a contiguous older A/B/C/D sequence or an explicit missing slot beside the validated B/C/D chain. The exact hashes, item endpoints and source roots are in the [repair ledger](AOR_BUGFIX_002_ALIAS_REPAIRS.csv). The fixes retain child order, duplicate tickets and authored rates.

The relevant pool aliases were already stale in `045725e46`. The public GameData import in `e289aee7a` added the direct Aesma A and Aesma Dom observations on the live-level Spetses and Paxos bands and replaced the Golem Toss alias. The same import put a Shiver Chi-only row on Algid 195. These earlier corrections lacked the wider category rebindings. The identical hash catalog was carried through `b36cf6b29` and the starting commit. The 42 rebindings cover 42 family/quality variants and 41 names because Shake has two separate qualities.

**Band selection.** Materialization selects one nearest level band. A sparse or empty band therefore provides only its own loot rows. Eight exact bands changed. The six full-table restorations reuse existing same-NPC records with matching body, identity, faction and equipment. Both sibling tables agree for the empty bands.

| NPC, band | Data correction |
| --- | --- |
| Spetses `RBUU` 250 | Copy 245's ordered `GXLV` 15%, `ARFLWV` 50%, `BRIN` 5%, `FWFN` 100%, `ECSC` 20% rows. The sparse direct 27% A row is replaced by the complete family path. |
| Paxos `UOAN` 250 | Copy 240's `MOPA` 38%, `ARFLWV` 40%, `BRIN` 5%, `FWFN` 100%, `RMXH` 20% rows. This resolves the corresponding direct D-only band. |
| Asase's Child `ASCH` 240 and Asase's Guardian `ASGU` 222 | Copy the same respective NPC sibling's `MOPA` 38%, `UNFL` 15%, `BRIN` 5%, `AACH` 7% rows. |
| Blazing Spirit `BZSI` 195 | Copy 200's `ARYSKM` 25%, `UNFL` 15%, `IERC` 5%, `AHBL` 7% rows. At level 195 the existing QL window admits Exsequiae; higher eligible levels can also reach the Lohel subfamily. |
| Heckler of Harmony `HLOH` 230 | Copy 235's `MOPA` 38%, `ARFLWV` 25%, `BRIN` 5%, `FWFN` 7%, `BNML` 3% rows. |
| Algid Slither `UNXE` 195 | Change only the 60% pattern row from `CFPI` to `SLPBPT` → `EDRO` (Shake 192) and `JXRB` (Shiver 192); keep the row's ±5% QL window. |
| Deadly Predator `EXFE` 20 | The pure `BJMG` Sabretooth Slicer pool is authored at 100% but had a ±25% window ending at 25. Apply the existing same-NPC Sabretooth row's ±75% variance to `BJMG` alone, making QL35 eligible at the inclusive upper endpoint. The independently authored 65% row and other loot rows stay in place. |

Historical documentation identifies Deadly Predator at L20 as the source of Sabretooth Slicer. It also supports the broader Adonis and Inferno family relationships. The reported boss rates are not inferred from the guides. [Aquarius Nascence guide](https://aquarius.aodb.us/guides/nascence/index.htm), [Inferno pattern sources](https://athenpaladins.org/forums/viewtopic.php?p=489)

**Production generation and item creation.** Spawn placement supplies the actual level to `NpcTemplateCatalog` and `SpawnService.SpawnMob`. Player damage credit admits loot at `SpawnService.PrepareCorpse`. `LootableDynel` fills carried and worn-spawn items first, then tries each authored row according to its chance and repeat count with a 20-slot corpse capacity. `HashItemMinter` filters candidate endpoints and traverses the ordered eligible `ItemTemplates.json` branches before interpolating the selected low/high pair. `ItemBuilder` mints the item instance, `SpawnService` registers the corpse, and the winner receives the populated InventoryUpdate on opening. Native investigations 025, 026 and 028 support the corpse/publication boundary. The available original client data supplies neither a retail server loot generator nor its weights.

The existing selection code uses a zero-based ticket in `[0, eligibleCount)`, a 1–100 chance draw, and an inclusive QL upper bound. Fragment order and repeated entries did not suppress A. The minter now excludes unresolved endpoints before they can take a ticket or a corpse slot, including direct leaves and SpawnAll children. The analysis found 49 wholly unmintable leaf families under positive authored NPC rows at baseline and eight after the alias repair. No valid-plus-invalid mixed family occurred under those positive rows. The two older paired A leaves repaired here had two missing endpoints. Corpse rolls now use the thread-safe RNG shared by the existing runtime instead of one mutable RNG accessed from dedicated playfield threads. A deterministic overload runs the same production draws in tests.

## Corpus coverage

The [family inventory](AOR_BUGFIX_002_COVERAGE.csv) records each discovered variant's A/B/C/D IDs, assembly IDs, playfield sources and eligibility gaps. It covers Nascence, Elysium, Scheol, Adonis, Penumbra, Inferno and additional declared playfields. It distinguishes 170 standard four-part variants and six separately named three-fragment quest projections. The [corpse witnesses](AOR_BUGFIX_002_WITNESSES.csv) record the exact NPC level, source row, quality and selected category path for every eligible ID.

| Measure | Before | After |
| --- | ---: | ---: |
| Fragment item IDs in decoded inventory | 708 | 708 |
| Fragment IDs with an eligible declared corpse route | 551 | 588 |
| Standard variants with every fragment eligible | 108 | 144 |
| Standard variants with an eligible A, B, C, D, respectively | 111 / 143 / 145 / 146 | 146 / 144 / 146 / 146 |
| Authored pattern-linked NPC table rows | 1,450 | 1,454 |
| NPC leaf hashes with a pattern-linked row | 594 | 594 |
| Canonical complete assembly chains | 158 | 158 |

Thirty-five A IDs and two Sabretooth B/C IDs gained a declared source, and all 551 previously reachable literal IDs retain a witness. Thirty-nine corrected A aliases reach a declared source after repair. Four of those IDs already had another route. The remaining three alias corrections preserve an inactive graph slot or a source blocked by the existing QL rule. Exsequiae also regained the Blazing Spirit band, bringing the affected family/quality count to 43 across 42 names. The 46 item-hash changes comprise 42 A alias corrections, three Shake Slither B/C/D endpoint corrections and one new data-only parent. No spell, vendor or non-loot catalog caller was found for the changed aliases or their existing parent roots.

## Measured outcomes

Each row below represents 20,000 deterministic corpse table rolls with fixed independent RNG seeds for chance/QL and hash tickets. Counts are local implementation measurements. The linked [simulation ledger](AOR_BUGFIX_002_SIMULATIONS.csv) contains every measured case, including A/B/C/D counts, empty corpses and non-pattern items.

| Source | A before → after | B/C/D before → after | Empty before → after |
| --- | ---: | --- | ---: |
| Spetses 250, Aesma Daeva | 5,392 → 5,005 | 0/0/0 → 5,026/5,019/4,950 | 14,608 → 0 |
| Fanatic Spirit Hunter 215, Lohel | 0 → 2,435 | 2,845/2,811/2,959 → 2,532/2,461/2,594 | 0 → 0 |
| Anansi's Abettor 250, Asase Ya | 0 → 5,102 | 6,670/6,698/6,632 → 4,937/5,004/4,957 | 0 → 0 |
| Asase's Child 240, Asase Ya | 0 → 348 | 0/0/0 → 318/343/343 | 20,000 → 9,361 |
| Nippy Slither 195, Shiver | 0 → 1,343 | 1,730/1,671/1,753 → 1,311/1,365/1,308 | 2,893 → 2,893 |
| Nippy Slither 195, Shake Slither | 0 → 1,374 | 1,669/1,710/1,727 → 1,297/1,330/1,309 | 2,893 → 2,893 |
| Algid Slither 195, Shiver | 0 → 1,524 | 0/11,967/0 → 1,493/1,505/1,510 | 2,718 → 2,718 |
| Algid Slither 195, Shake Slither | 0 → 1,449 | 0/0/0 → 1,508/1,510/1,468 | 2,718 → 2,718 |

Spetses also produced 17,853 non-pattern items across the 20,000 rolls. Real corpse checks minted the Scimitar of Spetses. Fanatic Spirit Hunter, Torrid Spirit, both Bigots and the Asase bosses retained their measured non-pattern item counts. Algid retained 16,153 non-pattern items in the same seed sequence. Nippy's non-pattern count fell from 18,426 to 18,049 because the Molock membrane shares its pool with the two restored A tickets. Its authored one ticket out of nine and the 60% parent roll remain intact. The 20-slot limit, independent rolls and equipment-first order still apply.

The regression executed 28 deterministic player-earned corpses through production spawn, kill, loot rights, item minting and InventoryUpdate code across seven source cases. Separately, all 588 audit witnesses minted the exact low/high item pair and QL on a real `Corpse` using its authored source row. This isolates an eligible route for each ID; the placement tests exercise full multi-row corpse contents, including other drops. Six full assembly chains reached their existing blueprint through the actual tradeskill and inventory transaction path. Both cross-variant Shake combines were rejected with inventory preserved. [Retail pattern assembly guide](https://www.ao-universe.com/guides/shadowlands/tradeskill-guides-5/general-crafting-4/pocket-boss-guide)

## Remaining source gaps

The inventory records ten standard variants with no A leaf, twelve with an A leaf and no positive placed combat source, and two A leaves excluded by the QL window. These counts distinguish item identity from corpse availability. Quest and ready-made blueprint acquisition is separate. The Great Ice Golem, for example, has a documented quest blueprint path. The six older QL1 projections have incomplete corpse and assembly evidence. [Great Ice Golem quest](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/penumbra/ice-golem-quest-redeemed)

Canceroid Cupid's mixed `ARVDNU` also contains Unpolluted Crystal. Raising its QL window would change the crystal's quality and relative chance. Razor the Battletoad's QL255 `RZTB` group is outside its sole declared Jagged Slither L190 window, and the available sources do not establish that Penumbra spawn as its retail QL255 owner. Those gaps need exact source or weighting evidence. Live client verification and retail drop rates are unverified.

## Local validation

| Check | Result |
| --- | --- |
| Baseline reproduction | 20 cases × 20,000 rolls. Every test failed its expected fragment-availability assertion on the baseline. Independent case seeds were reused in the corrected runs. |
| Focused gameplay and loot | 73 passed, zero failed or skipped. Includes 26 simulation cases × 20,000 rolls, 28 player-earned corpses, all 588 deterministic witnesses, the six full assembly chains and two cross-variant rejects, and existing equipment-loot checks. |
| Expanded regression | 1,084 passed, 37 inherited failures and 11 skipped of 1,132. All failed names, assertion or exception signatures, first stack frames and skip names match AOR-BUGFIX-001. |
| Architecture, governance and catalog | Passed on `c7210f756e88ceb550331c9368a01586ea3a75e2`. All 45 architecture mutation checks and 15 runtime catalog fixtures passed. No new architecture findings. The 206 inherited findings remain visible. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New all compiled and passed output checks. Governed feature receipt exit 0, 53.1 seconds. Existing dependency and compiler warnings remain. |
| GameData | Semantic baseline comparison verified exactly 46 item-hash changes and eight NPC loot bands and no other JSON fields. The feature wrappers verified all 480 canonical navigation meshes and bound source and data to local validation receipts. |
| Git integrity | `git diff --check` and `git fsck --connectivity-only --no-dangling` passed. |

Tests used `tools\windows_release_contract.cmd run-feature-validation -- dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter <selection>` with the installed .NET executable. Focused selection was `FullyQualifiedName~PocketBoss|FullyQualifiedName~EquipmentLootTests`. The optional existing RK test catalog input selected the owning checkout's canonical GameData. Expanded validation reused the exact 59-term Bugfix 001 selector. Declared subprocess timeouts were 760–1,250 seconds. All runs used host capacity preflight and the existing monitored storage reservation and process-tree cleanup.

ItemTemplates SHA-256 `f55813491710bf0ecc1dc5aef0c2acfee19edb375a7326e9ff2a5af5b12b4d3a`. NpcTemplates SHA-256 `bbdd358af4c30702b4a7e562e65a57a8019248450a2040ade93e9cfc32335149`.

The architecture command was `Tools\validate_local.cmd --base 9c7cc01aa7db7ae4fb9802f0d6d3b5655c703fca --receipt .local\aor-bugfix-002\architecture-gate.json`. The four-engine command was `tools\windows_release_contract.cmd run-feature-validation -- "%ComSpec%" /d /c "<owning checkout>\NewZoneEngineBuild\build.cmd"` with the resolved cmd.exe path and a 1,320-second timeout. The final report is the sole difference from the validated candidate. Removed 6,832,767 bytes of reproducible task scratch. The owning checkout retains 1,416,725 bytes of compact diagnostics and analysis in ignored `.local/aor-bugfix-002`. No push or deployment took place.
