# AOR-CONFORMANCE-006 · Training limits and stat reads

Local feature base `4364f1f9a54bb8c02bc8cda6c848e7fac19e84ed` (Task 005). Roadmap row 6 covers STAT-01 through STAT-05 and REQ-MODES. The fetched public master tip was `ada65912f91be2d3741f601e208c311fc486d92c`. Validation used the requested local feature line with pre-existing edits present. This is development evidence only. No GameData change, schema change, progression work on XP/SK/faction, modifier-order change, new service, client control, push or deployment.

## Gameplay results

**PROVEN on the production server paths under automated conditions.** Fake sessions and a recording persistence endpoint stand in for external I/O. The in-process tests execute the engine's codec, handlers, catalog, stats, inventory slots, buff runtime, perk loading and snapshot service where indicated. The examples below separate setup from the action under test. **UNVERIFIED** in the official client, on a live server and against a real database.

| Action or content | Observed at baseline | Corrected result and test boundary |
|---|---|---|
| Level 10 Solitus Soldier, Martial Arts 100, all six stored abilities 10 | A temporary +5 allowed stored 21 and 30. A −5 rejected 20. Mixed Agility 11 and Martial Arts 22 committed past the real cap. | Encoded requests reject 21 and 30 under +5. The invalid mixed raise keeps 10 and 5 and all IP. Stored 20 now succeeds under −5, charges 360 and yields effective 21. Removing the effect yields 22. Under +5 a legal 20 yields 23. |
| Same-packet Agility 11 and Martial Arts 21 | Simultaneous raises already worked. | Both orders charge 420 once. Stored 11 and 21 yield effective 16 and 24 with +5. The recorded snapshot contains 11, 21, extra IP 37 and UsedIP 1420. Repeating it spends nothing. Body Development 5 → 6 costs 5 and publishes +3 maximum health after the skills reply. |
| Concrete Cushion 125456, Agility Boost 26342 and Neuronal Stimulator 220345 | A placed QL 10 weapon and two landed buffs let Martial Arts 21 through. | Strength/Agility/Psychic progress through 18/22/33, 18/10/33, 10/10/33, 10/10/10 on strip, unequip and strip. Two rebases per step agree. Trickle changes each time it crosses a whole point, the 20 limit holds throughout, and 20 succeeds after removal. The weapon was inserted into an equipment slot and the nanos landed immediately. No claim of a full equip or casting request here. |
| Enhance DNA rank 330, template 211793 | The trained +4 ability perk allowed 21 with six stored tens. | Loading the real perk at level 100 changes Agility to 14 and effective Martial Arts to 8. Stored 21 is rejected without debit. Removing the rank restores 7. This tests the trained perk layer. Rank purchase was outside the exercise. |
| Diminish Intelligence 26402 | Intelligence 10 → 4 prevented Computer Literacy 20. With Atrox Intelligence 3 → −3, stored 5 read as 4 and the ability ceiling became unlimited. | At Intelligence 4 the SkillMessage handler rejects 21, then accepts 20 for 360 IP, which reads 21. The inventory ring and active Treatment cooldown survive both requests. At −3 the initial effective skill is 5. Buying 7 fails, 6 succeeds and the modifier expires. |
| Drain Stamina 26416 | Stamina 6 → −6 produced Body Development 3 from base 5. | It now produces 4. Raising to 13 fails, 12 succeeds and reads 11. Expiry restores Stamina and positive trickle. These debuff cases use real immediate nano applications and timed removal in a controlled world. Natural PvP acquisition was not tested. |
| False Profession Doctor 32033 → False Profession Adventurer 32030 | A grounded, trained, uploaded Agent in a Doctor disguise with adequate nano started the incompatible cast. | The start now returns RequirementsNotMet with feedback, the same buff, NCU and nano, no new cast, recharge or line lock. After removal, the compatible cast starts, finishes and sets visual Adventurer while retaining real Agent. The session gets CastNanoSpell, FinishNanoCasting and SetNanoDuration. The template explicitly asks for visual 5 or 6 **and** real 5 plus three skill thresholds. |
| Bail Out 227768 | An Agent disguised as Doctor received both Run Speed amounts, +361 and +150, yielding 518 from 7. | The landed nano and repeated rebase give 157. The undisguised Agent still receives +361. This verifies the bonus calculation with the disguise already present. Buff ordering and stacking lifetime are unchanged. |
| Phalanx 29245 → 162357 | An unconditional retry could accept a real Soldier disguised as Doctor. | The built child program reads the recipient, rejects that combination and a missing visual value, and accepts a visual Soldier. This checks the recipient gate. Full team delivery remains unverified. |
| Ring of the Nucleus Basalis 202717 and Stat Compare Test Item 287749 | Correct effective Treatment and ability comparisons. | ToWear still passes on effective Treatment above 5 when stored 5 fails. All four Intelligence/Psychic comparisons retain their signed results below, at and above equality. |
| Gridspace Emulator 289399 | The GUI override veto and server policy differ. | Isolated ChangeVariable sets displayed Run Speed to 2500. The existing server still prices the simultaneous Run Speed and Agility raise from 5 and 10. The test isolates a real modifier for one validation and rebase, without assuming a retail server veto. |

### Controlled effects and downstream limits

The 21 priced **skill** equality/inequality rows below are the entire exposed set for those two reads. Different inputs can also change results of ordinary threshold tests through corrected negative trickle. A changed comparison alone does not prove an encounter works.

| Record | Criteria and outcome |
|---|---|
| Kyr'Ozch Mine 288043–288047 | Three OnUseItemOn rows per template test role 3 Run Speed 156 equal to zero. Derived trickle alone no longer falsifies equality. GenericCmdMessageHandler supplies the target, but the 53229 consequence lacks a completing handler. No mine reward is claimed. |
| Event Loop Christie Wamala 291095 | Two OnTerminate rows check Vehicle Air 139 equal to 20000. With 19999 stored, +1 direct and +2 trickle, baseline skipped the Set. The real isolated 53026 row now executes through ExecuteTerminateSpells and clears stored 139 to zero. The sibling 53104 and repeating encounter were excluded. |
| Event Loop Rafael Dietmart 291181, Event Loop Ground Control to Major Aune 302609 and Event Loop Priestess 302710 | One equality each against 10000, 0 and 0. Priestess also has the only priced 24, Vehicle Air unequal to 0. Actual rows distinguish stored, direct and derived values. Completion depends on encounter setup, further criteria and 53104 processing. |
| Heal This 258501 and TestItem: Criteria 283593 | Remaining four equalities are Psychic 800 on the target, Strength/Stamina 0 on removal and Intelligence 0 on wield. There is no skill trickle on the ability itself. These are controls. |

Neither exotic Vehicle Air values nor zero Run Speed on these roles establishes a normal player progression route. Tests do not grant those events, activate unavailable NPC logic or implement additional action handlers.

## Original implementation and decisions

**PROVEN evidence boundaries.** Read-only reference revision `8ad87fab7106cacd4942e741a982482c5183d6c3`. Gamecode.dll SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. Offsets prefixed G are hexadecimal RVAs in that image. U denotes GUI.dll, SHA-256 `e485384721e2fe13972e840dfb6a9fe29b1ba4eb71b42cc049e5097a570b6de1`. Evidence paths below are relative to the evidence checkout. Existing extracts were cross-checked in two isolated Ghidra 12.2_DEV read-only runs on project copies with analysis disabled and a 300 s process limit each. Both sets decompiled successfully, 13 and 11 functions. The critical checks were the actual flag tests and float stores at G+65008, G+65a27 and G+656fb, the cached getter and override at G+59399, G+64b51, G+64d46 and G+64d77, and the caller arguments at G+4fbe4, G+816f6, G+960d and G+a5f4b. No capture or reference binary is a server or test dependency.

