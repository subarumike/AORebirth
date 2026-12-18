# AOR-BUGFIX-008 — Shadowlands Garden and Sanctuary Vendor Ammunition

## Summary

| Measure | Result |
| --- | --- |
| Starting integration commit | `7ec7d246c884d35359683e14a3ecaaf79c11def3` |
| Locations audited | 24 faction gardens and sanctuaries across all seven regions |
| NPC vendor placement records reviewed | 150 |
| NPC vendor endpoints corrected | 52 across six native shop templates |
| Weapon vendors gaining ammunition | 24 Flaming Barrels |
| Gear vendors gaining reliable ammunition | 24 Gear & Ammo and four Protection placements with the same native shop |
| Canonical stock records added | 36 entries across six profiles, yielding 312 stable offers |
| Native item and spawn records changed | 0 |

## Original evidence and root causes

**Observed.** The retained retail Nascence shop inventories, represented by the accepted `GameData/PlayfieldContent/4676/Npcs.json` and `4677/Npcs.json` records, show all six ordinary ammunition products at the two Gear & Ammo vendors. The corresponding Flaming Barrels captures carry weapons. The original item-resource shop inventories and canonical `items.dat` agree. Flaming Barrels uses native shop items `223551`, `223552` and `223553` with 16, 16 and eight weapon stock rows respectively. None of the three has an ordinary ammunition entry. Gear & Ammo uses `223562`, `223563` and `223564`. Each contains six ammunition hash rows with an inclusive QL band of 1–75, amount 1 and a chance value of 60. The eligible ammunition leaves exist at QL 1 only. The evidence was read from AO Stripdown's decoded original gameplay definition index and binary, and cross-checked against the retail shop hash catalog and canonical item records. No original evidence was modified.

**Proven.** The baseline Garden NPCs, including Nascence, use the native shop items equipped by the canonical NPC definitions. The accepted capture JSON inventory is evidence for these placements. It does not supply the stock of these hash-spawned actors. Native rows reach `ShopStock.EnsureFreshFromShopInventory` with their item hashes and original operands intact. For Gear & Ammo, the generator selects a QL uniformly from 1 through 75, then applies the 60% chance. A roll other than QL 1 cannot resolve an eligible ammunition leaf and yields no offer. Each affected native row therefore had a 0.8% chance per refresh before any other publication constraints. Flaming Barrels had no row to resolve. Item hashes, item creation, shop publication and purchase were able to handle valid QL 1 records.

**Reproduced.** On the Bugfix 007B baseline, the production shop regression opened Flaming Barrels on all 24 listed resources and found native weapons. All 24 cases stopped at the ammunition assertion with zero of six expected items. The raw Gear & Ammo rows and QL rejection establish the second failure mode independently. After the fix, all 52 applicable NPCs published all six exact templates once.

