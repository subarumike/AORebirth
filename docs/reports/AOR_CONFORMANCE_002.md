# AOR-CONFORMANCE-002 — Runtime requirement interpreter

The [roadmap](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) assigns rank 2 to REQ-ROLE and REQ-SECONDARY. This change addresses subject binding, expression failure, affected callers and admission before spending. Rank 3 and later findings remain open. No gameplay data, action opcode dispatch table, movement, persistence or engine topology changed.

## Observed inputs

The source baseline is Task 001 at `0d49202f612f7d050245f02ab53820b1a267aaf8`. The read-only original-gameplay-effects reference is at Stripdown commit `9ab6b7b552f789c4f2a83f780836f70a7bd07e95`. The [audit matrix](../Audits/GhidraConformance/AOREBIRTH_REQUIREMENT_OPERATOR_MATRIX.csv) supplies the branch addresses, historical status and operand types. The counts below are from a fresh join of the post-conversion data.

| SHA-256 input or result | Digest |
|---|---|
| GameData/items.dat, identical to Task 001 | `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` |
| original_gameplay_effects/manifest.json | `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87` |
| Ordered typed programs | `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511` |
| Unique signed triples | `e2dc034f14caa656f3ca128aba3bf5d8e6ec7ffb6ad1d001125fc4a6511667b9` |
| Reproducible operand inventory CSV | `74f68a8f7a6211ed00ed26ad8f256b628c3694f32bda63b016acff283177e970` |

[The census](../../Tools/tests/requirement_conformance_census.py) joins 120,842 items and 10,965 nanos by type and ID, then compares group order, spell ordinal, function and signed words in the original export, the serialized mirror and mapped requirements. It checks target and child fields, repetitions and empty groups. All 566,242 criteria matched. Of these, 521,581 belong to items and 44,661 to nanos. There are 89,535 nonempty action programs (461,258 rows) and 41,910 nonempty effect programs (104,984 rows) on 84,593 items and 5,484 nanos. The other 41,730 templates have no requirement words. There are 25,264 distinct ordered programs, 1,136 opcode sequences and 24,460 combinations when lexical subject is included.

## Coverage

**Observed dispatch coverage.** A dedicated branch means the server has an explicit comparison, stack operation, selection or context resolver for the ID. A branch may be partial, intentionally different or explicitly reject. An absent branch cannot authorize a full evaluation. Counts measure the availability of code across contexts. They do not prove a live actor exists, that a program passes or that server semantics match the client.

| Measure | Task 001 | Task 002 scoped change |
|---|---:|---:|
| Active operator IDs | 37 / 69 (53.6232%) | 38 / 69 (55.0725%) |
| Criterion rows | 564,331 / 566,242 (99.6625%) | 564,583 / 566,242 (99.7070%) |
| Signed (opcode, A, B) combinations | 23,258 / 23,602 (98.5425%) | 23,259 / 23,602 (98.5467%) |
| Programs with all IDs present | 129,850 / 131,445 (98.7866%) | 130,102 / 131,445 (98.9783%) |
| Owners with all IDs present | 89,071 / 90,077 (98.8832%) | 89,099 / 90,077 (98.9143%) |

All six used selection operators now have explicit handling, up from five (4,144 to 4,396 selector rows). Only opcode 21 adds new dispatch. The other fixes change behavior within existing branches. The census counts 331,215 comparison rows, 216,036 logical rows, 4,396 selectors, 12,563 other predicates, 2,011 reference constants and 21 native rejects. Reference constants describe the client switch, including client stubs.

**Evidence for individual operations.** On equivalent inputs, the [prior comparison](../Audits/GhidraConformance/REQUIREMENTS.md) marked 91, 98, 99, 101 and 107 as matches. Four are used here (4,246 / 566,242 (0.7499%) rows). This pass also verifies the three postfix operators and the role-14 abort in the unfiltered template language. That gives a conservative, operation-level subset of 8 / 69 (11.5942%) used IDs and 220,361 / 566,242 (38.9164%) rows. These counts exclude all context-dependent subject mappings and do not imply every enclosing expression is correct. End-to-end semantic coverage has no defensible single percentage without the unresolved server and actor bindings.

