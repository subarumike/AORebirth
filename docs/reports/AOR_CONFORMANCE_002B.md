# AOR-CONFORMANCE-002B — Runtime requirement operator coverage

**Partial result.** Starting from [Task 002](AOR_CONFORMANCE_002.md) at `b97b009167c40bce3889186e253c11c354e02488`, the generic interpreter gains 18 evaluable predicates and one proven native abort. Twelve of the original 31 operators still lack a generic authoritative answer. Their 1,233 occurrences remain outside supported dispatch. The client switch alone cannot settle those server decisions.

The [implementation roadmap](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) controls overlaps. This audit includes opcode 22. Its correction and the corresponding correction tests are reserved for Task 003. No Task 003 implementation, content changes, new engine, persistence change, movement change, release or client session is included.

## How to read the counts

**OBSERVED** means measured against the specified snapshots. **PROVEN** refers to an identified native branch, a scoped source path or a reproduced result. **INFERRED** associations such as a suggested meaning from a feedback string supply no authority. **UNVERIFIED** denotes a missing bridge or an unresolved policy.

The dispatch set includes partial implementations and intentional policy. It also counts two proven aborts. The narrower semantic set measures individual operations in full, unfiltered evaluation with equivalent operands, resolved actors, supplied role and state observations. It excludes any claim of identical server state, eligibility, native filtering, live actor behavior or successful end-to-end delivery. There is no defensible percentage for those stronger claims.

| Scope | Measure | Task 002 | Task 002B |
|---|---|---:|---:|
| Dispatch | Used opcodes | 38 / 69 (55.0725%) | 57 / 69 (82.6087%) |
| Dispatch | Criteria | 564,583 / 566,242 (99.7070%) | 565,009 / 566,242 (99.7822%) |
| Dispatch | Signed triples | 23,259 / 23,602 (98.5467%) | 23,298 / 23,602 (98.7120%) |
| Dispatch | Programs with every ID in set | 130,102 / 131,445 (98.9783%) | 130,505 / 131,445 (99.2849%) |
| Dispatch | Structurally eligible programs | 130,002 / 131,445 (98.9022%) | 130,384 / 131,445 (99.1928%) |
| Dispatch | Owners with every ID in set | 89,099 / 90,077 (98.9143%) | 89,462 / 90,077 (99.3173%) |
| Verified branch | Used opcodes | 8 / 69 (11.5942%) | 30 / 69 (43.4783%) |
| Verified branch | Criteria | 220,361 / 566,242 (38.9164%) | 221,715 / 566,242 (39.1555%) |
| Verified branch | Signed triples | 607 / 23,602 (2.5718%) | 1,139 / 23,602 (4.8259%) |
| Verified branch | Programs with every ID in set | 1,596 / 131,445 (1.2142%) | 1,886 / 131,445 (1.4348%) |
| Verified branch | Structurally eligible programs | 1,588 / 131,445 (1.2081%) | 1,862 / 131,445 (1.4166%) |
| Verified branch | Owners with every ID in set | 200 / 90,077 (0.2220%) | 386 / 90,077 (0.4285%) |

The dispatch gap drops from 31 IDs, 1,659 words, 343 triples, 1,343 programs and 978 owners to **12 IDs, 1,233 words, 304 triples, 940 programs and 615 owners**. The 19 additions span 426 rows. Of those, 405 now have an evaluable predicate on supplied inputs and 21 have the native terminal outcome. The 57 dedicated IDs comprise 28 verified operations with a result, two proven terminal failures (86 and 110), 20 partial or policy-dependent IDs and seven explicitly deferred discrepancies. In total, 39 IDs covering 344,527 words remain outside the verified subset.

**Runtime binding probe.** The real reader and interpreter visit every nonempty program. With explicit actor, user, target, caster, local secondary identity and stats 19 and 21, but no active slot, selection, auxiliary or team service, **130,310 / 131,445 (99.1365%)** programs produce a Boolean in binding-only mode. This is 74 below the structural ceiling. It is neither a pass count nor an estimate of live eligibility. The probe skips ordinary scalar decisions. Task 002 reported a 130,002 structural ceiling on its commit and measured a separate uncommitted raid branch. The current explicit inputs differ, so there is no like-for-like live success rate.

### Population and integrity

The [census](../../Tools/tests/requirement_conformance_census.py) re-reads the converted catalog, serialized mirror and the 024 resource archive by typed identity. It compares action groups, effect ordinals, event keys, functions, child fields, duplicates and signed operands. It additionally checks all 146 table RVAs against 051 and independently replays the 051 owner, program, occurrence and signature tables in converter order. Action and effect lanes remain separate. Program order within a lane is stable. An operand or ordering mismatch fails the check.

- 120,842 items and 10,965 nanos. 84,593 items and 5,484 nanos carry words. The other 41,730 definitions remain in the template denominator.
- 89,535 nonempty action programs contain 461,258 words. Another 41,910 effect programs contain 104,984. Items account for 521,581 words, nanos for 44,661.
- 25,264 distinct ordered programs, 1,136 operator sequences, 23,602 signed triples and 24,460 triples distinguished by lexical role. There are no authored child links in these template words.
- 051 also reports 5 placement-action, 2,655 placement-effect and 17 state-transition words. The 2,677 supplemental words are outside the template denominator. Their inclusion in the original evidence explains 568,919 total words and 71 used IDs.
- Stack classification before subject lookup finds 131,315 single results, 84 residual conjunctions, two empty results, 23 underflows and 21 direct default exits. The structural ceiling below the dispatch count additionally removes role-14 exits and invalid shapes without subtracting intersections twice.

| Input or output | SHA-256 |
|---|---|
| GameData/items.dat, unchanged from baseline | `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` |
| 024 manifest | `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87` |
| 051 manifest | `3f21964714773851b59c7e4c070b300d81472cc0e2e84b8fcecfdc19be6732a2` |
| 051 operators | `c63dee7a7676880ddb45889690f864642f6175bbbcb6aba267da8aecc108c441` |
| 051 census | `ae4cd3ba404db2a752c11ab22cfd8f2d5b6e819730dba07daea05554af67a533` |
| Ordered typed programs, both reference paths | `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511` |
| Unique signed triples | `e2dc034f14caa656f3ca128aba3bf5d8e6ec7ffb6ad1d001125fc4a6511667b9` |
| Occurrence CSV | `8c01bcd6f0927acf2ed1e14677a76d8e6039a2bfe19d641402d0bb65a90423c1` |
| Operand CSV | `74f68a8f7a6211ed00ed26ad8f256b628c3694f32bda63b016acff283177e970` |

### Native verification

**PROVEN for the examined client image.** Read-only Stripdown revision `a2767219b936743b5b77022672d4d3e70a7277c6` supplies investigation 051, which postdates the reference used for Task 002. Paths in this section are relative to that evidence root. Addresses with a plus sign are hexadecimal Gamecode.dll RVAs for 18.8.62_EP1. IDs and counts are decimal.

| Evidence | Scope |
|---|---|
| `Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md` lines 21–113 and `rebuild/exports/original_gameplay_effects/criteria.json` | Dispatch, signed words, stack reduction, selector failures, filtering, scalar modes |
| `Docs/evidence/AO_REQUIREMENT_OPERATORS_051.md` lines 109–175 and `original_requirement_operator_semantics/operators.json` under `rebuild/exports` | 117 recovered cases and 29 default exits. Only 86 among the defaults occurs in the template corpus. The newly identified 126 and 145 have zero template occurrences. |
| `Docs/evidence/AO_REQUIREMENT_SUBJECTS_051.md` lines 17–174 and `subjects.json` | Role sources, tag and cache lifetime, precheck vs lookup, selection and two-object publication |
| `Docs/evidence/AO_REQUIREMENT_CONTEXTS_051.md` lines 1–49 and `contexts.json` | Wrapper, equipment, dummy perk, paired action and effect invocation |
| `Docs/evidence/AO_REQUIREMENT_CORPUS_051.md`, `census.json` and `native.json` | Typed locators, full population, original instruction spans and direct references |

Fresh headless Ghidra 12.2_DEV analysis used a leased disposable copy of the existing analyzed project with `-process Gamecode.dll -readOnly -noanalysis -postScript ExportAppearanceTargets.java`. The first path containing a dot was rejected. One retry used a temporary drive alias for that same scratch only. All 23 selected functions decompiled, with image SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. Reviewed targets were +65d8, +1fba, +523b, +59399, +47720, +2a398, +4aba5, +4f045, +51e9e, +65d17, +816f6, +a5f4b, +3e643, +129b3e, +129d66, +129a4e, +1e2cf, +58d5d, +3fd9f, +81c30, +807e7, +808a4 and +89d84. After a separate reservation was deferred while the build owned the checkout, one bounded retry on release of that owner decompiled another 11/11 targets against the same image. These were +3b5b5, +49c49, +81c30, +88486, +58ae4, +58b35, +3d5b, +86a49, +5694b, +1ec4 and +4f0d7. The two passes shared +81c30. No original project, binary or resource was written. The scratch project and transient analysis outputs were retired.

### Evaluation contract

The +960d wrapper calls +65d8 at +962c. +816f6 supplies the initial actor and owning item auxiliary for an existing action group. Its missing-group shortcut is local to that helper. For example +82123 returns zero on an absent or empty group 136. Effect tick +a5f4b calls +65d8 at +a6011 on SpellData +28 with effect context and no item auxiliary after separate timing and undo guards. Those guards do not turn a client predicate into permission to perform a server operation.

At +72f1, +7332 and +7367 the postfix machine eagerly combines existing results. +9147 conjoins residual results. +9231, +9244, +9257 and +9267 terminate evaluation for malformed stacks and default exits. An unavailable server answer also terminates the fold. An ordinary false can be negated. An abort cannot be hidden by NOT, OR or an earlier true. A missing required server input cannot use the client's null-initial, rewrite or filtered path to authorize an action.

The fixed selectors use the initial subject. +21ff forwards to +1fba. Role 1 restores the initial reader, 2 follows +3c, 3 uses +44 for a nonzero +21c actor or the component selection at +5c, and 4 reads 83 then 82 for an item identity. Role 14 yields null. Candidate type, associated field and dynel byte +80 matter. Opcode 100 uses a separate context +10 identity. Current reader, cached actor, cached dynel and selector tag are distinct native state. +523b only checks the preconditions for a relationship. The server never authorizes an unavailable relationship through the native precheck shortcut. Explicit bindings do not establish every producer, cross-field filter or cache lifetime.

## Production path and corrections

