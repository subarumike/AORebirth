# Skroog'd · PF8080

## Mission and access

**OBSERVED** Santa's help menu leads directly from the previous Workshop question to the kill order. The recording shows General - Marl'Sinuh in the Entryway, the fixed Corridor elevator, Automated Sentry - Tannen'Bau in Assembly and Fleet Admiral - Skroog'Khazoh in the Control Room. This ordering and the displayed names differ from the [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/skroogd-4), which calls the General Iiari-Sinuh and the Sentry Tannen'Baum. Preserve one General and one Sentry. No second variant or extra floor was observed.

**PROVEN** The original 1YRS admission check belongs to PF791 (Holes in the Wall, west of Last Ditch via Stret West Bank). The journal waypoint [832, 6, 1523] differs from the physical entrance. The 24-hour assignment (105451, icon 11330, NoDelete) targets FACG. Admiral death completes it before looting or exiting and starts a 20-minute cooldown (105452, icon 244818). The local wait key S8CD is separate from the native mission hash. No direct cash, item or XP reward. The native exit leads to PF791 at [838, 1, 1523].

**INFERRED** Reuse the private solo policy of the other seasonal instances with durable kill progress. One observation cannot determine group eligibility, the prerequisites on older content, additional dialogue branches, death, reset, or cold reentry. No additional prerequisite has been added. A restart preserves completed kills and the remaining cooldown without respawning cleared bosses. No extra rewards on relog.

## Placement references

**PROVEN** Both native 304805 and 304806 OnTerminate programs contain these same 18 slots. Headings are preserved in [Quests.json](../../GameData/Quests.json). Each of 17 independent horizontal matches agreed to within 0.02 world units, before normal grounding. Slots describe spawn data, never live identities.

| Slot | Native key | X / Y / Z | Stage | Local template | Basis |
| ---: | --- | --- | --- | --- | --- |
| 0 | FACG | 355 / 23 / 44 | Control Room | S8FA | Matched |
| 1 | GODB | 232 / 1 / 36 | Corridor | S8SP | Matched |
| 2 | GODB | 17 / 2 / 78 | Entryway | S8SP | Matched |
| 3 | GODB | 232 / 1 / 67 | Corridor | S8SP | Matched |
| 4 | GODB | 312 / 7 / 96 | Assembly | S8SP | Matched |
| 5 | GODB | 47 / 2 / 118 | Entryway | S8SP | Matched |
| 6 | HEWR | 17 / 2 / 38 | Entryway | S8HG | Matched |
| 7 | HEWR | 313 / 20 / 89 | Assembly | S8HG | Matched |
| 8 | HEWR | 212 / 1 / 26 | Corridor | S8HG | Matched |
| 9 | HEWR | 252 / 7 / 1 | Corridor | S8HG | INFERRED, sixth gift outside room rectangle |
| 10 | HEWR | 59 / 2 / 98 | Entryway | S8HG | Matched |
| 11 | HEWR | 44 / 2 / 59 | Entryway | S8HG | Matched |
| 12 | MCFG | 192 / 10 / 78 | Corridor | S8CO | Matched |
| 13 | MCFG | 52 / 2 / 79 | Entryway | S8CO | Matched |
| 14 | MCFG | 294 / 25 / 99 | Assembly | S8CO | Matched |
| 15 | MCFG | 303 / 2 / 60 | Assembly | S8CO | Matched |
| 16 | NWSX | 143 / 7 / 79 | Entryway | S8GE | Matched |
| 17 | QINN | 302 / 2 / 16 | Assembly | S8SE | Matched |

**INFERRED** Slot 9 uses the same HEWR binding as all five observed gifts. Its native point lies beyond the Corridor rectangle in Rooms.json. It is preserved at the source point. No successful route requires killing it. The native level-one LE75 point remains under the normal hash spawn owner. A separate Spawn Leet (slot 18, first observed near 130 / 7 / 70) maps to the MDCK selection in 304807, which matches the 230 observation at owner level 220. The Decoy (slot 19, 138 / 5.585 / 76) appeared just after General death. Reconstruct that trigger once and persist its defeat independently. The General's portal does not require a decoy kill. The boss-linked portal sources ELEP, EPOR and KLNL match the native termination operations on 304808, 304809 and 304810. Native ToUse checks prohibit use during allied combat.

| Stage | Elevator template | Unlock | Destination |
| --- | ---: | --- | --- |
| Entryway | 304811 | General | 192 / 14 / 112 |
| Corridor | 304812 | LEPO, available on entry at 202.5 / 0.2 / 17 | 273 / 25 / 87 |
| Assembly | 304813 | Sentry | 355 / 23 / 86 |
| Control Room | 304814 | Admiral | 838 / 1 / 1523 in PF791 |

## Combat

**OBSERVED** The ordinary population and officers were level 228 at owner level 220. The Spawn Leet was level 230. The invader kill count advanced after 13 deaths, matching every family 1015 alien including the Decoy. Neither family 1014 gifts nor the Spawn Leet changed it. No measured AXP amount. The Invader flag opts these templates into existing alien pool, team splits, grey filters, caps and progression instead of overwriting their observed family.