### STAT-01, STAT-04 and STAT-05

* `Docs/AO_ORIGINAL_CHARACTER_PROGRESSION_031.md` lines 41–53, 64–72 and 128–132 and `Docs/evidence/AO_STAT_CALCULATIONS_052.md` lines 62–80 and 151–159 distinguish three meanings of 4. The training dependency flag selects provisional additions. A UI selector is a separate namespace. The actor's getter mode 4 subtracts specific mapped contributions from mode 3. It is not a synonym for stored skill, temporary buff removal or a training-cap query.
* G+65923 calls G+65008 with flag 4. Each weighted ability is the stored value plus that packet's delta. The prior shared helper always read Full. The corrected SkillCatalog separates effective trickle and stored training inputs. For weighted sum W of integer percentages times points the dependency cap truncates W / 50, before truncating individual trickle points. A known nonpositive bound is omitted. Missing nonzero-weight inputs fail admission. Zero weights need no observation. The level and dependency limits both receive the tier step after 200. Taking their minimum gives the same result as stepping the minimum.
* G+65a27 takes effective dependencies. G+65008 reads in order 17, 16, 18, 19, 20, 21, stores the weighted percentage sum at binary32 precision, multiplies by 0.25 and stores again. The conversion truncates toward zero. The previous floor rounded every negative fraction down. With the checked integral coefficients we use wide signed W / 400. The regression compares every numerator −1,100,000 through +1,100,000 with the float-store reference for both truncations, including −401, −400, −399, −100, 0, 399 and 400. Run Speed's 110% remains intact. This establishes equivalence for ordinary values within the tested envelope. Extreme out-of-range native conversions are unverified. Existing wide arithmetic and saturation remain.
* `Program.cs` registers SkillMessageHandler. The handler checks current in-play session, identity and quarantine. SkillTraining validates the whole request, accumulates the deltas, validates all raised skills, then charges UsedIP once and rebases. Previously a missing target cell could be priced as 5 and missing dependencies could yield unlimited training. Missing stored bases, uninitialized levels and missing weighted abilities now reject before any write. There is no change to BuildReply's diagnostic projection, reset policy, stat persistence format or earned IP. Character.AvailableIp subtracts UsedIP from extra plus earned IP. Player publishes spendable IP while the server retains the separate ledger. Successful rebase applies effective bonuses and trickle, then recomputes vitals. SkillMessage replies precede dirty StatMessage publication.
* Packet tests compare byte sequences including requested bases and remaining IP, stat snapshots, checkpoint eligibility and message counts. Cases include empty, duplicated, unchanged, descending, oversized, disallowed, over-cap and over-budget pairs, an invalid identity, a stale or inactive session and persistence quarantine. Refused packets leave the authoritative values and pending save unchanged. The Diminish Intelligence handler test checks inventory identity and the outstanding Treatment lock on both outcomes. No SQL was exercised by the recording checkpoint.

### STAT-02 and STAT-03 · Server policy retained

`Docs/evidence/AO_PROGRESSION_GUI_031.md` lines 35 and 59–75, `AO_PROGRESSION_COMPATIBILITY_031.md` lines 23–51 and the 031 training tables establish the client preview exclusions at G+656fb / G+16111c for Swim 138 and Map Navigation 140 and the saved override lookup G+642cd. U+fe568…fe58d and U+fabac / U+fabb1 require a positive remainder. The original **server** decisions on manually submitted requests remain **UNVERIFIED**. The 031 replay summary (lines 128–132) covers 399 sequences and 2,571,652 rows with 86 outgoing Skill messages (eight empty) and 91 incoming. All 86 projections matched the subsequent same-actor response, 82 with IP and four exact maps. Only six debits had sufficient prior observations and all matched. There is no paired, authoritative refusal or explicit admission for the disputed edge cases. A same-actor request and reply with prior bases, overrides and balance would resolve them.

The current AORebirth policy remains testable. At 10 available, purchases costing 9 and 10 pass and 11 fails. At 419, 420 and 421 available for a 420 mixed request, results are refusal, 0 and 1 remaining. The handler accepts 138, 139 and 140 at Soldier prices 7, 8 and 8 from base 5. The separate Map Navigation reset restriction is unchanged. Project policy is not inferred from GUI suppression.

### REQ-MODES

`Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md` lines 33–42, 69–73 and 95–111, `AO_REQUIREMENT_CONTEXTS_051.md`, `rebuild/exports/original_requirement_operator_semantics/contexts.json` and the fresh caller trace give the following bounded mapping.

| Operator | Original ordinary read | Production handling for this scope |
|---|---|---|
| 0 | G+68fa, mode 3, stored plus additive adjustment | Character.ResolveRequirement excludes computed percentage and trickle from skill equality. StatCollection tracks their contribution inside the existing bonus and clears it even when direct and computed adjustments cancel. This component never reaches storage or the wire. |
| 24 | G+6f20, mode 2, stored | Skill inequality reads the base even when an additive bonus or trickle is present. A 24 need not invert a 0 on a different layer. |
| 1, 2 | G+7065 / G+71f7, signed strict less / greater on mode 0 | Effective value retained. |
| 130–133 | Mode 0 on both operands, equal / less / greater / unequal | Preserved, including the four rows of 287749. |
| 22, 107 | Mode 2 masks | No rows on priced operands. Task 003's bit predicates remain unchanged. |

G+4fe7d in the nano group 3 caller uses filter 0, diagnostics 1 and rewrite 0. G+a6011 evaluates effect conditions with those mode flags clear. There is no retry on failed stat 368 in these calls. The former retry against real Profession 60 admitted invalid starts and could satisfy opposite conditional effects together. Nano ToUse, feedback, child-recipient checks and effect evaluation now request a literal visual read. Missing visual context cannot satisfy that read. ItemBuilder also had to retain the catalog's IsNanoProgram marker through copies and interpolation. A passing catalog predicate alone left the actual cast broken until this was corrected.

G+64d77 saves the prior stored value before a ChangeVariable write. AORebirth resets VisualProfession to the real profession and holds the current disguise in the bonus layer until removal. For these programs the current visual value represents that override, including for 24. Reading the local raw base instead would expose the original profession during the disguise. StatModifierSpells uses the specific live or projected collection being rebuilt. The separate 368 scan found 33 ChangeVariable and 40 Set sources, with no direct or percentage modifiers on 368 in the scanned families. There is no global change to the context-free or ordinary item-action retry.

**UNVERIFIED boundaries.** The original +140 guard can force threshold results true. G+66a9 filtering precedes rewrite and may skip 368. G+677d can replace 0/1/2/24 on 4, 33, 60 or 368 with a level 54 equality. An offline 024 reference matrix exercised all four keys and operators with guard, rewrite and filter independently toggled. Stored and effective inputs and operands ranged over signed minimum, −1, 0, 1 and signed maximum with both level observations fixed at 10. All 3,200 probes matched the recovered branches. 1,200 differed from plain comparison. Those are native reference controls only. Neither suppression is enabled as an inferred server permission. There is no new universal getter mode 4, alternate actor emulation or global disguise policy. The 024/052 calculation also has a positive stat 247 penalty term dependent on the selected input. The four observed Set sources (NPE Playfield Item 295830, Nano Can Resurrection Sickness Removal 301070/303390 and Rebirth 301117) set 1, which truncates to zero below 10,000 points. Other active server penalty inputs are unverified. No change to percentage magnitude, stacking order or source removal was made here.