**Binding coverage.** Independent stack replay finds 131,315 single-result programs, 84 with multiple residual operands, two with no final operands, 23 underflows and 21 native rejects. With explicit player, target, caster and a registered local item, 130,002 / 131,445 (98.9022%) programs are structurally bindable on the scoped dispatch set. This removes missing dispatch, failed role 14 and invalid stack shapes using set membership to avoid double subtraction. Actual permissions depend on state. There is no comparable pre-change abort metric because the old Boolean evaluator could turn an unsupported row into an ordinary false value.

**Working tree distinction.** Validation used the authorized checkout with 170 existing changes. Its separate, uncommitted raid branch adds opcode 121 (25 rows, 2 combinations, 17 owners). With that branch the candidate has 39 used IDs, 564,608 rows, 23,261 combinations, 130,127 programs and 89,116 owners with dedicated dispatch. The C# catalog probe deserializes every template and executes the binding pass for every nonempty program. It measured 130,027 / 131,445 (98.9212%) with these explicit roles. The test also asserts the 130,002 expectation when the raid resolver is absent. No claim of clean-checkout execution or universal semantic parity is made.

## Trace and corrections

The source for this comparison is `Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md`, lines 21–56, with `tools/original_gameplay_effects/criteria.py` and `rebuild/exports/original_gameplay_effects/criteria.json`. Gamecode +960d calls +65d8 at +962c for action vectors. The direct SpellData path calls it at +a6011 on the vector at +28. These addresses are client evidence. They do not establish who may perform a server action.

**Proven expression behavior.** The previous evaluator could substitute the initial subject, conflate a failed leaf with ordinary false, and retry malformed postfix input in another format. `ItemTemplate.EvaluateProgram` now returns true, false or abort. The public gates pass only true. OR (+72f1), AND (+7332) and NOT (+7367) consume the stack in order. Neither a previous true nor a previous false short-circuits evaluation. Failed selection, missing predicate, underflow (+9231, +9244, +9257) and unhandled dispatch (+9267) abort. NOT and OR cannot rescue them. At +9147 an empty stack succeeds and residual values are conjoined. Explicit authored child links remain separate. All mapped corpus child fields are zero. No permissive native null-initial-subject, filter or rewrite mode was introduced.

| Selector | Rows | Native evidence | Runtime binding and limits |
|---|---:|---|---|
| 18 OnTarget | 2,112 | +67db, role 3 | Explicit action or event target, including its own state resolver. No initial-subject fallback. |
| 19 OnSelf | 46 | +686b, role 1 | Restore the initial subject even after intervening selections. |
| 21 OnSecondaryItem | 252 | +6847, role 4 | Initial character's stats 82 and 83 must resolve to a current local simple item. Missing words, character identities, stale registrations and absent playfields fail. |
| 26 OnUser | 876 | +67ff, role 2, Beholder +3c | Use the caller's explicit user. Do not substitute the caster on lookup failure. |
| 100 OnCaster | 1,031 | +68ae, execution context +10 | Require an explicit origin. A missing origin cannot be recovered from the target. |
| 110 OnFightingTarget | 79 | +6823, role 14 | The helper returns null even when another target exists. All 75 action and four effect occurrences therefore abort in full evaluation. |

The roadmap groups 4,110 references for 18, 26, 100 and 110. The 4,098 template references here exclude the 12 opcode-26 placement HLOB references in the original matrix. These supplemental records are outside the requested template denominator.

Selectors change the current reader until another selector, without pushing a Boolean. The initial subject, actor performing an action, selected target, execution origin and secondary item are separate inputs. A real caller may supply the same character in multiple roles. The original +21ff → +1fba common filter checks matching +60 fields and a clear +80 byte. Exact parity between these checks and server lifetime or playfield checks, between +3c and every supplied user, or between +10 and every origin is **unverified**.

**Secondary item scope.** The 42 static controls use 252 OnUse criteria programs (168 on 53044 and 84 on 53051). They select the secondary item, test stat 33 against 0 or 1 and return to the user for stat 668. See also `Docs/evidence/AO_PVP_CORPUS_043.md`, line 114. The registry check uses both identity words and the live actor. No identity is synthesized from the clicked object, an inventory slot or a secondary template number. Production of those words for every activation is unresolved. The tests prove resolution under supplied inputs, without enabling tower or control gameplay.

