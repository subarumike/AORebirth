# AOR-CONFORMANCE-003 — Requirement masks and gameplay

**PROVEN in the server tests.** All 34 discrepancies in 27 converted programs on 26 templates are corrected. Twenty templates now reject incomplete combinations or withhold conditional effects. The other six can pass a previously impossible zero mask. Two of those are equippable tools, and four are Testlive terminals with no static placement found. This is a change in permission and conditional execution. It does not establish 26 new live actions.

**Scope.** [Roadmap row 3](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md), finding REQ-MASK. Starting commit `2da1bf76cbe91df3bdcf20be122699f233925517`. [001](AOR_CONFORMANCE_001.md) established the converted inputs. [002](AOR_CONFORMANCE_002.md) and [002B](AOR_CONFORMANCE_002B.md) describe the interpreter, its callers and the deferred opcode 22 discrepancy. No operator was added. No changes to GameData, targeting, resource prices, action handlers, movement, services or engine boundaries. Task 004 is outside this change.

## Predicate and evidence

**PROVEN for the original image.** The read-only evidence checkout advanced from the 051 reference `a2767219b936743b5b77022672d4d3e70a7277c6` to `8ad87fab7106cacd4942e741a982482c5183d6c3`. A scoped diff showed no changes to the cited 024, 033 and 051 documents or original gameplay and operator exports. See `Docs/evidence/AO_REQUIREMENT_OPERATORS_051.md` for operator 22 and `Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md` lines 11 and 72. In Gamecode.dll 18.8.62_EP1, +65d8 walks 12-byte A/B/operator triples. +717a compares the intersection of the selected stat S(A,2) and mask B with B itself. +7129 (107) compares the intersection with zero. Both succeed on an empty mask. For value 1 and mask 3, 22 and 107 are **both false**. A following postfix NOT of 22 is true. An unresolved subject or unsupported condition remains subject to the existing interpreter's rejection rules.

**PROVEN in source and execution.** Two comparisons were wrong.

* Zone's `Core/Inventory/ItemTemplate.cs` used `(statValue & required) != 0`. Any shared bit granted the leaf, even one shared by otherwise unrelated weapon families. No value could satisfy zero. `ItemTemplateCatalog` loads the criteria, action and event callers resolve the subject and `EvaluateLeaf` normalizes the existing unset sentinel before calling `EvaluateRequirement`. Specialized scalar callers for character attack rating, NPC hate and kill XP also use that scalar predicate. Numeric Knubot conditions use the same postfix interpreter. The 211280 wield program was also exercised through `KnubotRequirementCondition.Passes` as a control, without claiming a dialogue uses that rifle.
* Full Core's `Requirements/RequirementLambdaCreator.cs` used `(i & i1) > 0`, with the additional defect that a signed high-bit intersection was negative. `Requirement.CheckRequirement` calls `RequirementLambdaCreator.Create`, which uses `BuildExpression` and `SwitchStatOperator(22)`. This expression is compiled into the full Core used by the Login/Chat build. Zone uses a reduced Core and its own interpreter. No gameplay request through Login or Chat was established.

Both now compare `(value & mask) == mask` using the existing 32-bit values. No template identities enter production code. Extra bits are legal. A one-bit mask has only two possible intersections, zero and itself, so all 14,464 one-bit occurrences retain Zone's previous behavior for every input. Operator 107, logical negation, subject selection, stat lookup and every other operator remain unchanged.

## Reproduction and coverage

**OBSERVED before editing production.** With the existing working changes present, the actual catalog scan found 34 wrong leaf results and 27 wrong whole-program probes. The initial 63-case test set produced 45 failures and 18 passes after loading real progression data for stat rebasing. These counts describe assertions, not distinct defects. Before the patch, Expansion 1 admitted 211280 with Rifle and Aimed Shot 11, the toolbox at Tutoring 1401 was rejected, a partial specialization executed crystal use, a lone weapon-family bit admitted perk preparation, and MissionBits2 17 granted +20. A vicinity entry changed stat 301 from 1 to 0. The four valid Team/Level terminal uses were refused.