## Corpus and before/after measurements

The typed 051 replay matched the ordered signed criteria in the converted data. GameData/items.dat SHA-256 `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b`. Program SHA-256 `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511`. The same assets are used before and after. These counts measure data rows.

| Surface | Coverage and result |
|---|---|
| All 131,807 templates | 120,842 items and 10,965 nanos. 566,242 criteria in 131,445 programs, 23,602 operand combinations across 69 used operators. No data regeneration. |
| Priced operands | 173,903 rows on 75,244 items and 3,715 nanos in 80,892 programs. 051 categories assign 166,001 to items, 7,881 to nanos and 21 to research. Of those rows, operator 0 has 24, 1 has 352, 2 has 173,522, 24 has one and 130–133 have one apiece. |
| Scalar projection | All 173,899 priced 0/1/2/24 rows at five offsets (−3 through +1) from each read boundary. Direct bonus 1, derived 2 for skills, 0 for abilities. Of 869,495 probes, the old Full comparison differed in 42, one false pass and one false refusal for each of the 21 skill rows. The new live character leaf matched every expected result. Four stat-pair rows have a further 12 signed controls. |
| Visual profession 368 | 5,878 rows in 5,736 programs across 5,633 templates. 1,710 cast equalities in 1,649 nano programs and 136 effect rows in 116 programs on 15 templates use the proven literal routes. Effect split by 0/1/2/24 is 66/26/20/24. All 1,846 rows × 14 real × 14 visual professions give 361,816 controlled leaf decisions. The old retry contributes 22,230 extra cast-leaf passes and 2,722 extra event-leaf passes. Literal evaluation gives zero discrepancies. These are controlled predicate results. |
| Unchanged item admission | 4,032 visual equalities on 3,969 items, comprising 3,740 ToUse, 210 ToWear, 80 ToWield and two PlayShift. No blanket change based on the nano caller. Genuine scalar operands on 4, 33 and 60 occur 14,805, 4,734 and 20,911 times respectively for 0/1/2/24. |
| Limits | 69 skills × 14 professions × levels 10/200/201/220 × bonuses −5/0/+5 × proposed raises 0/+5 to all abilities = 23,184 ceilings. Baseline 15,456 wrong, corrected 0. All 7,728 no-bonus controls unchanged. At level 10, the ordinary limit with stored tens is 20 and with proposed fifteens is 30. Run Speed gives 22 and 33. At 201 the tier step applies once. |
| Tables | All 414 weights, 966 profession prices, 24 breed/ability pairs, 217,800 level caps and 870,259 one-point costs agree with the independent tables before and after. 1,088,497 checked cells. |

### Locating the affected records

The replay command below produces the exhaustive row locator with type, template, action or event, ordinal, function, role, operands and position. For scalar rows select operators 0, 1, 2, 24 with A in 16–21 or 100–168. Include either operand for 130–133. For visual reads select 368 with those scalar operators and partition by nano group 3, effect or remaining item action. Counts preserve duplicates. Restricting the independent 051 `census.json` to source 0 and joining programs to owners, occurrences and signatures yields the same keys. IDs are not hard-coded into production.

The visual event owners and their downstream function numbers are listed below. Static exposure alone does not validate the action following a condition.

| ID | Name | Function | Rows |
|---|---|---|---|
| 294555 | TESTLIVEITEM: Deluxe Box of Nanocrystals | 53064 | 14 |
| 227768 | Bail Out | 53045 | 8 |
| 227770 | Burst Out | 53045 | 8 |
| 227772 | Make Off | 53045 | 8 |
| 227774 | Slip Away | 53045 | 8 |
| 227776 | Disappear | 53045 | 8 |
| 227778 | Break Out | 53045 | 8 |
| 260517 | Corporeal Rend | 53002 | 14 |
| 267758 | Banished to the Darkness | 53016 | 9 |
| 268201 | Dragged to the Deep | 53016 | 9 |
| 269660 | Ancient Judgement of The Xan | 53051 / 53064 | 6 / 1 |
| 269663 | Ancient Judgement of The Xan | 53051 / 53064 | 5 / 2 |
| 269664 | Ancient Judgement of The Xan | 53051 / 53064 | 5 / 2 |
| 269665 | Ancient Judgement of The Xan | 53051 / 53064 | 5 / 2 |
| 280063 | Compression Blast | 53002 | 14 |

<details>
<summary>All nano ToUse owners grouped by the visual profession operand</summary>

The 1,649 catalog IDs are grouped by operand B of operator 0 on 368. Counts below are distinct per operand. For operand 2, eleven owners contain two occurrences each (28876, 28892, 81822–81827, 81829, 81830 and 267526). These account for the difference between 1,699 distinct owner/operand pairs and 1,710 rows. A multi-alternative program occurs in each applicable group. Other criteria may prevent a cast even when a listed comparison passes.

**1 · Soldier (89)**

29091, 29218, 29220, 29221, 29222, 29223, 29225, 29226, 29228, 29230, 29232, 29240, 29242, 29243, 29244, 29245, 29246, 29247, 29248, 29250, 29251, 29254, 29255, 32038, 70300, 70301, 70302, 70303, 70304, 70305, 70306, 70307, 70308, 70309, 70310, 70311, 70312, 70313, 70314, 70315, 70316, 70317, 70318, 70319, 70320, 70321, 70322, 70323, 70324, 70325, 70326, 70327, 70328, 70329, 70330, 70331, 70332, 70333, 70334, 70335, 70336, 70337, 75401, 75402, 75403, 75404, 75405, 75406, 75407, 75408, 75409, 75410, 75411, 75412, 75413, 95693, 95694, 95695, 95696, 95697, 100205, 100206, 100207, 100208, 117216, 117227, 162357, 281239, 292504

**2 · Martial Artist (102)**

28862, 28866, 28868, 28869, 28870, 28872, 28875, 28876, 28878, 28879, 28880, 28881, 28882, 28883, 28884, 28885, 28886, 28887, 28888, 28890, 28892, 28894, 28895, 28898, 28899, 28901, 28903, 28904, 28905, 28907, 32035, 43369, 75336, 75337, 75338, 75339, 75340, 75341, 75342, 75343, 75344, 75345, 75346, 75347, 75348, 75349, 75350, 75351, 81813, 81814, 81815, 81816, 81817, 81818, 81819, 81820, 81821, 81822, 81823, 81824, 81825, 81826, 81827, 81828, 81829, 81830, 81831, 82030, 82031, 82032, 82033, 82034, 82035, 82036, 82046, 82047, 82048, 82049, 82050, 100214, 100215, 100216, 100217, 117215, 117226, 160574, 160575, 160576, 218072, 218074, 252052, 252054, 266955, 266957, 266961, 266963, 266965, 266971, 267526, 279345, 301493, 301936

**3 · Engineer (107)**