`ItemsDatReader.Read` → `DatItemMapper.ToTemplate` → action or SpellData requirements → `ItemTemplate.EvaluateProgram` → selected subject and its resolver. Binding-only checks validate required context without spending charges or consuming event rolls. A false conditional effect remains distinct from an unbindable invocation. The changes extend that fold and the existing player, character, inventory and playfield owners.

| IDs | Evidence and change | Boundary exercised |
|---|---|---|
| 35, 36 | +7eb6 and +7f85 combine learned ID and nano-template lookup. B zero succeeds for either polarity. Use the same helper in the live character and frozen world-kill XP projection. | Learned and absent ID, resolved and missing template, absent catalog, zero, both polarities |
| 44, 122 | +7c73 and +88d5 resolve B for this leaf. +21c is the character NPC byte. `AO_KNUBOT_NPC_029.md` lines 20–25 records the set/clear path. 122 additionally requires stored family 90 or flag mask 2. | Actor, user, target, missing role, player, NPC, both sides of 90 and independent flag bits |
| 66 | +7ca7 reads packed stat 251. Wrapped magnitude, signed division by 1000, quotient masked to three bits, unsigned remainder comparison and final inversion. | Zero, positive/negative thresholds, wrapped slot, signed minimum. This fixes arithmetic without claiming tower state. |
| 70, 89 | +7bdd checks commanded mode 7 of role B. +844d checks vehicle +52. `AO_GAMEPLAY_NANO_LIFECYCLE_024.md` line 34 ties that byte to falling feedback. Read existing motor state only. | Ground, falling, flight, missing role and selected actor. No movement code touched. |
| 85 | +8354 compares S(A,2) on the user and its own current selection. +17790 and +58d5d identify the selection component. Require current registrations on the same playfield. | Clan 5 and side 33 stay distinct. Missing, stale, equal, unequal and bonus-distorted values |
| 86 | +9267 is a terminal exit in full evaluation, including eight rows immediately followed by NOT. Ignore the suggestive enum name and any caller resolver. | Both B values and attempted override. No positive case exists on this branch. |
| 88 | +842f → +47d30 tests the active slot identity type. Pass the held slot through `ItemUseService`, `Item.CanBeginUse`, effect binding and `SpellCriteria`. See `AO_INVENTORY_CORPUS_028.md` lines 60 and 79. | Types 100, 101, 102, 103, 104, 107, 250, 251, masks and missing slot. Only mask 2 occurs. |
| 106, 111, 125 | +8104 counts ordinary placements from 64 against capacity 30. +748f tests slot 1 for stat 658 exactly equal to 1. +894e resolves role B and examines occupied entries 0–63 across all four wearable pages. | Hydration, full and partially filled pages, stack size, reservations, vehicle location and value, social vs carried boundary. Allocation still enforces reservations. |
| 114 | +7c20 compares actor side with advertised auxiliary side. Use the placed object when present. Absence of advertised 33 is a negative result. Missing auxiliary cannot authorize. | Matching, differing and absent side, live override, event ordering and no grant from an unbound context |
| 119 | +8861 reads state +138 mask 4. +3ed59 and +3e57f establish grace and its removal in `AO_ORIGINAL_PVP_BATTLESTATION_043.md` line 53. | Read suppression-gas grace separately from disgrace. All 16 words immediately precede NOT. |
| 120 | +81a8 uses the signed land-control maximum of the actor's current district. Preserve the existing gas and minimum-level calculations. Require an auxiliary and use the existing grid without clamping. | Negative, zero, positive, outside grid, unknown district, missing playfield and missing auxiliary |
| 121 | +887c → +58c21 and +65d2f require manager type 57001 and nonnegative effective group. Use the current owned World raid roster. Group zero can be implicit when its serialized override is −1. See `AO_TRANSPORT_REQUIREMENTS_033.md` line 96. | No service, ordinary team and World raid membership. No inference from a nonzero team stat. |
| 124 | +891a → +21ff → +58ae4 resolves B, always 2 in this corpus. A player must be alive, attached, out of reconnect and actually in play. `Docs/AO_NANO_EFFECT_RUNTIME_ADMISSION_005.md` lines 99–157 and 461 distinguish initial SCFU flags from genuine CharInPlay. | Caster vs patient, missing user, activation and a subsequent server-in-play reset despite a stale stored 194. No movement timeout. Partial flag parity remains. |
| 130–133 | +8a26, +8a50, +8a86 and +8abc compare two signed reads on one subject. Both operands are keys. Actual occurrences use 19 and 21. | Equal, less, greater and unequal cases, both integer extremes, selector, either missing value and negation |
| 138 | +8c16 compares the current reader's team with role B's nonzero team. Use supplied stored values when available. | Same nonzero, unequal, zero, stored vs bonus, missing stat or role. Verification covers the reached comparison only. |

### Caller review

- **Equipment and perks.** +81d5f, +81e34 and +81ed7 distinguish wear, unwear and wield. +278db → +58ff8 → +52e48 → +2bdf5 reaches the dummy item wear query through v+5c. Inventory gates and training consume action programs, player state and the existing training resolver. Perk actions and pulses, rebase and the XP snapshot retain separate state scopes. The client query does not grant training or global research.
- **Items and interactions.** +3b5b5 → +49c49 invokes the source's v+54. +81c30 and +88486 evaluate two group-5 programs in order, dragged source first and destination second, with a fresh selection frame for each. See `Docs/AO_MISSION_PROTOCOL_OBJECTIVE_DISCOVERY_001.md` lines 145–160 and `Docs/AO_ORIGINAL_TRADESKILL_RECONSTRUCTION_015.md` line 50. `GenericCmdMessageHandler` now applies both checks to the ordinary item-on-item event and dragged encounter routes before execution. A handled refusal is final. An unclaimed pair still reaches the existing recipe lookup. The regression observes the read order and both failures, including no second read after an initial denial. The dummy-only stat 23 → 273 write and stat 299 veto are not generalized to SimpleItem. Two group-5 programs read stat 273 (258741, 281835). Exact dummy-vs-dynamic selection and mode-3 input for these remain unverified. List-4 effect context is distinct. No new recipe or mission semantics.
- **Nanos and effects.** `NanoRuntime` cast, child, paid-recipient and playshift paths use separate user and recipient bindings. `ItemTemplate` preflights OnUse and OnUseItemOn siblings before destruction or other execution. A missing actor or dispatch cannot be converted into a threshold waiver. Effect context carries the active item slot only for an actual subject. A successful binding cannot predict the effect condition. Knubot, tradeskill arithmetic and independent signal programs do not fill missing template operators.
- **Static and area interactions.** +8a360 v+dc → +89b2f dispatches event 3 first. +8a3c0 then checks group 111 before +8a3d6 v+e0 → +878aa dispatches event 16. See `AO_SL_NATIVE_034.md` line 24. Preserve actions when projecting a placed entry and gate OnEnter in the existing simulation and area services. Templates 263962–263973 lack native advertised side 33. Eleven have entry effects without a 53149/53159 area trigger needed by the current registration paths. Actual placement, runtime side producer and delivery for these mines are **UNVERIFIED**. No new trigger family or content was enabled.
- **Contact sampling.** `ContactSampleContent.Bind` already validates the paired events, running nano, packed key and conjunction. Binding now recognizes only that owned sampler and operand. `TrySample` still validates the active journal, current contact and held input before transformation. The sector regression now goes through item admission as well as execution. This limited path is excluded from generic opcode 117 coverage.

## Remaining blockers

### Twelve generic decisions still unavailable

The following records stay outside the supported set. Each missing server predicate aborts a normal full evaluation unless a separate authoritative owner supplies a scoped answer. A client constant, feedback key, separate effect guard or negated unknown is insufficient to decide eligibility.

| ID | Rows | Native observation | Missing evidence or state |
|---|---:|---|---|
| 45 | 25 | +66f3 true, B 1 or 2. Three immediate NOTs. | No fighting comparison or subject interpretation. Opponent, aggro list and combat flags are different observations. Need the authoritative test and polarity. |
| 80 | 152 | +824c uses active inventory identity, +4aba5, +3e643 and the land-control client virtual +c. +129b3e returns zero in the examined lane. | A successful preview supplies no authoritative organization, land-control, time or placement validation. REQ-TOWER, rank 19. |
| 83 | 3 | +82db looks up the active item and enters +129d66 land-control feedback. | No authoritative shield state, entitlement and transition decision. A feedback call cannot grant it. |
| 104 | 220 | +66f3 true. 62 packed operand pairs and 15 immediate NOTs. | No verified key namespace, owner or polarity covering these events. Matching an integer to a name is insufficient. |
| 109 | 25 | +66f3 true. Presentation suggests MustNotHaveUnique. | No proof of compared endpoint, inventory scope or duplicate handling across the 15 keys. `UniqueSpawnCheck` protects a different operation. |
| 115 | 5 | +66f3 true for (0,0). | No actor, state or failure path establishing this action guard. |
| 116 | 1 | +66f3 true for (0,0). | No predicate or authoritative activation decision. Cannot reuse 115 by proximity. |
| 117 | 576 | +66f3 true. Feedback suggests quest possession. 149 keys, 33 immediate NOTs. | Need an authoritative mapping from each key to journal scope, current/expired/completed state and owner. See the scoped exception above. |
| 123 | 15 | +72de false. Every occurrence immediately precedes NOT. Presentation suggests InDuel. | A literal false would unlock all 15. No verified duel state source, phase, subject or transition boundary. |
| 127 | 199 | +66f3 true. Presentation suggests MustHaveNCUFor. | No verified costs, recipient, replacement or stacking policy for these 69 keys. Existing NCU application checks cannot be inverted into this test. |
| 129 | 9 | +89e7 → +5694b tests the actor's quest vector length strictly below 20. | Need complete authoritative membership, insertion, removal and restore equivalence. All nine entry programs also depend on negated 117. |
| 134 | 3 | +66f3 true, B 1 on termination 53104. | No proof of subject or termination-state test. An effect opcode does not identify a pet or other prerequisite. |

Nine client literals account for 1,069 words in this table. `ClientLiteral` preserves their distinction in the audit and tests. The interpreter requires a resolver decision instead of pushing that client result. Explicit dispatch and the semantic subset both exclude these nine. The two land-control cases and the journal-count case account for the other 164 words.

