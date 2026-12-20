# Effect Conformance 006 – Child casts, stacking and passive resistance

## Scope and decision

Started at `1a69526d1b5ad51fd93438338720e4ffe9d078fd` in the Effect Conformance integration worktree. This is roadmap step 5. The history includes Deployment 005 (`070a9e03`) and excludes Progression 001 (`55352d35`). No release actions or client control.

**PROVEN on the server** by the production tests below. Equipment can now defend its wearer, previously disconnected style slots apply actual damage, healing and hate, and recurring pet grants refresh. Rejected immediate buffs no longer report a landed cast. **UNVERIFIED** on the official client and on the original server. No opcode was promoted to full retail parity.

## Original evidence and limits

* **OBSERVED** in the original 18.8.62_EP1 Gamecode analysis. Investigation 024, `AO_GAMEPLAY_TRIGGERS_024.md`, G+229d2, +22a2c and +22a6e separate proc nano key 10 from chance key 39 and offensive from defensive registration. G+21ec4 through +21f74 distinguish child key 88 and area radius key 11. 53051 instead uses key 39 for the child. The three Sheffy's Micro Coil templates 267591/267592/267594 have a child word of 100, absent as a nano, and first words 267590/267590/267358. Swapping operands based on magnitude invents a registration.
* **OBSERVED** in 050 `AO_ACTION_READERS_050.md`, `AO_ACTION_OPERANDS_050.md` and the dispatch records reproduced in the opcode matrix. The 53089 first call immediately returns. The two proc registrations, 53228, 53236, 53240 and 53242 reach the ordinary default at +a6ca0. 053 `AO_NANO_ACTIONS_053.md` identifies the 53162 category-2009 text lookup from key 152 at +21fbb/+21fd2 and the percentage at +21fde. +cba11 handles interpolation. +a97c7 forwards to a return at +12d7f2. These client branches do not specify a retail server RNG, threat formula, alternate cast or immunity priority.
* **OBSERVED** in 053 `AO_NANO_RUNTIME_053.md`, +26d0/+2fc7 and the 024 selector analysis. Actor binding precedes dispatch. The retained list attempts a row once per update. ApplyOn 14 resolves the actor's fighting link. A delayed cast is different from an immediate sibling. Bugfix 004 documents the +51c98, +4f542 and +5060e notification and lock contract. No new packets or client capture dependencies.
* **OBSERVED** in 024 decoded resource descriptions and effect words, compared to the canonical reader. Sanctifier and Reaper describe extra damage on successful attacks. Fearbringer specifies melee taunt and Toxic Shock specifies ranged hits. Aesir explicitly improves the defender, the Special Edition Ofab helmets inject bonuses, and Hit Harder improves the monster. The resource words agree with the results below. The existing read-only Ghidra exports cover the relevant entry points. No new client import or live capture was used.
* **INFERRED server policy**. Keep the current integer roll conventions, charge and stacking rules where original server code is absent. Retain source order, effective proc stats and the existing alias suppression between named registrations and stat slots. Interpret the two observed style masks using existing weapon flags. Apply a positive, exclusively wearer-directed stat-slot health hit to the holder. No second damage component was invented for Disharmony. Retain authored hostility and cancellation flags. Holder overrides apply to explicit validated registrations only.

## Production changes and observations

The first controlled feature run against the unchanged runtime recorded **11 failures and one pass** in 12 cases. The same 12 then passed. The level-201 positive control already selected all three registrations. The extended tests use real catalog definitions with in-memory inventory, playfield and recording sessions, controlled clocks and forced roll boundaries. They exercise server code without a connected client. Numbers below are test state, not estimates of live DPS.