29188, 29189, 29246, 29743, 29758, 29760, 29762, 29763, 29764, 29772, 29773, 29774, 29778, 29779, 29781, 29782, 29785, 29788, 29789, 31593, 32034, 55767, 55768, 55769, 55770, 55771, 55772, 55773, 55774, 70294, 70295, 70296, 70297, 70298, 70299, 70529, 70530, 70531, 70532, 70533, 70534, 70535, 70536, 70537, 70538, 70539, 70540, 70541, 70542, 70543, 70544, 70545, 70546, 70547, 70548, 70549, 70550, 70551, 70552, 70553, 70554, 70555, 70556, 70557, 81922, 116791, 116792, 116793, 116794, 116795, 116796, 116797, 117213, 117224, 154550, 154551, 154552, 154553, 154557, 154558, 154559, 154560, 154561, 154562, 154563, 154564, 154565, 154566, 154567, 154715, 154716, 154717, 154718, 154719, 154720, 154721, 154722, 154723, 154724, 154725, 154726, 154727, 154728, 269869, 269870, 269907, 269908

**4 · Fixer (118)**

31380, 31384, 31385, 31387, 31388, 31390, 31392, 31401, 31406, 31409, 31411, 31448, 32039, 43370, 56219, 56220, 56221, 56222, 56223, 56224, 56225, 56226, 81879, 81880, 81881, 81882, 81883, 81884, 81885, 81886, 81887, 82502, 82504, 82507, 82510, 82513, 82515, 82518, 85215, 85216, 85217, 85218, 85219, 85220, 85221, 85222, 85223, 85224, 85225, 85226, 85227, 85228, 85229, 85230, 85231, 85232, 85233, 85234, 93125, 93126, 93127, 93128, 93129, 93130, 93131, 93132, 117212, 117223, 129714, 142707, 142710, 142712, 142713, 142714, 152179, 152180, 152181, 152182, 152183, 155330, 155331, 155332, 155333, 155334, 155335, 155336, 155337, 155338, 155339, 155340, 155341, 155342, 155343, 155344, 155345, 155346, 155347, 155348, 155349, 155350, 155351, 155352, 155353, 155354, 155355, 155356, 155357, 155358, 155359, 162995, 163079, 163081, 163083, 215718, 223127, 279374, 279376, 301867

**5 · Agent (34)**

32030, 32032, 32033, 32034, 32035, 32036, 32037, 32038, 32039, 32040, 32041, 117207, 117208, 117209, 117210, 117211, 117212, 117213, 117214, 117215, 117216, 117217, 117218, 117219, 117220, 117221, 117222, 117223, 117224, 117225, 117226, 117227, 117228, 301838

**6 · Adventurer (145)**

25994, 26107, 26237, 26695, 26696, 26698, 26702, 26703, 26704, 26705, 31556, 32030, 32126, 55812, 55813, 55814, 55815, 55816, 55817, 55818, 55819, 55820, 55821, 55822, 55823, 55824, 55825, 55826, 55827, 55828, 55829, 55830, 55831, 55832, 55833, 55834, 55835, 55836, 55837, 74173, 74174, 74175, 74176, 74177, 74178, 82051, 82052, 82053, 82054, 82055, 82056, 82057, 82058, 82059, 82060, 82061, 82062, 82063, 82064, 82834, 82835, 82837, 85050, 85061, 85062, 85063, 85067, 85068, 85069, 85070, 85071, 85090, 85091, 85092, 85093, 85094, 117214, 117225, 136672, 136673, 136674, 136675, 136676, 136677, 136678, 136679, 136680, 136681, 136682, 136683, 136684, 136685, 136686, 136687, 136688, 136689, 143908, 161145, 161147, 161149, 161151, 161153, 161155, 161157, 161159, 161161, 161163, 161165, 161167, 161690, 161920, 162117, 162119, 162121, 162254, 162256, 162313, 162315, 162317, 162319, 162321, 204308, 204310, 204314, 204316, 204318, 222843, 222846, 229666, 229884, 252006, 252008, 301835, 302107, 302108, 302214, 302217, 302220, 302223, 302226, 302229, 302232, 302235, 302240, 302243

**7 · Trader (235)**

29100, 29101, 30265, 30706, 30707, 30708, 30713, 30715, 30718, 30719, 30720, 30721, 30722, 30724, 30725, 30726, 30727, 30728, 30729, 30730, 30731, 30732, 30733, 30734, 30735, 30736, 30737, 30738, 30739, 30745, 30746, 30747, 30748, 30753, 32040, 43374, 56227, 56228, 56229, 56230, 56231, 56232, 56233, 56234, 56235, 76475, 76478, 76481, 76484, 76487, 76491, 76494, 76499, 76503, 76571, 76614, 76651, 76653, 76656, 76679, 76681, 76684, 76686, 76688, 76691, 76715, 76717, 76720, 76722, 76724, 76727, 76729, 76732, 76742, 77195, 81928, 82242, 85845, 85846, 85847, 85848, 85849, 85850, 85851, 85852, 85853, 85854, 85855, 85856, 85857, 85858, 85859, 85860, 85861, 85862, 85863, 85864, 85865, 85866, 85867, 85868, 85869, 85870, 85871, 85872, 91314, 91316, 91317, 91319, 91320, 91322, 91323, 91325, 91326, 91328, 91329, 91331, 91332, 91334, 91335, 92130, 92132, 92133, 92135, 92136, 92138, 92139, 92141, 92142, 92144, 92145, 92147, 92148, 92150, 92151, 92153, 99604, 99605, 99606, 99607, 99608, 99609, 99610, 99611, 99612, 99613, 99614, 99615, 99616, 100433, 100434, 100435, 100436, 100437, 100438, 100439, 117211, 117222, 118230, 118231, 118232, 118233, 118234, 118235, 118236, 118237, 118238, 118239, 118240, 118241, 118242, 118243, 118244, 118245, 121317, 121318, 121319, 121320, 121321, 121322, 121323, 121324, 121325, 121326, 121327, 121328, 121329, 121330, 121331, 121332, 121333, 121334, 121335, 121336, 121337, 121338, 121339, 121340, 121341, 121342, 121343, 121344, 121345, 121346, 121492, 121493, 121494, 121495, 121496, 121497, 121498, 121499, 121500, 121501, 121502, 121503, 121504, 121505, 121506, 142737, 142738, 142766, 142767, 142768, 142769, 142770, 142771, 143894, 143895, 143896, 143897, 143898, 267110, 267114, 279368

**8 · Bureaucrat (144)**

29199, 29200, 29246, 29618, 30056, 30057, 30060, 30064, 30065, 30068, 30071, 30072, 30074, 30077, 30079, 30082, 30083, 30086, 30090, 30091, 30092, 30093, 30094, 30095, 30098, 32032, 43368, 55980, 55981, 55982, 55983, 55984, 55985, 55986, 55987, 55988, 55989, 55990, 55991, 55992, 55993, 78394, 78395, 78396, 78397, 78398, 78399, 78400, 81996, 81997, 81998, 81999, 82000, 82156, 82157, 82158, 82159, 82160, 82161, 82163, 82164, 82166, 82463, 82466, 82469, 82472, 82474, 82477, 82480, 82482, 82528, 82531, 85313, 85314, 85315, 90448, 90449, 90450, 95382, 95383, 99192, 99193, 99194, 99195, 99196, 99197, 99198, 99199, 99200, 99201, 99202, 99203, 99204, 99205, 99206, 99207, 99208, 99209, 100422, 100424, 100426, 100428, 100429, 100430, 100431, 100432, 116798, 117209, 117220, 121136, 121137, 121138, 121139, 121140, 121141, 155577, 155615, 155616, 155617, 157499, 157500, 157501, 157502, 207284, 219020, 222687, 222695, 224131, 224133, 224135, 224137, 224145, 224147, 267013, 267311, 269869, 269870, 269907, 269908, 279340, 302142, 302143, 302150, 302152

