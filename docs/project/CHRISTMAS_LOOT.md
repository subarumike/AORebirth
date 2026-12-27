# Winter leet drops and Christmas presents

## XMAS-004 provisional balance

The two wild profiles in `NpcTemplates.json` use the existing corpse roller. Each of the seven level bands has one opportunity per row. A miss is a valid result. `Chance / ChanceOutOf` controls each independent roll, with one QL1 item on success. Keep the original spawn levels, population selector and cooldowns separate from this policy.

| Roll | Profiles | Chance | ItemTemplates.json selection |
| --- | --- | --- | --- |
| XMSGIFTS | XMSANT and XMSICE | 50/100 | 294532 through 294539 with weights 7, 7, 7, 1, 7, 7, 7, 7 |
| XMSICEPARTS | XMSICE only | 50/100 | Each of the 17 materials has weight 1 |

**INFERRED** These are editable starting values. Half the kills offer one gift on average. Iceleets can also yield one component, so the chance of both drops is 25%. The weights make 294535 a 1% outcome per kill. Two of its eleven outcomes, 274144 and 274261, have base value 200,000 and are tradeable. Together they represent one such item per 550 wild kills in expectation. Vendor payout varies by merchant and skill. This limit only applies to the hunt. Wrapped Gifts use their own pool. No shop printer, Workshop wrapper or reusable scenery is part of the wild drops.

**OBSERVED** [Funcom describes winter leet gifts](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2760&table=CONTENT&template=content). The [AO Universe Christmas workbook](https://www.ao-universe.com/forum/viewtopic.php?p=33286) associates Iceleets with snowman components 296603–296610 and the etcher and sprays 284972, 284636, 284720–284722, 284739, 284742, 284776 and 284780. The exact winter gift editions, per-variant tables and chances still need retail confirmation.

## Opening gifts

**PROVEN from item definitions** At QL1 the eight gifts above invoke AAAA, M5VI, ZZFP, M9GQ, CR20, AAAA, M5VI and ZZFP respectively. 301742 requires two free slots and invokes FIUN twice. [AO Universe describes the Workshop gifts and held Unique outcomes](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/santa-leets-workshop). The existing random Unique rule issues feedback without a replacement draw. The existing fixed, already-held Unique check refuses the use up front.

**INFERRED** The following memberships are reconstructions. Each direct equally eligible child currently has weight 1. Set positive `SpawnWeights` for every direct leaf in a pool to tune only that parent's tied quality outcomes. The normal quality and inventory rules still apply.

| Pool | Evidence and selection |
| --- | --- |
| M5VI | Prior versions of gifts [205843](https://auno.org/ao/db.php?id=205843&patch=18030100), [285012](https://auno.org/ao/db.php?id=285012&patch=18030100) and [285017](https://auno.org/ao/db.php?id=285017&patch=18030100) point to MOSU, DNML and SFET. [Funcom](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2762&table=CONTENT&template=content) identifies Tree Dress 300793 as a Christmas gift. Its specific pool is inferred. |
| ZZFP | Prior versions of gifts [285008](https://auno.org/ao/db.php?id=285008&patch=18030100), [285013](https://auno.org/ao/db.php?id=285013&patch=18030100) and [285018](https://auno.org/ao/db.php?id=285018&patch=18030100) point to DCSA, SDLO and DLHK. A [community account](https://forums.funcom.com/t/gsps-christmas-2020-brainstorming-thread-ao/134867) places Throw Snowball v2.2 in gifts. The QL1 crystal 294023 and pool assignment are inferred. |
| FIUN | Six historical gift entries and six distinct icon/mesh pairs support 294534–294539. 294539 shares a visual with 294532 and 294533. Its selection is provisional. Both draws are independent, so matching non-Unique gifts are valid and receive distinct instances. |
| M9GQ | Retain the eleven historical families. Four mixed leaves use gift-specific QL1 carryable editions 273999, 274003, 274261 and 274175. This keeps the stationary 300859 out of inventory and preserves other uses of the original families. |

The Holiday Edition printer keeps its encoded tier gates, all 26 seals and original item restrictions. The four approved edition choices remain reconstructed. No new printer acquisition path is implied.

**UNVERIFIED** Exact retail weights require authoritative selection rows. Link kills, empty corpses and drops by monster, level and variant. Link each use to the source ID, pre-use inventory, resulting low/high IDs, QL and duplicate outcome. Verify repeated FIUN draws and the four printer editions in the client. Historical 274213 (D7EQ) and 285004 (PFMN) remain outside these pools pending unambiguous bindings.
