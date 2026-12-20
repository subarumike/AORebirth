# AOR-EFFECT-CONFORMANCE-007 — Damage, crowd control and resource changes

## Scope and decision

**PROVEN in local server tests.** Effects that already had a dispatch route could run twice on landing, never repeat, apply the wrong restraint, pay the wrong percentage or consume defenses on a refused attack. This change corrects those behaviors. It also connects previously unconsumed timing and equipment rows to the existing effect owners. The 40 new cases use the actual ZoneEngine code and canonical templates. Some cases invoke the resolved row directly to isolate arithmetic. They do not all represent a player learning, equipping and activating the complete program.

The base is `c4dd22c8e154712a31e3084cae3ff1cc20272993`. The implementation is `31bf0dbb739495c7700e90ae0eb32b87e73e2db0`. Roadmap step 6 follows admission and child-cast ownership. The branch contains Deployment 005 and Effects 001–006. Progression 001 (`55352d35`) is outside its ancestry. No canonical content, economy, reward divisor, progression, database or engine topology changes. The full development manifest remains `95762fac2e003202568ad11c837d6ac094b099b406eaad20e8bb388ad4336f7f`.

**UNVERIFIED** on a live client or production server. This is a local implementation candidate for Deployment 006 validation. No release was prepared or authorized by these checks.

## Original evidence and limits

* **OBSERVED** in the read-only 024 original gameplay effects export (definition index, decoded fields and environment) and the [opcode crosswalk](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv). The four damage forms share signed stat, minimum, maximum and damage-type words. AreaHit adds radius and DrainHit adds a return value. Examples include Consume the Soul 239839 with six 170–250 values, Skulking Life Siphon 293941 with `[27,-11,0,0,200]`, and Siphon Vitality 303331 with `[27,-5,0,91,100]`. The fifth word is interpreted as a return ratio. A cap of 100 would erase distinctions between authored ranks. The repeated list has its own count, interval and recipient. Matching against a separate instant row includes arguments and ordered criteria.
* **OBSERVED** in `AO_GAMEPLAY_MODIFIERS_024.md` and `AO_ACTION_OPERANDS_050.md`. Gamecode +a7bd4/+a7c79 and +44aac/+44c71 use key 73, count bits and reverse the operation on undo. +213ec identifies mask 4 as Root. Stun at +a879c has its own ordered mask operations. +45bdb/+45ab3 handles fear mode 1, +45c34/+45afe pacify mode 2 on NPCs, and +a8741/+45ba5/+45a8b a reversible mode 5 with vehicle handoff. Those branches do not supply the server's path planner or a universal priority rule. The original descriptions of Fearsome Shout, Lesser Hold Victim, Wandering Mind and Poke Eyes respectively describe flight, movement restriction without loss of combat, avoiding combat until attacked, and reduced chance to hit.
* **OBSERVED** in `AO_NANO_RUNTIME_053.md` at +26d0/+2fc7 and the +a5f4b interval reader. A client snapshot attempts actions once per update. The local admission gate rejects 53002. It cannot establish how a server catches up overdue damage. The engine retains existing online NCU Hit cadence, including in-session catch-up before the deadline. Restored schedules skip elapsed attempts. Detached and worn effects do not burst after a late update.
* **OBSERVED** in `AO_ORIGINAL_COMBAT_CALCULATIONS_056.md` and its retained disassembly. +67c74/+67d92 cover timing and initiative, +281fc special line of sight, +9b525 damage presentation for 90–97 and 168. Investigation 024 identifies dedicated nano absorb, reflect, shield and return cells. Existing independent server evidence includes the October 14 reflect/shield ordering observation recorded in `DamageReturn`, and the live negative-AC example recorded in `DamageCalculator`. The retained original investigations already expose the local control and timing branches. No additional client import, active capture or capture dependency was needed.
* **INFERRED server policy.** Existing AORebirth roll curves, percent interpretation, damage ordering, per-channel mitigation, opener matching, finite item lifetime and NPC navigation supply the server behavior. They are measured below. Client code alone cannot establish retail odds, hate amounts, equipment scaling, reflect priority or death attribution. No speculative retail combat formula was substituted.

## Reproduction and observable outcomes

The original runtime failed 14 of the first 18 controlled comparisons. The flight fixture also needed a world geometry service to exercise the corrected path. The baseline brain had no route away from the fear source. Four positive or boundary controls passed before editing. Later isolated comparisons were run before changing the respective weapon rating, NPC equipment and maximum-health paths. The log of the first full healing case contains a test error. It sent Give Life's negative cost directly to the patient. The corrected case executes both original rows with their actual recipients.

