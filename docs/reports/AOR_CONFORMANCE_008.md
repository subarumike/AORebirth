# AOR-CONFORMANCE-008 — Trained resistance and nano recovery

[Roadmap, row 8](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) · [PERK-RESIST and PERK-PULSE](../Audits/GhidraConformance/AOREBIRTH_CONSOLIDATED_FINDINGS.json#L2678) · [Task 007 baseline](AOR_CONFORMANCE_007.md)

Parent `905f3150b4478dec4bc02c1efb8e79055b1508a1`. Fetched public master `ada65912f91be2d3741f601e208c311fc486d92c`. Local feature validation used the authorized parent plus the same pre-existing workspace edits. The commit excludes the other work, including the raid and teleport edits in Player.cs. No changes to GameData, persistence, movement, progression, architecture or release tooling.

## Gameplay results

**PROVEN on the development server paths.** Fully trained Unstunnable now prevents Paralyzing Shout in both exercised landing paths. Notum Siphon restores current nano at every authored tier. Profession Ring Proc now supplies only the root and snare bonus for the recipient's level. The results below come from real templates and production methods with controlled actors, a test playfield, recording sessions and repository doubles. No official client or live database was used.

| Content | Before | After and observed boundary |
|---|---|---|
| Unstunnable, Martial Artist, strain 147 | 0% even at four ranks. Paralyzing Shout 266223 landed and stunned. | Training in order gives 20, 35, 50, 100%. Rank 4 suppressed at level 203 leaves 50%. Removing it also leaves 50%. Reset retains research. |
| Paralyzing Shout, PvP Enabled 214879 | The protected recipient acquired the hostile buff. | Full protection gives no buff, no stun, FinishNanoCasting 0 and TargetResisted. Reset during casting gives a landed finish 1 and a stun. Immediate application also fails at 100% and lands after reset. This is a stun effect on **147 Mezz**. Unstunnable's separate **1003 Stun** contribution reaches 60%. |
| Notum Siphon, Nanotechnician | Starting at 100 nano, all ten tiers stayed at 100. | First eligible pulse gives 150 through 517 depending on rank. Rank 1 at 990/1000 ends at 1000. Zero can refill, full and missing pools receive nothing. Rank 2 then untrain pays +90 then +50. No invented buff, NCU debit or cast. |
| Spatial Displacement and Outdoorsman | Rank 1 of each supplied 0 instead of 3 points against Root. | Combined 3, plus Unhallowed Carapace of the Infernal Tyrant (Helmet) 205967 gives 4, plus Total Mirror Shield Mk X 70300 gives 14. Suppressing the helmet gives 13. Restoring it and resetting perks gives 11, stripping the shield gives 1, removing the helmet gives 0. |
| Profession Ring Proc 267628, active on an Adventurer with Spatial Displacement 1 | Summed 25 + 50 + 100 and clamped to 100 even below 150. After expiry the trained 2 was absent. | For each of 145 and 146, levels 149, 150, 199, 200, 219, 220 give **2, 27, 27, 52, 52, 100**. Expiry leaves 2. The test admits the real buff directly. Its originating proc chance is outside the result. |
| Notum Repulsor | Missing every positive contribution. | Full line reaches 100 for 145–147 and 186–187, 60 for 6–10 and 13. First three ranks correctly add zero. |
| Worm ICE | No protection from the trained line. | Full line reaches 45 for 135–136, 40 for 158, 160, 162, 164, 166, 168 and 35 for 239. |

**Measured calculation changes.** The same 35 trained prefixes × 112 strain keys × three states produced 11,760 comparisons. Wrong totals fell from **116 to 0** just below the newest rank's threshold, **143 to 0** at the threshold and **143 to 0** after rebuilding. These are 402 repeated state comparisons including unaffected keys. They are not individual casts, unique records or a measured win rate. Twenty-one distinct strain keys receive trained values. The missing 214 records include 139 positive and 75 zero increments. All ten selected Hit amounts now match the source. Baseline training refusals were already enforced.

## Original evidence and limits

**OBSERVED.** Read-only evidence revision `8ad87fab7106cacd4942e741a982482c5183d6c3`. The 024 definitions, 031 `original_character_progression/advanced.json`, 053 `original_nano_lifecycle/actions.json` and fresh headless Ghidra inspection refer to Gamecode.dll SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. The audit identifies GameData.dll `7b7d4a44a9bcbbd771507332e3641bbfaf0f80f2a4ff2335c6757f6653f870e3`. The following addresses are Gamecode RVAs unless otherwise stated.

* **Eligibility.** AO_PROGRESSION_ADVANCED_031.md lines 57–71 and +538f7, +53582, +536ba, +533aa. Duplicate training is skipped. Refresh visits completed entries, resolves items, tests eligibility through vtable +5c and applies each admitted rank at +53406 → +80fc3. Removal uses +8121a. Full reset retains research. There is no highest-rank-only rule for the resistance pairs.
* **Resistance.** GameData+1237a and AO_NANO_ACTIONS_053.md lines 7–11. Presentation reads key 152 for the category 2009 line and 39 for an unsigned percentage. +a694d → +a97c7 → +12d7f2 terminates without a local roll. **INFERRED** additive increments fit the per-entry iteration and endpoints such as 20 + 15 + 15 + 50. AORebirth already sums the other sources and clamps once. The patch keeps that calculation and the existing integer roll. These observations do not prove retail server cap, combining formula, roll order or RNG.
* **Clock.** GameData+fc4e, AO_GAMEPLAY_ACTIONS_024.md lines 36–43, AO_GAMEPLAY_TARGETS_024.md lines 13 and 32 and AO_NANO_RUNTIME_053.md lines 26–43. +80fc3 treats count −1 specially, clones through +a4dca, initializes through +a4f16 and queues via +2595 with list 9. +a4f16 samples GameTime +28 even for −1. The ordinary +26d0 route skips −1. +a5f4b compares elapsed centiseconds, backdates only counts greater than one and decrements positive counts on successful dispatch. A failed native condition can decrement even a negative count while leaving the timestamp unchanged. That branch and the client Hit admission gate do not define a server retry policy. +2fc7 takes a snapshot and makes one attempt per update. +a57a0 rejects Hit in the local client execution gate. **INFERRED** applying the stored interval on the server is consistent with this schedule and the existing timed Hit consumer. The client cannot establish the retail server's first deadline, phase after transfer or treatment of missed periods.
* **Additional inspection.** Ghidra 12.2_DEV, isolated project copy, `analyzeHeadless <scratch> GamecodeRandomEvidence -process Gamecode.dll -readOnly -noanalysis -postScript ExportAppearanceTargets.java <scratch-output> <RVAs>`, 300 s per invocation. Verified the executable hash against the source binary. Two successful selections returned 11 and 8 bodies with two overlapping functions. Used the containing +a5f4b function for the interior +a611e address. The 031 observations summarize 733 distinct inputs with seven ordinary training messages each way and one incoming reset, without an attributable roll or recurring nano grant. No raw exports, client files, capture payloads or analysis project added to the product.

## Production trace and corrections

1. The catalog loads the rank → item association. DatItemMapper supplies the ordered wear rows, signed count, interval, target, operands, metadata and criteria. PlayerHydrator restores the completed IDs. CharacterActionMessageHandler routes TrainPerk and UntrainPerk to the existing ownership, expansion, point, predecessor, ToWear and reset-lock checks. Changes rebuild templates and stats with the existing confirmation callback. No new currency, modifier, cooldown or save field is introduced.
2. **PERK-RESIST, 53162.** Previously StatModifierSpells excluded this opcode and Character.NanoStrainResistPercent inspected only buff and worn-item lists. Player.RebasePerkEffects now indexes each trained owner once, excluding a shadowbreed-only template. TrainedStrainResist reads live ToWear eligibility. Character.StrainResist applies row criteria before adding the pair, including the six conditional 53162 rows on 267628 at OnUse indices 6, 7, 10, 11, 15 and 16. Previously that shared reader ignored them. The combined total is clamped to 0–100 once. No permanent stat, stacking-line or absorb pool is created.
3. CharacterActionType.CastNano → NanoRuntime.TryStartCast → completion → RollCastResist checks the recipient before ordinary nano defense. A completed resisted cast still pays its cost once. The exercised nano has NoTimerNotify and no recharge lock. NanoRuntime.LandImmediate checks hostile applications before announcing or applying. The direct completed path excludes self-centered casts from a roll against their own caster. Friendly and GM exceptions are unchanged.
4. **PERK-PULSE, 53002.** Previously only cast functions joined the perk clock. Hit was absent from both the clock and stat rebasing. The same scheduler now admits a fixed positive wearer CurrentNano Hit, count −1, positive interval, equal bounds, fourth operand zero and rank-only conditions. Existing HasPerk (93), Not (42) and And (4) select the authored alternative. Ambiguous alternatives in a broken saved prefix grant nothing. A matching owner and ordinal retain the deadline across rebuilds. A newly selected Hit waits one interval. New casts retain their existing next-tick behavior.
5. Player.Tick calls TickPerkPulses with UTC. It requires a living actor, playfield and inventory service. A due row advances to now plus its interval, checks current owner and row requirements and requires a present pool below a positive cap. ItemTemplate.ExecutePeriodicSpell → ItemUseFunctions.Hit → ApplyNanoDelta clamps the restore. Dirty CurrentNano and PercentRemainingNano reach the next normal StatMessage flush. A late tick attempts once. Dead or detached actors receive nothing while absent. A due entry retained through absence can pay once when eligible again. Fresh hydration starts a new interval without offline credit.

## Coverage and record identities

**OBSERVED, read-only comparison.** Streamed all 131,807 definitions and 425,868 template spell rows with `Tools/tests/requirement_conformance_census.py` records and programs. Joined the 2,063 unique Perks.json rank mappings to 031. Of these, 2,062 have a template. Rank 10001 item 2898004 has no original 024 definition or converted item, so it provides no row to restore. Compared the 024 ordinal against the position in index.jsonl, separate from the underlying archive index. Matched typed identity, event, ordinal, opcode, operand order, criteria, count, interval, target and common field 35 with the runtime mapping and checked ToWear programs against 031. No edits to the input records.

| Opcode | Whole corpus | Task 008 comparison |
|---|---:|---|
| 53162 ResistNanoStrain | 12,065 on 2,137 definitions, 112 keys | All matched. 11,574 OnWear target 2, 251 OnUse (36/126/89 at targets 1/2/3), 240 OnFriendlyInVicinity target 2. Only the 214 trained rows lacked this owner. All six conditional rows belong to 267628. 39 values above 100 retain the existing combined cap. |
| 53002 Hit | 6,267 | Ten trained rows, all matched, all on the same item. No generic enablement of arbitrary worn attacks. |
| 53066 TeamCastNano | 682 | All 39 trained control rows matched across nine owners. Existing first-tick scheduling confirmed for each owner. This does not verify every team recipient. |

Total comparisons across those selections were **12,114**. Trained controls comprise Aura of Revival 212161 (10), Channeling of Notum 211043 (4), Commanding Presence 210931 (10), Directorship 223630 (10) and Insurance Agent 236593–236597 (one each). The 240 vicinity rows and instant or child effect routes did not become trained bonuses. Association through another nano such as Disable Cuffs 266787 does not make that nano a rank item.

### All 35 resistance owners

Rows are zero-based OnWear ordinals. Each listed strain has one row with the indicated **increment** in percentage points, including explicit zeroes. All have count 1, interval 0, target 2, field 35 equal to 9 and no additional row condition. All 35 require level. Thirty also require the previous rank. Twenty-seven use profession. Spatial Displacement accepts Adventurer, Fixer, Martial Artist, Keeper and Shade. Outdoorsman requires Adventurer, Unstunnable Martial Artist and Worm ICE Fixer. Notum Repulsor has no profession restriction in these programs.

| Perk and tier | Rank ID | Item ID | Minimum level | Ordinals | Strain IDs → increment |
|---|---:|---:|---:|---|---|
| Spatial Displacement 1 | 440 | 212123 | 70 | 0–1 | 145, 146 → 2 |
| Spatial Displacement 2 | 441 | 212124 | 90 | 0–1 | 145, 146 → 2 |
| Spatial Displacement 3 | 442 | 212125 | 130 | 0–1 | 145, 146 → 2 |
| Spatial Displacement 4 | 443 | 212126 | 160 | 0–1 | 145, 146 → 2 |
| Spatial Displacement 5 | 444 | 212127 | 180 | 0–1 | 145, 146 → 3 |
| Spatial Displacement 6 | 445 | 212128 | 200 | 0–1 | 145, 146 → 4 |
| Spatial Displacement 7 | 446 | 212129 | 201 | 0–1 | 145, 146 → 5 |
| Spatial Displacement 8 | 447 | 212130 | 204 | 0–1 | 145, 146 → 6 |
| Spatial Displacement 9 | 448 | 212131 | 207 | 0–1 | 145, 146 → 7 |
| Spatial Displacement 10 | 449 | 212132 | 212 | 0–1 | 145, 146 → 12 |
| Notum Repulsor 1 | 580 | 212133 | 30 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 0 |
| Notum Repulsor 2 | 581 | 212134 | 60 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 0 |
| Notum Repulsor 3 | 582 | 212135 | 90 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 0 |
| Notum Repulsor 4 | 583 | 212136 | 110 | 7–17 | 6, 7, 8, 9, 10, 13 → 0<br>145, 146, 147, 186, 187 → 20 |
| Notum Repulsor 5 | 584 | 212137 | 130 | 7–17 | 6, 7, 8, 9, 10, 13 → 0<br>145, 146, 147, 186, 187 → 20 |
| Notum Repulsor 6 | 585 | 212138 | 200 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 20 |
| Notum Repulsor 7 | 586 | 212139 | 203 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 20 |
| Notum Repulsor 8 | 587 | 212140 | 207 | 7–17 | 6, 7, 8, 9, 10, 13, 145, 146, 147, 186, 187 → 20 |
| Outdoorsman 1 | 610 | 231354 | 80 | 5–6 | 145, 146 → 1 |
| Outdoorsman 2 | 611 | 231355 | 140 | 5–6 | 145, 146 → 2 |
| Outdoorsman 3 | 612 | 231356 | 200 | 5–6 | 145, 146 → 3 |
| Unstunnable 1 | 830 | 211080 | 150 | 0 | 147 → 20 |
| Unstunnable 2 | 831 | 211077 | 170 | 0–2 | 146 → 0<br>1003 → 10<br>147 → 15 |
| Unstunnable 3 | 832 | 211078 | 200 | 0–2 | 146 → 5<br>147 → 15<br>1003 → 20 |
| Unstunnable 4 | 833 | 211079 | 204 | 0–2 | 146 → 20<br>1003 → 30<br>147 → 50 |
| Worm ICE 1 | 840 | 223610 | 50 | 0–8 | 158, 160, 162, 164, 166, 168, 239 → 0<br>135, 136 → 2 |
| Worm ICE 2 | 841 | 223611 | 70 | 0–8 | 158, 160, 162, 164, 166, 168, 239 → 0<br>135, 136 → 4 |
| Worm ICE 3 | 842 | 223612 | 90 | 0–8 | 158, 160, 162, 164, 166, 168, 239 → 0<br>135, 136 → 6 |
| Worm ICE 4 | 843 | 223613 | 110 | 0–8 | 239 → 0<br>135, 136, 158, 160, 162, 164, 166, 168 → 8 |
| Worm ICE 5 | 844 | 223614 | 140 | 0–8 | 239 → 0<br>158, 160, 162, 164, 166, 168 → 6<br>135, 136 → 10 |
| Worm ICE 6 | 845 | 223615 | 160 | 0–8 | 239 → 0<br>135, 136 → 5<br>158, 160, 162, 164, 166, 168 → 6 |
| Worm ICE 7 | 846 | 223616 | 190 | 0–8 | 239 → 0<br>135, 136 → 5<br>158, 160, 162, 164, 166, 168 → 6 |
| Worm ICE 8 | 847 | 223617 | 201 | 0–8 | 135, 136 → 0<br>158, 160, 162, 164, 166, 168 → 4<br>239 → 15 |
| Worm ICE 9 | 848 | 223618 | 209 | 0–8 | 135, 136 → 0<br>158, 160, 162, 164, 166, 168 → 5<br>239 → 7 |
| Worm ICE 10 | 849 | 223619 | 215 | 0–8 | 135, 136, 158, 160, 162, 164, 166, 168 → 5<br>239 → 13 |

### All ten Notum Siphon alternatives

OnWear ordinals 0–9 **all belong to item 223600**. Each uses [214, amount, amount, 0], raw count 0xffffffff (−1), target 2 and field 35 equal to 9. The rank item's own minimum level governs its own wear program. The pulse tests owner 223600 (Nanotechnician, level ≥30) and the completed-rank selectors below. There is no invented second level test on the selected tier or fallback to a lower tier. All ten baseline results were 100. The last column gives the observed result from the same starting pool after one corrected pulse.

| Ordinal | Rank | Rank item | Rank level | HasPerk selector | Interval cs | Restore | Pool |
|---:|---:|---:|---:|---|---:|---:|---|
| 0 | 590 | 223600 | 30 | 590 and no 591 | 1000 | +50 | 100 → 150 |
| 1 | 591 | 223601 | 60 | 591 and no 592 | 1000 | +90 | 100 → 190 |
| 2 | 592 | 223602 | 90 | 592 and no 593 | 900 | +130 | 100 → 230 |
| 3 | 593 | 223603 | 130 | 593 and no 594 | 900 | +190 | 100 → 290 |
| 4 | 594 | 223604 | 170 | 594 and no 595 | 800 | +200 | 100 → 300 |
| 5 | 595 | 223605 | 200 | 595 and no 596 | 800 | +215 | 100 → 315 |
| 6 | 596 | 223606 | 203 | 596 and no 597 | 700 | +240 | 100 → 340 |
| 7 | 597 | 223607 | 209 | 597 and no 598 | 700 | +260 | 100 → 360 |
| 8 | 598 | 223608 | 214 | 598 and no 599 | 700 | +300 | 100 → 400 |
| 9 | 599 | 223609 | 218 | 599 | 500 | +417 | 100 → 517 |

### Potential incoming hostile nanos

The second read-only comparison joined all **10,965** original 053 nano definitions to items.dat by ID. Primary strain (MetaType 75) agreed for each. Of the **912** definitions on the 21 lines, **911** qualify as hostile by NanoSpell's flags or hostile-only Can rule. Flags and Can agreed with the original fields for all 912. Blessing of Blumbo 302844 on line 135 is friendly by this classification and excluded. All 21 labels were verified against the original mapped text database and category 2009 entry hashes.

The possible hostile matches per full line overlap across perks (Spatial Displacement 208, Notum Repulsor 741, Outdoorsman 208, Unstunnable 276, Worm ICE 162). This is an inventory of potential incoming effects. It does not establish acquisition, target legality, area delivery, a successful cast or a live encounter. The tested hostile example is Paralyzing Shout 266223. The ring correction concerns the same 208 root and snare candidates.

| Strain | Original label | All | Hostile | Example hostile definition |
|---:|---|---:|---:|---|
| 6 | DOT - Line A | 57 | 57 | 28640 Wrack and Ruin |
| 7 | DOT - Line B | 20 | 20 | 44146 Sentient Nano Gorger |
| 8 | DOT Nanotechnician Strain A | 15 | 15 | 28595 Blight |
| 9 | DOT Agent Strain A | 87 | 87 | 81930 Delayed Assassin |
| 10 | DOT Nanotechnician Strain B | 12 | 12 | 266281 Izgimmer's Double |
| 13 | AAO Debuffs | 42 | 42 | 83938 Enveloping Darkness |
| 135 | Trader Skill Transfer Target Debuff (Deprive) | 86 | 85 | 85846 Divest Skills (Advanced) |
| 136 | Trader Skill Transfer Target Debuff (Ransack) | 53 | 53 | 85845 Plunder Skills (Advanced) |
| 145 | Snare | 99 | 99 | 82463 Shackles of Obedience |
| 146 | Root | 109 | 109 | 42110 Malaise of Movement |
| 147 | Mezz | 159 | 159 | 25980 Death's Gaze |
| 158 | MatMet Debuff | 2 | 2 | 29289 Dominate: MatMet |
| 160 | MatCrea Debuff | 2 | 2 | 29287 Dominate: MatCrea |
| 162 | MatLoc Debuff | 2 | 2 | 29288 Dominate: SpaceTime |
| 164 | BioMet Debuff | 7 | 7 | 29286 Dominate: BioMet |
| 166 | SenseImp Debuff | 2 | 2 | 29291 Dominate: SenseImp |
| 168 | PsyMod Debuff | 2 | 2 | 29290 Dominate: PsyMod |
| 186 | Initiative Debuffs | 89 | 89 | 99577 Uncontrollable Body Tremors |
| 187 | MetaPhysicist Damage Debuff | 52 | 52 | 99112 Shed Anger |
| 239 | Nano Shutdown Debuff | 7 | 7 | 29306 Nano Shutdown |
| 1003 | Stun | 8 | 8 | 125772 Stunned by Brawl |

<details>
<summary>All 911 candidate nano IDs by primary strain, with inclusive ranges</summary>

* **6** — 28640–28644, 43376, 44144–44145, 44148–44150, 44152–44153, 44158, 44161–44162, 44164–44167, 44170, 44175–44176, 45324, 205596, 209774, 216100, 216199, 216210, 216301, 216439, 216456, 216477, 216510–216513, 216548–216551, 223267, 223273, 223279, 230545, 230554, 230557, 230798, 230801, 230816, 230819, 230894, 246362, 263281, 275829, 280715, 305864
* **7** — 44146–44147, 44151, 44154–44157, 44159–44160, 44163, 44168–44169, 44171–44174, 223269, 223275, 263282, 273318
* **8** — 28595–28596, 28602, 28606, 28622, 28636, 70622, 70628–70629, 254432, 254435, 254437, 254439, 254441, 303325
* **9** — 81930–81942, 204594, 206199, 230495, 230498, 230504, 230507, 230510, 230513, 230516, 230790, 230793, 231029, 239937, 239939, 239941, 239943, 239945, 239949, 239951, 240342, 240344, 240346, 240426, 240428, 240430, 240432, 240434, 240436, 240438, 240442, 240526, 240528, 240530, 240534, 240536, 240538, 240540, 240679, 240681, 240683, 240685, 240687, 240689, 240693, 240695, 240697, 240699, 240944, 240948, 240950, 240956, 241492, 241494, 241496, 241533, 241535, 241537, 241788, 241790, 242016, 242019, 242021, 242023, 242025, 242027, 242083, 242085, 243122, 243254, 243280, 269444, 273298, 305492, 305810
* **10** — 266281–266292
* **13** — 83938–83958, 154701–154705, 204597, 206200, 213396, 230459, 230461, 230463, 246371, 250349, 250351, 250354, 250356, 250358, 269771, 275697, 304051, 305756
* **135** — 85846, 85848, 85850, 85852, 85854, 85856, 85858, 85860, 85862, 85864, 85866, 85868, 85870, 85872, 240210, 240212, 240214, 240216, 240218, 240222, 240234, 240236, 240240, 240242, 240244, 240246, 240248, 240252, 240848, 240854, 240858, 240860, 240862, 240866, 240868, 241392, 241394, 241545, 241547, 241551, 241556, 241561, 241563, 241565, 241925, 267114, 275030, 301422–301437, 301902–301917, 302674, 302864–302865, 303327–303329
* **136** — 85845, 85847, 85849, 85851, 85853, 85855, 85857, 85859, 85861, 85863, 85865, 85867, 85869, 85871, 213013, 216475, 216569, 258617, 267110, 275029, 301405–301420, 301918–301933, 305873
* **145** — 82463, 82466, 82469, 82472, 82474, 82477, 82480, 82482, 82502, 82504, 82507, 82510, 82513, 82515, 82518, 82528, 82531, 82537, 82539, 82542, 82545, 82889–82905, 204357–204361, 207152, 207233–207234, 216001, 216568, 217039, 218742–218743, 218814–218819, 218875–218880, 223133, 223135, 223137, 223139, 223141, 223143, 230637, 230640, 230643, 230646, 230649, 230652, 230655, 230658, 230661, 230664, 239778, 252397, 267894, 268083, 268219, 269580, 269672, 269846, 275834, 301887, 302139, 302253, 303326, 304356, 305272, 305289, 305337–305338, 305721, 305992
* **146** — 42110, 43368, 55980–55993, 56022–56028, 56207–56235, 82137–82148, 149998, 205377–205378, 205592, 206664, 211342, 211344–211345, 211367, 215999, 216567, 224115, 224117, 227325, 230465, 244629–244634, 246364, 250454–250458, 256427, 258618, 259337–259338, 259372–259377, 266803, 270249, 293273, 293881, 305244, 305497, 305731, 305874
* **147** — 25980, 28625, 29199, 29285, 30056, 30060, 30065, 30079, 30093, 100423, 100425, 100427–100443, 144621–144622, 144631, 155577, 163388, 163394, 163396, 168656, 168680–168681, 168898, 200729, 204292, 204568, 204604, 205556, 210373, 210375, 210648, 211377, 213012, 216003, 216104, 216208, 216217, 216294, 216495, 216514, 216533, 216552, 219020, 224131, 224133, 224135, 224137, 224139, 224141, 224143, 224145, 224147, 224149, 224151, 224153, 224391, 225265, 225827, 225846, 225853, 225861, 225868, 226487–226489, 226512, 226535, 226686, 227071, 227074–227075, 227193, 227805, 227808, 230441, 231280, 231282, 231290, 231294, 233380, 233382, 233384, 233390, 233392, 233826, 234417, 241620, 243855, 248861, 250360, 252057, 252329, 252486, 253380, 253382, 253384, 259335–259336, 259362–259367, 260508, 263948–263950, 263954–263959, 266223, 267070–267071, 267416, 267421, 267540, 268430, 269474, 269525, 274227, 279358, 279360, 279367, 288389, 295860–295861, 301899, 302635, 302858, 304598, 304850, 305282, 305308, 305324, 305390–305391, 305433, 305764, 305767
* **158** — 29289, 29324
* **160** — 29287, 29322
* **162** — 29288, 29323
* **164** — 29286, 29321, 234489, 234491, 246381, 246383, 246385
* **166** — 29291, 29326
* **168** — 29290, 29325
* **186** — 99577–99578, 99582–99583, 168897, 168900, 168920, 210397–210400, 216291, 216441, 216482, 216571, 224156–224158, 225854, 230439, 230443, 236506, 236508, 236514, 239972, 239974, 239976, 239978, 239980, 239982, 240352, 240354, 240358, 240360, 240362, 240364, 240366, 240715, 240717, 240719, 240721, 240723, 240725, 240727, 240729, 240967, 240969, 240971, 240975, 240977, 240979, 240981, 240983, 241795, 241797, 241799, 242039, 242041, 242045, 242119, 242121, 242123, 242157, 242159, 243128, 243344, 243487, 273426, 275061, 275824, 276074, 288728, 301843–301845, 301847–301852, 305241–305242, 305278–305279, 305281, 305722, 305747, 305863
* **187** — 99112–99123, 205602, 240001, 240003, 240005, 240007, 240011, 240013, 240015, 240017, 240019, 240021, 240107, 240109, 240111, 240113, 240115, 240119, 240121, 240557, 240559, 240561, 240565, 240567, 240569, 240571, 240575, 241500, 241668, 241672, 241674, 241676, 241678, 241901, 241903, 243050, 243052, 243054, 243056, 243204, 243571
* **239** — 29306, 206307, 206309, 267283, 305321, 305773, 305839
* **1003** — 125772, 211405, 275145, 281252, 301145, 303336, 303531, 304595

</details>

## What the tests establish

* **Controlled evaluation.** TrainedEffectCatalogTests checks every resistance prefix, boundary, key and rebuild, all six conditional rows, overlapping ownership, all ten pulse alternatives, one tick before due, due, repeated deadline, twenty intervals late, new tiers, caps, absent stats and detached playfield. It checks that an ambiguous saved set cannot stack alternatives. The 112-key oracle sums decoded data separately from the production query. The original-resource comparison independently checks those inputs.
* **Production paths.** TrainedResistanceTests and TrainedPulseTests use CharacterActionMessageHandler, PlayerHydrator, trained-set dirty snapshots, actual perk templates, inventory, registration, equipment, immediate and completed nanos, buff removal, the existing tick executor and outbound message objects. Rejected requests for missing predecessor, expansion, profession or level, research, duplicates, dependent ranks or reset lock cannot grant the requested training change. Checks after refused requests include trained membership, available points, held item identity, vitals, NCU and cooldowns. The two-hour lock stays in force after successful single reset. Clearing all ordinary ranks preserves research. These are server-side assertions with in-memory collaborators.
* **Lifecycle.** Untraining cancels the pending restore. Death prevents an attempted award and revival can refill to the cap. Repeated same-player registration in a new playfield and template rebuild preserve the scheduled time. A new actor hydrated from saved ranks waits a full interval. The test supplies the due timestamp to the production method, then uses Player.Tick(0) for publication. This exercises a logical deadline without sleeps or a running network server. No wall-clock drift, database round trip, packet delivery or client display is implied.

## Validation and remaining limits

| Check | Outcome |
|---|---|
| Baseline with production unchanged | 26 failed, 6 passed of 32. These include the wrong totals, all ten missing restores, train to tick, reload, revival and both protected stun paths. An early test invoked the private scheduler before the clock parameter existed. |
| Initial corrected pass | 34/34, including deterministic clock checks. The final selection also exercises a tier change through the message handler, the full cast request and extra rejection checks. |
| Final catalog-selected run | 86 passed, 0 failed, 0 skipped. All 35 new cases, 50 Task 007 modifier, pool, lifecycle, equipment and termination cases and the catalog-dependent Aimed Shot absorption case. |
| Final Task 007 selection plus the 35 new cases | **937 passed, 40 failed, 14 skipped of 991**. The suite is red. Compared with 902/40/14 of 956, all 40 names and parameters, first 310 diagnostic characters and first Zone frame excluding line numbers matched. No new, changed or resolved failure signatures. Results overlap with the catalog-selected run. |
| Runtime architecture | Guard build passed. 43/43 mutation tests. PASS_PROPOSED_CHANGES against the parent, 216 open inherited findings, zero introduced or resolved. Content checks above were separate from the guard. |
| Windows development build | Passed. NewZoneEngineBuild verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs. Existing compiler/analyzer and dependency warnings remain, including NU1902, NU1903 and NU1904. Development only. |
| Governance | Verified the three policy SHA-256s against [the existing receipt](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). The existing test_patch_mode_governance.py line 147 discrepancy remains. The storage paragraph in BUILD_RELEASE_CONTRACT.md lines 202–205 is absent from the local AGENTS.md block. No policy change or repeat of that unrelated failure. |
| Git | Checked the selected file set, parent, staged and unstaged whitespace, staged content, unrelated working changes and connectivity. |

**OBSERVED downstream limits.** Ten inherited failures first reach Playfield.QueueRebase, including PerkRequirementUsesTargetsRunningNanoResolverAndReportsTargetFailure. Nine first reach GetRequiredService and four reach FightModeOf. The other 17 include delayed effects, team, area and nested casts, friendly targeting, inventory, feedback, weapon selection and teleport admission. See the [prior triage](AOR_CONFORMANCE_007.md#boundaries-and-remaining-failures). Team aura recipient failures remain a limit even though existing cast deadlines were preserved. The successful direct hostile and personal pulse paths do not depend on those team delivery cases. No new failing downstream action appeared in the exercised paths.

**UNVERIFIED.** The client evidence and retained observations do not determine the original server's random roll policy, offline phase, reconnect phase or exact late-update behavior. Partial percentages were tested as calculated chances. They were not estimated by sampling live fights. The result covers completed personal ranks. It establishes no additional global research semantics and no alternate-strain roll using stats 546–550. Live acquisition, real persistence and transport, visual indicators and retail timing still need independent observation. No client launch, external connection to game services, push or deployment. XP, SK, faction progression and Task 009 remain untouched.

### Reproduction

Used host preflight with projected C/D growth of 2/8 GiB and the checkout's monitored reservations. Feature operations were bounded at 720 seconds each. Read-only comparisons used the repository's Python 3.13.14 and monitored runner with a 180-second command limit. The initial scratch driver had quoting and indentation errors. A first comparison also joined the 031 ordinal to the archive index. The corrected join uses the definition position specified by 031. Results above use only the successful full comparison. No project safeguard was disabled. Input SHA-256 values in the tested checkout were `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` for items.dat and `10056b66c1f6388cff472d39f170376e7d74874f032a0e16e13694fc80b01874` for Perks.json.

The first selection was used for the initial red and green runs. The catalog root was set in the second child process only. The final selection extends the Task 007 filter verbatim. Substitute the owning checkout for `<root>` and run each CMD command in its own PowerShell child.

```powershell
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~TrainedResistanceTests|FullyQualifiedName~TrainedPulseTests|FullyQualifiedName~TrainedEffectCatalogTests"'
$env:AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT=(Resolve-Path -LiteralPath 'GameData').Path;cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~TrainedResistanceTests|FullyQualifiedName~TrainedPulseTests|FullyQualifiedName~TrainedEffectCatalogTests|FullyQualifiedName~ModifierConformanceTests|FullyQualifiedName~ModifierPoolTests|FullyQualifiedName~ModifierLifecycleOrderTests|FullyQualifiedName~ModifierEquipmentTests|FullyQualifiedName~ModifierTerminationTests|FullyQualifiedName~HighSkillAimedShotAppliesItsExistingCapBeforeAbsorb"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~TrainedResistanceTests|FullyQualifiedName~TrainedPulseTests|FullyQualifiedName~TrainedEffectCatalogTests|FullyQualifiedName~ModifierConformanceTests|FullyQualifiedName~ModifierPoolTests|FullyQualifiedName~ModifierLifecycleOrderTests|FullyQualifiedName~ModifierEquipmentTests|FullyQualifiedName~ModifierTerminationTests|FullyQualifiedName~Absorb|FullyQualifiedName~OverEquip|FullyQualifiedName~TrainingConformance|FullyQualifiedName~SkillTrainingTests|FullyQualifiedName~StatCollectionTests|FullyQualifiedName~PassiveRegenCalculatorTests|FullyQualifiedName~Requirement|FullyQualifiedName~NanoLine|FullyQualifiedName~WorldKillXpPlanTests|FullyQualifiedName~ShopStockTests|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<root>\NewZoneEngineBuild\build.cmd"'
```

The local monitored runner used these guard commands with limits of 180, 180 and 390 seconds.

```text
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <root>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <root> 905f3150b4478dec4bc02c1efb8e79055b1508a1
git diff --cached --check
git diff --check
git diff --check HEAD^ HEAD
git fsck --connectivity-only --no-dangling
git status --short --branch --untracked-files=all
```

### Changed files

* `AORebirth/Server/ZoneEngine_New.Tests/TrainedEffectCatalogTests.cs`
* `AORebirth/Server/ZoneEngine_New.Tests/TrainedPulseTests.cs`
* `AORebirth/Server/ZoneEngine_New.Tests/TrainedResistanceTests.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Entities/Player.cs`
* `AORebirth/Server/ZoneEngine_New/Core/Entities/Character.cs`
* `docs/reports/AOR_CONFORMANCE_008.md`
