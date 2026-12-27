# Slush to Slush actors and rewards

## Evidence

**Observed.** The [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/slush-to-slush-3) names the creatures and bosses, describes owner-level scaling, and separates general, Dust Brigade and boss loot. Each linked item ID was checked against the decoded item definitions. The guide links the QL220 shirt for the entire set. The seven pieces have corresponding QL1 and QL220 rows. Both Christmas 2018 placement items (304350 and 304351) carry the same 22 positions.

**Observed.** All 22 actor updates link by name, MonsterData, original slot coordinates, identity and corpse. All had level 231 for a level 220 owner, family 135 and initial health damage zero. The exact level point in NpcTemplates records measured health, speed, size, initiatives and AggDef. The native source keys and coordinates remain unchanged.

| Site | Actor | Name | Model | HP | Scale | Speed | Weapon | SAW samples |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- | ---: |
| DOBP ×4 | S7DO | Dust Brigade Trooper | 26092 | 60071 | 105 | 955 | IDIF | 1 |
| DTBX ×5 | S7DB | Dust Brigade Excavator | 26090 | 60071 | 105 | 955 | QLRN | 2 |
| GDSE ×3 | S7GS | Gelid Spinetooth | 226557 | 69313 | 76 | 1242 | QLRN | 2 |
| EFEW ×4 | S7ME | Malah-Efewel | 209245 | 73934 | 127 | 955 | QLRN | 2 |
| RXXB ×3 | S7IS | Bleeding Shadow | 209125 | 73934 | 127 | 955 | QLRN | 3 |
| LHSI | S7LS | Lethargic Spinetooth | 226557 | 138626 | 200 | 478 | PWDP | 1 |
| IEGL | S7IG | Ice Golem | 95384 | 184834 | 200 | 955 | PWDP | 1 |
| AFDE | S7AD | Afreet Deavello | 209448 | 184834 | 200 | 955 | QRZU | 1 |

**Observed.** All Troopers carried appearance item 304252 at QL1. Their actual attack weapon differs. Both Dust Brigade roles use the measured faces, head and backpack meshes, textures and overrides. Armor values were unavailable. Neither visual meshes nor body overrides imply armor bonuses. Frostfire and Frostburn share MonsterData 302651 at levels 1 and 300 respectively. Unnatural Ice uses the existing visual body 269727. Indicator appearances and damaging ground objects are distinct.

**Inferred.** Thirteen attack starts establish each role's weapon. The other nine slots inherit their role's profile. Outside the single measured level, preserve the solo donor bands and combat tuning. S7ME starts with the same provisional combat donor as S7IS and has its own identity, appearance and rewards. Missing AC values retain previous canonical donor limits.

## Scaling and combat

The normal NPC resolver rounds each interpolated stat to the nearest integer with midpoint ties away from zero. At actor level L between adjacent bands A and B the value is round(statA + (statB − statA) × (L − A) / (B − A)). Values at the three anchors are editable in NpcTemplates.json. Other stats come from the named base actor.

| Roles | HP at 1 | HP at 150 | HP at 300 | Health donor |
| --- | ---: | ---: | ---: | --- |
| S7DB, S7GS | 25 | 13,369 | 86,667 | DIBP |
| S7DO, S7IS, S7ME | 20 | 10,695 | 69,333 | DTBC |
| All bosses | 125 | 26,738 | 173,334 | W6GR |

The exact 231 overlay does not affect interpolation on adjacent levels. Outside that point, the health anchors above remain fixed and independent of later donor updates. There is no inferred cash award from the corpse credit field. Attack weapon wrappers 304362, 294064, 304342 and 294067 expand IDIF, QLRN, PWDP and QRZU. Their Heavy Strike and Heavy Smash effects follow native on-hit rows. The direct Cryo Blast from Excavators and Afreet uses a provisional ten-second combat pulse.

## Loot policy

**Observed.** Nineteen opened corpses contained 30 visible single items covering 26 identities. Three corpses had no inventory window. The additional 20 identities in this table are associated with their recorded sources. The observed legwear and sleeves used equal QL220 endpoints. No probabilities or guarantees can be measured from one journey.