| Path and content | Baseline | Observed after |
| --- | --- | --- |
| Sanctifier 210484 → 210478, 13% | NPC remained at 1,000 HP | Melee and physical styles 1,000 → 957. Wrong style draws zero times. Removing the source stops it. |
| Toxic Shock 226911 → 226904, 50% | 1,000 HP | Ranged 1,000 → 965. The first excluded roll preserves health. |
| Reaper 210500 → 210496, 15% | 1,000 HP, no return | Target 1,000 → 900 and holder +42 HP. |
| Fearbringer 226270 → 226059 | No hate | 687 threat on the attacker, zero for the other player. |
| Disharmony rank 300, item 211783 → 233816 | The ranged drain filter excluded this style | After hydration 400 → 425 on the holder, target stays at 500. Removing the rank clears the slot. |
| Aesir Absorption 263361 → 263362 and Special Edition Ofab helmets → 267355/267359/267360 | A hostile flag routed defensive bonuses to the opponent | The holder owns the child through expiry and the attacker has none. GameData binds 1 Aesir, 18 helmets and Ruin Guardian Wear Item 268270 → Hit Harder 268272. Existing Ferocious Hits binding retained. |
| Ruin Guardian Wear Item 268270 | Three rolls regardless of level | 1/2/3 rolls at 199/200/201. Lethargic Touch, Hit Harder (>199) and Cramped Muscles (>200) keep their individual conditions. |
| Sympathetic Reactive Cocoon 154550 → 154535 | Two opening announcements on the owner and no recurring pet schedule | One opening announcement. Pet child expires at +22 s, refresh at +20 extends to +42. After strip the child expires independently. A restore 46 s into the parent preserves the +60 pulse. No +40 replay or burst at +126. |
| Teachings of Material Metamorphose 151767 and Composite Teachings 220331 | Correct stronger buff survived but weaker grant published success | Orders 6/10 share 157 through the composite's extra lines. Single → composite → refresh stays at +25 once. Refresh resets four hours. Rejected weaker and insufficient-NCU attempts leave the active entry and emit no landed pair. Death returns the stat to baseline. |
| Control Tower – Clan 202920, controlled friendly field | 0% for strain 147 | 50% while eligible, 0% on organization departure. The six authored lines are 136, 135, 239, 147, 146, 145. This needs a bound live field source. |
| Missing child on Partial Invisibility 153958 → 153959 and invalid use programs | ItemBuilder preserves the requested ID even for an unknown placeholder. This could announce a fictitious nano. | Typed child check rejects unknown and ordinary item templates. Sheffy's Micro Coil 267591, Boss Instancelock Wearitem 275628 and Golden Trophy 285443 reject use without item, charge, nano, lock or NCU changes. |

### Ownership and lifecycle

1. The connected weapon path in `Character` runs the weapon's OnHit list and then `ProcRules`. The special-attack path keeps its existing per-result hook. Miss and evade checks precede registration, the offensive side runs before the defensive side, and death stops subsequent rolls. A suppressed weapon does not fire. Conditions use the holder with an explicit opponent for target predicates. NPC equipment participates, including non-weapon wear sources. Both effective stat slots now use style, chance and typed child together. Styles 3 and 4 indicate melee/physical and ranged. Normal weapon assignments and registration aliases retain the previous one-roll behavior.
2. `ItemTemplate` checks unconditional mandatory references using the production catalog before use. Optional and conditional rows retain their execution-time gates. `NanoCastFunctions` shares its bounded synchronous branch across ordinary and chance launches. Re-entry on the same source, bound recipient and program is refused. Unwinding allows deliberate siblings and future periodic casts. A sole immediate 53051 self-loop such as Restrain Enthusiasm 266302 cannot recurse or pretend to perform its advertised removal. Its intended removal logic is unresolved. Missing programs are never reinterpreted as empty nanos. A valid duration-only marker remains eligible.
3. `NanoRuntime` evaluates hostile legality, evasion and specific strain resistance. Existing manual Nano Resist and non-centre hostile area contests remain separate. Weapon procs do not acquire a speculative extra general NR roll. The target must admit a buff before a success announcement or a friendly PvP flag. Manual casting retains its own payment, interruption and recharge protocol. No synthetic pending cast or extra child charge is introduced. Team spread remains in the local immediate group, a pet must still belong to the caster, and an absent external buff source cannot turn a periodic or termination child into a self-cast. Cross-instance test pairs made no rolls and took no damage.
4. Explicit opener/recurring pairs compare function, target, arguments and requirements. Other siblings remain independent. The scheduler carries the effect clock through nested execution and trained pulses, keeps phase after hydration and drops elapsed launch opportunities. Replacing, stripping or losing the active owner invalidates later work. The independent child expires normally. Existing live NCU rules still compare primary and additional lines, exclude configured lines and credit the NCU freed by replaced entries.
5. Strain protection continues to sum qualified wear, trained, active buff and now held field contributions, clamped to 0–100 for one line roll. 53236 removes matching primary strains. There is no new secondary-line immunity rule. Unstunnable, ordinary shields and spendable blockers retain separate paths. The explicit hostile-flag exceptions in `GameData/ItemBehavior.json` are checked against the parent event, unique registration, child identity and positive user/wearer-only payload at load.