| Content and path | Earlier observation | Corrected result |
| --- | --- | --- |
| Consume the Soul 239839, first admitted perk row | A 150 HP loss restored 150. Caster 400 → 550. | 170% restores 255, caster 400 → 655. With only 11 HP left, the victim dies, return is 18, caster 400 → 418. Further drain and healing of the dead fail. |
| Siphon Vitality 303331, resource row | Rejected the zero upper operand. | 5% of 1,000 removes 50, heals 50. |
| Skulking Life Siphon 293941, immediate nano and NCU | Victim remained at 1,000. | Victim 1,000 → 890 → 780, caster 400 → 620 → 840 at 0 and 2 s. Removing the caster before 4 s leaves both unchanged. |
| Convulsive Tremor 225272 and Corrosive Cloud 161689, NPC to player | HP 400 → 284 and 400 → 100 at landing. SpecialHit had no repeat timer. | 400 → 342 → 284 and 400 → 250 → 100 at 0/2 s. No early hit at 1,999 ms or further loss after stripping. |
| Unsealed Blight 225460, conditional paired HP and nano rows | Immediate and repeating copies both eligible at landing under the old list walker. | HP 400 → 306 → 212, nano 500 → 400 → 300 at 0/5 s. The other alternative stays inactive. |
| Mesmeric Gaze 233826 | Player erroneously stunned. | Family 0 rooted only. Family 42 stunned. Both still rooted at 11,999 ms and free at 12 s. |
| Puissant Momentary Daze 224115 | Levels 77 and 133 rooted outside the predicates. | Only 78–132 of the tested boundaries root. A level 133 target still receives the separate speed penalty 500 → 380 → 500 over 17 s. |
| Fearsome Shout 121132 | Excluded families 94 and 98 controlled. Eligible NPC had no flight path. | Excluded actors keep control. Family 42 switches to flight, has a navigation path without a fighting target and recovers on strip or at 20 s. |
| Poke Eyes 83944 and Customized IMI Desert Reet 1000 156771 | A visible −20 AMS contribution left a high-armor minimum hit at 130. | At skill 400 the same hit is 126, returning to 130 after 10 s. |
| Bite of the Queen Blade 202270 | A nonattackable target lost 60 chemical absorb while losing zero HP. | Retains all 60 and all 1,000 HP. In the PvP fixture an unflagged target retains 10 absorb. After PvP Enabled the same hit spends 10 and takes 90. |
| Health and Nano Spindle 291040 | Stopped at 410 HP after a 400 start. | HP 400 → 410 → 420 and nano 500 → 510 → 520. Exactly two attempts, two seconds apart. Zoning before the second suppresses it. |
| Jeuru's Oscillating Ligature 206064 | Worn health stayed at 400. | 400 → 420 → 440 on successive ten-second deadlines. No third grant after removal. |
| Boss Modifier Item (Massive Health Booster) 164283 | Health and maximum stayed at 1,000 on equip. | Both 1,145 after equipment and two more rebases. |
| Instant Rejuvination 290411 | Ten termination executions increased base maximum from 1,000 to 1,401 in one run. | Remains 1,000. No roll against an undefined maximum-of-maximum. Intended retail benefit remains unresolved. |


## Execution and ownership

### Direct combat, area damage and survival