| Source | Additional templates observed |
| --- | --- |
| Trooper | 274174, 294530, 284718 |
| Excavator | 296544, 205839, 304220 |
| Gelid Spinetooth | 289552, 296558, 294040 |
| Malah-Efewel | 294443, 296557, 289461 |
| Bleeding Shadow | 284658, 294669 |
| Lethargic Spinetooth | 284651, 289461, 296544 |
| Ice Golem | 294034, 296955, 296581 |
| Afreet | 259904, 284657, 284658, 274174 |

**Inferred.** Keep the existing ordinary social chance of 25% and Brigade gear chance of one in eight. Each ordinary role has another independent 25% ticket for its observed additions. Bosses retain one common draw and a separate 50% gear draw. The first new item on Spinetooth and Afreet joins that boss's common options. The other boss additions each roll independently at 50%. These choices make the observed three and five item inventories possible without guaranteeing those counts. The maximum is four on Spinetooth and five on the other two. Per-source pools are disjoint. NpcTemplates contains the provisional chances and ItemTemplates the weighted membership.

All rows are single nonstackable items. A dash indicates neither Unique nor NoDrop. Carried Unique checks, corpse ownership and transfer use the existing inventory and loot services. No separate mission payout is inferred.

| Pool | ID or low/high pair | Name | QL | Restrictions |
| --- | --- | --- | --- | --- |
| Social | 284613 | Christmas Lights | 1 | — |
| Social | 274313 | Dancing Mr. Claus | 1 | Unique, NoDrop |
| Social | 304218 | Festive Sweater | 1 | Unique, NoDrop |
| Social | 289447 | Holly Nanospray | 1 | — |
| Social | 284717 | Snowflake Placard | 1 | NoDrop |
| Social | 289532 | Snowglobe | 1 | — |
| Social | 273999 | The Naughty List Boxers | 1 | NoDrop |
| Social | 274003 | The Naughty List Bikini Top | 1 | NoDrop |
| Social | 274002 | The Naughty List Bikini Bottoms | 1 | NoDrop |
| Social | 285057 | Winter Leet Pet (Winter Leet Series 1) | 1 | — |
| Social | 259929 | Winter Survival Kit | 1 | Unique, NoDrop |
| Social | 294047 | Wrapped Box Head | 1 | NoDrop |
| Gear | 304238/239 | Frozen Excavation Helmet | 1–220 | NoDrop |
| Gear | 304240/241 | Frozen Excavation Satchel | 1–220 | NoDrop |
| Gear | 304242/243 | Frozen Excavation Legwear | 1–220 | NoDrop |
| Gear | 304244/245 | Frozen Excavation Shirt | 1–220 | NoDrop |
| Gear | 304246/247 | Frozen Excavation Sleeves | 1–220 | NoDrop |
| Gear | 304248/249 | Frozen Excavation Gloves | 1–220 | NoDrop |
| Gear | 304250/251 | Frozen Excavation Boots | 1–220 | NoDrop |
| Gear | 304252 | Frostburned Mother Nitrogena | 1 | NoDrop |
| Boss exclusive | 296545 | Candy Shoulderpads | 1 | NoDrop |
| Boss exclusive | 259931 | Crown of Winter | 1 | Unique, NoDrop |
| Boss exclusive | 304222 | Elf Mask | 1 | NoDrop |
| Boss exclusive | 304221 | Festive Tights of the North | 1 | NoDrop |
| Boss exclusive | 259897 | Holiday Hologram | 1 | Unique, NoDrop |
| Boss exclusive | 259939 | Holiday Hologram Burst | 1 | Unique, NoDrop |
| Boss exclusive | 284715 | Holiday Hologram Swirl | 1 | Unique, NoDrop |

Armor follows the actor level up to QL220, using a single high endpoint from that level onward. The armor endpoint convention for the other five pieces and the exact lower-level spread are inferred. The weapon and additional rewards are QL1. The pet remains the linked Series 1 edition. The existing native properties and restrictions apply. No separate journal item payout was observed.