**Policy.** Stable stock for Gear & Ammo is consistent with the retained retail inventories. Adding ammunition to Flaming Barrels is an AORebirth convenience requested to make these weapon shops usable on their own. The exact original server depletion and replenishment behavior was unavailable. The stable, repeatable offer is the ordinary Rubi-Ka ammunition default. Original QL 1 item templates supply the quantities and prices. The existing access and purchase rules still apply. The separate Rocket Shop and anti-vehicle ammunition were reviewed and are outside this ordinary weapon-shop selection. [AO Universe Shopping Guide](https://www.ao-universe.com/guides/classic-ao/gameplay-guides-6/shopping-guide-2) · [AO Index item directory](https://www.aoindex.com/items)

## Ammunition selection

| Ammunition | Item ID | Original shop hash | QL | Rounds per purchase | Unmodified base value in credits |
| --- | ---: | --- | ---: | ---: | ---: |
| Bullets | 21605 | `EJEC` | 1 | 100 | 25 |
| Energy Weapon Ammo | 21609 | `AMKN` | 1 | 100 | 50 |
| Shotgun Shells | 21613 | `AMMO` | 1 | 100 | 80 |
| Arrows | 125219 | `ARRO` | 1 | 100 | 100 |
| Launcher Grenades | 126757 | `LAGR` | 1 | 100 | 120 |
| Flamethrower Ammunition | 21601 | `AMWV` | 1 | 100 | 80 |

The listed values are item values before the existing machine and character pricing rules. The affected native machine templates retain their price modifiers. The purchase path creates and persists ordinary ammo stacks and does not decrement the published offer. Repeated purchases use the same credit, stack, capacity and persistence checks as the rest of the shop.

## Vendor inventory audit

The table gives resource playfield, named vendor identity, authored four-byte placement hash, equipped shop item and coordinates (X, Y, Z) for corrected shops. The two rightmost columns identify the four vendors named Protection whose existing equipment is a Gear & Ammo shop, and the dedicated melee vendors reviewed. Every ranged and Gear & Ammo row in the table was opened through the normal NPC use path in validation. Nascence and Pandemonium have only the two applicable faction gardens in this dataset. [AO Universe Shadowlands travel](https://www.ao-universe.com/guides/shadowlands/gameplay-guides-5/travelling-through-the-shadowlands) · [AO Wiki Shadowlands Missions](https://wiki.aodb.us/wiki/Shadowlands_Missions) · [AO Wiki Pandemonium](https://wiki.aodb.us/wiki/Pandemonium)

| Region | Faction | PF | Garden or Sanctuary | Flaming Barrels | Gear & Ammo | Additional native ammo endpoint | Furious Fists, unchanged |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Nascence | Redeemed | 4676 | Aban | `OOOA` / 223551 at (414.43, 111.10, 439.27) | `OOOM` / 223562 at (422.55, 108.18, 425.50) | — | `OMOS` / 223544 |
| Nascence | Unredeemed | 4677 | Thrak | `CIOA` / 223551 at (491.24, 33.40, 311.52) | `CGOF` / 223562 at (490.96, 33.40, 306.00) | — | `CROU` / 223544 |
| Elysium | Redeemed | 4678 | Enel | `OMOI` / 223551 at (513.14, 97.11, 220.34) | `OMOE` / 223562 at (501.41, 97.11, 225.21) | — | `OAOU` / 223544 |
| Elysium | Redeemed | 4679 | Enel Sanctuary | `OMOI` / 223551 at (513.14, 97.11, 220.34) | `OMOE` / 223562 at (501.41, 97.11, 225.21) | — | `OAOU` / 223544 |
| Elysium | Unredeemed | 4680 | Shere | `CFOI` / 223551 at (645.89, 17.40, 415.65) | `CIOR` / 223562 at (645.60, 17.40, 406.31) | — | `CIOP` / 223544 |
| Elysium | Unredeemed | 4681 | Shere Sanctuary | `CFOI` / 223551 at (645.89, 17.40, 415.65) | `CIOR` / 223562 at (645.60, 17.40, 406.31) | — | `CIOP` / 223544 |
| Scheol | Redeemed | 4682 | Ocra | `OAOA` / 223552 at (501.41, 97.11, 225.21) | `OAOG` / 223563 at (513.14, 97.11, 220.34) | — | `OROU` / 223545 |
| Scheol | Unredeemed | 4683 | Roch | `CROA` / 223552 at (642.68, 17.40, 426.39) | `CGOM` / 223563 at (645.78, 17.40, 398.13) | — | `CAOU` / 223545 |
| Adonis | Redeemed | 4684 | Gilthar | `ODOL` / 223552 at (507.25, 96.96, 256.00) | `OROE` / 223563 at (501.41, 97.11, 225.21) | — | `OOOP` / 223545 |
| Adonis | Redeemed | 4685 | Gilthar Sanctuary | `ODOL` / 223552 at (507.25, 96.96, 256.00) | `OROE` / 223563 at (501.41, 97.11, 225.21) | — | `OOOP` / 223545 |
| Adonis | Unredeemed | 4686 | Dalja | `CGOA` / 223552 at (645.78, 17.40, 398.13) | `CAOA` / 223563 at (642.68, 17.40, 426.39) | — | `CFOU` / 223545 |
| Adonis | Unredeemed | 4687 | Dalja Sanctuary | `CGOA` / 223552 at (645.78, 17.40, 398.13) | `CAOA` / 223563 at (642.68, 17.40, 426.39) | — | `CFOU` / 223545 |
| Penumbra | Redeemed | 4688 | Cama | `ODOF` / 223553 at (506.40, 97.11, 221.45) | `OMOG` / 223564 at (513.14, 97.11, 220.34) | `ODOP` / 223564 at (510.15, 96.96, 251.34) | `OMOU` / 223546 |
| Penumbra | Redeemed | 4689 | Cama Sanctuary | `ODOF` / 223553 at (506.40, 97.11, 221.45) | `OMOG` / 223564 at (513.14, 97.11, 220.34) | `ODOP` / 223564 at (510.15, 96.96, 251.34) | `OMOU` / 223546 |
| Penumbra | Unredeemed | 4690 | Vanya | `CIOM` / 223553 at (645.89, 17.40, 415.65) | `CROM` / 223564 at (645.60, 17.40, 406.31) | — | `CIOU` / 223546 |
| Penumbra | Unredeemed | 4691 | Vanya Sanctuary | `CIOM` / 223553 at (645.89, 17.40, 415.65) | `CROM` / 223564 at (645.60, 17.40, 406.31) | — | `CIOU` / 223546 |
| Inferno | Redeemed | 4692 | Lord Galahad | `OAOL` / 223553 at (507.25, 96.96, 256.00) | `OAOF` / 223564 at (506.40, 97.11, 221.45) | `OAOR` / 223564 at (501.41, 97.11, 225.21) | `ODOS` / 223546 |
| Inferno | Redeemed | 4693 | Lord Galahad Sanctuary | `OAOL` / 223553 at (507.25, 96.96, 256.00) | `OAOF` / 223564 at (506.40, 97.11, 221.45) | `OAOR` / 223564 at (501.41, 97.11, 225.21) | `ODOS` / 223546 |
| Inferno | Unredeemed | 4694 | Lord Mordeth | `COOI` / 223553 at (645.60, 17.40, 406.31) | `CEOA` / 223564 at (642.68, 17.40, 426.39) | — | `CROS` / 223546 |
| Inferno | Unredeemed | 4695 | Lord Mordeth Sanctuary | `COOI` / 223553 at (645.60, 17.40, 406.31) | `CEOA` / 223564 at (642.68, 17.40, 426.39) | — | `CROS` / 223546 |
| Pandemonium | Redeemed | 4696 | Redeemed Pandemonium | `OROL` / 223553 at (506.40, 97.11, 221.45) | `OROG` / 223564 at (510.15, 96.96, 251.34) | — | `OMOF` / 223546 |
| Pandemonium | Unredeemed | 4697 | Unredeemed Pandemonium | `CMON` / 223553 at (645.89, 17.40, 415.65) | `CGOG` / 223564 at (645.60, 17.40, 406.31) | — | `CSOP` / 223546 |
| Scheol | Redeemed | 4698 | Ocra Sanctuary | `OAOA` / 223552 at (501.41, 97.11, 225.21) | `OAOG` / 223563 at (513.14, 97.11, 220.34) | — | `OROU` / 223545 |
| Scheol | Unredeemed | 4699 | Roch Sanctuary | `CROA` / 223552 at (642.68, 17.40, 426.39) | `CGOM` / 223563 at (645.78, 17.40, 398.13) | — | `CAOU` / 223545 |

### Native stock tables

Redeemed placement hashes in the audit resolve to Or-Mada of Flaming Barrels, Or-Mada of Gear & Ammo, Or-Mada of the Furious Fists or Or-Mada of Protection. The Unredeemed counterparts are Craig-Or of Flaming Barrels, Craig-Or of Gear & Ammo and Craig-Or of the Furious Fists.

| Native shop | QL band | Native stock groups |
| --- | --- | --- |
| Flaming Barrels `223551` and `223552` | 1–75 and 75–150 respectively | `COAS`, `COBW`, `COGR`, `COLR`, `COPS`, `CORI`, `COSH`, `COSU`, `UCLO`, `UCPI`, `UNAS`, `UNBO`, `UNGR`, `UNRI`, `UNSH`, `UNSU` |
| Flaming Barrels `223553` | 100–150 | `RAAS`, `RABO`, `RAGR`, `RALR`, `RAPS`, `RARI`, `RASH`, `RASU` |
| Gear & Ammo `223562`–`223564` | 1–75 | The six ammunition hashes listed above |
| Gear & Ammo `223562`–`223564` | 1–75, 75–150 and 100–150 respectively | `SKWE`, `AGEN`, `MAAS` |
| Gear & Ammo `223562`–`223564` | 1 and 201 respectively | QL 1 groups `BWOR`, `BXON`, `BXOL`, `BUOC`, `BBOT`, `BFOG`. QL 201 groups `SVLN`, `SOLM`. |

The native generator expands each line by child group, rolls QL and chance for each requested attempt, and keeps distinct item and QL triplets up to the existing 64 random-slot cap. All six listed shop templates use a chance value of 60. Flaming Barrels supplies ten attempts per child group. Gear & Ammo uses 30 attempts for `SKWE`, 15 for `AGEN` and `MAAS`, and one for each remaining group. The data supplement adds six or fewer fixed offers after the existing rolls. The original Nascence captured ranged inventories published 144 and 148 rows.

### Related inventory

The 24 Furious Fists shops use native melee templates `223544`, `223545` and `223546`. Their lists have no ordinary ammunition. The other 74 shop placement rows cover protection, nano, keyed or specialized merchandise. None of those 98 endpoints was changed. An additional 32 placement rows outside these gardens and sanctuaries share the affected native machine IDs. The playfield guard preserves their current behavior. At PF4312 the production village Flaming Barrels shop published weapons without the new supplement.

The original catalog review covered 732 native shop items. Eight contain standard ammunition hashes. Five of those use at least one QL band broader than the available ammunition leaves. Three were the Gear & Ammo templates fixed here. Howard Machine `42959` and GregorHallMachine `45121` have four other broad-band ammunition rows between them. Those rows are outside this change and their current live bindings and intended inventory were unverified.

## Implementation

`GameData/VendingMachines.json` supplies fixed-QL items selected by native machine and resource playfield. The existing vending-machine reader validates the shape and bounds, including duplicate item and playfield checks. `TradeService` resolves every selected item to its exact QL in the existing item catalog before publishing shop stock. An unresolvable selected item rejects the shop opening and logs the offending record. Fixed, configured and key-gated stock keep their existing precedence.

`ShopStock` performs the original rolls first, then adds any missing fixed offers by item triplet. If a native Gear & Ammo roll already supplied an item, the existing offer is retained once. The additional offers do not consume any randomized inventory slots or RNG draws. NPC bindings, equipment, specialized restrictions, purchase pricing, persistence and anti-duplication rules are unchanged.

## Gameplay validation

| Check | Before | After |
| --- | --- | --- |
| 24 Flaming Barrels shops | 24 published weapons, zero ordinary ammunition offers at each | 24 publish their weapons and all six ammunition types |
| 28 shops equipping native Gear & Ammo stock | Native availability limited by the 1–75 roll against QL 1-only leaves | All 28 publish all six ammunition types once |
| Purchases | Ammunition could not be purchased from the 24 ranged vendors | Purchases from both named vendor types at all 24 locations deduct the expected credits, persist QL 1 stacks of 100 and stack to 200 |
| Reopen and insufficient credits | Ammunition offer missing from ranged vendors | Stock remains available on reopen. Zero-credit purchases leave the inventory, cash and persistence batch unchanged |
| Full storage | Ammunition offer missing from ranged vendors | Full inventory and overflow reject the purchase without a charge or insert. A freed overflow slot permits one persisted 100-round stack |
| Reload and fire | Ranged-vendor ammunition could not be acquired for the check | All six purchased ammunition types reload a compatible canonical weapon and consume the expected rounds through the normal reload and firing paths |
| Unrelated stock | Baseline seeded native rolls | 576 matched stock generations across the six affected templates retain the baseline non-ammunition rows and publish each offered ammunition type once |
| Outside target playfields | Village native ranged stock | PF4312's offers remain unaffected |

The purchase cases use canonical placement, NPC templates, item structures, shop publication and the incoming trade handler. Assertions inspect the published shop messages and persistence batches. The firing cases purchase the ammunition through the shop, equip a compatible canonical weapon, and exercise the production reload logic and weapon tick. These are automated server gameplay tests using controlled network and persistence endpoints. The official AO client and a live database were outside this validation.

## Regression and integration

| Gate | Outcome |
| --- | --- |
| New production-path suite | All 38 passed. The baseline reproduction failed at the expected missing-ammunition assertion in all 24 ranged-shop cases. |
| Combined gameplay regression | 1,181 passed, 37 inherited failures, 11 skipped. Every inherited failure name, error and first stack frame matched Bugfix 007B. All skip names matched. |
| Canonical stock diff | Both pre-existing vending profiles are identical to the baseline. The six added profiles each contain the same six exact QL 1 items and together cover all 24 resources for each vendor type. The packed navigation mesh set is unchanged. |
| Architecture, catalogs and governance | Passed 45 mutation checks, 19 catalog contract tests, seven input-admission tests and 15 runtime fixtures. Architecture recorded 206 inherited findings and zero introduced findings. |
| Four Windows engines | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New built and verified. The five package advisory warning signatures matched Bugfix 007B. |
| Git and isolation | Whitespace, ancestry and object connectivity verified. The original checkout retained the same 170 tracked and untracked change entries. |
| Supplemental vendor, trade and weapon regression | 63 passed, 20 inherited failures and one skip on both the baseline and patch. All 20 failure messages and first stack frames, and the skip name, matched. These failures were outside the combined suite and include captured shop fixtures, vendor death, player trades, shop pick removal and one NPC weapon tag assertion. |

The feature wrapper ran `ZoneEngine_New.Tests.csproj` with the 38-case `ShadowlandsVendorAmmoTests` selection, the unchanged Bugfix 007B combined selection plus that class, and a supplemental vendor, trade and weapon selection on both revisions. `Tools\validate_local.cmd --base 7ec7d246c884d35359683e14a3ecaaf79c11def3` passed. The Windows build used the existing `NewZoneEngineBuild\build.cmd` through `run-feature-validation`. The build and combined test receipts agree on GameData manifest `05a91c0e1f5a0dc1aad4c6182a5fbc0e32e1c32947f5bb5cdc9430dc5a1b0575`. The architecture and build ran against `edeadac72840eca0b21c5be5df3864dd8ebedd35`. The combined test receipt identifies the same runtime changes and test source. The final amendment updates this report only.

The combined integration is ready for Deployment 003 release validation. The 37 combined and 20 supplemental inherited failures remain. Official-client verification for the shop interface and live purchases is still pending. Exact retail replenishment is unverified.

Retained 7 scoped run logs and the architecture receipt, totaling 82,100 bytes, under the integration worktree's ignored `.local/aor-bugfix-008/` directory. Temporary report staging was retired.

The integration branch retains Bugfix 003 `044b1f4c2`, Bugfix 006 `b31af3cc4`, Bugfix 007 `80353e179` and Bugfix 007B `7ec7d246c`. Bugfix 008 is the next local commit in that history. No push, deployment or production data change was performed.