**Production paths.** `ItemsDatReader.Read` → `DatItemMapper.ToTemplate` → `ItemAction.Requirements` or `ItemSpell.Requirements` → `ItemTemplate` → the selected subject's scalar reader and state resolver. The fold also supplies action failure diagnostics. Identity comparison 50 is restricted to the sole observed pair (1, 3) across 54 rows. Missing identity cannot satisfy negation. Derived AMS and NPC hate-list reads now require a stat comparison so an unrelated opcode with that first word cannot be treated as a known false. Signed comparisons and the existing event-owned Rnd, LastRnd and secondary-template reads remain distinct.

* Item use, active perks and nano cast checks bind OnUse programs before the charge, cooldown or nano cost. OnUse and OnUseItemOn check all sibling programs before execution, including the early destroy path. The binding pass skips scalar comparisons and event rolls. A normal false condition is still evaluated at its proper point. A missing dispatch or subject blocks the invocation.
* Nano child gates start on the candidate and preserve the original caster. Paid recipient checks retain the separate caster-threshold waiver, validate the provider's dispatch and reject an unbindable effect before payment. Direct effects receive their source from item, command, static and area callers when available. A modifier that already passed its contextual gate no longer repeats that test with stats alone. Ordinary rebase still evaluates its own rows.
* Area effect signal reads take place in order on a pending mask. A Boolean result commits consumption, including ordinary false. An abort leaves the original signal available. Static transition condition grammar and its existing consumption rules remain separate.
* Wear, playshift, encounter, training, stat rebuild and periodic effects keep their existing owners. A caller supplying only stats cannot implicitly authorize a missing role or predicate. Full service delivery, every buff lifecycle and live client behavior remain unverified.

## Task 001 regression evidence

[The restored programs](AOR_CONFORMANCE_001.md) enter through the actual reader, mapper and `MeetsActionRequirements`. These cases cover all 14 programs and 18 original words.

| Template identities | Interpreter checks |
|---|---|
| 81797 Clan Member Chip - Omni Style | Use succeeds only on side 2 among 1, 2, 3. |
| 160646 LC - testcontroller | Missing or false tower permission rejects. With an explicit test resolver the expansion-bit and tower conjunction accepts 1 and 3 and rejects 0 and 2. Production still has no tower grant. |
| 205407–205410 and 209562–209567 Knut multitemplate test1 | Wear fails below and at each Psychology threshold and passes one above. |
| 213967 and 213968 Gloves of High Sensation | Both strict Intelligence and Sense tests must pass. Test each equality independently and both above. |

The tests also cover eager nested signed comparisons, integer limits, residual AND, malformed input, omitted roles, target state isolation, selector persistence, denied sibling effects before any random roll or mutation, modifier origin, outside-service projection and signal consumption. The previous assertions for link-only underflow and residual operands were reconciled to the independent +65d8 evidence.

## Validation results

| Gate | Observed result |
|---|---|
| Independent census | PASS. 131,807 templates, 566,242 words and 23,602 signed triples. No ordering or operand drift. |
| Focused runtime regression | PASS. 62 passed, zero failed, zero skipped. Includes all Task 001 programs. |
| Wider applicable suite before edits | 500 passed, 39 failed, 12 skipped, 551 total. |
| Same filter after edits | 519 passed, 39 failed, 12 skipped, 570 total. All 19 additional cases passed. |
| Supplemental eligibility, placement, trap and teleport checks | 31 passed, one failure after the eligibility check. See the Wetlands fixture below. |
| Architecture | PASS. 43/43 mutation tests, 216 inherited findings, zero introduced. Enforcement compared runtime sources with Task 001. The separate template census checked the data. |
| Windows development build | PASS. Chat, Login, World and Zone compiled and all four outputs verified. Existing dependency and analyzer warnings remain. |
| Git | Staged and working-tree whitespace checks passed. Existing WORKFLOW.md line-ending warning only. The 17 selected files exclude unrelated edits in four overlapping files. |

The focused and wider filters overlap. Do not sum their totals. The four-engine check runs in the same owning checkout with its existing local modifications, including the unrelated travel policy. Only Task 002 changes are selected for the local commit.

All 39 baseline cases reappeared. The comparison used the test name including data arguments, the first 310 characters of the failure message and the first ZoneEngine stack frame without its line number. No case was added, removed or changed under that comparison. These remain failing tests, including failures in related subsystems. They limit any claim about complete delivery to a live actor.