**Quest and capture cross-check.** Of 149 distinct 117 B values, 16 have a big-endian key match under `GameData/Quests` (73 occurrences). The remaining 133 values cover 503 rows. A hash match alone does not establish eligibility. `QuestJournalPublication.cs` lines 10–77 tracks attempted publications per instance, while `SpawnService.cs` lines 1180–1196 invokes authored and generated restore paths. `Docs/AO_ORIGINAL_QUEST_SYSTEM_024.md` lines 7–13 and 36–40 distinguish appends, secondary loading and offered entries. Of 362 journal entries, 154 matched a diagnostic QAS and LinkHash pair and 69 of those remained ambiguous. +5694b compares the accepted vector byte span with 0x50. Neither a deduplicated publication count nor the active quest dictionary reproduces that collection. See [sector restoration](SECTOR_10_AND_7_RESTORATION.md) line 57 and [Windcaller Karrec evidence](../evidence/WINDCALLER_KARREC_SUBWAY_ENTRANCE_QUEST_20260717_223626.md) lines 3–8 and 78–89. One observed quest body cannot generalize across all lifecycle states.

The [retained capture inventory](../generated/aosharp_capture_inventory.csv) has 358 metadata rows. The referenced 333 tools-temp and 25 Captures locations were unavailable at the indexed checkout paths. The ten distinct quest/mission names found in the index are leads only. No claim of a fresh raw packet replay is made. `Docs/evidence/AO_SERVICE_TOWER_COMPATIBILITY_047.md` lines 51–65 documents the separate historical scan of 1,102 journal locations, 733 distinct contents, 399 sequences and 2,571,652 rows. The 249 PlayfieldAllTowers bodies include 42 nonempty bodies and 2,393 proxies. Neither those proxies nor the absence of a selected build or tower-update observation establishes server permission. Captures have no runtime role.

### Existing operators with incomplete equivalence

- **Opcode 22, PROVEN discrepancy and deferred.** At +717a the original requires `(value & mask) == mask`. `ItemTemplate.EvaluateRequirement` still uses `(value & mask) != 0`. Among 14,498 occurrences, 34 zero or multibit rows on 26 template IDs are exposed, including six zero-mask IDs. For 211280, stat 389 equal to 1 and mask 3 passes the current server check and fails the original. Mask zero always passes the original and fails the current check. The [roadmap](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) assigns both correction and correction tests to Task 003. Neither was started. Operator 107 separately requires zero intersection.
- **31–34 and 92/102.** Rank 4 covers 1,022 equipment words and the native slot ranges, endpoint identity and prospective swap/remove view. Rank 5 covers 861 strain words. The server uses primary strain, while a match can come from 546–550 as well. The initial audit identifies 344 candidate strain rows on 288 owners. Both routes remain deferred.
- **0, 1, 2, 24.** `AO_GAMEPLAY_REQUIREMENTS_024.md` lines 87–109 distinguishes +59399 mode 3 stored plus additive, mode 0 scaled plus additive and mode 2 stored, with alternate holders and exceptional keys. Missing-stat normalization, VisualProfession fallback, comparison bypass, caller filtering and rewrite flags are different dimensions. Existing projections do not prove all modes. Rank 6 owns the training and stat work.
- **18, 19, 21, 26, 50, 100.** The supplied roles and sole (1,3) identity pair can be tested. Unverified native field producers, filter bytes, precheck and cache effects prevent a universal equivalence claim. In particular, +87b5a writes secondary words on a received interaction. It does not establish that every activation publishes them.
- **93, 103, 94, 97.** The trained set omits the native definition check, completion field and global lane selected by definition +c bit 0x80. The recovered global key is side stat 33. Rank 16 owns research policy. Native timed entry presence and the +52f2e hit callback require equivalent expiry, removal and rehydration observations before replacing the existing lock service.
- **108, 112, 118, 135, 136.** Existing training ownership, outdoor/expansion flight policy, pet ownership and allied combat restrictions remain separate from client presentation or literals. No additional permissions were introduced.
- **124.** The actor readiness check is narrower now. +138 mask 0x20000 and the Beholder +4c cached flag mask 0x20 have no established equivalent server producers and lifecycle. Byte +80 is an offset, not a proved synonym for death. See `Docs/AO_GARDEN_SANCTUARY_PROGRESSION_RECOVERY_001.md` lines 242–259 and `AO_INVENTORY_CORPUS_028.md` line 20. No item-cache rule or unrelated flags were substituted for these character guards.

## Regression and validation evidence

**OBSERVED on the owning Windows development checkout.** These are overlapping filters. Do not add the results together.

| Check | Observation |
|---|---|
| Focused requirement and conversion tests | 88 passed, zero failed or skipped. Includes all 14 Task 001 programs, expression order, binding and failed spend paths, vehicle and page boundaries, action pair order and the operator-specific cases above. |
| Applicable regression suite | 575 passed, 40 failed, 12 skipped, 627 total. Includes the focused filter, wider item, nano, perk and equipment coverage, supplemental travel checks and the sector core-slot network regression. No new or changed failure identified. |
| Corpus and reference replay | PASS. 131,807 templates, 566,242 words, 23,602 triples. The CSV digests and ordered stream were stable across runs. |
| Architecture guard | PASS against the starting SHA. 43/43 mutation checks, 216 inherited open findings, zero introduced and zero resolved. The guard did not take an authoritative GameData argument. The separate catalog and evidence checks above covered these data. |
| Four-engine developer build | PASS. The development wrapper compiled Chat, Login, World and Zone and verified all four outputs. No release authorization. |
| Git | Working-tree whitespace and connectivity checks passed. Existing WORKFLOW.md line-ending warning only. The scoped file list below excludes unrelated changes. |

**Baseline comparison.** The [Task 002 results](AOR_CONFORMANCE_002.md) recorded 39 main-filter failures, 12 skips and one supplemental Wetlands failure. The same 39 signatures returned. No main-filter baseline case disappeared. The 40th failure reproduces the previously documented supplemental Wetlands case. The comparison for the main set uses each test name with data arguments, the first 310 characters of the diagnostic and the first ZoneEngine stack frame excluding its line number. The supplemental `TeleportFunctionTests.PassageToTheWetlandsTeleportsWhenShadowlandsExpansionIsSet` reaches `Playfield.TryAcquireAdmission` and throws a null reference. The constructor-bypassing fixture lacks the initialized lifecycle lock. These failures limit regression assurance, including for buff, cast, item use, equipment and transport paths. No failing expectation was weakened.

**Inherited governance failure.** The working hashes of AGENTS.md, the contract and the test match the [recorded audit inputs](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). `Tools/tests/test_patch_mode_governance.py:147` reports the storage paragraph at `docs/project/BUILD_RELEASE_CONTRACT.md:202–205` missing from the matching AGENTS.md section. This unchanged issue was recorded under the baseline rule. The unrelated governance suite was not rerun or changed.

**Checkout scope.** The checkout had 170 pre-existing changes. The feature wrapper measured the working sources, including separate travel work and a local opcode-121 enum label and membership helper. Only this task's edits are selected for the commit. The scoped 121 implementation uses the same membership and ownership conditions via `TeamService.GetTeam` and `TeamSnapshot.IsRaid` available at the baseline. The raid regression also checks that snapshot for each state. An absent service supplies no result. The existing local helper and enum edits are excluded. The earlier Task 002 count for the local raid path was 39 dispatch IDs rather than the committed 38. The measurements here compare committed baseline and scoped changes, with the actual local probe reported separately. No isolated clean-tree build or live gameplay acceptance is claimed.

### Reproduction

Use the existing project storage preflight with the physical checkout, C growth 2 GiB and D growth 8 GiB, then monitored development reservations. Feature operations used a 2,048 MiB reservation, the existing 64-bit Python 3.13.14 environment and a 720-second limit each. Headless steps had 300 seconds per run, the census 240 seconds internally and 265 externally, the guard 180 seconds for build, 180 for mutations and 390 for enforcement. The project runner owns child cleanup and scratch retirement. No storage, validation or governance policy was modified.

Run within those monitored operations. Substitute the actual owning checkout, evidence root and fresh leased scratch directory. The ID sets are explicit review inputs for counting coverage. Neither a case label nor a census argument establishes semantic conformance. The occurrence CSV retains typed owner, group, effect ordinal and function, word index, signed operands, lexical role and repetition count for every word. The operands CSV groups all 23,602 signed combinations. Raw evidence and the temporary CSVs stay outside the repository.

```powershell
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root "$EvidenceRoot" --before 0,1,2,3,4,18,19,20,21,22,24,26,31,32,33,34,35,36,42,50,66,75,91,92,93,94,97,98,99,100,101,102,103,107,108,110,112,118,124,135,136 --after 0,1,2,3,4,18,19,20,21,22,24,26,31,32,33,34,35,36,42,44,50,66,70,75,85,86,88,89,91,92,93,94,97,98,99,100,101,102,103,106,107,108,110,111,112,114,118,119,120,121,122,124,125,130,131,132,133,135,136,138 --replay-051 --semantic-after 3,4,35,36,42,44,66,70,85,86,88,89,91,99,101,106,107,110,111,114,119,120,121,122,125,130,131,132,133,138 --baseline-ref b97b009167c40bce3889186e253c11c354e02488 --inventory "$Scratch/inventory.csv" --semantic-before 3,4,42,91,99,101,107,110 --operands "$Scratch/operands.csv"
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~RequirementExpressionTests|FullyQualifiedName~RequirementRoleTests|FullyQualifiedName~RequirementInventoryTests|FullyQualifiedName~RequirementDistrictTests|FullyQualifiedName~RequirementOperatorTests|FullyQualifiedName~RequirementRaid|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~LosslessItemConversionTests|FullyQualifiedName~ConditionalSpellEventTests|FullyQualifiedName~AreaTriggerTests"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~Requirement|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"'
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test "$PWD"
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce "$PWD" b97b009167c40bce3889186e253c11c354e02488
git diff --check
git diff --cached --check
git status --short --untracked-files=all
git fsck --connectivity-only --no-dangling
```

### Files in scope

- `AORebirth/Server/ZoneEngine_New.Tests/RequirementDistrictTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementInventoryTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementOperatorTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/RequirementRoleTests.cs`
- `AORebirth/Server/ZoneEngine_New.Tests/SectorSamplingTests.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Entities/Character.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Entities/Player.WorldKillXp.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Entities/Player.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/ContactSampleContent.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/Item.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemTemplate.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemUseService.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Inventory/RequirementPredicates.cs`
- `AORebirth/Server/ZoneEngine_New/Core/MessageHandlers/GenericCmdMessageHandler.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Pets/PetTypes.cs`
- `AORebirth/Server/ZoneEngine_New/Core/Playfield/DistrictFightModes.cs`
- `AORebirth/Server/ZoneEngine_New/Core/WorldSimulation/AreaTriggerService.cs`
- `AORebirth/Server/ZoneEngine_New/Core/WorldSimulation/PlayfieldWorldSimulation.cs`
- `Tools/tests/requirement_conformance_census.py`
- `docs/reports/AOR_CONFORMANCE_002B.md`