**OBSERVED after editing production.** The tests first used a minimal world that lacked destination geometry. Three direct transfers reached `PlayfieldWorldSimulation.TrySnapToFloor` and dereferenced the fixture's null geometry. The proxy did not take that path. Loading the real destination geometry through `PlayfieldWorldSimulation.Create` exercised floor snapping and collision without changing production. The final tests also load all three real apartment placements, check both terminal family routes, and run the perk queue. Fixture setup errors are excluded from gameplay failure counts.

**OBSERVED.** The independent census matched investigation 051 and the 002B inventory. The production reader visited 131,807 definitions. The offline comparison includes 566,242 criteria, 23,602 signed operand combinations and 131,445 nonempty programs. Opcode 22 accounts for 14,498 rows in 13,234 programs on 11,956 typed owners (11,133 items and 823 nanos). The rows split into 13,141 item and 1,357 nano occurrences, 13,762 action and 736 conditional effect occurrences, 96 distinct stat/mask pairs and 105 role-aware combinations. There are six empty masks, 14,464 one-bit masks, 26 two-bit masks, one three-bit mask and one seven-bit mask.

| Source | Rows | Effect opcode × frequency |
|---|---:|---|
| action PlayShiftRequirements | 2 | — |
| action ToTriggerTargetInVicinity | 1 | — |
| action ToUse | 4395 | — |
| action ToWear | 5615 | — |
| action ToWield | 3722 | — |
| action UseItemOnItem | 27 | — |
| event OnActivate | 14 | 53028 × 14 |
| event OnEnter | 21 | 53016 × 4, 53137 × 10, 53226 × 4, 53229 × 2, 53233 × 1 |
| event OnTargetInVicinity | 1 | 53140 × 1 |
| event OnTerminate | 8 | 53051 × 4, 53064 × 2, 53087 × 2 |
| event OnUse | 630 | 53002 × 5, 53016 × 172, 53026 × 247, 53030 × 14, 53033 × 14, 53044 × 48, 53045 × 1, 53051 × 20, 53057 × 14, 53063 × 12, 53064 × 45, 53079 × 1, 53083 × 4, 53089 × 2, 53115 × 1, 53127 × 11, 53134 × 2, 53177 × 2, 53226 × 14, 53227 × 1 |
| event OnUseItemOn | 62 | 53016 × 59, 53044 × 1, 53064 × 1, 53137 × 1 |

Of these rows, 14,355 are in the initial context, 11 in context 10 and 1, 18 and 113 follow selectors 1, 2 and 3 respectively. These counts describe the serialized programs, not a claim that every caller can resolve every subject. The census writes every position with `--inventory`. Select `operator_id == 22` to reproduce the full 14,498 rows. Within that set select unsigned 32-bit B with population count other than 1 for the 34 rows below. This retains repeated occurrences, including the same mask in two different programs on 274102.

| Reproducible input or output | SHA-256 |
|---|---|
| GameData/items.dat | `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` |
| Complete ordered inventory CSV | `8c01bcd6f0927acf2ed1e14677a76d8e6039a2bfe19d641402d0bb65a90423c1` |
| All 22 locations and operands, census binary encoding | `2e644243a062a736425752f0a602ab3e6c881a750eca3ae4eec7dbf8902b76ff` |
| Distinct signed pairs for 22 | `1982cb853b8326136f6b8326214acc0d56f6bfedc07f5798573ff812c1a9d0a9` |

## Gameplay by template

**PROVEN at the production method boundaries described below.** The table gives strict thresholds in stat order. Grove skills means Biological Metamorphosis (BM), Material Metamorphosis and Sensory Improvement (SI) each > 749, VisualProfession = 6, Level > 174 and Expansion mask 2. PM means Psychological Modifications, TS means Time and Space, 2HE means Two-Handed Edged, Spec means Specialization. A weapon alternative tests EquippedWeapons (274). The profession check really is a mask on stat 60 followed by an independent equality alternative. It must not be rewritten as a list of professions.

