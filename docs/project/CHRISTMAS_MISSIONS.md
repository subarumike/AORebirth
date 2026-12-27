# Outdoor Christmas missions

## Dialogue and rewards

All three original Santa Leets (SALE, PF540 Old Athen, PF655 ICC and PF710 Omni-1 Trade) use the same script. The English lines are reconstructed. The mission journal, deletion, reacquisition, expiry and reward processing use the existing quest service.

- **Return the Stolen Gifts** starts with GFLE in Borealis. The [AO Universe walkthrough](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/return-the-stolen-gifts---holiday-2) supports two ordered inspections, retention of the six gifts and repeat play. The XMAS-003 NB35 objective and rewards are unchanged. Use STGI, SLGT, STGF, SOGF, SEGI and SOGT for 289475, 289578, 289580, 289588, 289587 and 289596 respectively. Present the same set of six types to GFLE and then any SALE. The inspection returns the submitted instances. The existing reward records grant Santa Bag 284567 and Atrox Ski Rack 289481. Exact visual variants and the stage representation remain inferred. Five source items name NB35. The sixth (289577) follows the same collection rule by reconstruction.
- **Find Gingerleet** uses existing OQTF, QAS 103716, with no XP or credits. The original quest dump supplies its name and action. The handoff from Santa to GERL in Stret West Bank, waypoint and completion upon reassurance are inferred. No SXUB objective or reward was established. Gingerleet remains reachable without this assignment.
- [Funcom](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2778&table=CONTENT&template=content) describes reassurance and the lantern or tent choice. Each interaction can give one QL1 item, 279551 or 279539. Existing possession checks include equipment, nested bags, open offers and bank. The restriction while held is reconstructed. There is no additional timer or permanent exclusion.
- **Craft supplies** use the same possession and capacity checks. The [tree guide](https://wiki.aodb.us/wiki/Christmas_Trees) supports Santa as the source for pine tree 245609 and ornaments 245649. The [craft workbook](https://www.ao-universe.com/forum/viewtopic.php?p=33286) associates dough 274121 with gingerleets. Offering that NoDrop ingredient through GERL after reassurance is an inference. Neither an exact retail dialogue for these supplies nor a dough vendor was established. See [crafting](CHRISTMAS_CRAFTING.md), [shops](CHRISTMAS_SHOPS.md) and [items](CHRISTMAS_ITEMS.md).

## Dungeon prerequisites

| Assignment | Observed native prerequisite | Outdoor trigger | Destination |
| --- | --- | --- | --- |
| [Santa Leet’s Workshop](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/santa-leets-workshop) | 8HQ8 or 15UR | 565 / 95351 | 6028 / 71564 |
| [Slush to Slush](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/slush-to-slush-3) | H03B | 665 / 304175 | 8070 / 73606 |
| [Skroog’d](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/skroogd-4) | 1YRS | 791 / 304777 | 8080 / 73616 |

**Observed** The outdoor points, packed quest requirements and destinations come from the native TeleportProxy2 programs. The workshop guide describes a 24-hour assignment. The other two offers have no established expiry here.

**Reconstructed** Santa offers journal entries with entrance waypoints. The workshop offer uses the first branch 8HQ8. The alternative 15UR is recognized as the other operand in that door's expression. No second mission or bypass was created. Only an active, unexpired entrance assignment in its originating playfield can satisfy the corresponding predicate. The native program supplies the destination. Unknown quest predicates still abort evaluation, including negated programs.

**Remaining** These are entrance prerequisites. Interior progress, completion, instance cleanup, follow-on missions, re-entry timers and encounter payouts require XMAS-006 through XMAS-008. No extra rewards or lockouts are assigned for taking an offer. Compare retail offer and journal packets, including the alternate workshop route, entry acknowledgments and post-completion eligibility before treating the scripted branches as exact retail dialogue.