## Complete 146-slot coverage matrix

All named slots use the historical audit label for identification. The native rule takes precedence over inferred enum names. `S(key,mode)` denotes a virtual getter. Dashes in the operand column mean no established use of that word. All original bits still participate in inventory. A slash separates the action/effect and item/nano row counts. Pairs are distinct signed (A,B) operands for this ID. Programs and owners are distinct within each row and overlap between rows.

| Code | Meaning before and after |
|---|---|
| V | Verified operation for equivalent inputs in the stated scope |
| R | Verified terminal rejection in the reached full-evaluation path |
| P | Partial, intentional policy or unresolved state equivalence |
| D | Specific proven discrepancy reserved to the roadmap |
| U | No generic authoritative implementation |
| – | No template occurrence. Native branch recorded, no server coverage credit |

| ID | Label | RVA | A / B | Original reached rule | Action / effect | Item / nano | Pairs | Programs | Owners | 002 → 002B | Current scope |
|---:|---|---|---|---|---:|---:|---:|---:|---:|---|---|
| 0 | EqualTo | +68fa | stat / bits32 | S(A,3) == B | 31449 / 47204 | 69580 / 9073 | 1005 | 50249 | 22060 | P → P | Equality on provided values. Mode 3, projection and VisualProfession retry remain open. |
| 1 | LessThan | +7065 | stat / i32 | S(A,0) &lt; B | 206 / 5815 | 4058 / 1963 | 833 | 5696 | 3075 | P → P | Strict signed less than. Mode 0 producer unresolved. |
| 2 | GreaterThan | +71f7 | stat / i32 | S(A,0) > B | 219142 / 9375 | 216713 / 11804 | 17324 | 93272 | 85299 | P → P | Strict signed greater than. Mode 0 producer unresolved. |
| 3 | Or | +72f1 | - / - | OR | 7575 / 3765 | 9507 / 1833 | 2 | 5097 | 3577 | V → V | Pop two eagerly. An abort is terminal. |
| 4 | And | +7332 | - / - | AND | 177648 / 25312 | 188262 / 14698 | 5 | 102582 | 83878 | V → V | Pop two eagerly. Conjoin residual stack. |
| 5 | TimeLess | +738b | - / u32 | u32(GameTime+0xb4) &lt; B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 6 | TimeLarger | +73a7 | - / u32 | u32(GameTime+0xb4) > B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 7 | ItemHas | +73c3 | type / instance | actor slot identities contain A,B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 8 | ItemHasnot | +7429 | type / instance | no actor or slot identities lack A,B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 9 | Id | +75a2 | type / instance | actor identity matches A,B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 10 | TargetId | +79ea | type / instance | save lookup identity for 11/12 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 11 | TargetSignal | +79fb | mask32 / - | any A bit at resolved Beholder+8 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 12 | TargetStat | +7a5e | stat / bits32 | resolved Beholder S(A,2) == B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 13 | PrimaryItem | +75c4 | type / instance | S(80,2)==A and S(81,2)==B, B=0 wildcard, A=70099 rejected, A=0xffffffff wildcard | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 14 | SecondaryItem | +7615 | type / instance | S(82,2)==A and S(83,2)==B, B=0 wildcard, A=70099 rejected | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 15 | AreaZMinMax | +7831 | type / instance | dynel playfield exists and identity matches A,B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 16 | User | +7882 | type / instance | S(84,2)==A and S(85,2)==B, B=0 wildcard, A=70099 rejected | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 17 | ItemAnim | +7a9a | u32 / - | A==3 and SimpleItem byte +0x194 set, cast result required if A==3 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 18 | OnTarget | +67db | - / - | select initial role 3, fail evaluation on miss | 654 / 1458 | 1708 / 404 | 4 | 2109 | 883 | P → P | Explicit target. +44 or selection producer and lookup filters vary. |
| 19 | OnSelf | +686b | - / - | select initial role 1, fail evaluation on miss | 10 / 36 | 17 / 29 | 1 | 46 | 29 | P → P | Restore initial reader. Native lookup and refresh guards unverified. |
| 20 | Signal | +7a30 | mask32 / - | any A bit at initial Beholder+4, true calls v+8(A) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 21 | OnSecondaryItem | +6847 | - / - | select initial role 4, fail evaluation on miss | 0 / 252 | 252 / 0 | 1 | 252 | 42 | P → P | Live registered item via 82/83. Publication not universal. |
| 22 | BitAnd | +717a | stat / mask32 | (S(A,2) & B) == B | 13762 / 736 | 13141 / 1357 | 96 | 13234 | 11956 | D → D | REQ-MASK. Server tests any bit. Correction and tests reserved for Task 003. |
| 23 | BitOr | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 24 | Unequal | +6f20 | stat / bits32 | S(A,2) != B | 763 / 1570 | 2019 / 314 | 86 | 2078 | 1187 | P → P | Inequality works on supplied values. Stored vs effective input open. |
| 25 | Illegal | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 26 | OnUser | +67ff | - / - | select initial role 2, fail evaluation on miss | 28 / 848 | 834 / 42 | 1 | 867 | 218 | P → P | Explicit user. No general identity proof for +3c. |
| 27 | OnValidTarget | +7ac8 | - / - | raw initial Beholder+0x44 lookup hit | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 28 | OnInvalidTarget | +7ac8 | - / - | raw initial Beholder+0x44 lookup miss | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 29 | OnValidUser | +7aea | - / - | raw initial Beholder+0x3c lookup hit | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 30 | OnInvalidUser | +7aea | - / - | raw initial Beholder+0x3c lookup miss | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 31 | HasWornItem | +7400 | - / item | slot 16..31 entry+0xc == B exists | 52 / 3 | 44 / 11 | 53 | 46 | 45 | D → D | Worn page and comparison word. Prospective swaps rank 4. |
| 32 | HasNotWornItem | +7466 | - / item | slot 16..31 entry+0xc == B absent | 620 / 2 | 622 / 0 | 55 | 55 | 55 | D → D | Negated worn page. Same rank 4 limitation. |
| 33 | HasWieldedItem | +741c | - / item | slot 0..15 entry+0xc == B exists | 73 / 117 | 128 / 62 | 58 | 110 | 42 | D → D | Wielded page. Same rank 4 limitation. |
| 34 | HasNotWieldedItem | +7482 | - / item | slot 0..15 entry+0xc == B absent | 104 / 51 | 155 / 0 | 85 | 65 | 64 | D → D | Negated wielded page. Same rank 4 limitation. |
| 35 | HasFormula | +7eb6 | - / nano | actor and (B==0 or hit in learned list plus template resolution) | 6 / 3 | 5 / 4 | 6 | 9 | 8 | P → V | Learned ID plus nano lookup. Zero passes. |
| 36 | HasNotFormula | +7f85 | - / nano | actor and (B==0 or miss in learned list plus template resolution) | 489 / 14 | 503 / 0 | 479 | 503 | 503 | P → V | Invert lookup only. Zero also passes. |
| 37 | OnGeneralBeholder | +688f | - / role | select initial role B, fallback initial, preserve cache tag | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 38 | IsValid | +7b06 | - / role | current role B present | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 39 | IsInvalid | +7b19 | - / role | current role B absent | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 40 | IsAlive | +7b2c | - / role | current role B must be SimpleChar with flags138 & 0x10 clear, !IsDying, testFlag(0x20) clear, S(194,2)!=0 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 41 | IsWithinVicinity | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 42 | Not | +7367 | - / - | NOT | 479 / 1257 | 1188 / 548 | 5 | 1715 | 1022 | V → V | Invert a Boolean only. No operand or abort cannot grant. |
| 43 | IsWithinWeaponrange | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 44 | IsNpc | +7c73 | - / role | current role B must be SimpleChar with byte +0x21c set | 13 / 24 | 7 / 30 | 3 | 37 | 36 | U → V | Explicit role. NPC character type. |
| 45 | IsFighting | +66f3 | - / - | push true | 3 / 22 | 0 / 25 | 2 | 25 | 17 | U → U | No native fighting test. Server polarity and key unknown. |
| 46 | IsAttacked | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 47 | IsAnyoneLooking | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 48 | IsFoe | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 49 | IsInDungeon | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 50 | IsSameAs | +8ae6 | role / role | failed +523b precheck passes, otherwise roles A,B resolve to same nonnull SimpleChar | 54 / 0 | 0 / 54 | 1 | 54 | 54 | P → P | Reference identity for (1,3). No speculative precheck pass. |
| 51 | DistanceTo | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 52 | IsInNoFightingArea | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 53 | TemplateCompare | +78c7 | u32 / u32 | inventory item from S(80/81,2) has unordered pair A,B in stats 702,703 (703=0 or 1234567890 falls back to 702) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 54 | MinMaxLevelCompare | +7976 | u32 / u32 | inventory item from S(80/81,2) has A &lt;= (S(701,2)&511) &lt;= B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 55 | Subject vehicle X within integer bounds | +767f | u32 / i32 | dynel exists with A &lt;= vehicle global X &lt;= B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 56 | Subject dynel Z within integer bounds | +76da | u32 / i32 | dynel exists with A &lt;= dynel global Z &lt;= B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 57 | MonsterTemplate | +803c | type / u32 | S(84,2)==A and B==0 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 58 | HasMaster | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 59 | CanExecuteFormulaIOnTarget | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 60 | AreaTargetInVicinity | +7729 | type / instance | A=50000, B nonzero, resolved dynel, absolute f32 X and Z deltas each &lt;=50 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 61 | IsUnderHeavyAttack | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 62 | IsLocationOk | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 63 | IsNotTooHighLevel | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 64 | HasChangedRoomWhileFighting | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 65 | KullNumberOf | +72de | - / - | push false | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 66 | TestNumPets | +7ca7 | - / i32 | q,r = signed divmod(wrapped abs(B),1000) truncating toward zero, S(251,2) nibble q&7 &lt; u32(r), invert for B&lt;0 | 354 / 62 | 177 / 239 | 8 | 391 | 330 | P → V | Stat 251 and signed IDIV. No tower-count synthesis. |
| 67 | NumberOfItems | +7642 | - / bits32 | S(396,2)==B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 68 | PrimaryTemplate | +766d | - / bits32 | S(395,2)==B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 69 | IsTeleporting | +7ba8 | - / role | current role B must be SimpleChar with testFlag(0x20) set | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 70 | IsFlying | +7bdd | - / role | current role B must be SimpleChar with commanded mode == 7 | 5 / 0 | 4 / 1 | 1 | 5 | 5 | U → V | Role B commanded Fly mode. No movement changes. |
| 71 | ScanForStat | +805e | stat / bits32 | recursive inventory search for advertised S(A,2)==B, chest via type 51017 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 72 | HasMeOnPetList | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 73 | TrickleDownLarger | +66f3 | - / - | push true | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 74 | TrickleDownLess | +66f3 | - / - | push true | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 75 | IsPetOverEquipped | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 76 | HasPetPendingNanoFormula | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 77 | IsPet | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 78 | Unsupported switch slot | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 79 | CanAttackChar | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 80 | IsTowerCreateAllowed | +824c | - / - | actor dereference required, active item resolves, LandControlClient v+c returns zero | 152 / 0 | 152 / 0 | 1 | 152 | 152 | U → U | Client land control preview. Placement authority missing. |
| 81 | InventorySlotIsFull | +807c | - / instance | actor inventory (104,B) hit | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 82 | InventorySlotIsEmpty | +80b1 | - / instance | actor inventory (104,B) miss | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 83 | CanDisableDefenseShield | +82db | - / - | actor active inventory identity +0x190/+0x194 resolves, land control feedback | 3 / 0 | 3 / 0 | 1 | 3 | 3 | U → U | Active slot and client feedback. Shield decision missing. |
| 84 | IsNpcOrNpcControlledPet | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 85 | SameAsSelectedTarget | +8354 | stat / - | actor component +0x5c resolves Beholder with same S(A,2) as actor | 6 / 2 | 8 / 0 | 2 | 8 | 6 | U → V | Actor selection, local registry and stored clan or side value. |
| 86 | IsPlayerOrPlayerControlledPet | +9267 | - / - | unsupported, direct evaluator failure | 0 / 21 | 13 / 8 | 2 | 21 | 14 | U → R | Default exit +9267. No predicate or grant. |
| 87 | HasEnteredNonPvpZone | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 88 | UseLocation | +842f | - / mask8 | active type in B groups, 1=101..103, 2=104, 4=i32(type)>250 | 7 / 20 | 27 / 0 | 1 | 27 | 17 | U → V | Active slot mask. No instance or template substitution. |
| 89 | IsFalling | +844d | - / - | actor vehicle byte +0x52 nonzero | 24 / 0 | 24 / 0 | 1 | 24 | 24 | U → V | Motor falling state, independent of allowed flight. |
| 90 | IsOnDifferentPlayfield | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 91 | HasRunningNano | +8496 | - / nano | actor and any running nano B | 300 / 1415 | 1163 / 552 | 300 | 1571 | 671 | V → V | Buff ID membership with an actor. |
| 92 | HasRunningNanoLine | +8605 | - / strain | actor and any running template with stat 75 or 546..550 == B | 175 / 398 | 208 / 365 | 38 | 542 | 378 | D → D | Only primary strain currently checked. Rank 5. |
| 93 | HasPerk | +8750 | - / perk | definition B and entry+0x1c clear, definition+0xc bit 0x80 selects global S(33,2) &lt; 3 table with negative entry replaced by max(0,i32(definition+0x18)), otherwise actor map | 3123 / 1793 | 4650 / 266 | 1927 | 4332 | 3167 | P → P | Personal trained set only. Global table and eligibility unverified. |
| 94 | IsPerkLocked | +87e6 | - / perk | actor perk entry +4=B present, hit calls +52f2e | 43 / 0 | 43 / 0 | 10 | 43 | 43 | P → P | Timed lock. Native presence, expiry and updates need reconciliation. |
| 95 | IsFactionReactionSet | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 96 | HasMoveToTarget | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 97 | IsPerkUnlocked | +8830 | - / perk | actor perk entry +4=B absent, hit calls +52f2e | 803 / 0 | 803 / 0 | 315 | 803 | 803 | P → P | Absence of timed lock. Same lifecycle gap. |
| 98 | True | +66f3 | - / - | push true | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 99 | False | +72de | - / - | push false | 535 / 0 | 535 / 0 | 1 | 535 | 535 | V → V | Push false. This value can be negated. |
| 100 | OnCaster | +68ae | - / - | require context +0x10 identity to resolve as Beholder or abort false | 0 / 1031 | 818 / 213 | 1 | 1023 | 203 | P → P | Explicit effect origin. +10 producer coverage incomplete. |
| 101 | HasNotRunningNano | +8571 | - / nano | actor and no running nano B | 322 / 485 | 648 / 159 | 208 | 580 | 374 | V → V | Buff ID absence with an actor. |
| 102 | HasNotRunningNanoLine | +86b2 | - / strain | actor and no running template with stat 75 or 546..550 == B | 257 / 31 | 254 / 34 | 29 | 202 | 195 | D → D | Only primary strain currently excluded. Rank 5. |
| 103 | HasNotPerk | +87c6 | - / perk | invert (including no actor) definition B and entry+0x1c clear, definition+0xc bit 0x80 selects global S(33,2) &lt; 3 table with negative entry replaced by max(0,i32(definition+0x18)), otherwise actor map | 8 / 607 | 520 / 95 | 218 | 510 | 80 | P → P | Inverse personal membership. Same global gap as 93. |
| 104 | Client literal true | +66f3 | - / - | push true | 16 / 204 | 198 / 22 | 62 | 154 | 47 | U → U | Packed keys. No authoritative relation or polarity. |
| 105 | No free ordinary inventory slots | +80e6 | - / - | actor and free == 0, free=30 minus occupied from slot 64 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 106 | Minimum free ordinary inventory slots | +8104 | - / i32 | actor and (free >= B if B>1 else free != 0), free as 105 | 173 / 19 | 186 / 6 | 16 | 192 | 189 | U → V | Hydrated ordinary placements. Grant reservations remain independent. |
| 107 | NotBitAnd | +7129 | stat / mask32 | (S(A,2) & B) == 0 | 831 / 358 | 985 / 204 | 85 | 1172 | 742 | V → V | No masked bits on provided value. Getter parity separate. |
| 108 | ObtainedItem | +66f3 | - / - | push true | 1 / 9 | 10 / 0 | 10 | 10 | 10 | P → P | Training ownership and effect bypass are existing policy. |
| 109 | Client literal true | +66f3 | - / - | push true | 5 / 20 | 23 / 2 | 15 | 25 | 16 | U → U | No server test. Unique spawn checks are separate. |
| 110 | OnFightingTarget | +6823 | - / - | select initial role 14, fail evaluation on miss | 75 / 4 | 77 / 2 | 1 | 79 | 75 | R → R | Role 14 fails in the native helper. No opponent fallback. |
| 111 | No blocking equipped vehicle | +748f | - / - | no slot 1 item advertising S(658,2)==1 | 30 / 0 | 30 / 0 | 1 | 30 | 30 | U → V | Hydrated equipment slot 1. Only explicit vehicle value 1 blocks. |
| 112 | FlyingAllowed | +754c | - / - | actor required, playfield resource +0x58 & 0x80000 clear | 142 / 4 | 66 / 80 | 1 | 146 | 75 | P → P | Project flight policy additionally restricts zones. |
| 113 | Client literal false | +72de | - / - | push false | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 114 | Actor and auxiliary subject differ on stat 33 | +7c20 | - / - | actor and auxiliary exists, auxiliary advertises 33, S(33,2) differs | 12 / 0 | 12 / 0 | 1 | 12 | 12 | U → V | Auxiliary must publish side. Gate entry, not earlier vicinity. |
| 115 | Client literal true | +66f3 | - / - | push true | 5 / 0 | 5 / 0 | 1 | 5 | 5 | U → U | Literal cannot establish permission or state. |
| 116 | Client literal true | +66f3 | - / - | push true | 1 / 0 | 1 / 0 | 1 | 1 | 1 | U → U | Literal cannot establish permission or state. |
| 117 | Client literal true | +66f3 | - / - | push true | 33 / 543 | 483 / 93 | 149 | 402 | 179 | U → U | One owned sampler path. Generic journal binding missing. |
| 118 | MustBeCastersPet | +66f3 | - / - | push true | 41 / 3 | 28 / 16 | 3 | 44 | 41 | P → P | Owner relationship policy on explicit target. |
| 119 | Current actor state flags bit two set | +8861 | - / - | actor flags +0x138 & 4 set | 16 / 0 | 15 / 1 | 1 | 16 | 16 | U → V | Current grace state, distinct from disgrace. |
| 120 | Current land-control district has a positive maximum level | +81a8 | - / - | actor, playfield, auxiliary, district at global position and i32(GetLandControlMaxLevel)>0 | 3 / 0 | 2 / 1 | 1 | 3 | 3 | U → V | Auxiliary and current grid district. Positive signed maximum. |
| 121 | MustBeInRaid | +887c | - / - | actor and manager identity type == 57001 and i32(group) >= 0 | 8 / 17 | 25 / 0 | 2 | 25 | 17 | U → V | World raid membership, including implicit first group. |
| 122 | Selected SimpleChar meets family or NPC flag condition | +88d5 | - / role | current role B must be SimpleChar with byte +0x21c set and (S(455,2)==90 or S(179,2)&2) | 3 / 0 | 0 / 3 | 1 | 3 | 3 | U → V | Explicit NPC role with family 90 or NPCFlags mask 2. |
| 123 | Client literal false | +72de | - / - | push false | 15 / 0 | 8 / 7 | 1 | 15 | 15 | U → U | Literal false under NOT could grant. Missing server decision. |
| 124 | MustBeAbleToTeleport | +891a | - / role | current role B must be SimpleChar with bytes +0x21c,+0x80 clear, flags138 & 0x20000 clear, S(194,2)!=0, testFlag(0x20) clear | 44 / 44 | 75 / 13 | 1 | 88 | 50 | P → P | Role B and actual in-play lifecycle. Two independent flag tests unresolved. |
| 125 | Selected character has no worn-slot entries | +894e | - / role | current role B must be SimpleChar with no occupied slots 0..63 | 18 / 0 | 18 / 0 | 1 | 18 | 18 | U → V | Hydrated wearable pages, including social. No backpack. |
| 126 | Actor indexed component predicate equals zero | +89c7 | unused32 / timer-category bits32 | Cached actor exists and its registered timer reference vector contains no nonnull entry whose +14 category equals B | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 127 | Client literal true | +66f3 | - / - | push true | 199 / 0 | 198 / 1 | 69 | 199 | 199 | U → U | Separate NCU effect checks do not establish this decision. |
| 128 | Client literal true | +66f3 | - / - | push true | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 129 | Current actor has fewer than 20 accepted quests | +89e7 | - / - | actor and quest vector count &lt; 20 | 0 / 9 | 9 / 0 | 1 | 9 | 9 | U → U | Incomplete journal publication vector. Cannot count safely. |
| 130 | Stat equals another stat | +8a26 | stat / stat | i32(S(A,0)) == i32(S(B,0)) | 0 / 1 | 1 / 0 | 1 | 1 | 1 | U → V | Two signed stat reads on same selected subject. |
| 131 | Stat less than another stat | +8a50 | stat / stat | i32(S(A,0)) &lt; i32(S(B,0)) | 0 / 1 | 1 / 0 | 1 | 1 | 1 | U → V | Strict signed ordering, both reads required. |
| 132 | Stat greater than another stat | +8a86 | stat / stat | i32(S(A,0)) > i32(S(B,0)) | 0 / 1 | 1 / 0 | 1 | 1 | 1 | U → V | Strict signed ordering, both reads required. |
| 133 | Stat differs from another stat | +8abc | stat / stat | i32(S(A,0)) != i32(S(B,0)) | 0 / 1 | 1 / 0 | 1 | 1 | 1 | U → V | Signed inequality, both reads required. |
| 134 | Client literal true | +66f3 | - / - | push true | 0 / 3 | 0 / 3 | 1 | 3 | 3 | U → U | Termination guard unknown. No pet-state inference. |
| 135 | MustAlliedCombat | +66f3 | - / - | push true | 0 / 9 | 0 / 9 | 1 | 9 | 9 | P → P | Allied combat policy. Native literal supplies no server truth. |
| 136 | MustNotAlliedCombat | +66f3 | - / - | push true | 339 / 5 | 329 / 15 | 2 | 304 | 299 | P → P | Inverse allied combat policy. Same limit. |
| 137 | Unsupported switch slot | +9267 | - / - | unsupported, direct evaluator failure | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 138 | Target in same team | +8c16 | - / role | failed +523b precheck passes, otherwise (role B SimpleChar and target S(6,2) nonzero and equal to current) | 1 / 0 | 1 / 0 | 1 | 1 | 1 | U → V | Resolved role, equal nonzero team. No missing-role shortcut. |
| 139 | Target outside same team | +8c16 | - / role | failed +523b precheck passes, otherwise invert (role B SimpleChar and target S(6,2) nonzero and equal to current) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 140 | Target in same raid | +8dd0 | - / role | failed +523b precheck passes, otherwise (role B SimpleChar and current raid includes target identity) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 141 | Target outside same raid | +8dd0 | - / role | failed +523b precheck passes, otherwise invert (role B SimpleChar and current raid includes target identity) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 142 | Target in same organization | +8f69 | - / role | failed +523b precheck passes, otherwise (role B SimpleChar and target S(5,2) nonzero and equal to current) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 143 | Target outside same organization | +8f69 | - / role | failed +523b precheck passes, otherwise invert (role B SimpleChar and target S(5,2) nonzero and equal to current) | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 144 | Current accepted-quest vector is empty | +8a04 | - / - | actor and quest vector count zero | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |
| 145 | Selected identity passes auxiliary actor predicate | +90ef | unused32 / signed precheck selector and raid-lock key bits32 | Current Beholder passes523b(B), cached actor exists with byte21c clear, and a published raid-lock row has word1=B and word4 different from GameTime+b4 | 0 / 0 | 0 / 0 | 0 | 0 | 0 | – | – |