| ID | Template and QL | Purpose and remaining conditions | Before | Corrected | Production path and result | Remaining limit |
|---:|---|---|---|---|---|---|
| 121525 | Reset free apartment object. (QL 1) | Apartment vicinity reset, MinMembers (301) mask 2001 | 1 cleared to 0 | 1 and 2000 unchanged. 2001 → 2000, 2003 → 2002 | OnTargetInVicinity 53140 clears bit 0 on entrant only. PF 1405, 1406, 1407. | Apartment ownership lifecycle untested. |
| 211280 | Thunder Stick of Elysium (QL 1) | Wield, Rifle/Aimed Shot > 10/10 | Expansion 1 or 2 admitted | Expansion needs mask 3. 3 and 7 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 211281 | Thunder Stick of Elysium (QL 299) | Wield, Rifle/Aimed Shot > 1395/698 | Expansion 1 or 2 admitted | Expansion needs mask 3. 3 and 7 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 229884 | Grove Custodian (QL 51) | Self cast, Grove skills plus MonsterData = 0 or running line 223 | Spec 2, 4 or 5 started a cast | Spec mask 6. 6 and 7 pass. | Cast and tick, 1780 nano charged once, 51 NCU, strain 145 resistance 100%, line 223 lock. | Tested unmorphed. Periodic and termination chains unverified. |
| 229885 | Nano Crystal (Grove Custodian) (QL 175) | Upload 229884, Grove skills, MonsterData = 0 | Spec 2 or 4 permitted use | Spec mask 6 required | Use from bag, learns 229884 once, removes crystal. Partial match leaves it intact. | Cast tested separately. |
| 230387 | Nano Crystal (Gallant Slave: The Incensed Subordinate) (QL 190) | Upload 230386, PM/BM/TS > 1049/1049/974, profession 8, level > 179, Expansion bit 2 | Spec 1 or 2 permitted use | Spec mask 3 required | Use from bag, learns 230386 once, removes crystal. Partial match leaves it intact. | Later casting untested. |
| 231024 | Nano Crystal (Team Empowered Voice of Truth) (QL 180) | Upload 231011, PM/SI/BM > 999/999/999, profession 8, level > 194 | Spec 1 or 2 permitted use | Spec mask 3 required | Use from bag, learns 231011 once, removes crystal. Partial match leaves it intact. | Later casting untested. |
| 246057 | Spirit Tech Toolbox (QL 250) | Left hand skill tool, Tutoring > 1400 | Never wieldable | Expansion mask 0 passes. Equal skill still fails. | Wield at threshold + 1 with Expansion 0 and 1. +70 Chemistry and Pharmaceuticals, −5 SkillLockModifier. Bonuses removed on unequip. | Subsequent tradeskills untested. |
| 246058 | Spirit Tech Toolbox (QL 254) | Left hand skill tool, Tutoring > 1480 | Never wieldable | Expansion mask 0 passes. Equal skill still fails. | Wield at threshold + 1 with Expansion 0 and 1. +70 Chemistry and Pharmaceuticals, −5 SkillLockModifier. Bonuses removed on unequip. | Subsequent tradeskills untested. |
| 252988 | Electrophoridae Gloves (QL 1) | Wear on hands, Agility/Strength > 10/10 | Expansion 1 or 2 admitted | Expansion mask 3. 3 and 7 pass. | Equip, verify EnergyAC/EnergyDamageModifier +4/+1 and removal. | Combat after wear untested. |
| 252989 | Electrophoridae Gloves (QL 300) | Wear on hands, Agility/Strength > 950/950 | Expansion 1 or 2 admitted | Expansion mask 3. 3 and 7 pass. | Equip, verify EnergyAC/EnergyDamageModifier +400/+60 and removal. | Combat after wear untested. |
| 253060 | Bluntness (QL 1) | Attack, trained and unlocked rank 1144 | 2 alone admitted | Weapon alternatives 128, 256, 16386. One complete mask required. | Perk use damages NPC, applies 253059, publishes once. Hit/evade locks 65/33 s. | Landing formula provisional. |
| 253063 | Break (QL 1) | Attack, trained and unlocked rank 1149 | 2 alone admitted | Weapon alternatives 128, 256, 16386. One complete mask required. | Perk use damages NPC, applies 253062 + 253061, publishes once. Hit/evade locks 120/60 s. | Landing formula provisional. |
| 253104 | Fuzz (QL 1) | Attack, trained and unlocked rank 1174 | 4 alone admitted | Weapon alternatives 2048, 4096, 16388, 32772, 65540. One complete mask required. | Perk use damages NPC, applies 253103, publishes once. Hit/evade locks 65/33 s. | Landing formula provisional. |
| 253107 | Fire Frenzy (QL 1) | Attack, trained and unlocked rank 1179 | 4 alone admitted | Weapon alternatives 2048, 4096, 16388, 32772, 65540. One complete mask required. | Perk use damages NPC, applies 253106 + 253105, publishes once. Hit/evade locks 120/60 s. | Landing formula provisional. |
| 254941 | Favor (QL 1) | OnUse 53045, OnSelf, MissionBits2 (257) | 17, 33 or 48 gave +20 | Mask 49. 49 and 51 qualify. | Cast still uses 1 NCU. Stat rebase adds and removes +20 AMSModifier as bits change. | Mission-bit acquisition untested. |
| 274102 | The Machine Grinds to Life (QL 1) | Cast parent, OnUse 53051 calls 274101 only for NPCFamily 0 | Weapon bit 4 sufficient for both | Cast needs 1028. Effect needs 1028, 4100, 12 or 20. | Cast and tick, parent buff lands. Immediate applications verify all four child alternatives. Family 1 suppresses child. | Triggered entry tested directly. Source encounter untested. |
| 275418 | Honed Edge of Tarasque (QL 100) | Wield, 2HE/Fast Attack/Brawl/Dimach > 736/368/442/147 | Profession 1, 8 or 10 admitted | Profession mask 9 or equal to 14. 9, 11, 14 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 275419 | Honed Edge of Tarasque (QL 199) | Wield, 2HE/Fast Attack/Brawl/Dimach > 1461/730/876/292 | Profession 1, 8 or 10 admitted | Profession mask 9 or equal to 14. 9, 11, 14 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 275420 | Honed Edge of Tarasque (QL 200) | Wield, 2HE/Fast Attack/Brawl/Dimach > 1468/734/881/294 | Profession 1, 8 or 10 admitted | Profession mask 9 or equal to 14. 9, 11, 14 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 275421 | Honed Edge of Tarasque (QL 299) | Wield, 2HE/Fast Attack/Brawl/Dimach > 2193/1096/1316/439 | Profession 1, 8 or 10 admitted | Profession mask 9 or equal to 14. 9, 11, 14 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 275422 | Honed Edge of Tarasque (QL 300) | Wield, 2HE/Fast Attack/Brawl/Dimach > 2200/1100/1320/440 | Profession 1, 8 or 10 admitted | Profession mask 9 or equal to 14. 9, 11, 14 pass. | Equip, verify slot and armed main hand, then remove. Partial match leaves bag intact. | Combat after equip untested. |
| 295085 | Testlive Teleporter (QL 1) | Transfer, Team > −1 and Level > 0 | Always rejected | Expansion mask 0 passes. Both bounds enforced. | Static use requests ICC Unicorn Landing Pad, PF 655 (3440,10,1270). Family 5000 → PF 4107 line 6. | No static placement found. Session handoff only. |
| 295086 | Testlive Teleporter (QL 2) | Transfer, Team > −1 and Level > 0 | Always rejected | Expansion mask 0 passes. Both bounds enforced. | Static use requests Fixer Grid, proxy PF 4107 line 6. Family 5000 → PF 4001 (850,35,900). | No static placement found. Session handoff only. |
| 295090 | Testlive Teleporter (QL 6) | Transfer, Team > −1 and Level > 0 | Always rejected | Expansion mask 0 passes. Both bounds enforced. | Static use requests Dust Brigade Instances, PF 570 (2106,1,2765). Family 5000 → PF 4107 line 6. | No static placement found. Session handoff only. |
| 295093 | Testlive Teleporter (QL 9) | Transfer, Team > −1 and Level > 0 | Always rejected | Expansion mask 0 passes. Both bounds enforced. | Static use requests Tarasque, PF 120 (110,10,273). Family 5000 → PF 4107 line 6. | No static placement found. Session handoff only. |