* **PROVEN** in [CombatEffectConformanceTests](../../AORebirth/Server/ZoneEngine_New.Tests/CombatEffectConformanceTests.cs). The fixtures use the catalog, a registered playfield and actual player, NPC, pet, buff, weapon, messaging and AI paths with controlled stats, session sinks and stub inventory persistence. `ItemTemplate` binds a row to the admitted actor, `ItemUseFunctions` resolves the effect, and `Character` owns the resulting pools and death. The area and drain handlers reject a missing or foreign caster. Ineligible hostile HP hits now stop before breaking control, reflecting or spending a shield. An evading target reports zero. The combat callback now measures HP actually removed after the authoritative damage call, including a lethal clamp. The existing attacker, pet-owner credit and normal death service remain in place. No change to XP, SK or faction.
* In the NPC-to-player chemical hit, 100 × 150% + 10 = 160. Reflect at 25% removes 40, with 15 returned. The 30 layer takes its share before the remaining 90 comes off HP. Patient 400 → 310, caster 1,000 → 985. Give Life (28886) charges the caster 100 (985 → 885). The positive 100 scales first by 125% on the caster and then by 120% on the patient, producing 150 and HP 310 → 460. A bystander remains at 400. The outbound `HealthDamageMessage` observations include source, recipient, new HP, signed change and channel (93 for −90 and 0 for +150). The health dirty bit is cleared to avoid another damage line. Nano uses the ordinary stat update path. This checks message objects before transport.
* Frisky Wen-Wen 129650 with a 3 m center hit two local NPCs for 40–141 each. The NPC at 4 m, the other instance's counterpart, the user and a friendly player were untouched. Per-recipient eligibility, line of sight and rolls use existing services. The Penumbra environmental Hit 231237 removes 900 NanoAC absorb and 600 HP from a 1,000 HP actor and leaves 500 cold absorb intact. Channel 168 was missing from the absorb, reflect and damage-shield lookups. Ordinary nano effects still do not trigger a weapon damage shield.
* `DamageCalculator` used a nonnegative skill accessor for signed AMS, DMS and AggDef. The effective rating now includes the penalty before flooring. Existing weapon skill weighting and AMS cap, post-1,000 curve, AC/10 on the maximum, minimum floor, damage bonus, crit bonus on the armored maximum, crit resistance and Burst exclusion remain. Hostile effect ranges and weapons use the same inclusive integer sampler, even with reversed endpoints or a high of Int32.MaxValue. Only the applicable attacks check hit chance. The zero-chance endpoint now refuses even a zero sample.
* `DrainHit` formerly took only sorted strictly negative ranges and clamped the last operand at 100. The corrected return uses whole points of actual loss × ratio / 100, truncated and capped by available space. A zero upper value uses the target maximum, with at least one point for a nonzero pool. A zero HP damage channel consults the active weapon or override as for Hit. No invented fallback type for the unarmed case. Percentage damage excludes flat Add Damage. Return ignores heal modifiers, including the case with +100 efficiency and +80 reactivity. Primitive Dissipation 210383 that requests 50 from 9 leaves 0 and credits 6 (500 → 506). A second attempt adds zero. Signed percentage and scaling intermediates use wide arithmetic.

### Scheduled and conditional execution

* A timed Hit matching a separate immediate row used to pay on landing as well. `Buff` now recognizes the distinct opener by function, target, ordered operands and criteria. Only its repeating copy waits for the interval. Other rows retain independent eligibility. SpecialHit and DrainHit now enter the NCU timer. A repeating row without a separate opener still spends one attempt on landing. The NCU deadline takes precedence over the remaining count. Ticks omit the direct-only bonuses. `NanoRuntime` checks the current NCU entry and resolves the source in its instance. An absent external attacker no longer becomes a self-hit. Missing ownership consumes the attempt without substituting the victim.
* The second Corrosive Cloud at 1 s replaced the previous entry. An NPC had 850 after landing, 700 through the old 2 s deadline, then 550 at 3 s with one NCU entry. Restoring a running cloud with seven seconds left applied one due pulse (400 → 250), skipped the next after caster removal, and expired normally. This exercises restore from saved expiry, without an offline burst. Escrow 266914 has **separate** victim and caster rows. At landing, +5 s and +10 s, victim nano went 1,000 → 867 → 734 → 601 and caster nano 500 → 600 → 600 → 700. The victim-local depletion continued during caster absence. Re-registering the same actor without its fighting selection restored the return on the next attempt only. The other player stayed at 500.
* `ItemTemplate.ExecuteSpells` now keeps remaining unconditional finite item pulses on the admitted target via the existing detached timer. The source must still be the same registered actor, alive in the same playfield at the pulse. Recipient entry into another playfield drops that schedule. Death clears detached work. Wearer health regeneration shares the trained-perk clock, keyed by actual item and row. Rebases preserve due times and removal prevents another grant. `WearCastNano` runs fixed unconditional NPC Health and MaxHealth rows at equipment installation. Rebase does not replay them. Unresolved maximum percentages are refused rather than writing a random additive base stat.
* Previously raw control rows could supply markers even if their criteria failed. `Buff.BindModifiers` admits them against holder and source before `OnBuffsChanged`. The current entries determine the root, stun, combat restriction and fear source immediately and on rebase. Existing stun handling interrupts casting, blocks nano admission, pauses weapon bars and holds movement. The real `AttackMessageHandler` now sends `StartingAttackFailed` under Neural Stunner 28625. After strip, Lesser Hold Victim 56216 roots the same player but permits fighting. PvP Disable 214936 masks the matching active grant from 202732 for 500 ms, then releases it. A movement restriction cannot clear an unrelated grant.
* `NpcBrain` uses its current navigation segment away from a live caster, respecting anchoring, roots, casting, pacification and evade. Missing source or coincident horizontal positions provide no travel direction. Flight prevents pursuit and stops on removal. The geometry test checks a planned route and absence of a fighting target. It does not measure a retail flee distance. Wandering Mind 100429 suppressed acquisition. A pet's 100-damage hit broke calm, left 900 HP and created threat against the pet. For 56216 the actual break path held on roll 35/42/9 and broke at 34/41/8 respectively for attack, spell attack and debuff.