## Exact inventory of the 31 outstanding IDs at baseline

The following lists include every affected typed identity, signed operand frequency and context frequency. Items are resource type 1000020 and nanos are 1040005. An en dash between IDs denotes an inclusive consecutive range. Event names are followed by the SpellData function. Roles describe the lexical selector, including instructions after a possible abort. They do not imply a successful resolution. Per-ID SHA-256 hashes cover the ordered little-endian fields type, instance, lane, group, index, function, word position, signed A and signed B. The occurrence CSV supplies the full cross-product of locations and operand data.

### 44 IsNpc

37 occurrences in 37 programs on 36 owners. Location digest `f21f5c8075d1a7e05e810c127d8bbe169a91c188ae51b856612af5432461faf0`.

- Signed operands (0, 1) × 18, (0, 2) × 13, (0, 3) × 6
- Contexts ToTriggerTargetInVicinity × 4, ToUse × 9, OnUse/53002 × 1, OnUse/53051 × 14, OnUse/53230 × 9
- Lexical roles initial × 37
- Items 280421, 280444, 280447, 280448, 281352, 281354, 282147
- Nanos 223444, 279340, 279345, 279347, 279357, 279361, 279368, 280804, 280814, 280815, 280818, 280822, 280824, 280826, 280828, 280830, 280832, 280834, 280836, 280838, 280840, 304848, 304852, 304853, 304905, 305283, 305327, 305805, 305927