## What the tests establish

* **Equipment.** `InventoryMoveService.Handle` and `Tick` drive the move, the persistence boundary, equip notification, weapon or stat rebase, and the reverse move. A refusal retains the original instance and slot, leaves no lock or pending move, sends no equip and commits no move. The persistence receiver is a test double. These checks cover item endpoints at the stated qualities. They do not count interpolated instances as additional templates.
* **Use and casting.** `ItemUseService.TryBegin` and `Tick` exercise real upload effects (53019). On denial, the same crystal and stack remain unlocked, health and nano are unchanged, no upload is sent or recorded and nothing is pending. `NanoRuntime.TryStartCast` denies before charging or broadcasting. No new buff, NCU use, pending cast, line 223 lock or recharge occurs. A Grove cast **already started** with mask 6 and then reduced to 2 is different. Completion fails, keeping the original 1780 cost with no second charge, buff, line lock or recharge. This follows the existing pay-at-start rule in `NanoRuntime.cs`. Favor gates the modifier independently of admitting its parent. The Machine's manual cast gate is narrower than the conditional child. `TryApplyImmediate` tests the latter without substituting it for normal cast permission.
* **Perks.** The production rank and action catalogs supply the held hashes. `TryBeginPerkAction` checks the mask at preparation. Partial masks produce no pending use, damage, buff, publication or lock. Actor health, nano and weapon state are checked. On a hit, queue completion checks the held action and target again and executes the target effects. An eligible attack that is evaded intentionally applies its shorter failure lock. A repeat during the lock cannot damage again. `Player.PerkActionLands` still labels its attack/defense formula provisional. These are controlled hit and evade cases, not validation of retail hit rates.
* **Derived weapon state.** Starting from a hydrated hand slot, `Player.RebaseWeapons` derives the mask using `GetWeaponTypeFlags`. Unbalanced Right Slice 121741 (34) cannot unlock Bluntness or Break. Sparkling Breathing Space 129069 supplies 16386, or 16387 with combined martial arts at skill 9. Both contain 16386. Solar-Powered Pistol 121567 (1028) cannot unlock Fuzz or Fire Frenzy. Faded Magical Stave of Inferno 130082 (16388) can. For The Machine a Thunder Stick 211280 (4100) cannot start the cast, whereas the pistol can. The tests supply explicit martial arts skill. A missing stat in the initial sparse fixture read the positive unset sentinel in `MeetsCombinedMartialArts`, adding bit 1. No inference is made about a fully hydrated live character missing this skill.
* **World interaction.** The apartment object is a vicinity effect, not a door destination. In the placement cross-check all 12,624 original (playfield, template) occurrences were present by multiplicity in 12,627 canonical placements across 630 `Dynels.dat` files. Only PF 1405, 1406 and 1407 contain 121525. Each loaded world exercised its actual baked pad. The second character remained unchanged. For the four Testlive objects the tests register an in-memory terminal with the real definition. All eight routes check a loaded destination with collision. Direct requests use the authored coordinates adjusted to the floor. The proxy resolves line 6 and supplies a heading. Team −1 or Level 0 produces no transfer or pending use. A valid request produces exactly one call at the session boundary.
* **UNVERIFIED end to end.** No shipped static Testlive placement was found. This does not rule out a dynamically created terminal. No client, production database, remote zone handoff, persistence restart, natural acquisition, or live gameplay was exercised. These are real server paths with controlled actors, in-memory registries, recording sessions and test persistence. No new downstream production failure was observed on the 26 template paths within those boundaries.