### Seeded production measurements

Each row uses 100,000 eligible evaluations. The test hook controls the random sample. The production path makes the decision. Health deltas, applied buffs, the passive roll or the contest result are counted independently of the sample count.

| Mechanism and seed | Authored or controlled chance | Samples | Results |
| --- | ---: | ---: | ---: |
| Fear-forged Blade 151903 OnHit → 149782, 53089 | 5% | 100,000 | 5,075 × 12 damage, 5.075% |
| Sanctifier weapon slot, 53110 | 13% | 100,000 | 13,153 × 43 damage, 13.153% |
| Aesir defensive registration, 53224 | 10% | 100,000 | 9,964 holder buffs, 9.964% |
| Tower-derived line 147, 53162 | 50% | 100,000 | 50,013 resisted, 50.013% |
| General Nano Resist contest, seed 53087, controlled equal ratings | 1/√2 | 100,000 | 70,780 landed, 70.780% |

The two outgoing damage paths together produced 18,228 matching cast messages. The registration and slot path compares one integer in 0–99 against the percent. The 53089 path uses shared 1–100 criteria with an inclusive upper boundary and bypasses random choice for guaranteed entries. A zero percentage cannot win. A zero attack ratio now loses even when the floating sample is exactly zero. No-defense template 266223 consumes no general contest sample. Stun-specific passive immunity is still evaluated separately. The seeded samples are controlled server events, not a measurement of weapon attack frequency, private raid performance or client rendering.

## Coverage reconciliation

Two fresh runs of `Tools/tests/effect_conformance_census.py --evidence-root <read-only evidence> --output <scratch>` agreed on every output hash. [Child scope](../Audits/EffectConformance/EFFECT_CHILD_SCOPE.csv) records every occurrence, event, source identity, canonical receiver, timing, original and projected words, conditions, candidate identity, resolution, explicit chance and independent route class. SHA-256 `3822bd189a7c83ca20236bdee41377a20ad2b9e2b0d54190f8c1f29eecee2972`. [Opcode matrix](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv) reflects changed implementation sites. The other inventories including [affected content](../Audits/EffectConformance/AFFECTED_CONTENT.csv) reproduced unchanged.

The paired scan checks 120,842 items and 10,965 nanos (131,807 total), 425,863 canonical template rows after five prior intentional lock removals, 23 state rows and 3,944 placement rows. The reference resolver uses every verified template, including entries without instructions. Never use the effect-bearing owner index as a proxy for the full catalog.

| Opcode | Function | Rows | Template owners | Nano matches | Missing or wrong type |
| --- | --- | ---: | ---: | ---: | ---: |
| 53051 | Direct child | 9,629 | 4,305 | 8,001 | 1,627 absent, 1 ordinary item |
| 53066 | Team | 682 | 379 | 679 | 3 |
| 53087 | Area | 759 | 628 | 759 | 0 |
| 53089 | Chance | 7,421 | 6,565 | 7,197 | 224 |
| 53162 | Strain resistance | 12,065 | 2,137 | — | — |
| 53224 | Defensive registration | 98 | 96 | 95 | 3 |
| 53227 | Offensive registration | 263 | 258 | 263 | 0 |
| 53228 | Playfield | 108 | 98 | 108 | 0 |
| 53236 | Strain removal | 450 | 95 | — | — |
| 53240 | Owned pets | 93 | 47 | 93 | 0 |
| 53242 | Alternate cast, unresolved | 67 | 36 | 67 candidate references | 0 |
| 53206 | Related optional child | 337 | 68 | 3 | 334 |
| 53110 | Related proc slots | 165 | 49 | 58 references | 0 |