### Mezz and other open cases

**OBSERVED** in an additional read-only trace of the original 18.8.62_EP1 Gamecode image. SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726` matches the 050 Ghidra receipt, including the 38-byte +a706a span. For Mezz 53153, the matrix's first call is a constructor. The dispatch at +a68cc also invokes +a4d54. It casts to SimpleChar, uses +1d4, skips +44 equal to 1, looks up ordinary slots 0–15 at +685bb and reaches +a4d02 via +6b5ec. The latter checks bit 4 at timer +10. Only for a held timer does it derive a remaining attack time from rand × 0.5 × attack / 32767, clear hold and set attack. The timer layout, fight predicate, constants and import agree with `AO_COMBAT_TIMING_025.md` and `AO_COMBAT_DISPATCH_025.md`.

**UNVERIFIED on the server.** The client can hold an expired attack awaiting the response. `CharacterWeapon.Tick` resolves a valid swing synchronously and enters recharge. A full bar waiting for range or line of sight is still pre-swing. There is no matching post-swing held result to release. Extending this to every attacking or recharging weapon would introduce a new combat rule. Ten of the thirteen Mezz entries also have a separate Pacify route. Astringent 266807, Muscular Malaise 266812 and Anatomic Blight 266814 do not acquire a new calm. Their separate initiative penalties remain. No claim that a blind should erase the selected target.

* **PolymorphAttack 53193.** 050 at +a90a6 → +d775a shows two local stores for keys 44 and 7 and visual 12270. No evidence binds the pair to a server weapon substitution, dose or attack result. **KnockBack 53230** falls through the client's default dispatch. Distance, impulse, clipping and authoritative destination remain unknown. No impulse or teleport was added.
* **MindControl 53232** keeps the existing reversible AI-control marker. The client vehicle handoff does not establish server possession, forced PvP steering or an attack target. NPC fear direction uses the newest remaining admitted fear source. Server movement conflicts, fear distance, blind presentation and client-side camera effects need live verification. No movement I/O or global scans were added.
* **Small Campfire 96072** is the only positive AreaHit. A timed 12 m world source lacks an established anchor, faction/recipient rule and lifetime owner. Routing its twelve attempts through an arbitrary character would invent an aura. Ten event-15 rows on Central Controller and Bio-technology Central Controller still lack admission. An item row alone does not prove a persistent owner. The 62 item fighting masks do not acquire a new permanent buff on use. Worn restrictions keep their existing owner.

## Probability measurements

**OBSERVED** on the production arithmetic with `Random(7107)`, 100,000 trials **per mechanism** in the same sequence. The expanded and matched runs returned identical counts. Injected draws are for deterministic testing. Ordinary play uses the engine's RNG.

| Check | Result out of 100,000 |
| --- | ---: |
| Reversed signed range −40 through −141 | −141 hit 979 times, −40 hit 999, zero outside |
| Desert Reet attack 100 vs defense 120 − 20, AggDef −100 | 50,465 hits |
| Forced-hit crit roll at 25 | 24,975 crits |
| Forced-hit Burst, same crit input | 0 crits, endpoints 81 and 178 seen 992 and 990 times |
| Poke Eyes land check | 70,603 landed |
| Shared integer percent comparison with 42 | 41,906 successes |
| Stealth multiplier table at skill 1,000, ×2 to ×11 in order | 56,193 / 18,275 / 9,148 / 5,526 / 3,916 / 2,711 / 1,589 / 1,276 / 1,259 / 107 |

These are sampled production decisions with controlled actors. The tests separately enforce the break thresholds against a real buff. The earlier child-cast, proc and strain resistance gate remains in force. No new retail probability is inferred.

## Census reconciliation

[Full occurrence ledger](../Audits/EffectConformance/EFFECT_COMBAT_SCOPE.csv) · [Opcode matrix](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv) · [Content](../Audits/EffectConformance/AFFECTED_CONTENT.csv)

The ledger retains native ordinal, typed owner, child, action, event, both recipient values, signed operands, canonical positional words, original criteria, count, interval, role and route status. It covers 8,189 instructions across 1,615 items and 3,395 nanos, plus 15 Cash −50 rows on nine environment resources (100, 556, 630, 635, 656, 695, 760, 790, 4894). No recipient mismatches. The 350 RestrictAction masks project only the mask into positional arguments. The separate key 25 is zero on 332 and −1 on 18, with no positive delay to schedule. All other template positional words agree after signed conversion. The 15 environmental rows have no template DAT argument vector. Non-vital 53002 uses, including the 15 environmental charges, are inventoried without changing their reward or economy semantics.

| Opcode | Rows | Distinct owners | Execution or limit |
| --- | ---: | ---: | --- |
| 53002 Hit | 6,282 | 3,672 | Item, NCU, equipment and stat paths. Includes 1,846 other-stat rows. |
| 53068 RestrictAction | 350 | 344 | Character and CombatRules, 16 conditional |
| 53073 AreaHit | 74 | 72 | Hostile area resolution, one open campfire |
| 53118 Pacify | 130 | 69 | Active NCU and hate suppression, repeated markers do not stack hate changes |
| 53121 Fear | 39 | 39 | Control and NPC navigation, 11 conditional |
| 53122 Stun | 211 | 211 | Cast, movement and weapon gates, 9 conditional |
| 53153 Mezz | 13 | 13 | Server authority open |
| 53185 DrainHit | 253 | 150 | Source-owned HP and nano transfer |
| 53193 PolymorphAttack | 46 | 46 | Unsupported |
| 53196 SpecialHit | 757 | 477 | Health resolution and newly admitted periodic rows |
| 53230 KnockBack | 42 | 31 | Unsupported |
| 53232 MindControl | 7 | 7 | Reversible marker only |

Within these 8,204 occurrences, the inherited route labels remain 7,308 implemented with unverified semantics, 785 partial, 88 unsupported, 13 unresolved server actions and 10 silently ignored. The 98 unsupported or ignored rows here occupy 87 unique templates. The tests establish specific semantic improvements, without promoting whole opcodes.

**Content exposed to the changed logic.** The union of the following overlapping shapes is 570 rows on 393 templates. It is a static review set. Conditions, real equipment assignments and target state still determine whether any specific cast changes.

* 218 paired recurring entries on 186 templates (205 Hit, 13 SpecialHit). Fourteen new timed admissions on nine nanos consist of the 13 SpecialHit rows on Convulsive Tremor 225272–225274, Unsealed Blight, Bane, Unsealed Pestilence and Unsealed Contagion 225460–225464, plus the DrainHit on 293941.
* 19 finite Hit rows on 14 items, including Enigma, Touch of Sai Fung, Torus of Nano Energy and the first-aid and spindle families. Three indefinite worn pulses on Jeuru's Oscillating Ligature and two Manta Sportline templates.
* 199 fixed wearer rows on 100 definitions. Ninety-nine pairs and one current-only row on Enigma Grove Sage Armor 293115, bounded by the existing maximum. This is eligibility by shape. No claim that every NPC equips them. The NPC catalog lists 164283–164291 among the equipment choices for 152 level bands across 66 nodes. Alternative equipment choices must not be summed. One ambiguous termination maximum was protected.
* 36 conditional control rows on 30 nanos, 39 Fear entries, one inverse PvP mask, 33 drain returns above 100% on 16 templates, two relative drains, 23 zero-channel HP drains and nine type-168 rows on five templates.
* Counted separately, 145 negative AMS/DMS modifier rows on 116 nanos (98 AMS, 47 DMS) feed rating resolution outside the twelve-opcode ledger. Eligibility and arithmetic at runtime can affect additional items. Counts across categories must not be added.

| Global metric | Effect 006 | Effect 007 |
| --- | ---: | ---: |
| Active opcodes | 134 | 134 |
| Direct dispatch handlers | 53 | 53 |
| Candidate-complete programs of 125,004 | 100,058 | 100,058 |
| Unsupported instructions | 874 | 874 |
| Silently ignored instructions | 1,668 | 1,668 |
| Combined route gaps | 2,542 | 2,542 |
| Programs with these gaps | 1,174 | 1,174 |
| Affected templates | 897 | 897 |
| Affected environment resources | 60 | 60 |

The native total is 425,868 template rows. Canonical content keeps the five intentional lock removals, giving 425,863 plus 3,967 environment instructions. No new direct handlers or whole-program promotions. All 13 generated outputs (12 CSV files and summary) matched byte-for-byte across two runs. Only server reference locations changed on 74 existing matrix rows. The new scope CSV has SHA-256 `dd661e4db4c57371b5b8c0373b19884a20b9b16e87fe685cbcebb253c70a0ab1`.

## Validation record

All checks used the integration worktree. The host space preflight and monitored storage reservations applied. A concurrent owner's exit raced one admission check, and another attempt had insufficient free reservation capacity. Work resumed serially once capacity was available. No budget change, private deployment operation or engine restart was required.

| Check and time limit | Measured result |
| --- | --- |
| `Tools/windows_release_contract.py run-feature-validation -- dotnet test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --environment DOTNET_TieredCompilation=0 --filter <selection>` | Canonical GameData, focused limit 540 s. 4 of 18 initially passed. All 40 final CombatEffectConformance cases passed. |
| Supplemental attack info, boss health, combat rules, synchronization, Hit/HealthDamage, nano target/defense, monster equipment, max HP publication, weapon special, stealth, pet, navigation and mission NPC coverage | On clean Effect 006, 75 passed and 15 failed. With the 40 new tests, 115 passed and 15 failed. Failure identities and normalized messages identical. Includes three attack info, two health synchronization, three mission NPC, four navigation and three monster weapon publication failures. Separate selection with overlap, excluded from matched totals. |
| Matched Effect 006 selection plus CombatEffectConformanceTests, 1,500 s | **1,415 passed, 28 failed, 11 skipped** in one 1,454-case run (11.61 minutes reported by the runner). All 28 inherited failure identities and normalized messages matched, skip names unchanged. No new failures. |
| `Tools/tests/effect_conformance_census.py --evidence-root <read-only-original-root> --output <scratch>` and `Tools/tests/test_effect_conformance_census.py` | Two generations within 240 s each, identical file digests. 8/8 census tests within 90 s. |
| `Tools/canonical_gamedata.py verify` and runtime catalogs | 480 meshes, 9,725,113,168 bytes within 540 s. 19 contract and 7 admission/source checks passed. Repository data checked, 12 required paths, no dependency or catalog delta. |
| `Tools/validate_local.py --base c4dd22c8e154712a31e3084cae3ff1cc20272993 --receipt <local-receipt>`, 780 s | Passed on the implementation commit with 45/45 mutation checks, 206 inherited findings, zero new, both policy checks and 15/15 focused Windows fixtures. |
| `run-feature-validation -- cmd.exe /d /c <owning-worktree>/NewZoneEngineBuild/build.cmd`, 1,000 s | Passed Chat, Login, World and ZoneEngine_New. Matched and build receipts bind the implementation SHA and manifest above. Used 24 verified pinned package directories with reservation-scoped hard links, removed on exit. Existing compiler and NuGet advisory warnings remain. No new warning codes compared with Effect 006. |
| Git | Source diff whitespace and `git fsck --connectivity-only --no-dangling` within 150 s. No GameData changes. |

The matched baseline is the reconciled 1,375/28/11 from [Effect 006](AOR_EFFECT_CONFORMANCE_006.md). Its original log had an extra untyped fixture failure subsequently corrected and rerun. Known gaps include old uninitialized periodic/termination worlds, delayed one-shot and launcher assertions, hostile pet permissions, selected-item admission and monster equipment. Baseline comparison measures regressions. Inherited failures still require separate resolution. Passing controls include authored nano defense, Unstunnable before and after reset, encounter cast interruption, death clearing NCU, child proc and strain checks, post-shield monster hits, Aimed Shot and Burst. Live reconnect, official client UI, complete kill shares for simultaneous attackers, every encounter's placement and retail-server probability equivalence remain unverified.

## Release boundary

**Effects 001–007 are ready for local release review and Deployment 006 validation.** The combined branch retains Deployment 005. Inherited test failures and the unverified mechanics above remain visible. The feature receipts carry no deployable build or player acceptance. The next documented milestone is [step 7](../Audits/EffectConformance/IMPLEMENTATION_ROADMAP.md), Effect 008. It covers exact spawn, inventory and death-event bindings for 53063, 53064, 53100, 53167, 53181, 53192, 53220 and 53130, including isolated corpses, delayed spawns and exactly-once inventory exchange. That work has not started here.