### 45 IsFighting

25 occurrences in 25 programs on 17 owners. Location digest `72935cc21c59c7f5297dc6c2d4079e4346c8dbc1d78ecf5a33ac97f98c2b7e53`.

- Signed operands (0, 1) × 23, (0, 2) × 2
- Contexts ToUse × 3, OnTerminate/53051 × 1, OnTerminate/53104 × 21
- Lexical roles initial × 25
- Nanos 273383, 292129, 302813, 303350, 303569, 305333, 305334, 305353, 305388, 305409, 305412, 305436, 305450, 305529, 305809, 305903, 305931

### 70 IsFlying

5 occurrences in 5 programs on 5 owners. Location digest `9bfd9f2e623ebd44e8aee72637ce13171c9ccb9aec499d9f6f8ea0c482ab25f1`.

- Signed operands (0, 2) × 5
- Contexts ToUse × 2, ToWield × 3
- Lexical roles initial × 5
- Items 259782, 289989, 290215, 303580
- Nanos 120499

### 80 IsTowerCreateAllowed

152 occurrences in 152 programs on 152 owners. Location digest `fe93721d4fe699412f915e437d40037c84823a14df5a3cb3f7807ba4f3a0fcd6`.

- Signed operands (0, 0) × 152
- Contexts ToUse × 152
- Lexical roles initial × 152
- Items 160646, 201003, 201004, 201534–201537, 201602–201617, 202920–202923, 202928–202931, 202936–202939, 202944–202947, 202952–202955, 202960–202963, 202968–202971, 202976–202979, 202984, 202985, 202988, 202989, 202992, 202994–202997, 203002–203005, 203010–203013, 203018–203021, 203026–203029, 203034, 203035, 203038, 203039, 203042, 203044–203047, 203052–203055, 203060–203063, 203068–203071, 203076–203079, 203084, 203085, 203088, 203089, 203092, 203094, 203096, 203098, 203100, 204581, 204583, 204585, 204587, 230912–230915, 230920–230923, 230928–230931, 230936–230939, 230944–230947, 230952–230955, 230960–230963, 230968–230971, 262550, 262551

### 83 CanDisableDefenseShield

3 occurrences in 3 programs on 3 owners. Location digest `6286370088b756f66a81d136cc56110f91e972e769815c6af0b50af9458c37dc`.

- Signed operands (0, 0) × 3
- Contexts ToUse × 3
- Lexical roles initial × 3
- Items 203562, 204180, 204181

### 85 SameAsSelectedTarget

8 occurrences in 8 programs on 6 owners. Location digest `d4be9015d41caf90f13c23bb6f850572358f227357eccfc35b1811533a790187`.

- Signed operands (5, 0) × 7, (33, 0) × 1
- Contexts ToUse × 6, OnUse/53044 × 1, OnUse/53249 × 1
- Lexical roles context10 × 1, initial × 1, role_2 × 6
- Items 205224–205228, 300751

### 86 IsPlayerOrPlayerControlledPet

21 occurrences in 21 programs on 14 owners. Location digest `adfc4a704bd7bb7dc27ed97ec4a698465a77d391208c5f1d0d8e43411a7a2283`.

- Signed operands (0, 0) × 11, (0, 1) × 10
- Contexts OnEnter/53002 × 2, OnUse/53003 × 2, OnUse/53051 × 13, OnUse/53057 × 1, OnUse/53063 × 1, OnUse/53230 × 2
- Lexical roles initial × 21
- Items 225870–225874, 226531–226533, 302637, 303349
- Nanos 285266, 285267, 301153, 303335

### 88 UseLocation

27 occurrences in 27 programs on 17 owners. Location digest `3f777824aeb40354cdea268cac4de4e1be13bbb2338594c9ca4e67e9f9fd0fd7`.

- Signed operands (0, 2) × 27
- Contexts ToUse × 7, OnUse/53064 × 10, OnUse/53130 × 10
- Lexical roles initial × 25, role_2 × 2
- Items 164489, 164490, 164497, 164498, 164500, 164501, 164510–164513, 246887, 246889–246892, 281352, 282147

### 89 IsFalling

24 occurrences in 24 programs on 24 owners. Location digest `f64112ea857e590254e413b2095ace5910224f447db534dfdf9d66b8c5401653`.

- Signed operands (0, 0) × 24
- Contexts ToUse × 24
- Lexical roles initial × 24
- Items 93655, 93659, 94057, 94061, 94524, 94554, 94581, 94583, 94807, 94811, 95213, 95243, 128161–128172

### 104 Client literal true

220 occurrences in 154 programs on 47 owners. Location digest `de81c0892f1d07886019e55de2e5e0aa87770757f5483d7940077606c52e680a`.