**9 · Enforcer (89)**

29630, 29641, 29642, 29644, 29645, 29646, 29649, 29652, 29658, 32041, 43371, 49742, 49743, 49744, 49745, 49746, 49747, 49748, 49749, 49750, 49751, 49752, 49753, 49754, 49755, 49756, 49757, 49758, 49759, 55741, 55742, 55743, 55744, 55745, 55746, 55747, 55748, 55749, 55750, 55751, 95698, 95699, 95700, 95701, 95702, 95703, 95704, 95705, 95706, 95707, 95708, 100197, 100198, 100199, 100200, 100209, 100210, 100211, 100212, 100213, 100250, 100251, 100252, 100253, 100254, 117217, 117228, 117680, 117681, 117682, 117683, 117684, 117685, 117686, 117687, 117688, 121132, 121133, 121134, 121135, 223107, 223109, 223111, 223117, 223119, 223121, 279347, 279361, 281239

**10 · Doctor (203)**

27804, 28640, 28641, 28642, 28643, 28644, 28645, 28648, 28649, 28650, 28651, 28654, 28657, 28658, 28659, 28660, 28662, 28663, 28665, 28667, 28669, 28671, 28672, 28674, 28675, 28676, 28677, 28681, 29246, 32033, 42395, 42396, 42397, 42398, 42399, 42400, 42401, 42402, 42403, 42404, 42405, 42408, 42409, 43376, 43808, 43809, 43810, 43811, 43812, 43813, 43814, 43815, 43816, 43817, 43818, 43819, 43820, 43821, 43822, 43823, 43824, 43825, 43826, 43827, 43828, 43829, 43830, 43831, 43832, 43833, 43834, 43835, 43836, 43837, 43838, 43852, 43867, 43868, 43869, 43870, 43871, 43872, 43873, 43874, 43875, 43876, 43877, 43878, 43879, 43880, 43881, 43882, 43883, 43884, 43885, 43886, 43887, 43888, 43889, 43890, 43891, 43892, 43893, 43894, 43895, 43896, 43897, 43898, 43899, 43900, 43901, 43902, 43903, 43904, 43905, 43906, 43907, 43908, 43909, 43910, 43911, 43912, 43913, 43914, 43915, 43916, 43917, 44144, 44145, 44146, 44147, 44148, 44149, 44150, 44151, 44152, 44153, 44154, 44155, 44156, 44157, 44158, 44159, 44160, 44161, 44162, 44163, 44164, 44165, 44166, 44167, 44168, 44169, 44170, 44171, 44172, 44173, 44174, 44175, 44176, 45324, 82007, 82008, 82009, 95709, 95710, 95711, 95712, 95713, 95714, 95715, 95716, 95717, 95718, 95719, 95720, 96247, 96248, 96249, 96250, 96251, 96252, 96253, 96254, 96255, 96256, 96257, 96258, 96259, 99577, 99578, 99582, 99583, 117210, 117221, 142735, 142736, 222823, 222824, 222855, 222856, 279372, 301845

**11 · Nano-Technician (275)**

28592, 28593, 28594, 28595, 28596, 28597, 28598, 28599, 28600, 28601, 28602, 28603, 28604, 28605, 28606, 28607, 28608, 28609, 28610, 28611, 28612, 28613, 28614, 28616, 28618, 28619, 28620, 28621, 28622, 28623, 28625, 28626, 28627, 28628, 28629, 28630, 28631, 28632, 28633, 28634, 28635, 28636, 28637, 28638, 28639, 29294, 32037, 42110, 42539, 42540, 42541, 42542, 42543, 44538, 45137, 45138, 45139, 45140, 45191, 45192, 45193, 45194, 45195, 45196, 45197, 45198, 45199, 45200, 45201, 45202, 45203, 45204, 45205, 45206, 45207, 45208, 45209, 45210, 45211, 45212, 45213, 45214, 45215, 45216, 45217, 45218, 45219, 45220, 45221, 45222, 45223, 45224, 45225, 45226, 45227, 45228, 45229, 45230, 45231, 45232, 45233, 45234, 45235, 45236, 45237, 45238, 45239, 45240, 45241, 45242, 45243, 45244, 45245, 45246, 45247, 45248, 45249, 45250, 45251, 45252, 45253, 45254, 45255, 45256, 45257, 45258, 45259, 45260, 45261, 45323, 45879, 45880, 45881, 45882, 45883, 45884, 45885, 45886, 45887, 45888, 45889, 45890, 45891, 45892, 45893, 45894, 45895, 45896, 45897, 45898, 45899, 45900, 45901, 45902, 45903, 45904, 45905, 45906, 45907, 45908, 45909, 45910, 45911, 45912, 45913, 45914, 45915, 45916, 45917, 45918, 45919, 45920, 45921, 45922, 45923, 45924, 45925, 45926, 45927, 45928, 45929, 45930, 45931, 45932, 45933, 45934, 45935, 45936, 45937, 45938, 45939, 45940, 45941, 45942, 45943, 56022, 56023, 56024, 56025, 56026, 56027, 56028, 70628, 70629, 83942, 83943, 83944, 83947, 83948, 83949, 83950, 83951, 83952, 83953, 83954, 83955, 83956, 83957, 83958, 83959, 83960, 83961, 83962, 83963, 83964, 90400, 90401, 90402, 90403, 90404, 90405, 90406, 95407, 95412, 95413, 95414, 95415, 95416, 95417, 95442, 95443, 95444, 95445, 95446, 95447, 95448, 100440, 100441, 100442, 100443, 117207, 117218, 117675, 117676, 117677, 117678, 117679, 150334, 150346, 150501, 150502, 150620, 150621, 150622, 150623, 150624, 150625, 150626, 150627, 150628, 150629, 150630, 150631, 151765, 279354

**12 · Meta-Physicist (153)**

29113, 29114, 29246, 29272, 29275, 29285, 29286, 29287, 29288, 29289, 29290, 29291, 29294, 29295, 29296, 29297, 29298, 29299, 29300, 29301, 29302, 29303, 29304, 29306, 29307, 29308, 29309, 29312, 29315, 29321, 29322, 29323, 29324, 29325, 29326, 29327, 32036, 43324, 43714, 43715, 43717, 43718, 43719, 43721, 43722, 43723, 43724, 43725, 43727, 43728, 43729, 43730, 43731, 43732, 43733, 43734, 43735, 43736, 43737, 43739, 43741, 43742, 43743, 43744, 43745, 43747, 43748, 43749, 43750, 43751, 43753, 43756, 43919, 43920, 95408, 95409, 95410, 95411, 95521, 95522, 95523, 95524, 95525, 99112, 99113, 99114, 99115, 99116, 99117, 99118, 99119, 99120, 99121, 99122, 99123, 116811, 116812, 116813, 116814, 116815, 116816, 116817, 116818, 116819, 116820, 116821, 117208, 117219, 120499, 125738, 125739, 125740, 125741, 125742, 125743, 125744, 125745, 125746, 125760, 125761, 125762, 125763, 125764, 125765, 144617, 144620, 151757, 151758, 151759, 151760, 151761, 151762, 151763, 151764, 151765, 151766, 151767, 151768, 151824, 151825, 151826, 151827, 151828, 151829, 151830, 151831, 220331, 220333, 266299, 269869, 269870, 269907, 269908