| First frame or failing assertion group | Cases | Baseline examples |
|---|---:|---|
| Playfield.QueueRebase | 10 | Null reference during buff or perk fixture setup, including the target running-nano integration case |
| Playfield.FightModeOf | 4 | Null reference on combat and target paths |
| Playfield.GetRequiredService | 9 | Item use fixtures lack IGameData registration |
| BuffRepairIntegrationTests and Buff.Create | 2 | Non-repeating count and NCU admission |
| CastNanoTests | 7 | Nested, pet, team, aura and area delivery assertions |
| FriendlyItemUseTests | 3 | Missing patient, self permission and world-object routing |
| InventoryActionTests | 2 | Delete and unsupported function results |
| NanoCastRulesTests and NpcEquipmentTests | 2 | UniqueItemHeld feedback and weapon instance |

**Inherited governance issue.** All three input hashes match [the recorded validation](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). `Tools/tests/test_patch_mode_governance.py:147` reports that the storage paragraph at `docs/project/BUILD_RELEASE_CONTRACT.md:202–205` is absent from the corresponding working AGENTS.md section. Reused the existing failure under project policy. No policy, storage, deployment or unrelated fixture changes. The aggregate clean-proposal gate is outside this dirty development checkout. No push, deployment or client test was performed.

**Additional fixture failure, outside the paired run.** `TeleportFunctionTests.PassageToTheWetlandsTeleportsWhenShadowlandsExpansionIsSet` passed the expansion check and reached `ItemUseFunctions.Teleport`. Destination admission then threw a NullReferenceException at `Playfield.TryAcquireAdmission`, line 434. `TeleportFunctionTests.BlankPlayfield` uses `GetUninitializedObject` and leaves the constructor-initialized `_lifecycleSync` lock unset. The fixture, field initializer, lock site and reached teleport path are present at the Task 001 baseline. This is source evidence of a pre-existing fixture defect. The supplemental filter ran only on the candidate. The expansion-denial and invalid-destination controls passed. Successful transport in that fixture remains unverified.

## Changed files

Under `AORebirth/Server/ZoneEngine_New/Core/` the change touches these existing owners.

* `Inventory/ItemTemplate.cs`, `Inventory/Item.cs` and `Inventory/StatModifierSpells.cs`
* `Entities/Character.cs`, `Entities/NpcCharacter.cs`, `Entities/Player.cs`, `Entities/Player.WorldKillXp.cs` and `Entities/StaticDynel.cs`
* `Nanos/NanoRuntime.cs` and `Nanos/NanoCastFunctions.cs`
* `MessageHandlers/GenericCmdMessageHandler.cs` and `WorldSimulation/AreaTriggerService.cs`

The regression files under `AORebirth/Server/ZoneEngine_New.Tests/` are `RequirementRoleTests.cs`, `RequirementExpressionTests.cs` and `ItemsDatCompressionCompatibilityTests.cs`. The other files are `Tools/tests/requirement_conformance_census.py` and this report.

## Reproduction and validation

Automated Windows development checks used the repository feature wrapper and a monitored development lease for the census and architecture checks. The host storage preflight passed with 2 GiB projected on C and 8 GiB on D, preserving the 50 GiB floor. Scratch is leased and retired by the existing runner. The wrapper timeout is 720 seconds per operation. The census has a 240-second limit. Guard build, self-test and enforcement limits are 180, 180 and 390 seconds. No release receipt or manual acceptance is implied.

To reproduce, substitute the read-only evidence root and a new lease-local CSV path. The comma-separated dispatch sets were reviewed against the baseline and scoped candidate. They are explicit inputs so this command can be rerun without using the working tree's separate raid change as the baseline. The CSV contains every signed operand combination, occurrence counts, distinct program and owner counts and lexical role frequencies. Its digest is above.

```powershell
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root "$EvidenceRoot" --before 0,1,2,3,4,18,19,20,22,24,26,31,32,33,34,35,36,42,50,66,75,91,92,93,94,97,98,99,100,101,102,103,107,108,110,112,118,124,135,136 --after 0,1,2,3,4,18,19,20,21,22,24,26,31,32,33,34,35,36,42,50,66,75,91,92,93,94,97,98,99,100,101,102,103,107,108,110,112,118,124,135,136 --operands "$Scratch/operands.csv"
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~RequirementExpressionTests|FullyQualifiedName~RequirementRoleTests|FullyQualifiedName~LosslessItemConversionTests|FullyQualifiedName~ConditionalSpellEventTests|FullyQualifiedName~AreaTriggerTests"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~Requirement|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests"'
cmd.exe /d /c 'tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"'
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test "$PWD"
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce "$PWD" 0d49202f612f7d050245f02ab53820b1a267aaf8
git diff --check
git diff --cached --check
git status --short --untracked-files=all
```

