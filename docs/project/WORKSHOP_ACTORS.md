# PF6028 actor and hazard evidence

## Sources and limits

**Observed** — [AO Universe’s Workshop guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/santa-leets-workshop) identifies the five activities, their personnel, attacking gifts, alien reinforcements, prison targets, commander, persistent adds, regenerating corner presents and corpse gifts. The original `Playfields/6028/Spawns.json` supplies eight mine points, eight dialogue sites including elevators, three corner sites, two objective triggers, nine crafting props and one ordinary Leet. The Gallery and Sorting visits establish the actor records below for one level-220 owner. All packet material stays outside the runtime.

**Proven in data** — The following item formulas, family predicates, weapon rows, intervals and model resources occur in `items.dat`, `MonsterWeapons.json`, `MonsterData.json` and the [client resource index](../reference/enemies/data/ClientRdbNpcTemplateHints.csv). A formula’s presence does not establish which actor wore it. Dialogue roles and actors in the other three activities remain inferred from the guide and client records. W6 keys remain local scoped identities.

## Actor bindings

| Key | Role | MonsterData | Stat and equipment source |
| --- | --- | --- | --- |
| ENEL | Master Elevator | 256022 | Observed level 1, 25 HP, stationary dialogue |
| EXEL | Five Express Elevators | 256022 | Same terminal profile |
| EXEE | Transport Express Elevator | 256022 | Same terminal profile with separate exit role |
| SDEL | Scared Elfleet | 294111 | Level 1, family 8, scale 90 |
| W6AL | Assembly Line Elfleet | 294329 | GERL level 1 |
| W6FO | Elfleet Foreman | 294111 | Owner level, family 1014, scale 125 |
| W6FS | Factory Supervisor | 294329 | GERL level 1 |
| W6FE | Rescued Factory Elfleet | 294329 | GERL level 1 |
| W6SC | Scared Factory Leet | 294329 | BARL civilian Leet bands with GERL flags and family 0 |
| W6NG | Gift | 294206 | Level 1, 25 HP, family 1014, scale 90 |
| W6EW | Elfleet Worker | 294111 | Same decoy profile |
| W6EG | Alien Infested Gift | 294110 | Same level-1 family and scale as the two decoys |
| W6WG | Wrapping failure enemy | 294110 | ZIXS with Christmas weapon 294064 |
| W6PG | Panicked Alien Infested Gift | 294110 | Family 1015, scale 130, passive |
| W6JA | Invader - Jaax'Sinuh | 251782 | UKJN matching name and body, one native mid-speed Ensign weapon 251088 |
| W6PR | Kyr'Ozch Prison | 259308 | UKJN bands with ALPI prison identity, scale 130 and cage 287897 |
| W6GR | Fleet Commander - Grin'Cha | 248111 | Family 1015, scale 100, 294064 resolves QLRN |
| W6HG | Heavily Wrapped Alien Infested Gift | 294110 | Family 1014, scale 130, QLRN |
| W6CP | Alien Corrupted Present | 294115 | Family 1015, scale 200, Gift of Combustion |
| W6SA | Santa Leet on completion | 157180 | Family 36, scale 250, isolated from outdoor dialogue and loot |

**Reconstructed** — Each donor supplies all unmentioned base stats. No donor loot, bonus XP, credits, raid equipment, spawn tomes or additional attacks are carried across. Passive contacts retain no weapons. W6JA’s hate rule allows it to target the family-0 escort when exposed. Scared Leet Respawn 294339 and 294340 name SDFC at levels 1 and 300, a role correlation only. The two elf identities 294111 and 294329 share mesh 294252. Ordinary 294206 and infested 294110 use distinct meshes 294207 and 294109. Throw Snowball v2.2 (294174) accepts target families 0 and 1014 and emits its target signal for 1014.

**Scaling** — Owner-level actors retain reconstructed lower bands. Recorded health at level 220 is 183349 for the commander, 7072 for both heavy and panicked gifts, 38224 for the Foreman and corrupted present, and 81489 for Santa. Panicked gifts have base run speed 2000. The two armed roles advertise QLRN. Dedicated armor slots and the exact curve at other levels remain unverified. Repeatable enemies have no loot, cash or ambient kill XP. The actor feature suppresses normal kill XP independently of the observed family.

## Combat, items and loot

* **Weapons** — 294064 equips QLRN (294062–63), whose on-hit spell casts Heavy Strike 294058. 294067 equips QRZU (294065–66), which casts Heavy Smash 294059. The weapon pairs cover QL1–400. Both list 320 centiseconds attack and recharge and a 100% proc on a connecting hit. The respective health bands are 1–5% and 3–7% of maximum, with native random partitions 1–10, 11–30, 31–50, 51–80 and 81–100. For these three actors, `UseOnHitWeaponRatings` preserves the weapons’ explicit 100% Martial Arts versus 100% Evade Close Combat contest despite zero base damage. This retains normal damage fallback, misses, resistance and on-hit execution. Other weapon ratings are unchanged.
* **Reinforcements** — Event 294077 has a 300-centisecond repeat, full-health reset and successive strict health thresholds below 90, 80, 70, 50, 30, 20, 10 and 5 percent. The first five thresholds were observed. Pair placement, five corrupted spawns and survivors are supported. Their distribution over thresholds, later adds and exact phase timing remain provisional.
* **Presents** — UGS9 gives three original locations and a 23-second respawn. The guide shows four. The fourth coordinate and visual assignment are inferred. Items 294103–105 share a single roll. Each interval of ten from 1 through 60 heals the corresponding 10–60% of maximum health. The remaining 40% sends text and an 80-metre area cast of Surprise! 294106. Its one-second expiry signal checks NPCFamily 1015. The favorable reaction is reconstructed with the existing 4.8-second Stunned nano 128221. It requires the actual commander to receive the player's device effect. Activation uses the existing static-use path and rechecks ownership, the active encounter and reach. Used objects renew in the same slot. A stale object cannot be collected or reused.
* **Mines** — KCME matches eight floor positions and the named template 294211. A character entering the configured radius triggers 294212. The owner's expiry consumes the mine through hash-spawn death handling. Remaining on its footprint does not count as another entry. The native nano holds movement for three seconds. Equal 20% roll intervals select ChangeEffect 3400, 10% health loss, 20% nano loss, KnockBack, or combined 15% health and nano loss. **Unverified** — the generic engine has no handlers for the visual ChangeEffect or GfxEffect rows, or for [KnockBack](../reports/AOR_EFFECT_CONFORMANCE_007.md). The hit and root effects use the original nano. No surrogate teleport or guessed packet is emitted.
* **Rewards** — Both recorded kills yielded five gifts with replacement across 274209–274213 and one crystal (294055 or 294061). Use that structure provisionally. No second direct activity gift was observed. Gift 274212 produced 296559 via M9GQ. No evidence links this opening to D7EQ.

## Remaining limits

Unobserved room geometry, mine effects, escort pathing, the fourth corner gift, secondary effects and per-item probabilities are reconstruction boundaries. Reconcile new independent evidence as available.