**14 · Keeper (3)**

279378, 281239, 301602

**15 · Shade (2)**

281239, 301593

</details>

Scanning the target stat operand of the direct modifier/assignment families across all templates gives 149,588 rows on 57,436 IDs including the four 247 sources. There are 148,849 for 53045, 435 for 53175, 234 for 53184, 45 for 53110, 25 for 53026 and zero for 53012 on the selected operands. The source inventory includes conditional and inactive sources. Positive and negative ability effects and passive sources can change trickle. A direct skill bonus does not increase the underlying ability. The existing bonus order, expiry ownership, unrelated handlers and recharge logic remain unchanged.

### Reference table and reproducibility

`rebuild/exports/original_character_progression/training.json` SHA-256 `99e9c169037921146b6c3e406ec70791c735ad0709885b5d323bb7625e107cb3`. Runtime inputs are `GameData/AbilityCosts.json`, `SkillCosts.json` and `SkillTrickle.json`. The independent reference reads training tables 1000027 for breed starts and ceilings, 1000200 for title starts, 1000209 for price tiers and 1000204 for dependencies. For each stat in order, record the six weights once for a skill, then for each applicable column record the ability floor if applicable, limits for levels 1–220 and every point price from the floor to one below the final cap. Prices use integer division of current point × tenths by 10, summed point by point. For the ability tier use 3 per level up to the breed limit at 200 and 20/15/10 above for costs 1/2/3. Skill tiers use integer (tenths + 5) / 10, the title ramp and plateau, then 5 × (6 − tier) per level above 200. The regression uses an impulse of 400 to read each weight. Little-endian signed 32-bit SHA-256 streams yield these digests.

* 23,713 ability cells — `aab3d2a0299710962be2905778d61d9d2c0db575ef2b178891fd2ec934820273`
* 1,064,784 skill cells — `637295e3c89a4554f2ae88bd1af8b4d37b18e0a59448812c455334c340c9db3b`

Prices are in tenths for breed IDs 1–4 or profession IDs 1–12, 14, 15 in that order. Weight columns follow IDs 16–21. † marks the two preview exclusions. A stat-pair program appears under each operand so the columns must not be summed as distinct owners.