- Signed operands (0, 1095126854) × 1, (0, 1095127617) × 3, (0, 1095190068) × 2, (0, 1095190096) × 6, (0, 1095190868) × 4, (0, 1095323726) × 12, (0, 1095390017) × 1, (0, 1095517746) × 6, (0, 1095517748) × 7, (0, 1095520335) × 6, (0, 1095648818) × 1, (0, 1095648819) × 1, (0, 1095782476) × 12, (0, 1095976499) × 7, (0, 1112296266) × 4, (0, 1112495174) × 1, (0, 1113018184) × 3, (0, 1128810570) × 4, (0, 1129137225) × 1, (0, 1145128006) × 4, (0, 1145589850) × 1, (0, 1146046546) × 2, (0, 1146242117) × 4, (0, 1146242118) × 4, (0, 1146242126) × 4, (0, 1179795783) × 2, (0, 1179928140) × 1, (0, 1196774224) × 3, (0, 1245987913) × 4, (0, 1264145477) × 4, (0, 1279346254) × 3, (0, 1279482437) × 1, (0, 1279610706) × 4, (0, 1296192322) × 4, (0, 1296319300) × 1, (0, 1296909135) × 1, (0, 1296974660) × 1, (0, 1313690436) × 2, (0, 1313690450) × 4, (0, 1330206034) × 11, (0, 1346521159) × 1, (0, 1347569998) × 2, (0, 1347635525) × 6, (0, 1347639631) × 4, (0, 1347703381) × 15, (0, 1363298903) × 2, (0, 1363628881) × 3, (0, 1380274260) × 1, (0, 1381257798) × 4, (0, 1397312838) × 3, (0, 1397770052) × 2, (0, 1397770063) × 2, (0, 1397900367) × 1, (0, 1398035289) × 1, (0, 1413762631) × 3, (0, 1413826628) × 2, (0, 1414024777) × 4, (0, 1414682443) × 4, (0, 1447183441) × 4, (0, 1447515224) × 4, (0, 1464812623) × 1, (0, 1464949062) × 4
- Contexts ToUse × 16, OnEndCollide/53051 × 2, OnEndCollide/53110 × 2, OnEnter/53026 × 4, OnEnter/53051 × 3, OnEnter/53110 × 2, OnEnter/53242 × 1, OnTerminate/53026 × 1, OnTerminate/53064 × 8, OnTerminate/53104 × 1, OnTerminate/53126 × 1, OnUse/53002 × 14, OnUse/53026 × 4, OnUse/53030 × 13, OnUse/53044 × 39, OnUse/53051 × 19, OnUse/53063 × 12, OnUse/53064 × 8, OnUse/53066 × 1, OnUse/53104 × 9, OnUse/53127 × 1, OnUse/53130 × 14, OnUse/53226 × 2, OnUse/53228 × 1, OnUse/53229 × 42
- Lexical roles initial × 79, role_2 × 4, role_3 × 137
- Items 269992, 275512, 275676–275678, 275712, 275890–275892, 276612, 281350, 281352, 281354, 281467, 281955, 282147, 283850, 283851, 285741, 287016, 287875, 287879, 287880, 289600–289602, 289609, 290891, 291088, 292145, 295800, 297044, 297052, 297243, 297257, 297284, 297366, 300527
- Nanos 285828, 287515, 287524–287526, 291122, 295887, 297247, 305464

### 106 Minimum free ordinary inventory slots

192 occurrences in 192 programs on 189 owners. Location digest `b6914bec3664d5695181f026544ae34a7db279be4b950b386158f905a62660e8`.

- Signed operands (0, 0) × 5, (0, 1) × 103, (0, 2) × 16, (0, 3) × 1, (0, 4) × 3, (0, 5) × 5, (0, 6) × 5, (0, 7) × 5, (0, 8) × 5, (0, 9) × 11, (0, 10) × 13, (0, 11) × 2, (0, 12) × 2, (0, 13) × 6, (0, 16) × 8, (0, 17) × 2
- Contexts ToUse × 172, UseItemOnItem × 1, OnEnter/53064 × 9, OnEnter/53137 × 5, OnUse/53044 × 1, OnUse/53064 × 1, OnUseItemOn/53044 × 1, OnUseItemOn/53064 × 1, OnUseItemOn/53137 × 1
- Lexical roles initial × 184, role_2 × 8
- Items 118262–118264, 205842–205844, 225624, 225625, 274208–274213, 275057, 281160, 281835, 285002, 285003, 285005–285020, 286457, 286458, 286463–286465, 290287, 294532–294539, 295728, 295999–296001, 297014, 297054, 301742, 301782–301806, 301823, 302041–302059, 302295, 302556, 302982, 303050, 303136–303141, 303181, 303267, 303427–303444, 303461, 303462, 303466, 303474–303476, 303520, 303652, 303653, 303715, 303740–303742, 303777, 304000–304006, 304059, 304063, 304280, 304490, 304492, 304502, 304559–304573, 304585, 304591, 304638, 304674, 304953–304957, 305604, 306119
- Nanos 160979, 160981, 273376, 297632, 301867

### 109 Client literal true

25 occurrences in 25 programs on 16 owners. Location digest `61fdea2c8b80acc3cca64872cee430c359b17de902e7e0efafb9b7ac0356011e`.

- Signed operands (0, 160978) × 2, (0, 265479) × 1, (0, 290938) × 2, (0, 290939) × 2, (0, 290940) × 2, (0, 290941) × 2, (0, 290942) × 2, (0, 290943) × 2, (0, 290944) × 2, (0, 290945) × 2, (0, 290946) × 2, (0, 294015) × 1, (0, 297046) × 1, (0, 297047) × 1, (0, 297274) × 1
- Contexts ToUse × 5, OnUse/53026 × 9, OnUse/53064 × 11
- Lexical roles initial × 14, role_2 × 11
- Items 290632–290640, 296805, 297049, 297050, 297156, 303393
- Nanos 160979, 295896

### 111 No blocking equipped vehicle

30 occurrences in 30 programs on 30 owners. Location digest `db295df4b171272c8b00da81acaacf02e116d03a5ab9ebc107d70cf2737f4713`.

- Signed operands (0, 0) × 30
- Contexts ToWear × 30
- Lexical roles initial × 30
- Items 88067–88078, 160439, 160440, 206136–206150, 267317

### 114 Actor and auxiliary subject differ on stat 33

12 occurrences in 12 programs on 12 owners. Location digest `562df9e50a60eabf785129b1a5ad2a378b25e622f5aaf530bb8c92df47d796b4`.

- Signed operands (0, 0) × 12
- Contexts ToTriggerTargetInVicinity × 12
- Lexical roles initial × 12
- Items 263962–263973

### 115 Client literal true

5 occurrences in 5 programs on 5 owners. Location digest `d6fed14749f2da3ebed05ea88d1f8c6a3f697d61620d1f8ba9fe2d1be67b25d5`.

- Signed operands (0, 0) × 5
- Contexts ToUse × 5
- Lexical roles initial × 5
- Items 259882, 263974–263977

### 116 Client literal true

1 occurrences in 1 programs on 1 owners. Location digest `20d24d1cc84f8277b94f118bc84a8c1713cef5cba1ef457e904a16b545dda641`.

- Signed operands (0, 0) × 1
- Contexts ToUse × 1
- Lexical roles initial × 1
- Items 259782

### 117 Client literal true

576 occurrences in 402 programs on 179 owners. Location digest `a621bf84b7ed7f00a84444ddb7c116c02aa62c443cf57843a1367aef913e9cf7`.

- Signed operands (0, 809716291) × 2, (0, 825578834) × 1, (0, 826625622) × 8, (0, 826818881) × 3, (0, 826886993) × 3, (0, 827275084) × 12, (0, 827799107) × 3, (0, 842483010) × 1, (0, 843000000) × 1, (0, 843208758) × 3, (0, 844126775) × 1, (0, 860238414) × 3, (0, 861095746) × 2, (0, 876108369) × 13, (0, 876694839) × 4, (0, 876754521) × 3, (0, 876760656) × 1, (0, 877000000) × 1, (0, 877481522) × 23, (0, 878330676) × 5, (0, 894847832) × 3, (0, 909594936) × 15, (0, 910316098) × 2, (0, 910504261) × 3, (0, 910580018) × 2, (0, 910902613) × 2, (0, 911100980) × 3, (0, 911558981) × 4, (0, 911622961) × 2, (0, 926038090) × 9, (0, 926046004) × 3, (0, 926371396) × 3, (0, 927347782) × 5, (0, 927487031) × 12, (0, 927746132) × 3, (0, 927805768) × 1, (0, 928007758) × 1, (0, 928205910) × 3, (0, 928331095) × 7, (0, 928470600) × 2, (0, 928526647) × 3, (0, 928666693) × 4, (0, 942754114) × 2, (0, 942821188) × 1, (0, 943272774) × 2, (0, 944263480) × 1, (0, 944976181) × 15, (0, 959461465) × 9, (0, 961560919) × 1, (0, 962024498) × 15, (0, 1096169553) × 1, (0, 1096239944) × 1, (0, 1110585669) × 15, (0, 1110792524) × 3, (0, 1110852425) × 4, (0, 1112365636) × 1, (0, 1113076017) × 1, (0, 1127299159) × 3, (0, 1127305543) × 3, (0, 1129531462) × 5, (0, 1144080435) × 1, (0, 1146181974) × 1, (0, 1146768986) × 4, (0, 1161056080) × 7, (0, 1161118789) × 27, (0, 1161184086) × 2, (0, 1178939705) × 3, (0, 1178947378) × 6, (0, 1179340339) × 2, (0, 1180127306) × 3, (0, 1194669396) × 3, (0, 1194678865) × 7, (0, 1196051018) × 2, (0, 1196118094) × 2, (0, 1200000000) × 1, (0, 1211318870) × 1, (0, 1211580739) × 1, (0, 1212434246) × 2, (0, 1213083735) × 4, (0, 1213282131) × 3, (0, 1213542996) × 1, (0, 1213610322) × 1, (0, 1213880153) × 5, (0, 1229207368) × 1, (0, 1230255408) × 1, (0, 1230395738) × 1, (0, 1245925712) × 7, (0, 1246253645) × 15, (0, 1246643542) × 3, (0, 1261914456) × 4, (0, 1262049847) × 6, (0, 1263027796) × 1, (0, 1264076869) × 1, (0, 1264137796) × 2, (0, 1280063316) × 4, (0, 1280066369) × 3, (0, 1295205466) × 2, (0, 1295604274) × 2, (0, 1296122166) × 12, (0, 1296449872) × 1, (0, 1296581682) × 1, (0, 1297238593) × 1, (0, 1297498958) × 1, (0, 1312897329) × 2, (0, 1312961333) × 6, (0, 1312965191) × 3, (0, 1313026650) × 6, (0, 1328830020) × 1, (0, 1330065477) × 1, (0, 1330655312) × 2, (0, 1330924116) × 6, (0, 1346718025) × 2, (0, 1347898957) × 1, (0, 1363692595) × 2, (0, 1364015414) × 1, (0, 1364022094) × 1, (0, 1364342338) × 8, (0, 1364738647) × 7, (0, 1379349558) × 6, (0, 1380734257) × 5, (0, 1381058869) × 4, (0, 1395871286) × 7, (0, 1412909892) × 5, (0, 1412968502) × 2, (0, 1413568834) × 4, (0, 1413696085) × 2, (0, 1414354738) × 3, (0, 1414549074) × 1, (0, 1430738483) × 5, (0, 1446000690) × 8, (0, 1447641649) × 1, (0, 1448364104) × 1, (0, 1448687955) × 7, (0, 1463045706) × 4, (0, 1463048281) × 1, (0, 1464943948) × 1, (0, 1465463617) × 1, (0, 1465534275) × 5, (0, 1479946820) × 3, (0, 1480673592) × 1, (0, 1481329233) × 1, (0, 1482244658) × 3, (0, 1496664630) × 3, (0, 1497451601) × 2, (0, 1497781584) × 7, (0, 1498302290) × 3, (0, 1513500724) × 3, (0, 1514950966) × 1, (0, 1515542081) × 1
- Contexts ToTriggerTargetInVicinity × 8, ToUse × 24, ToWield × 1, OnCreate/53226 × 2, OnCreate/53250 × 2, OnEndCollide/53051 × 7, OnEnter/53016 × 21, OnEnter/53026 × 13, OnEnter/53030 × 3, OnEnter/53044 × 41, OnEnter/53051 × 22, OnEnter/53057 × 1, OnEnter/53063 × 22, OnEnter/53064 × 10, OnEnter/53083 × 4, OnEnter/53226 × 13, OnEnter/53229 × 22, OnTerminate/53051 × 17, OnTerminate/53083 × 1, OnTerminate/53087 × 4, OnUse/53002 × 15, OnUse/53026 × 20, OnUse/53030 × 15, OnUse/53033 × 1, OnUse/53044 × 54, OnUse/53051 × 23, OnUse/53063 × 12, OnUse/53064 × 46, OnUse/53068 × 2, OnUse/53073 × 15, OnUse/53083 × 1, OnUse/53130 × 1, OnUse/53134 × 1, OnUse/53226 × 56, OnUse/53229 × 40, OnUse/53247 × 13, OnUse/53250 × 2, OnUseItemOn/53003 × 1, OnUseItemOn/53030 × 1, OnUseItemOn/53044 × 4, OnUseItemOn/53064 × 1, OnUseItemOn/53229 × 4, OnWear/53229 × 10
- Lexical roles initial × 497, role_2 × 79
- Items 226262, 275512, 275554, 275739, 275890–275892, 276612, 278526, 278529, 278531, 281288–281291, 282144, 283749, 283775, 283787, 284221, 284229, 284445, 284479, 284693, 284700–284702, 284954–284962, 285199, 285294, 285297, 285478, 285578, 285579, 285741, 287372, 287784, 287878, 287883, 287951, 287981, 287993, 288007–288009, 288043–288047, 288066, 288684–288689, 288715, 289398, 289573–289576, 289584, 289586, 289609, 290482, 290632–290640, 290891, 291452, 292836, 294541, 295604, 295620, 295706–295718, 295740, 295800, 296452, 296580, 297044, 297052, 297277, 297302, 297315, 297366, 300813, 301250, 302556, 302608, 302611, 302612, 303078, 303081, 303087–303092, 304059, 304063, 304591, 304953–304957
- Nanos 274356, 284385, 285473, 285557, 285566, 285573, 285576, 285577, 287958, 290667–290669, 290696–290698, 291252–291254, 291258–291260, 291268–291270, 291274–291276, 292321, 292323, 292328, 292330, 292332, 292470, 292473, 292475, 292477, 292479, 292481, 292483, 292485, 296777, 297173, 297276, 303183