* The eleven roadmap opcodes comprise **31,635 rows in 14,047 templates plus 12 environmental resources**. 53051 includes 113 placement instructions. With the optional/slot dependencies there are **32,137 rows, 14,098 templates and 12 resources**. This is reviewed scope. It does not assert that every template has changed behavior. 53212/53215/53216 have no occurrences. The 165 slot operands are 49 styles, 58 chances and 58 child assignments. Of 19,515 candidate references, 17,323 identify 6,949 nanos. The 2,191 absent references name 1,786 IDs. Generic Test Item for Nanos 284160 references an ordinary item 279490. Invalid references touch 679 owners. No replacement IDs were guessed.
* A strongly connected component pass on resolved nano→nano candidate edges finds 490 owners with self-edges and 107 multi-node components covering 474 nodes. This over-approximates runtime cycles by including expiration, registration and timer edges. Restricting to recognized immediate OnUse launches gives one self-edge (266302) and zero multi-node cycles. The two-sibling synthetic guaranteed chance cycle demonstrates bounded recursion without suppressing legitimate repeats.
* There are **248 matching immediate/recurring pairs on 163 templates** (148 team, 47 area, 34 pet and 19 direct). All 34 recurring pet rows previously lacked scheduler classification. The affected families include Empowered Harmonic Cocoon, Motivational Speech and Sympathetic Reactive Cocoon. The 53089 population contains 5,240 guaranteed, 2,179 partial and two zero-percent entries. Seventeen proc registrations carry conditions. Ten Disharmony ranks and 28 slot-equipped nano sources are distinct from the ten current Accumulator ranks and an additional older Accumulator template. Slot presence alone does not establish an active rank.
* Across the extended scope 19,556 rows are implemented with unverified semantics, 12,241 partial, 273 ignored and 67 unresolved. 240 friendly-field strain rows on 40 tower templates have a controlled consumer but still lack verified tower deployment. The 31 direct and two area ignored rows remain uncredited. All 67 alternate-cast rows resolve a candidate word, including Teleport A and ARK Event Protection. The client default branch and the 043 PvP data around those rows do not establish execution. No fabricated 53242 dispatch, selection or cooldown was added.

| Route metric | Effect 005 | Effect 006 |
| --- | ---: | ---: |
| Used opcodes | 134 | 134 |
| Direct item dispatch | 53 | 53 |
| Candidate-complete programs | 100,058 | 100,058 |
| Unsupported | 874 | 874 |
| Silently ignored | 1,668 | 1,668 |
| Combined gaps | 2,542 | 2,542 |
| Programs with absent routes | 1,174 | 1,174 |
| Templates / environmental resources with absent routes | 897 / 60 | 897 / 60 |

Zero newly credited generic routes or candidate-complete programs. Semantic repairs and restored recipients inside existing handlers are reported above. No end-to-end program count can be inferred from these route counts.

## Validation record

Implementation `2d9324567a173d5beb7771b63f1695d43b8c307a` against `1a69526d1b5ad51fd93438338720e4ffe9d078fd`. The only subsequent changes are an explicit child type and additional negative assertions in an Effect 002 fixture, and this report. The only GameData change appends 20 validated holder bindings. Removing those additions reproduces the prior parsed JSON exactly. The selected complete development GameData manifest was `95762fac2e003202568ad11c837d6ac094b099b406eaad20e8bb388ad4336f7f`.