## Exposed records

The indices are zero-based. 1000020 denotes an item, 1040005 a nano. Actions 3, 6 and 8 are ToUse, ToWear and ToWield. Event 0 is OnUse, event 3 is OnTargetInVicinity. Brackets give the effect index. Row is the criterion within the original postfix program. The witness is zero for an empty mask and the lowest requested bit otherwise. The before and after columns refer to this leaf alone. The 27 full-program probes independently exercise the remaining conjuncts and alternatives.

| # | Resource / ID | Program | Row | Stat A | Mask B | Value tested | Before → after |
|---:|---|---|---:|---:|---:|---:|---|
| 1 | 1000020 / 121525 | event 3 [0] 53140 | 0 | 301 | 2001 | 1 | true → false |
| 2 | 1000020 / 211280 | action 8 | 0 | 389 | 3 | 1 | true → false |
| 3 | 1000020 / 211281 | action 8 | 0 | 389 | 3 | 1 | true → false |
| 4 | 1040005 / 229884 | action 3 | 11 | 182 | 6 | 2 | true → false |
| 5 | 1000020 / 229885 | action 3 | 13 | 182 | 6 | 2 | true → false |
| 6 | 1000020 / 230387 | action 3 | 9 | 182 | 3 | 1 | true → false |
| 7 | 1000020 / 231024 | action 3 | 9 | 182 | 3 | 1 | true → false |
| 8 | 1000020 / 246057 | action 8 | 0 | 389 | 0 | 0 | false → true |
| 9 | 1000020 / 246058 | action 8 | 0 | 389 | 0 | 0 | false → true |
| 10 | 1000020 / 252988 | action 6 | 3 | 389 | 3 | 1 | true → false |
| 11 | 1000020 / 252989 | action 6 | 3 | 389 | 3 | 1 | true → false |
| 12 | 1000020 / 253060 | action 3 | 6 | 274 | 16386 | 2 | true → false |
| 13 | 1000020 / 253063 | action 3 | 6 | 274 | 16386 | 2 | true → false |
| 14 | 1000020 / 253104 | action 3 | 6 | 274 | 16388 | 4 | true → false |
| 15 | 1000020 / 253104 | action 3 | 8 | 274 | 32772 | 4 | true → false |
| 16 | 1000020 / 253104 | action 3 | 10 | 274 | 65540 | 4 | true → false |
| 17 | 1000020 / 253107 | action 3 | 6 | 274 | 16388 | 4 | true → false |
| 18 | 1000020 / 253107 | action 3 | 8 | 274 | 32772 | 4 | true → false |
| 19 | 1000020 / 253107 | action 3 | 10 | 274 | 65540 | 4 | true → false |
| 20 | 1040005 / 254941 | event 0 [0] 53045 | 1 | 257 | 49 | 1 | true → false |
| 21 | 1040005 / 274102 | action 3 | 0 | 274 | 1028 | 4 | true → false |
| 22 | 1040005 / 274102 | event 0 [0] 53051 | 0 | 274 | 1028 | 4 | true → false |
| 23 | 1040005 / 274102 | event 0 [0] 53051 | 1 | 274 | 4100 | 4 | true → false |
| 24 | 1040005 / 274102 | event 0 [0] 53051 | 3 | 274 | 12 | 4 | true → false |
| 25 | 1040005 / 274102 | event 0 [0] 53051 | 5 | 274 | 20 | 4 | true → false |
| 26 | 1000020 / 275418 | action 8 | 0 | 60 | 9 | 1 | true → false |
| 27 | 1000020 / 275419 | action 8 | 0 | 60 | 9 | 1 | true → false |
| 28 | 1000020 / 275420 | action 8 | 0 | 60 | 9 | 1 | true → false |
| 29 | 1000020 / 275421 | action 8 | 0 | 60 | 9 | 1 | true → false |
| 30 | 1000020 / 275422 | action 8 | 0 | 60 | 9 | 1 | true → false |
| 31 | 1000020 / 295085 | action 3 | 0 | 389 | 0 | 0 | false → true |
| 32 | 1000020 / 295086 | action 3 | 0 | 389 | 0 | 0 | false → true |
| 33 | 1000020 / 295090 | action 3 | 0 | 389 | 0 | 0 | false → true |
| 34 | 1000020 / 295093 | action 3 | 0 | 389 | 0 | 0 | false → true |