## Remaining semantics

**Unresolved dispatch.** 44, 45, 70, 80, 83, 85, 86, 88, 89, 104, 106, 109, 111, 114, 115, 116, 117, 119, 120, 121, 122, 123, 125, 127, 129, 130, 131, 132, 133, 134, 138. These 31 used IDs account for 1,659 rows, 343 signed triples, 1,343 programs and 978 owners on the scoped commit. This includes 21 rows of 86 that the client itself rejects. A client literal true does not establish server-side authorization. A server-side grant for those stubs would require independent evidence.

**Unresolved equivalence.** Branch presence alone does not settle stat mode, client filter and rewrite flags, cached comparison guards, target acquisition, pet or team state, teleport eligibility, tower authority or the secondary identity producer. Retain the project flight policy. The #22 mask mismatch, prospective equipment checks, alternate strains and later roadmap items stay open. No change here authorizes the next task.

## Complete operator matrix

The 146 switch slots below include all 69 used operators. Counts are occurrences in actions and effects, then occurrences on items and nanos. Pairs are distinct signed (A, B) tuples for that opcode. Scoped pairs also distinguish lexical selection, even on paths that would abort. Programs and owners are distinct per row and overlap across rows. A dash in the operand column means the branch has no established use for that word. The inventory still counts its exact bits. The branch column is a Gamecode RVA.

Before and after describe scoped server dispatch. Absent means no dedicated branch, including absent before where a generic false could be inverted. Other unchanged labels carry the historical audit's comparison classification, including intentional differences and unknown client authority. Changed labels describe only the verified behavior in this pass. Each unresolved leaf in a full program now aborts.