| ID | 031 stat | Price tenths | Weights % | Operator × rows | Items / nanos | Programs |
|---|---|---|---|---|---:|---:|
| 16 | Strength | 20 20 30 10 | — | 0×1, 2×10731 | 10422 / 0 | 10732 |
| 17 | Agility | 20 10 30 20 | — | 2×18094 | 17759 / 0 | 18094 |
| 18 | Stamina | 20 30 20 10 | — | 0×1, 2×8538 | 8286 / 0 | 8539 |
| 19 | Intelligence | 20 20 10 30 | — | 0×1, 2×9135, 130×1, 131×1, 132×1, 133×1 | 8816 / 0 | 9140 |
| 20 | Sense | 20 10 20 30 | — | 2×9536 | 9322 / 0 | 9536 |
| 21 | Psychic | 20 20 10 30 | — | 0×1, 1×139, 2×8789, 130×1, 131×1, 132×1, 133×1 | 8310 / 69 | 8932 |
| 100 | MartialArts | 20 10 28 28 16 28 20 28 16 20 28 28 30 16 | 20 50 0 0 0 30 | 2×340 | 340 / 0 | 340 |
| 101 | MeleeMultiple | 20 25 40 25 25 14 32 40 10 32 40 40 20 10 | 30 60 10 0 0 0 | 2×6 | 6 / 0 | 6 |
| 102 | 1hBluntWeapons | 25 25 24 25 16 15 18 32 10 24 40 26 32 40 | 50 10 40 0 0 0 | 2×962 | 962 / 0 | 962 |
| 103 | 1hEdgedWeapon | 20 20 32 20 20 10 32 40 10 24 40 40 32 40 | 30 40 30 0 0 0 | 2×1042 | 1042 / 0 | 1042 |
| 104 | MeleeEnergyWeapon | 22 30 40 32 32 15 25 40 18 32 32 40 12 40 | 0 0 50 50 0 0 | 2×598 | 598 / 0 | 598 |
| 105 | 2hEdgedWeapons | 25 20 32 25 25 15 25 40 10 32 25 25 10 40 | 60 0 40 0 0 0 | 2×815 | 805 / 0 | 815 |
| 106 | Piercing | 25 20 32 25 25 15 25 40 10 24 40 32 32 10 | 20 50 30 0 0 0 | 2×964 | 964 / 0 | 964 |
| 107 | 2hBluntWeapons | 25 20 32 32 25 15 25 40 14 32 32 40 32 40 | 50 0 50 0 0 0 | 2×503 | 503 / 0 | 503 |
| 108 | ThrowingKnife | 16 10 32 25 12 16 24 32 16 32 24 32 40 16 | 20 60 0 0 20 0 | 2×19 | 19 / 0 | 19 |
| 109 | Grenade | 16 24 20 22 16 16 24 40 25 32 24 40 40 40 | 0 40 0 20 40 0 | 2×387 | 387 / 0 | 387 |
| 110 | ThrownGrapplingWeapons | 10 40 20 25 30 30 40 40 25 40 40 40 40 40 | 40 60 0 0 0 0 | 2×302 | 284 / 0 | 302 |
| 111 | Bow | 24 10 40 24 20 18 40 40 40 40 40 25 40 40 | 20 40 0 0 40 0 | 2×451 | 451 / 0 | 451 |
| 112 | Pistol | 10 35 15 16 18 10 20 16 30 16 16 24 40 40 | 0 60 0 0 40 0 | 2×1689 | 1689 / 0 | 1689 |
| 113 | Rifle | 20 40 40 20 13 17 28 40 40 40 40 40 40 40 | 0 60 0 0 40 0 | 2×1013 | 1013 / 0 | 1013 |
| 114 | SubMachineGun | 15 30 32 10 25 25 24 32 25 32 32 32 40 40 | 30 30 30 0 10 0 | 2×1080 | 1080 / 0 | 1080 |
| 115 | Shotgun | 15 40 32 18 32 24 15 32 25 24 30 40 40 40 | 40 60 0 0 0 0 | 2×727 | 727 / 0 | 727 |
| 116 | AssaultRifle | 10 40 30 28 30 16 40 40 35 40 45 40 40 40 | 10 30 40 0 20 0 | 2×1726 | 1726 / 0 | 1726 |
| 117 | DriveWater | 16 25 16 10 24 10 14 24 16 24 24 25 24 32 | 0 20 0 20 60 0 | 2×2 | 2 / 0 | 2 |
| 118 | CloseCombatInitiative | 24 20 32 25 16 18 32 40 10 32 35 30 10 10 | 0 10 0 10 60 20 | 2×2 | 2 / 0 | 2 |
| 119 | DistanceWeaponInitiative | 10 24 32 16 16 20 25 32 30 32 30 40 38 40 | 0 10 0 10 60 20 | 2×5 | 5 / 0 | 5 |
| 120 | PhysicalProwessInitiative | 24 10 30 24 16 16 32 20 16 20 32 32 38 34 | 0 10 0 10 60 20 | — | 0 / 0 | 0 |
| 121 | BowSpecialAttack | 20 10 35 20 20 16 40 40 20 40 40 25 40 40 | 10 50 0 0 40 0 | 2×16 | 16 / 0 | 16 |
| 122 | SenseImprovement | 24 16 24 24 16 16 18 10 25 16 10 16 24 16 | 20 0 0 80 0 0 | 1×6, 2×5858 | 4674 / 1178 | 5860 |
| 123 | FirstAid | 20 16 20 12 20 12 16 20 16 10 20 20 12 25 | 0 30 0 30 40 0 | 2×108 | 108 / 0 | 108 |
| 124 | Treatment | 20 20 16 12 20 10 16 20 20 10 20 20 18 15 | 0 30 0 50 20 0 | 2×45748 | 45744 / 0 | 45748 |
| 125 | MechanicalEngineering | 20 24 10 15 15 12 12 18 20 20 20 20 32 32 | 0 50 0 50 0 0 | 2×52 | 46 / 0 | 52 |
| 126 | ElectricalEngineering | 24 32 10 15 20 16 10 24 18 16 16 20 32 32 | 0 30 20 50 0 0 | 2×60 | 58 / 0 | 60 |
| 127 | MaterialMetamorphose | 20 20 10 24 12 18 16 16 25 10 10 10 32 32 | 0 0 0 80 0 20 | 1×6, 2×3898 | 3064 / 829 | 3900 |
| 128 | BiologicalMetamorphose | 24 16 24 32 16 15 18 10 25 10 10 10 14 19 | 0 0 0 80 0 20 | 1×39, 2×4366 | 3164 / 1159 | 4378 |
| 129 | PsychologicalModification | 20 20 24 24 16 18 15 10 25 16 10 16 14 14 | 0 0 0 80 20 0 | 1×22, 2×6637 | 5161 / 1455 | 6647 |
| 130 | MaterialCreation | 25 24 10 25 14 18 15 16 25 16 10 10 32 32 | 0 0 20 80 0 0 | 1×19, 2×4984 | 3503 / 1389 | 4988 |
| 131 | MaterialLocation | 32 16 10 32 24 18 15 16 25 16 10 10 14 19 | 0 20 0 80 0 0 | 1×6, 2×4099 | 2698 / 1255 | 4102 |
| 132 | NanoEnergyPool | 20 16 18 16 12 16 12 14 20 10 10 10 22 25 | 0 0 10 10 10 70 | 2×9 | 9 / 0 | 9 |
| 133 | LR_EnergyWeapon | 10 40 30 25 25 24 30 40 40 40 40 40 40 40 | 0 0 0 20 40 40 | 2×1070 | 1051 / 0 | 1070 |
| 134 | LR_MultipleWeapon | 20 40 40 20 18 15 25 40 40 40 40 25 40 40 | 0 60 0 40 0 0 | 2×6 | 6 / 0 | 6 |
| 135 | DisarmTrap | 24 25 16 10 20 16 24 24 24 24 24 24 24 18 | 0 20 0 20 60 0 | — | 0 / 0 | 0 |
| 136 | Perception | 24 16 24 10 10 16 14 16 24 24 24 24 12 24 | 0 0 0 30 70 0 | 1×6, 2×43 | 37 / 2 | 45 |
| 137 | Adventuring | 15 16 20 20 30 10 14 20 15 20 20 20 18 16 | 20 50 30 0 0 0 | 1×24, 2×82 | 90 / 0 | 106 |
| 138 | Swim † | 15 14 20 20 16 10 15 20 20 20 20 20 18 14 | 20 20 60 0 0 0 | — | 0 / 0 | 0 |
| 139 | DriveAir | 16 30 16 10 24 10 14 20 16 24 24 25 24 32 | 0 20 0 20 60 0 | 0×5, 2×72, 24×1 | 34 / 42 | 78 |
| 140 | MapNavigation † | 16 20 16 20 16 10 13 20 16 16 16 20 12 24 | 0 0 0 40 50 10 | 2×55 | 55 / 0 | 55 |
| 141 | Tutoring | 10 10 10 10 10 10 10 10 10 10 10 10 10 10 | 0 0 0 70 20 10 | 2×58 | 56 / 0 | 58 |
| 142 | Brawl | 20 12 24 18 28 24 20 32 10 28 28 28 20 40 | 60 0 40 0 0 0 | 2×2920 | 2913 / 0 | 2920 |
| 143 | Riposte | 24 10 32 24 30 32 32 32 12 32 24 32 10 14 | 0 50 0 0 50 0 | 2×182 | 180 / 0 | 182 |
| 144 | Dimach | 40 12 40 40 16 40 40 30 40 40 25 25 13 10 | 0 0 0 0 80 20 | 2×2405 | 2392 / 0 | 2405 |
| 145 | Deflect | 25 15 40 24 16 15 25 32 14 24 32 40 10 14 | 50 20 0 0 30 0 | 2×277 | 261 / 0 | 277 |
| 146 | SneakAttack | 30 30 40 39 10 15 40 24 20 32 32 40 15 10 | 0 50 0 30 20 0 | 2×1229 | 1229 / 0 | 1229 |
| 147 | FastAttack | 24 20 40 25 25 20 30 40 15 24 32 40 10 14 | 0 60 0 0 40 0 | 2×2255 | 2253 / 0 | 2255 |
| 148 | Burst | 15 40 30 15 32 18 35 40 30 30 40 40 40 40 | 30 50 20 0 0 0 | 1×23, 2×2279 | 2255 / 1 | 2280 |
| 149 | NanoProwessInitiative | 40 25 16 24 16 20 15 10 24 10 10 10 32 28 | 0 40 0 0 60 0 | — | 0 / 0 | 0 |
| 150 | FlingShot | 10 32 32 16 32 10 25 40 35 24 40 40 40 40 | 0 100 0 0 0 0 | 2×2219 | 2219 / 0 | 2219 |
| 151 | AimedShot | 18 30 40 25 11 22 25 40 35 32 32 40 40 40 | 0 0 0 0 100 0 | 1×3, 2×1271 | 1269 / 0 | 1272 |
| 152 | BodyDevelopment | 11 15 24 18 24 12 20 24 10 20 24 24 12 26 | 0 0 100 0 0 0 | 2×31 | 22 / 0 | 31 |
| 153 | Duck | 18 10 22 10 16 16 19 24 20 24 24 24 16 12 | 0 50 0 20 30 0 | 1×6, 2×6 | 0 / 2 | 8 |
| 154 | Dodge | 15 10 25 10 21 16 19 24 20 24 24 16 16 24 | 0 50 0 20 30 0 | 1×6, 2×8 | 2 / 2 | 10 |
| 155 | Evade | 20 10 40 16 24 18 19 24 15 32 32 16 14 10 | 0 50 0 20 30 0 | 1×6, 2×30 | 24 / 2 | 32 |
| 156 | RunSpeed | 20 10 20 10 16 10 19 24 24 24 24 24 20 10 | 20 40 40 0 10 0 | 0×15, 1×6, 2×9 | 7 / 3 | 26 |
| 157 | FieldQuantumPhysics | 24 32 10 15 20 16 12 24 32 16 16 24 32 14 | 0 0 0 50 0 50 | 2×31 | 31 / 0 | 31 |
| 158 | WeaponSmithing | 15 24 10 13 40 16 10 25 15 15 32 25 20 32 | 50 0 0 50 0 0 | 2×17 | 17 / 0 | 17 |
| 159 | Pharmaceuticals | 20 24 15 15 16 24 10 24 16 10 24 20 32 18 | 0 20 0 80 0 0 | 2×99 | 19 / 0 | 99 |
| 160 | NanoProgramming | 20 24 12 20 24 40 14 16 24 16 10 10 32 40 | 0 0 0 100 0 0 | 2×88 | 82 / 0 | 88 |
| 161 | ComputerLiteracy | 20 20 13 10 16 16 15 10 16 10 10 10 24 24 | 0 0 0 100 0 0 | 2×1853 | 1786 / 0 | 1853 |
| 162 | Psychology | 15 16 24 15 10 16 10 10 10 23 24 16 10 24 | 0 0 0 50 50 0 | 1×1, 2×118 | 110 / 0 | 118 |
| 163 | Chemistry | 24 24 12 20 15 16 13 24 10 20 20 20 32 32 | 0 0 50 50 0 0 | 1×10, 2×11 | 3 / 0 | 13 |
| 164 | Concealment | 20 15 32 15 10 17 18 24 20 24 25 25 32 10 | 0 30 0 0 70 0 | 1×18, 2×16 | 13 / 3 | 30 |
| 165 | BreakingEntry | 20 20 16 10 15 20 18 20 20 20 25 24 24 16 | 0 40 0 0 30 30 | 2×50 | 36 / 6 | 50 |
| 166 | DriveGround | 10 25 16 10 24 10 14 24 10 16 24 25 24 32 | 0 20 0 20 60 0 | 2×62 | 23 / 33 | 62 |
| 167 | FullAuto | 15 40 30 22 40 24 35 40 30 40 50 40 40 40 | 60 0 40 0 0 0 | 2×1369 | 1369 / 0 | 1369 |
| 168 | NanoAC | 22 16 15 16 16 24 16 16 22 12 10 16 18 15 | 0 0 0 20 0 80 | 1×6, 2×10 | 4 / 2 | 12 |