## Separate placement finding

**OBSERVED, outside the 26-template count.** Investigation 051 counts 14,557 opcode 22 occurrences when the supplemental environment is included. Joining `census.json` occurrences to signatures and programs by index gives 59 placement spell occurrences among 2,677 supplemental words. Fifty-eight masks are single-bit. One further multibit requirement belongs to a placement, not to the reusable template in `items.dat`.

**PROVEN in data and runtime.** Original resource 1000026/4604, ordinal 10, identity 51005/3221426684 references 95351, **Exit the Grid**. The placement carries OnTargetInVicinity 53142 with arguments [0, 65000, 0, 0] and its own (389, 3, 22). The base template has no such effect. The corresponding `GameData/Playfields/4604/Dynels.dat` entry keeps that program. The old scalar admitted Expansion 1 or 2. The production placement reader, `DynelEventSpells.WithOnUseFromDynel` and `ItemSpell.MeetsRequirements` now require both bits. The test accepts 3 and 7 and rejects 0, 1 and 2.

**Downstream blocker.** Even on a full match, `ItemTemplate.ExecuteSpells` returns false for this row. `ItemUseFunctions.TryExecute` has no 53142 case and the default returns false. The handler gap predates this stricter predicate. `Docs/evidence/AO_TRANSPORT_REQUIREMENTS_033.md` line 87 identifies an immediate return at Gamecode +a972e via +a67c6. `AO_TRANSPORT_OBJECTS_033.md` line 39 supplies no destination. A coordinate-shaped argument tuple does not authorize teleportation. No handler or destination was added, and this exit is not counted as working.