### 119 Current actor state flags bit two set

16 occurrences in 16 programs on 16 owners. Location digest `df6fd68e46bf0ab7987f67322dbf3bbafbf64e9705756625db9d3a8ddf53970b`.

- Signed operands (0, 0) × 16
- Contexts ToUse × 16
- Lexical roles initial × 16
- Items 266784, 266785, 274370, 287828, 287829, 287836, 287837, 287911, 287912, 287914–287916, 287918, 289663, 289664
- Nanos 274373

### 120 Current land-control district has a positive maximum level

3 occurrences in 3 programs on 3 owners. Location digest `b6012a259873de4d0c2ca81d3bfe1da232db16cb6ce843ea9e370908d3ce89e4`.

- Signed operands (0, 0) × 3
- Contexts ToUse × 3
- Lexical roles initial × 3
- Items 259782, 274370
- Nanos 274373

### 121 MustBeInRaid

25 occurrences in 25 programs on 17 owners. Location digest `8d07da56728d2d07cbe61a79ac2f6511b1710e3dbac2a001f47d1f4474f6087b`.

- Signed operands (0, 0) × 22, (0, 1) × 3
- Contexts ToUse × 8, OnEndCollide/53026 × 1, OnEnter/53026 × 1, OnEnter/53083 × 4, OnEnter/53134 × 4, OnUse/53016 × 2, OnUse/53044 × 2, OnUse/53083 × 2, OnUse/53134 × 1
- Lexical roles initial × 25
- Items 281485, 281501, 281513, 291310, 293114, 302806, 302830–302835, 302883, 302891, 305502, 305933, 306167

### 122 Selected SimpleChar meets family or NPC flag condition

3 occurrences in 3 programs on 3 owners. Location digest `03d4b06c1bf5c186d8621402df6942f0a31d1292c602c487e021fc86b158b6c7`.

- Signed operands (0, 2) × 3
- Contexts ToUse × 3
- Lexical roles initial × 3
- Nanos 279357, 279361, 279368

### 123 Client literal false

15 occurrences in 15 programs on 15 owners. Location digest `46c084e5a12d799abc95efdbf7c6d0729ca02a03e2cc862384b5ed2eb3f35cb3`.

- Signed operands (0, 2) × 15
- Contexts ToUse × 15
- Lexical roles initial × 15
- Items 159196, 159197, 259103, 268748, 296465, 301675, 303201, 303225
- Nanos 279340, 279345, 279347, 279357, 279361, 279368, 301160

### 125 Selected character has no worn-slot entries

18 occurrences in 18 programs on 18 owners. Location digest `ff2044ae8fdd5e2487487dc0b104e214b3ff96a06d5b0c94cf97ff7c77e55b3a`.

- Signed operands (0, 2) × 18
- Contexts ToUse × 18
- Lexical roles initial × 18
- Items 296251, 296262, 296263, 296265–296270, 303362–303369, 303371

### 127 Client literal true

199 occurrences in 199 programs on 199 owners. Location digest `e532365c2cb4b431e3166f26f7ad1232275d764ee22cb657afc3fc324bb2642d`.

- Signed operands (0, 288960) × 3, (0, 288964) × 3, (0, 288965) × 3, (0, 288966) × 3, (0, 288967) × 3, (0, 288968) × 3, (0, 288969) × 3, (0, 288970) × 3, (0, 288971) × 3, (0, 288972) × 3, (0, 288973) × 3, (0, 288974) × 3, (0, 288975) × 3, (0, 288976) × 3, (0, 288977) × 3, (0, 288978) × 3, (0, 290429) × 1, (0, 292268) × 3, (0, 292269) × 3, (0, 292270) × 3, (0, 292271) × 4, (0, 292272) × 4, (0, 292273) × 3, (0, 292274) × 3, (0, 292275) × 3, (0, 292276) × 4, (0, 292277) × 4, (0, 292278) × 3, (0, 292279) × 3, (0, 292280) × 3, (0, 292281) × 3, (0, 292282) × 3, (0, 292283) × 3, (0, 292284) × 3, (0, 292285) × 4, (0, 292286) × 3, (0, 292287) × 3, (0, 292288) × 3, (0, 292289) × 3, (0, 292290) × 3, (0, 292291) × 3, (0, 292292) × 3, (0, 292293) × 3, (0, 292294) × 3, (0, 292295) × 3, (0, 292296) × 3, (0, 292297) × 3, (0, 292298) × 3, (0, 292299) × 3, (0, 292300) × 3, (0, 292301) × 3, (0, 292302) × 3, (0, 292303) × 3, (0, 292304) × 4, (0, 292305) × 3, (0, 292306) × 3, (0, 292307) × 3, (0, 292308) × 3, (0, 292309) × 3, (0, 292310) × 3, (0, 292311) × 3, (0, 296433) × 3, (0, 300554) × 2, (0, 300727) × 2, (0, 301124) × 1, (0, 301249) × 1, (0, 303383) × 1, (0, 303386) × 1, (0, 303387) × 1
- Contexts ToUse × 199
- Lexical roles initial × 198, role_3 × 1
- Items 157296, 288826–288953, 288957–288959, 288961–288963, 288979–289023, 292500, 300555, 300728, 301250, 303384, 303385, 303388, 303389, 303391, 303394–303402
- Nanos 290584

### 129 Current actor has fewer than 20 accepted quests

9 occurrences in 9 programs on 9 owners. Location digest `aaed5b3b0375771bd522d322ecafc2f941ba2dbc900f186d630752e66b89bb5e`.

- Signed operands (0, 2) × 9
- Contexts OnEnter/53064 × 9
- Lexical roles initial × 9
- Items 302556, 304059, 304063, 304591, 304953–304957

### 130 Stat equals another stat

1 occurrences in 1 programs on 1 owners. Location digest `e6d929087211a388316a872a2cba2a57b8c38b6d753b7d23b2410e19a6ae1348`.

- Signed operands (19, 21) × 1
- Contexts OnUse/53044 × 1
- Lexical roles initial × 1
- Items 287749

### 131 Stat less than another stat

1 occurrences in 1 programs on 1 owners. Location digest `626352b912885d8194fa826fb9372a86f33a55c37c4dea2c0e980542fe9c7d6b`.

- Signed operands (19, 21) × 1
- Contexts OnUse/53044 × 1
- Lexical roles initial × 1
- Items 287749

### 132 Stat greater than another stat

1 occurrences in 1 programs on 1 owners. Location digest `eaeeaf23ce85689a70d822b92b74e42a5bb7e7e9597dede5607115de473a665c`.

- Signed operands (19, 21) × 1
- Contexts OnUse/53044 × 1
- Lexical roles initial × 1
- Items 287749

### 133 Stat differs from another stat

1 occurrences in 1 programs on 1 owners. Location digest `6fd32d608bed87790efa21f0e932da16a6adf7e1b2e5213996760ba07c744f39`.

- Signed operands (19, 21) × 1
- Contexts OnUse/53044 × 1
- Lexical roles initial × 1
- Items 287749

### 134 Client literal true

3 occurrences in 3 programs on 3 owners. Location digest `3499bbb40ef4e0fadf647ca45294376ccd596f727072dd911b1ca1b01f6f4baf`.

- Signed operands (0, 1) × 3
- Contexts OnTerminate/53104 × 3
- Lexical roles initial × 3
- Nanos 302623, 302701, 302710

### 138 Target in same team

1 occurrences in 1 programs on 1 owners. Location digest `6cab5ecaa273eaccf670e6f16ca580076887a592a1a67518ee7482ede35e3dba`.

- Signed operands (0, 3) × 1
- Contexts ToUse × 1
- Lexical roles role_2 × 1
- Items 301250