| Check | Observed result |
| --- | --- |
| Monitored `Tools/windows_release_contract.py run-feature-validation -- dotnet test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 --filter <selection>` | Focused 540 s budget. Baseline 1/12, corrected 12/12. Expanded selection of child, HitProc, Accumulator, trained resistance, ownership, notifications, maps, buff, shield and casting tests 207 passed and four inherited failures out of 211. |
| Matched Effect 005 selection plus ChildCastConformanceTests | 1,500 s budget. Initial 1,414 cases in 11.766 min, **1,374 passed, 29 failed, 11 skipped**. Compared by identity and normalized message, all 28 prior failures matched, no prior failures retired and skip names identical. The additional failure was `ImmediateChildChecksItsOwnRecipientBeforeAnnouncingAnyExecution`. Its stub declared a regular item as a child program. |
| Affected rerun after test-only correction | `EffectCoverageAuditTests\|ChildCastConformanceTests` passed 38/38 within 540 s. Kept the original target and notification assertions and added a negative control with the same ID and identical ordinary item payload. The reconciled selection is **1,375 passed, 28 inherited failures, 11 inherited skips**, including 28 new passes. This total combines the full run with the affected rerun. The full gate still reports failure. |
| `Tools/validate_local.py --base 1a69526d1b5ad51fd93438338720e4ffe9d078fd --receipt <local receipt>` | PASS within 780 s. 45/45 guard mutations, 206 inherited findings, zero introduced. Catalog contracts 19, admission/source 7, dependency and governance checks, 15 Windows fixtures passed. |
| Coverage tests and content | `Tools/tests/test_effect_conformance_census.py` 7/7 within 90 s. Two deterministic generations within 240 s each. All 11 tracked CSVs match. `Tools/canonical_gamedata.py verify` passed within 540 s, 480 meshes and 9,725,113,168 bytes. |
| Four engines | `Tools/windows_release_contract.py run-feature-validation -- cmd /d /c <checkout>/NewZoneEngineBuild/build.cmd` passed within 1,000 s for ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New. Temporary package links removed. Existing compiler and NU1902–NU1904 warnings remain. |
| Integrity | `git diff --check`, staged checks and `git fsck --connectivity-only --no-dangling` passed. Development reservations were monitored. Pre-execution storage census contention was retried after the competing owner finished. No guard was disabled. |

## Limits and remaining work

* **PROVEN by source trace**. The current proc holder becomes the launch source, even for a buff granted by someone else. A periodic buff instead resolves its stored caster identity in the active playfield. The Hit and DrainHit handlers keep the source through shields, damage announcements, health loss and healing. `Character.ApplyDamage` records actual HP removed, attributing a player's pet to that player, before death and reward resolution. The reward divisor, progression, shield accounting and weapon damage formulas were left alone. The controlled runs verify damage, healing, hate, cast and buff ownership. They did not run a live multi-party loot or kill-share session.
* **UNVERIFIED**. No claim of exact retail RNG, special multi-bullet frequency, server ordering of unrelated procs, actual tower construction, every NPC binding or every possible simultaneous attacker. The trigger's generic event admission still matters. For example, 53227 on the Pet Program Mission Collsphere event 16 is not a durable wearer registration. Scream of Yidira 269771 has no executable effect rows from which to reconstruct the described shriek. No unsupported damage or world behavior was inferred from names. Timing of external transfers and official-client recharge presentation need live verification by the owner.
* Remaining known test failures include uninitialized playfield services in old periodic/termination fixtures, an older assertion against delayed one-shot casts, a two-NCU expectation for a launcher-only parent and three hostile pet cases subject to PvP gates. Existing combat permissions were not relaxed. The new initialized-world cases above exercise the actual lifecycle. Baseline equality is regression evidence, not a claim those mechanisms are all complete.
* Deployment 006 is a **local integration candidate for release validation**. This development run does not authorize publication. The next documented task, **Effect 007**, is roadmap step 6, damage, crowd control and resource changes (53002, 53068, 53073, 53118, 53121, 53122, 53153, 53185, 53193, 53196, 53230, 53232). It has not started.