## Validation and limits

| Check | Observed result |
|---|---|
| Converted catalog and independent 051 replay | PASS. The ordered program hash is `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511`. The inventory hash is identical to 002B. The catalog regression verifies the counts and checks every mask with a witness, plus disjoint and full-with-extra values for all nonzero masks. The 34 leaf and 27 program mismatches both fell to zero. |
| Zone signed and logical controls | PASS. Nine masks × twelve inputs, including zero, sign bit, negative mask, all-ones and supersets. Scalar 22, postfix NOT and operator 107 checked against independent expectations. |
| Full Core built expression | PASS after rebuild. 22 mismatches fell from 43/108 to 0/108, and 107 stayed at 0/108. Full Core SHA-256 changed from `717536C77B3F7140A539DD198BFAC4C32498F0BC022F1F6AC0276EBFE8BED4E2` to `CC657D9E020546DA1946814FA914AD8BAE75BE860B4EEE904A3F50571ABAA5C9`. |
| Final focused regression | PASS, 77/77. Includes the separate PF 4604 placement, plus the 26 template owners. |
| Applicable wider suite | 738 total, 685 passed, 40 failed, 13 skipped. This run included the first 76 focused cases, before adding the isolated placement regression. Production code was the same. The final 77-case run includes that last case. No new or changed failure signature. |
| Architecture | PASS against the starting commit. 43/43 mutation tests, 216 inherited open findings, 0 introduced, 0 resolved. The guard took no authoritative GameData argument. The catalog regression and census checked the content independently. |
| Four-engine Windows development build | PASS. ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs verified. NuGet NU1902/3/4 and compiler/analyzer warnings remain. None referenced the two changed production files. |
| Git | Scoped index and working-tree whitespace checks, commit file list, parent, connectivity and final status checked separately from the test runs. |