## Validation and changed files

| Check | Actual result |
|---|---|
| Pre-change targeted run | Existing 24 checks gave 20 passes and four stale IP expectations. The first expanded run gave 36 passes and 18 failures, including those four. Pre-change gameplay runs were repeated after providing adequate nano and grounding the caster. The resulting baseline cast returned None, meaning it started. |
| Focused final | **67 passed**, 0 failed, 0 skipped. The four existing training tests now check spendable IP, separate UsedIP and unchanged stored extra IP instead of expecting level-earned points to be debited directly from the IP base. No production ledger change. The fixture includes the earned amount once. After the broad run the focused checks were repeated with a stronger handler/lock assertion and a nullable assertion. No production input changed. |
| Wider Zone regression | **845 passed, 40 failed, 13 skipped** of 898. The suite remains red. [Task 005](AOR_CONFORMANCE_005.md) recorded 778/40/13 of 831. The expanded selection adds the 67 focused tests. All 40 failures matched by case with parameters, first 310 diagnostic characters and first Zone frame excluding line numbers. No new or changed failure. |
| Failure groups | BuffEndSpawn 4, BuffRepairIntegration 8, CastNano 7, FightingOpponent 1, FriendlyItemUse 5, InventoryAction 2, ItemUseDelay 9, NanoCastRules 1, NpcEquipment 1, PerkRequirementIntegration 1 and TeleportFunction 1. These validation failures remain open. |
| Runtime architecture | 43/43 mutation tests passed. Enforcement against the parent returned PASS_PROPOSED_CHANGES with 216 open inherited findings, zero resolved and zero introduced. The guard received no authoritative GameData argument. The separate census and catalog tests checked the actual data. |
| Four Windows engines | The monitored Debug workflow succeeded and verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs. The build emitted dependency advisory and compiler/analyzer warnings. No packaging, service restart or release validation. |
| Policy baseline | The hashes for AGENTS.md, BUILD_RELEASE_CONTRACT.md and test_patch_mode_governance.py match [the audit receipt](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). The existing assertion at Tools/tests/test_patch_mode_governance.py line 147 concerns the storage paragraph at docs/project/BUILD_RELEASE_CONTRACT.md lines 202–205 missing from the working AGENTS.md block. Reused this baseline under patch policy. No policy edit or bypass. |
| Local integrity | Scope checked against Task 005, with the pre-existing ItemTemplate edits excluded from the staged blob. Working tree and index whitespace checks, committed diff, parent and Git connectivity checked. No release acceptance. |

The source changes are under `AORebirth/Server/ZoneEngine_New/Core` and the tests under `AORebirth/Server/ZoneEngine_New.Tests`.

* `GameData/SkillCatalog.cs` and `Characters/SkillTraining.cs` — dependency inputs, truncation and invalid training state.
* `Entities/StatCollection.cs` and `Entities/Character.cs` — derived contributions and skill reads.
* `Inventory/ItemTemplate.cs`, `ItemBuilder.cs` and `StatModifierSpells.cs` — caller modes, nano identity and rebase criteria.
* `SkillTrainingTests.cs`, `TrainingConformanceCatalogTests.cs`, `TrainingConformancePathTests.cs` and `TrainingConformanceGameplayTests.cs` — ledger assertions, full table and corpus probes, wire path and actual template cases.
* `docs/reports/AOR_CONFORMANCE_006.md` — this report.

### How to reproduce

Use the repository storage preflight (C growth 2 GiB, D growth 8 GiB) and the documented monitored development runner in the owning checkout. Feature commands run on a `codex/` branch through the development contract, 2048 MiB with a 720 s limit per command. Run the CMD commands through `cmd /d /c`. The paths below are relative to the root. Expand `<checkout>` to its absolute path. The application and test code were exercised with the pre-existing working changes in place. Tests do not confer release acceptance.

```cmd
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~SkillTrainingTests|FullyQualifiedName~PassiveRegenCalculatorTests|FullyQualifiedName~StatCollectionTests|FullyQualifiedName~TrainingConformance"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~TrainingConformanceGameplayTests"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~TrainingConformance|FullyQualifiedName~SkillTrainingTests|FullyQualifiedName~StatCollectionTests|FullyQualifiedName~PassiveRegenCalculatorTests|FullyQualifiedName~Requirement|FullyQualifiedName~NanoLine|FullyQualifiedName~WorldKillXpPlanTests|FullyQualifiedName~ShopStockTests|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"
```

The remaining read-only checks use the existing local runner and its monitored reservation. Substitute a read-only evidence root, new disposable CSV paths and the checkout path. Census timeout 265 s (240 s internal), guard build and self-test 180 s each and enforcement 390 s. The runner owns subprocess cleanup and temporary outputs. The supplemental read-only items.dat scan used Tools/tests/requirement_conformance_census.records with a 160 s limit. The 024 comparison used tools.original_gameplay_effects.criteria.evaluate with explicit mode observations and a 75 s limit.

```text
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root <evidence> --replay-051 --baseline-ref 4364f1f9a54bb8c02bc8cda6c848e7fac19e84ed --inventory <scratch>/inventory.csv --operands <scratch>/operands.csv
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <checkout>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <checkout> 4364f1f9a54bb8c02bc8cda6c848e7fac19e84ed
git diff --cached --check
git diff --check
git diff HEAD^ HEAD --check
git fsck --connectivity-only --no-dangling
git status --porcelain=v1 --untracked-files=all
```