| ID | Name or reference operation | Branch | A / B | Action | Effect | Item | Nano | Pairs | Scoped pairs | Programs | Owners | Before | After |
|---:|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 0 | EqualTo | 0x68fa | stat / bits32 | 31449 | 47204 | 69580 | 9073 | 1005 | 1089 | 50249 | 22060 | partial | partial |
| 1 | LessThan | 0x7065 | stat / i32 | 206 | 5815 | 4058 | 1963 | 833 | 942 | 5696 | 3075 | partial | partial |
| 2 | GreaterThan | 0x71f7 | stat / i32 | 219142 | 9375 | 216713 | 11804 | 17324 | 17452 | 93272 | 85299 | partial | partial |
| 3 | Or | 0x72f1 | - / - | 7575 | 3765 | 9507 | 1833 | 2 | 5 | 5097 | 3577 | partial | eager OR |
| 4 | And | 0x7332 | - / - | 177648 | 25312 | 188262 | 14698 | 5 | 10 | 102582 | 83878 | partial | eager AND |
| 5 | TimeLess | 0x738b | - / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 6 | TimeLarger | 0x73a7 | - / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 7 | ItemHas | 0x73c3 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 8 | ItemHasnot | 0x7429 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 9 | Id | 0x75a2 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 10 | TargetId | 0x79ea | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 11 | TargetSignal | 0x79fb | mask32 / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 12 | TargetStat | 0x7a5e | stat / bits32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 13 | PrimaryItem | 0x75c4 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 14 | SecondaryItem | 0x7615 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 15 | AreaZMinMax | 0x7831 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 16 | User | 0x7882 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 17 | ItemAnim | 0x7a9a | u32 / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 18 | OnTarget | 0x67db | - / - | 654 | 1458 | 1708 | 404 | 4 | 4 | 2109 | 883 | mismatch | target or abort |
| 19 | OnSelf | 0x686b | - / - | 10 | 36 | 17 | 29 | 1 | 1 | 46 | 29 | partial | restore initial |
| 20 | Signal | 0x7a30 | mask32 / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | partial | partial |
| 21 | OnSecondaryItem | 0x6847 | - / - | 0 | 252 | 252 | 0 | 1 | 1 | 252 | 42 | absent | identity or abort |
| 22 | BitAnd | 0x717a | stat / mask32 | 13762 | 736 | 13141 | 1357 | 96 | 105 | 13234 | 11956 | mismatch | mismatch |
| 23 | BitOr | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 24 | Unequal | 0x6f20 | stat / bits32 | 763 | 1570 | 2019 | 314 | 86 | 98 | 2078 | 1187 | partial | partial |
| 25 | Illegal | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 26 | OnUser | 0x67ff | - / - | 28 | 848 | 834 | 42 | 1 | 1 | 867 | 218 | mismatch | explicit user |
| 27 | OnValidTarget | 0x7ac8 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 28 | OnInvalidTarget | 0x7ac8 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 29 | OnValidUser | 0x7aea | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 30 | OnInvalidUser | 0x7aea | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 31 | HasWornItem | 0x7400 | - / item | 52 | 3 | 44 | 11 | 53 | 53 | 46 | 45 | mismatch | mismatch |
| 32 | HasNotWornItem | 0x7466 | - / item | 620 | 2 | 622 | 0 | 55 | 55 | 55 | 55 | mismatch | mismatch |
| 33 | HasWieldedItem | 0x741c | - / item | 73 | 117 | 128 | 62 | 58 | 58 | 110 | 42 | mismatch | mismatch |
| 34 | HasNotWieldedItem | 0x7482 | - / item | 104 | 51 | 155 | 0 | 85 | 85 | 65 | 64 | mismatch | mismatch |
| 35 | HasFormula | 0x7eb6 | - / nano | 6 | 3 | 5 | 4 | 6 | 6 | 9 | 8 | partial | partial |
| 36 | HasNotFormula | 0x7f85 | - / nano | 489 | 14 | 503 | 0 | 479 | 479 | 503 | 503 | partial | partial |
| 37 | OnGeneralBeholder | 0x688f | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 38 | IsValid | 0x7b06 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 39 | IsInvalid | 0x7b19 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 40 | IsAlive | 0x7b2c | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 41 | IsWithinVicinity | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 42 | Not | 0x7367 | - / - | 479 | 1257 | 1188 | 548 | 5 | 8 | 1715 | 1022 | partial | NOT retains abort |
| 43 | IsWithinWeaponrange | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 44 | IsNpc | 0x7c73 | - / role | 13 | 24 | 7 | 30 | 3 | 3 | 37 | 36 | absent | absent |
| 45 | IsFighting | 0x66f3 | - / - | 3 | 22 | 0 | 25 | 2 | 2 | 25 | 17 | absent | absent |
| 46 | IsAttacked | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 47 | IsAnyoneLooking | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 48 | IsFoe | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 49 | IsInDungeon | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 50 | IsSameAs | 0x8ae6 | role / role | 54 | 0 | 0 | 54 | 1 | 1 | 54 | 54 | partial | 1 vs 3 only |
| 51 | DistanceTo | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 52 | IsInNoFightingArea | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 53 | TemplateCompare | 0x78c7 | u32 / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 54 | MinMaxLevelCompare | 0x7976 | u32 / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 55 | Subject vehicle X within integer bounds | 0x767f | u32 / i32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 56 | Subject dynel Z within integer bounds | 0x76da | u32 / i32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 57 | MonsterTemplate | 0x803c | type / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 58 | HasMaster | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 59 | CanExecuteFormulaIOnTarget | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 60 | AreaTargetInVicinity | 0x7729 | type / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 61 | IsUnderHeavyAttack | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 62 | IsLocationOk | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 63 | IsNotTooHighLevel | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 64 | HasChangedRoomWhileFighting | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 65 | KullNumberOf | 0x72de | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 66 | TestNumPets | 0x7ca7 | - / i32 | 354 | 62 | 177 | 239 | 8 | 8 | 391 | 330 | partial | partial |
| 67 | NumberOfItems | 0x7642 | - / bits32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 68 | PrimaryTemplate | 0x766d | - / bits32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 69 | IsTeleporting | 0x7ba8 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 70 | IsFlying | 0x7bdd | - / role | 5 | 0 | 4 | 1 | 1 | 1 | 5 | 5 | absent | absent |
| 71 | ScanForStat | 0x805e | stat / bits32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 72 | HasMeOnPetList | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 73 | TrickleDownLarger | 0x66f3 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 74 | TrickleDownLess | 0x66f3 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 75 | IsPetOverEquipped | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | unknown | unknown |
| 76 | HasPetPendingNanoFormula | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 77 | IsPet | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 78 | Unsupported switch slot | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 79 | CanAttackChar | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 80 | IsTowerCreateAllowed | 0x824c | - / - | 152 | 0 | 152 | 0 | 1 | 1 | 152 | 152 | absent | absent |
| 81 | InventorySlotIsFull | 0x807c | - / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 82 | InventorySlotIsEmpty | 0x80b1 | - / instance | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 83 | CanDisableDefenseShield | 0x82db | - / - | 3 | 0 | 3 | 0 | 1 | 1 | 3 | 3 | absent | absent |
| 84 | IsNpcOrNpcControlledPet | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 85 | SameAsSelectedTarget | 0x8354 | stat / - | 6 | 2 | 8 | 0 | 2 | 4 | 8 | 6 | absent | absent |
| 86 | IsPlayerOrPlayerControlledPet | 0x9267 | - / - | 0 | 21 | 13 | 8 | 2 | 2 | 21 | 14 | absent | absent |
| 87 | HasEnteredNonPvpZone | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 88 | UseLocation | 0x842f | - / mask8 | 7 | 20 | 27 | 0 | 1 | 2 | 27 | 17 | absent | absent |
| 89 | IsFalling | 0x844d | - / - | 24 | 0 | 24 | 0 | 1 | 1 | 24 | 24 | absent | absent |
| 90 | IsOnDifferentPlayfield | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 91 | HasRunningNano | 0x8496 | - / nano | 300 | 1415 | 1163 | 552 | 300 | 320 | 1571 | 671 | match | match |
| 92 | HasRunningNanoLine | 0x8605 | - / strain | 175 | 398 | 208 | 365 | 38 | 46 | 542 | 378 | mismatch | mismatch |
| 93 | HasPerk | 0x8750 | - / perk | 3123 | 1793 | 4650 | 266 | 1927 | 2298 | 4332 | 3167 | partial | partial |
| 94 | IsPerkLocked | 0x87e6 | - / perk | 43 | 0 | 43 | 0 | 10 | 10 | 43 | 43 | partial | partial |
| 95 | IsFactionReactionSet | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 96 | HasMoveToTarget | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 97 | IsPerkUnlocked | 0x8830 | - / perk | 803 | 0 | 803 | 0 | 315 | 315 | 803 | 803 | partial | partial |
| 98 | True | 0x66f3 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | match | match |
| 99 | False | 0x72de | - / - | 535 | 0 | 535 | 0 | 1 | 1 | 535 | 535 | match | match |
| 100 | OnCaster | 0x68ae | - / - | 0 | 1031 | 818 | 213 | 1 | 1 | 1023 | 203 | mismatch | explicit caster |
| 101 | HasNotRunningNano | 0x8571 | - / nano | 322 | 485 | 648 | 159 | 208 | 215 | 580 | 374 | match | match |
| 102 | HasNotRunningNanoLine | 0x86b2 | - / strain | 257 | 31 | 254 | 34 | 29 | 30 | 202 | 195 | mismatch | mismatch |
| 103 | HasNotPerk | 0x87c6 | - / perk | 8 | 607 | 520 | 95 | 218 | 238 | 510 | 80 | partial | partial |
| 104 | Client literal true | 0x66f3 | - / - | 16 | 204 | 198 | 22 | 62 | 98 | 154 | 47 | absent | absent |
| 105 | No free ordinary inventory slots | 0x80e6 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 106 | Minimum free ordinary inventory slots | 0x8104 | - / i32 | 173 | 19 | 186 | 6 | 16 | 18 | 192 | 189 | absent | absent |
| 107 | NotBitAnd | 0x7129 | stat / mask32 | 831 | 358 | 985 | 204 | 85 | 88 | 1172 | 742 | match | match |
| 108 | ObtainedItem | 0x66f3 | - / - | 1 | 9 | 10 | 0 | 10 | 10 | 10 | 10 | partial | partial |
| 109 | Client literal true | 0x66f3 | - / - | 5 | 20 | 23 | 2 | 15 | 24 | 25 | 16 | absent | absent |
| 110 | OnFightingTarget | 0x6823 | - / - | 75 | 4 | 77 | 2 | 1 | 1 | 79 | 75 | mismatch | abort |
| 111 | No blocking equipped vehicle | 0x748f | - / - | 30 | 0 | 30 | 0 | 1 | 1 | 30 | 30 | absent | absent |
| 112 | FlyingAllowed | 0x754c | - / - | 142 | 4 | 66 | 80 | 1 | 1 | 146 | 75 | intentional | intentional |
| 113 | Client literal false | 0x72de | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 114 | Actor and auxiliary subject differ on stat 33 | 0x7c20 | - / - | 12 | 0 | 12 | 0 | 1 | 1 | 12 | 12 | absent | absent |
| 115 | Client literal true | 0x66f3 | - / - | 5 | 0 | 5 | 0 | 1 | 1 | 5 | 5 | absent | absent |
| 116 | Client literal true | 0x66f3 | - / - | 1 | 0 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 117 | Client literal true | 0x66f3 | - / - | 33 | 543 | 483 | 93 | 149 | 170 | 402 | 179 | absent | absent |
| 118 | MustBeCastersPet | 0x66f3 | - / - | 41 | 3 | 28 | 16 | 3 | 4 | 44 | 41 | unknown | unknown |
| 119 | Current actor state flags bit two set | 0x8861 | - / - | 16 | 0 | 15 | 1 | 1 | 1 | 16 | 16 | absent | absent |
| 120 | Current land-control district has a positive maximum level | 0x81a8 | - / - | 3 | 0 | 2 | 1 | 1 | 1 | 3 | 3 | absent | absent |
| 121 | MustBeInRaid | 0x887c | - / - | 8 | 17 | 25 | 0 | 2 | 2 | 25 | 17 | absent | absent |
| 122 | Selected SimpleChar meets family or NPC flag condition | 0x88d5 | - / role | 3 | 0 | 0 | 3 | 1 | 1 | 3 | 3 | absent | absent |
| 123 | Client literal false | 0x72de | - / - | 15 | 0 | 8 | 7 | 1 | 1 | 15 | 15 | absent | absent |
| 124 | MustBeAbleToTeleport | 0x891a | - / role | 44 | 44 | 75 | 13 | 1 | 1 | 88 | 50 | mismatch | mismatch |
| 125 | Selected character has no worn-slot entries | 0x894e | - / role | 18 | 0 | 18 | 0 | 1 | 1 | 18 | 18 | absent | absent |
| 126 | Actor indexed component predicate equals zero | 0x89c7 | - / u32 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 127 | Client literal true | 0x66f3 | - / - | 199 | 0 | 198 | 1 | 69 | 69 | 199 | 199 | absent | absent |
| 128 | Client literal true | 0x66f3 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 129 | Current actor has fewer than 20 accepted quests | 0x89e7 | - / - | 0 | 9 | 9 | 0 | 1 | 1 | 9 | 9 | absent | absent |
| 130 | Stat equals another stat | 0x8a26 | stat / stat | 0 | 1 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 131 | Stat less than another stat | 0x8a50 | stat / stat | 0 | 1 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 132 | Stat greater than another stat | 0x8a86 | stat / stat | 0 | 1 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 133 | Stat differs from another stat | 0x8abc | stat / stat | 0 | 1 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 134 | Client literal true | 0x66f3 | - / - | 0 | 3 | 0 | 3 | 1 | 1 | 3 | 3 | absent | absent |
| 135 | MustAlliedCombat | 0x66f3 | - / - | 0 | 9 | 0 | 9 | 1 | 1 | 9 | 9 | unknown | unknown |
| 136 | MustNotAlliedCombat | 0x66f3 | - / - | 339 | 5 | 329 | 15 | 2 | 5 | 304 | 299 | unknown | unknown |
| 137 | Unsupported switch slot | 0x9267 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 138 | Target in same team | 0x8c16 | - / role | 1 | 0 | 1 | 0 | 1 | 1 | 1 | 1 | absent | absent |
| 139 | Target outside same team | 0x8c16 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 140 | Target in same raid | 0x8dd0 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 141 | Target outside same raid | 0x8dd0 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 142 | Target in same organization | 0x8f69 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 143 | Target outside same organization | 0x8f69 | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 144 | Current accepted-quest vector is empty | 0x8a04 | - / - | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
| 145 | Selected identity passes auxiliary actor predicate | 0x90ef | - / role | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | absent | absent |