The wider suite includes the 002B filter plus Knubot protocol and teleport cases. Comparison with the 002B baseline (575 passed, 40 failed, 12 skipped) matched every failed name and data argument, the first 310 diagnostic characters and first Zone stack frame without line number. The comparison includes the Wetlands failure in `Playfield.TryAcquireAdmission`. All 40 still fail. The additional skip is `KnubotTeleportTests.ApprovedArrivalHallFilesResolveThroughTheirProductionCatalogs`, which requires `AO_REBIRTH_ARRIVAL_HALL_VALIDATION_ROOT`. The other twelve skips cover existing optional loot, equipment and tradeskill checks.

The working hashes of AGENTS.md, the build contract and the governance test match [the audit record](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). The existing `Tools/tests/test_patch_mode_governance.py:147` discrepancy concerns the storage paragraph in `docs/project/BUILD_RELEASE_CONTRACT.md:202–205` missing from the matching AGENTS.md section. It was recorded under the unchanged baseline policy. No governance change or unrelated rerun.

### Changed files

- `AORebirth/Libraries/Source/AORebirth.Core/Requirements/RequirementLambdaCreator.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementMaskEquipmentTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementMaskNanoTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementMaskPerkTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementMaskTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementMaskUseTests.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemTemplate.cs`
- `docs/reports/AOR_CONFORMANCE_003.md`

The production diff is restricted to two predicates and an evidence comment. There were 170 unrelated working entries at the start, including other hunks in `ItemTemplate.cs`. Only the mask hunk from that file belongs to this task. Existing source and content edits were retained. This is a local development result, with no push, deployment, client launch or release approval.

### How to reproduce

Use the repository storage preflight (C growth 2 GiB, D growth 8 GiB) and the documented monitored development runner in the owning checkout. Feature commands run on a `codex/` branch through the development contract, 2048 MiB with a 720 s limit per command. Run the CMD commands through `cmd /d /c`. The paths below are relative to the root. Expand `<checkout>` to its absolute path. The application and test code were exercised with the pre-existing working changes in place. Tests do not confer release acceptance.

```cmd
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~RequirementMask"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~Requirement|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"
```

The remaining read-only checks use the existing local runner and its monitored reservation. Substitute a read-only evidence root, new disposable CSV paths and the checkout path. Census timeout 265 s (240 s internal), guard build and self-test 180 s each, enforcement 390 s and full Core expression probe 45 s. The runner owns subprocess cleanup and temporary outputs.

```text
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root <evidence> --replay-051 --baseline-ref 2da1bf76cbe91df3bdcf20be122699f233925517 --inventory <scratch>/inventory.csv --operands <scratch>/operands.csv
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <checkout>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <checkout> 2da1bf76cbe91df3bdcf20be122699f233925517
git diff --cached --check
git diff --check
git diff HEAD^ HEAD --check
git fsck --connectivity-only --no-dangling
git status --porcelain=v1 --untracked-files=all
```

For the separate full Core probe, in a fresh compatible PowerShell process after the four-engine build, use the same values and masks as the permanent Zone regression. Each 22 result is compared with the absence of missing bits. Errors are counted independently of 107.

```powershell
$ErrorActionPreference='Stop'
$lib=(Resolve-Path 'AORebirth/Built/Debug/AORebirth.Core.dll').Path
$asm=[Reflection.Assembly]::LoadFrom($lib)
$t=$asm.GetType('AORebirth.Core.Requirements.RequirementLambdaCreator',$true)
$all=$t::SwitchStatOperator(22).Compile()
$none=$t::SwitchStatOperator(107).Compile()
$bad=0
$count=0
foreach($v in @(0,1,2,3,4,7,8,9,[int]::MinValue,([int]::MinValue -bor 1),[int]::MaxValue,-1)){
 foreach($m in @(0,1,2,3,6,9,[int]::MinValue,([int]::MinValue -bor 1),-1)){
  $count++
  if ($all.Invoke($v,$m) -ne (($m -band (-bnot $v)) -eq 0)){$bad++}
  if ($none.Invoke($v,$m) -ne (($v -band $m) -eq 0)){throw "operator 107 changed"}
 }
}
Write-Output "Core SHA=$((Get-FileHash $lib).Hash) 22 errors=$bad/$count 107 errors=0/$count"
```