| Local hash | Actor | Model | Family | HP | Scale | Run speed | Donor |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| S8SL | Spawn Leet | 40059 | 8 | 45483 | 127 | 942 | LE75 |
| S8SP | Specialist - Xoch'Nakthi | 247879 | 1015 | 22016 | 50 | 2748 | ARCTEK |
| S8HG | Heavily Wrapped Alien Infested Gift | 294110 | 1014 | 8146 | 130 | 2000 | W6HG |
| S8CO | Commando - Ankari'Uri | 260280 | 1015 | 35225 | 100 | 2748 | W6JA |
| S8GE | General - Marl'Sinuh | 251784 | 1015 | 128031 | 200 | 2748 | W6GR |
| S8DE | Decoy - Marl'Sinuh | 251781 | 1015 | 441 | 75 | 2748 | ARKQQR |
| S8SE | Automated Sentry - Tannen'Bau | 304794 | 1015 | 192047 | 400 | 2748 | W6GR |
| S8FA | Fleet Admiral - Skroog'Khazoh | 304718 | 1015 | 230456 | 200 | 2748 | W6GR |

**PROVEN** Four gifts, two Specialists, a Commando and the Decoy advertised QLRN before attacks. The Sentry advertised BPXU. The associated native equipment 294064 and 304817 invokes the respective weapon ranges 294062–294063 and 304815–304816, which cast Heavy Strike 294058. The observed 3–5% cold hits fit its native 1–5% range. Material overrides were observed on the General and Admiral. Glacial Lance 125763 was attempted by the Decoy. Weapon advertisements establish attack profiles. No verified armor slots or armor ratings were available.

**INFERRED** Glacial Lance is a fixed 602–1268 hit before the nano line bonus. The native skill checks are 130 > 750 and 129 > 679. The donor crosses both checks at actor level 154 between the 150 and 228 anchors. Use that as the timed cast minimum. Lower-level Decoys retain their native weapon. The threshold and four-second interval are provisional.

**INFERRED** Use QLRN for the unobserved members of the same infantry/gift groups and both other alien commanders, plus the donor's leet bite for the Spawn Leet. Guide-backed secondary behavior uses the ordinary timed attack caster for the General's stun and Sentry's explosion. The specific choices 128221 at 18 seconds and 304682 at 25 seconds, the stationary Sentry and the four-second decoy cast interval are provisional. Self-casts 304677, 304349 and 304675 are event chatter loops. Their intervals do not establish combat cadence. Exact chatter, a General knockback, telegraphs and alternative boss variants remain unverified.

**INFERRED** The sequence uses round-away-from-zero(owner level × 228 / 220). The helper alone follows 304807's five-through-215 owner bands, then 230 at level 220. Actor anchors 1, 150, observed level and 300 use the listed donor's skills and defensive stats. The Workshop solo equivalents W6GR for officers, W6HG for gifts and W6JA otherwise supply the HP curve and upper AC bounds. Scale HP by the ratio of the observed value to the curve evaluated at the measured level. Health regeneration uses max(1, round(HP / 120)). Run speed is capped at the observed value. Combat aggression uses the solo donor policy. Observed corpse credits 5458 for ordinary aliens and bosses are scaled with level. No separate cash reward.

## Loot

Observed template membership and native identity survive the canonical loot, ownership and inventory rules. Source odds, counts outside the single observed roll and pool weights are provisional in [NpcTemplates.json](../../GameData/NpcTemplates.json) and [ItemTemplates.json](../../GameData/ItemTemplates.json).

- The guide links common QL1 items 304818, 304819, 284690, 304820, 304821, 259929, 274174, 259904 and 296544. Use equal weights within each boss's combined pool, without replacement.
- Commandos have one 25% roll, equally divided between 156763 and 294047. Neither Specialists nor gifts yielded a nonempty inventory. The helper and Decoy have no observed item rewards.
- General draws one, adding the observed 294521 to the common pool.
- Sentry draws two, adding 205840 and 294040. Two independent 30% chances for 304790 at its native QL100 retain the two separate Gag Nose slots seen in the same inventory.
- Admiral draws five, adding 304788, 274002 and 300837. The other recorded items, 304820 and 259929, already belong to the common pool. Only this officer has the separate provisional 10% chance for [Skroog's List 304822](https://www.aogalaxy.com/_items/item.php?aoid=304822), QL1. No guaranteed List.

The mid-level acceptance profile checks restart and early offer rejection. With Zone stopped, it advances the two quest dates by 21 minutes in the disposable fixture only and checks reoffer, fresh progress, evacuation and retained rewards. The independent acceptance route uses the existing disposable MySQL and loopback Login, World and Zone harness with AO_REBIRTH_CONNECTED_CHRISTMAS=skroog. AO_REBIRTH_SKROOG_SCOPE selects low, mid, high, death, admission, levels (death plus low and high), or all. It provisions non-GM martial artists offline and drives live actions through normal messages. The straight final aisle uses short player movement steps. The Control Room map's base is at Y1.01 with a constant-height ground layer and one packed path layer at Y1.125. The actual officer and player stood at Y21.455. Preserve the original action's Y23 and correct only the officer's grounded spawn height before publication. Boss portals use the observed ground positions. No local client geometry changes. Capture archives are unnecessary at runtime or during validation.
