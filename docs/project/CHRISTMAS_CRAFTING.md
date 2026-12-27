# Outdoor Christmas crafting

## Coverage for XMAS-005

The review covers 52 directional recipes in `GameData/Tradeskills.json`. The starting catalog held 12 older recipes and 33 from XMAS-003. Seven additional screwdriver conversions bring the complete catalog from 107,070 to 107,077 rows. The two robot-brain recipes and all other existing entries retain their original bytes.

| Family | Steps | Inputs and output |
| --- | ---: | --- |
| [Christmas Tree](https://wiki.aodb.us/wiki/Christmas_Trees) | 1 | Apply ornaments 245649 to pine tree 245609 for 245611. Consume both. |
| Gingerbread | 9 | Keep cutters 274122–274124 and cut dough 274121 into 274137–274139. Bake each in cooker 274130, keeping the cooker. Frost 274140–274142 with 274126 for 274116, 274118 or 274120. |
| Snowman | 7 | Add 296604 to 296603. Add 296605, 296606, 296608 and 296607 in sequence. Finish with 296610 for 296611 or 296609 for 296612. |
| Snowflake etching | 16 | Apply 284972 and its successive states to sprays 284636, 284720, 284721, 284722, 284739, 284742, 284776 and 284780 in order. The resulting 284980 cycles through seven other patterns and back with a screwdriver. |
| Clothing, lights and weapons | 18 | Two Snowflake Shirt, two Icicle Sword, four lantern, two Winter Bell, four star torch and four Snow Blower conversions. |
| Workshop toy | 1 | Put 294130 in 294126 to make 294127. The wrapping table is a separate Workshop interaction. |

**Observed** The [AO Universe workbook](https://www.ao-universe.com/forum/viewtopic.php?p=33286) documents the snowman, etching, cookie and several reversible item combinations. The Christmas Tree and gingerbread catalog entries specify no skill requirements. The cooker, cutter and screwdriver stay in inventory. Results are fixed QL1. Stored item properties govern equipping and using a result separately.

## Seven added directions

Each recipe uses 150922 as the retained source, consumes one QL1 target and delivers one QL1 result. The existing Icicle Sword conversions supply that policy. No numeric skill threshold is documented for the new recipes.

| Target | Result | Basis |
| --- | --- | --- |
| 294040 and 294041 | Each other | Both Floating Golden Star Torch descriptions explicitly name the screwdriver and the opposite equipment slot. The two templates share an icon and appearance. |
| 289234 | 290969 | Inferred reverse of the replica lantern conversion. Both replicas share flags, value, appearance and wear requirements. The standard lantern has both conversions. |
| 294521 and 294669 | Each other | Inferred Snow Blower editions. Both describe the hand change and have the same MonsterData use condition. |
| 294192 | 294669 | Earlier left edition. Its decoded properties match 294521 apart from identity. |
| 294438 | 294192 | Earlier right edition. Its description calls for conversion to the left. This is the only right edition lacking the MonsterData use condition. |

**Reconstructed** Converting either left edition produces the gated right edition. The catalog never grants unrestricted 294438 through a combine. Switching an older edition twice can therefore change its item ID. Confirm exact editions with paired before-and-after inventory records. Retail skill thresholds and consumed quantities for the reconstructed conversions also need direct observations.

**Scope** The portable tree uses its own activation effect. Gingerbread House 274144 is a present reward. The item text describes a house built of gingerbread plates, but no ingredient IDs or assembly sequence were recovered. The workbook identifies Gingerleets as the ingredient source and leaves the dough vendor unknown.
