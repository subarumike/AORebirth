# AOR-EFFECT-CONFORMANCE-001 — SpellData execution coverage and gameplay impact

**Baseline** `18ff3a72a5b915cd509686a992bebccb9249cf29`, the deployed public source named for this audit. The integration worktree is `codex/aor-effect-conformance-001`. This commit contains audit artifacts and test tooling. Production source, canonical GameData, packed meshes, schemas and the separate Progression 001 branch retain their original revisions.

## Findings

The canonical template corpus and the original archive reconcile to **131,807 templates and 425,868 SpellData rows**. Another **3,967 instructions** belong to environment resources. The audit counts the template and supplemental domains separately, then joins them into one original opcode inventory. The current interpreter has usable implementations for core item effects, stat modifiers, nano execution, combat effects, banking, inventory and a number of world interactions. A direct handler count substantially overstates what happens when a particular event, recipient, caller or owner fails to reach it. Passes in controlled scenes establish their observed state changes. The original server's complete gameplay contract remains unresolved for most effect families.

**PROVEN:** Opcode 53139 on template **118128, Dummy questbooth startup noselect use**, rejects the authored bit index 179 in AORebirth. The original client's `Gamecode+a8a65` shifts by `179 & 31`, selecting bit 19 if the stat exists. The row is one of 671 SetFlag occurrences. Its normal player reachability is unverified. The controlled actor had the stat present at value 100. The native branch produces 524,388 and the AORebirth dispatcher retains 100. The 53033 source-to-canonical crosswalk exposes seven authored ApplyOn changes. Investigation 024 recovered a client preparation rule that could account for them. The audit preserves them as differences pending an exact caller/cache comparison.

**OBSERVED in production code paths under fixtures:** **269497 Resolves Mission GR1U** and **275339 Magma Leet Useitem** reach the standard use executor and produce no action, health/nano/position mutation or publication. The scoped tests show missing generic SolveQuest and KnockBack dispatch. They do not measure original mission acceptance or knockback physics. **116648 Map - Broken Shores** sets the intended recipient’s bit and leaves the other actor unchanged at the dispatcher. **267311 Improved Red Tape** publishes its scoped percentage modifier to its owner and removes it on expiration. The server can resolve Machete Slice 266726 to the event recipient when the caster has no fighting target. The controlled test exercises that result separately from PvP damage admission.

**PROVEN at load/admission boundaries:** All 3,944 original placement instructions have a matching canonical aggregate decoded by the production reader. The 630 canonical placement files contain 12,627 dynels, including 3,144 with modifiers. The ordinary adapter copies 1,815 effect rows into its accepted lists, and the separate portal/walk-in probe reads 2,107 rows. The adapters can overlap and these counts must not be added as completed effect coverage. The original export and production placement reader also agree across all 49 event/opcode buckets. These totals alone do not certify every placement operand or individual row activation. One of five original state-machine resources is present in canonical `ObjectStateMachines.json`. Its eight entry rows match by state/ordinal/opcode and all four common words. Five positional rows are exact and three string operands differ only by stripping the native trailing NUL. Fifteen original entry effects in resources 1, 7, 8 and 9 lack matching canonical state definitions. The authored Crypt resource 200964 has its explicit initial-state and queue policy. Native 54001 timers are a separate instruction family and are not added to 3,967.

## Corpus and evidence

| Population | Count |
| --- | ---: |
| Item templates / nano templates | 120,842 / 10,965 |
| Original template SpellData / state-entry / placement rows | 425,868 / 23 / 3,944 |
| Original registered layouts / registry identifiers | 236 / 241 |
| Used opcodes, templates only / all sources | 124 / 134 |
| Raw unique operand combinations, templates / all sources | 76,744 / 79,449 |
| Unique combinations including common words, templates / all sources | 83,508 / 86,247 |
| SpellList event IDs with rows in templates / templates plus placements | 18 / 19 |
| Repeated identical source rows in their own list | 621 |
| Rows with their own criteria, templates / all sources | 41,910 / 43,134 |
| Typed child reference candidates / unresolved targets | 32,424 / 2,291 |

The current `items.dat` SHA-256 is `3d497d4d87b8ceb91d76356eb6fa024644a2a00a2e0e5dfa82345a508f3d1070`. The independent 024 and 050 export manifests verified at `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87` and `6f6fe0c830a9c63f70b345763c7860bf67f363c00bd8550fed1498517eff6200`. AO Stripdown remains read-only at `e08f4fde3bcbbf28fc315a53b284f2a1fbfbc24a`. Original inputs were the checked 024 template archive and environment export and the 050 registry, corpus, graph, context and reader exports. Visual effect IDs and SpellData opcodes live in distinct namespaces.

The comparator joins original resource-order data to canonical typed identity, event and ordinal, then checks mirror and runtime opcode, record version, ordered criteria and all four common words. It preserves duplicates. Across the template corpus 338,220 positional operands agree and 87,648 differ under the already documented rectangular projection. Those differences break down into 56,761 configured skips, 20,981 hash conversions, 6,513 string trims, 3,155 combined skip/hash, 237 combined skip/trim and one hash/trim. These are conversion categories. Operand loss from a configured projection still needs an independent runtime consumer comparison. The 39,605 zero spell-kind headers become template IDs, and 32 empty action/event groups retained by the mirror are omitted from the projection. Ten template TargetList values differ from the prevalent value 9. The runtime preserves common word 35 but the generic item executor uses ApplyOn and the supplied actors. The native state binding at `Gamecode+25f7` reads word 35 as a list key. The ten authored exceptions require owner-specific comparison. For each affected nano with an effect row, the binding inventory retains authored strain cells and the distinct six-slot requirement view, including missing versus zero.

### SpellList events

The event table uses the native SpellList namespace. A state-entry locator has no SpellList event. The native trigger and action-group enums reuse numeric values for different purposes.

| SpellList ID | Native name | Template rows | Placement rows |
| ---: | --- | ---: | ---: |
| 0 | Use | 96,505 | 561 |
| 3 | Collide | 202 | 1,209 |
| 4 | UseItemOnTarget | 373 | 36 |
| 5 | Attack | 2,267 | 0 |
| 7 | OnCombineItem | 12 | 0 |
| 10 | Init | 36,074 | 0 |
| 14 | Equip | 282,823 | 0 |
| 15 | UseFailed | 20 | 0 |
| 16 | Pass | 793 | 2,107 |
| 17 | AutoSelect | 0 | 31 |
| 18 | Open | 9 | 0 |
| 20 | OnDeath | 4,662 | 0 |
| 21 | OnSpawnItem | 2 | 0 |
| 23 | EndCollide | 26 | 0 |
| 24 | VicinityFriendly | 339 | 0 |
| 25 | VicinityHostile | 227 | 0 |
| 26 | PersonalBuffs | 861 | 0 |
| 27 | Unlabelled in native map | 662 | 0 |
| 28 | OnCancel | 11 | 0 |

The registry contains 30 native SpellList names, including unused slots and sentinels. ID 17 appears only in the placement population. The 23 state-entry rows stay outside this table.

### Original execution contracts

- **Descriptor and admission.** `GameData+fb0a` registers operand descriptors. `Gamecode+a57a0` gates ordinary admission; `+a5f4b` ticks and dispatches. The 050 reader ledger has 166 non-default branches, 161 distinct first-call targets and 41 targets that return immediately. It recovers 197 direct descriptor sites, branches, 236 layouts and typed storage without certifying unavailable server handlers. Of 521 fixed local operand roles, 61 are proven, seven partial and 453 unknown. The 241 native registry grades are 3 proven, 162 partial and 76 unknown. [Opcode matrix](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv)
- **Target ownership and failure.** `Gamecode+26d0` selects the supplied subject for ApplyOn 3, the receiver’s linked actor for 2 and a separately resolved fighting or selected actor for 14 or 23. Missing 2/3 can end a native list. Failure of the resolved sublink for 14/23 skips its row. Reversal can substitute the peer in a particular branch. The selector alone establishes neither area nor team membership. 024 documents the whole-list conditional filter, and 050 separates source and child lists and rearming. AORebirth’s `AreaTriggerService` already refuses unresolved remote chains. The shared item/nano character executor uses a separate `fighting ?? eventTarget` fallback. Its effect is observed on a canonical row below; wholesale replacement would also affect its specialized transferred-nano route.
- **Numbers and clocks.** Duration at key 3 is a signed execution count plus separate scheduling rules. Key 4 is stored by AORebirth as an unsigned word; the native timer uses signed centiseconds and an absolute-value comparison. `AreaTriggerService` explicitly converts the word back for static effects. 050 and 052 distinguish raw signed magnitude, interpolation key selection, current value, modifier-map contribution and cached undo delta. `Gamecode+a8a65/a8acd/a8b1f` implement local flag branches with low-five-bit shifts. `+827cd` implements AddSkill’s first matching pair replacement or append. No general skill award follows from that operation.
- **Running nanos and stacking.** 053 separates pending cast, effect row, scheduled actions, NCU updates and graphics. The original success path can visit lists 4 and 0. Removal detaches an auxiliary, can reverse 4 and 0, and visits termination list 20 and conditional list 28. Refresh or snapshot reapplication has different admission. `Gamecode+50b90`, `+51041` and `+5aa4f` give bounded remove and retirement chains. They do not resolve authoritative death/reconnect retention, server damage, proc probabilities or all team eligibility. 056 recovers parts of combat requests and local arithmetic while leaving original server resolution open.
- **Display and client responsibility.** The bounded 019/050 graphical paths, including the attractor variants, ChangeEffect and notification 53247, show local rendering or presentation consumers. Their reference counts are excluded from server execution deficiencies unless a separate gameplay consumer is proven. Scope is per evidenced branch, so server publication and availability of a renderer still need testing. An admitted local handler returning immediately also does not prove an original server no-op.
- **Additional reverse engineering.** Ran Ghidra 12.2_DEV `analyzeHeadless` with a disposable project copy and `-readOnly -noanalysis`. Fifteen of sixteen selected Gamecode RVAs decompiled, including `+a5f4b`, `+26d0`, `+25f7`, `+a50d3`, `+827cd`, the three attractor first-call functions and the three flag functions. `+80de5` did not resolve to a function entry in this targeted project. The 024 instruction-window evidence remains the basis for the SkillTime cache rewrite. An independent PE section walk compared 2,353 instructions and 7,280 instruction bytes from the fresh decompile with the original file. The verified image SHA-256 was `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. Ghidra refused a hidden project path on the first launch. The bounded retry used managed isolated scratch with an ordinary path. No original project, image or game process was modified.

## AORebirth execution trace

| Context | Actual server owners and boundaries | Evidence and remaining risk |
| --- | --- | --- |
| Extraction and hydration | `RDBDataExtractor/ItemRdbMapper` projects positionals from `FunctionSets.cfg`. `ItemsDatReader` and `DatItemMapper` build ordered spell lists and preserve metadata from the mirror. `ItemTemplate.ExecuteSpells` admits the event and per-row criteria. | Exact typed reconciliation of all template rows. Tests verify all rows load through the production catalog. The presence of a `FunctionType` enum value is not a route. |
| Carried, wearable and targeted item use | `GenericCmdMessageHandler` and `ItemUseService` gate ownership and slots and schedule execution. `ItemTemplate` dispatches with the subject, source and effect target; `ItemUseFunctions` owns state changes. Mint/consume exchanges can go through `InventoryActionService` for a durable atomic write. | Standard use cases cover known unsupported rows and successful bit mutation. Existing transaction tests exercise real effects separately from request acknowledgements. OnWear has an allowlist of specialized stat, cast, appearance, resistance and proc consumers, while generic OnActivate/PersonalModifier lists lack equivalent dispatch. |
| Equipment, interpolation and appearance | `ItemBuilder` chooses or interpolates the item endpoints. `WearBonusApplier`, `StatModifierSpells`, `WearCastNano` and character display code consume specific functions. `Player.RebaseStats` reuses the trained-rank routes. | Modifier apply/undo and subsequent publication have scoped witnesses. Unconnected OnWear functions are not automatically executed by a switch that exists for OnUse. Numeric and visual interpolation require separate authority before changing policy. |
| Nano casting, pulses and termination | `NanoRuntime` binds caster and recipient and controls cost, resistance and running buffs. `Buff` owns scheduled effects, direct/periodic execution, cancellation and expiry. `NanoCastFunctions` handles child references and expanded recipients. Hydration restores buff state through its existing path. | Scaled modifier expires on the correct owner. Tested historical regressions cover recharge and aura sync. Scoped behavior for indefinite pulses, restore suppression and removal events needs further parity evidence. |
| Perks, research, weapons and procs | `Player` admits trained ranks and resolves action items through `PerkActionCatalog`. Its rank stats and pulses are separate. `Character` executes weapon OnHit lists. `SpecialAttacks` has separate request paths. `ProcRules` scans registrations on buff, equipment and weapon hit. | Registration rows for AddOffProc and AddDefProc can return true intentionally at landing. An observed attack roll and child outcome are needed before crediting delivered effects. Weapon attack/defense weights in the census are a typed association, not proof of a weapon or of an eligible attack. |
| NPC abilities, summons and rewards | `NpcCharacter` reads equipment uploads and monster weapon links. `NpcNanoCaster` resolves an eligible cast and `NanoRuntime` owns its execution. `MonsterCombatRules` and `NpcPetSummons` hold authored rules. `SpawnService.EquipmentDeaths` and `HashSpawnSystem` own admitted NPC death actions. | Catalog associations are linked by NPC hash, level band, equipment endpoint and child spell. Range interpolation, activation, loot and throttle decisions still require their actual caller. An upload candidate is not an inherently castable or hostile NPC spell. |
| World, environment and quests | `PlayfieldDynels` parses placed modifiers. `DynelEventSpells`, `PortalDoorLandingResolver` and `AreaTriggerService` consume selected event families. `StaticObjectStateMachineCatalog` owns canonical state entries. `QuestPropService` and `AuthoredQuestService` use explicit content policies and durable mission/inventory owners. | Raw environment count and adapter entry counts are measured through production readers. They cannot establish activation of all doors or conversion identity of every placement. Generic SpawnQuest/SolveQuest coverage remains separate from functioning authored AORebirth quests. |

## Coverage denominators

| Measure | Result | Meaning |
| --- | --- | --- |
| Direct item-dispatch labels, used opcodes | 53 / 134 (39.55%) | Presence in the ordinary item switch. Wear, running markers, static and NPC-specific readers have separate owners. |
| Occurrences whose opcode has a direct label | 80,498 / 429,835 (18.73%) | 76,830 template rows, 8 state rows and 3,660 placement rows. This is independent of branch admission. |
| Nonempty programs with all rows on candidate server routes | 99,890 / 125,004 (79.91%) | Includes partial routes. A candidate route count is an upper bound for this model, not verified completion. |
| Programs containing an absent or ignored route | 7,087 / 125,004 (5.67%) | Deduplicated by typed source, placement child and ordered action list. |
| Typed effect owners with an absent or ignored route | 6,859 / 108,656 (6.31%) | Includes source resources as separate owners. Also see the per-category populations below. |
| Typed effect owners with any partial, missing, ignored or wrong row | 23,073 / 108,656 (21.23%) | Static review population. Real gameplay depends on item, actor, location, prerequisites and trigger. |
| Entire used opcodes and programs verified at every original authority boundary | 0 / 134 opcodes and 0 / 125,004 programs | Bounded calculation and gameplay witnesses pass. None certifies a complete original-server contract. |

The context matrix contains **1,063** unique source/opcode/event/storage/selector/schedule/condition classifications, with histograms preserving exact raw counts and intervals.

| Occurrence classification | Original rows |
| --- | ---: |
| Fully implemented and semantically verified | 0 |
| Implemented with unverified semantics | 318,303 |
| Partially implemented | 70,005 |
| Incorrectly implemented | 1 |
| Placeholder or stub | 0 |
| Silently ignored | 2,016 |
| Completely unsupported | 6,644 |
| Client-only presentation | 32,343 |
| Unresolved server-authoritative behavior | 523 |

Unused by current content covers **107** original identifiers. Those entries have zero occurrence weight. The placeholder count excludes explicit registration rows and reserved/default cases. A non-player acknowledgement or missing state mutation must be checked for its actual caller before counting it as a stub.

The original archive’s exclusive source categories are 376,364 item, 38,398 nano, 7,271 perk, 3,835 research and 3,967 supplemental rows. Perk, research, weapon, NPC, pet and quest associations can overlap within a single typed owner. The owner and program totals deduplicate those overlaps. The opcode counts alone therefore cannot quantify the number of affected players or actions exercised per hour.

| Canonical association | Effect owners | Owners with at least one missing or ignored route | Owners with any audited implementation gap |
| --- | ---: | ---: | ---: |
| Item templates | 97,862 | 6,593 | 20,308 |
| Nano definitions | 10,425 | 206 | 2,396 |
| Perk rank templates | 1,984 | 0 | 558 |
| Perk action templates | 430 | 43 | 43 |
| Personal research rank templates | 990 | 0 | 167 |
| Templates with attack and defense weights | 17,602 | 147 | 633 |
| NPC equipment templates | 7,917 | 55 | 4,080 |
| Nano definitions linked through NPC equipment uploads | 2,100 | 6 | 272 |
| NPC combat policy ability templates | 7 | 0 | 4 |
| NPC pet creation items | 56 | 0 | 33 |
| Quest item hash candidate templates | 116 | 17 | 57 |
| Placed resource owners | 364 | 56 | 364 |
| State-machine resource owners | 5 | 4 | 5 |

The **8,660** absent or ignored occurrences affect **7,087** lists and **6,859** distinct typed owners. The broader **32,988** lists needing review include partial behavior and independent uncertainty. Effects with a server-ready dispatch label can still appear in an absent or ignored context.

## Highest-impact findings and repair candidates

Score uses three points for shared gameplay owners and one for other mechanics, plus the decimal order of magnitude of unique owners. It adds up to three points for a demonstrated discrepancy or an absent/partial route, and up to two for native evidence. Owner count, occurrences and opcode break ties. The same opcode can appear for different, independently reproducible routes. An inventory row, an eligible use attempt and a successful execution are separate observations. No live execution frequency was available. Labels such as **Partially implemented** identify scope to test and do not count all listed records as broken. See the [implementation roadmap](../Audits/EffectConformance/IMPLEMENTATION_ROADMAP.md) for prerequisites and acceptance tests.

| Rank | Opcode and scope | Occurrences | Typed owners | Programs | Canonical witness or resource |
| ---: | --- | ---: | ---: | ---: | --- |
| 1 | 53033 LockSkill · Partially implemented. Seven ApplyOn rewrites compared separately. LockSkill executes on a bound recipient. | 5,746 | 5,739 | 5,739 | 23314 Simple First-Aid Kit · event 0 |
| 2 | 53064 SpawnItem · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 13,480 | 2,622 | 2,622 | 43325 Feeble Automaton · event 0 |
| 3 | 53162 ResistNanoStrain · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 11,825 | 2,097 | 2,097 | 70300 Total Mirror Shield Mk X · event 0 |
| 4 | 53063 SpawnMonster2 · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 2,506 | 1,155 | 1,155 | 44228 Feeble Automaton Replacement · event 0 |
| 5 | 53045 Modify · Silently ignored. No general production caller for this authored event. Specialized world policies are separate. | 1,183 | 237 | 383 | 160646 LC - testcontroller · event 24 |
| 6 | 53026 Set · Silently ignored. OnWear is filtered by passive, appearance, equipment, proc and NPC-specific readers. | 283 | 103 | 103 | 164283 Boss Modifier Item (Massive Health Booster) · event 14 |
| 7 | 53028 AddSkill · Completely unsupported. No matching effect execution route. Alternate authored policies have separate identities. | 5,764 | 5,752 | 5,752 | 23314 Simple First-Aid Kit · event 10 |
| 8 | 53064 SpawnItem · Partially implemented. NPC equipment death and nano termination have separate eligibility and ownership. | 920 | 266 | 266 | 163959 Lootgiver Type 1 · event 14 |
| 9 | 53089 CastChance · Partially implemented. Missing fighting target falls back to the event recipient in the shared character executor. | 451 | 237 | 237 | 70292 Brawl Item · event 0 |
| 10 | 53082 TeleportProxy · Partially implemented. Placement row requires canonical dynel join and portal or static-event admission. | 1,394 | 194 | 1,394 | 101 placement resource · event 16 |
| 11 | 53229 SolveQuest · Completely unsupported. No matching effect execution route. Alternate authored policies have separate identities. | 290 | 189 | 190 | 99481 OT Basic Medical Supplies · event 4 |
| 12 | 53026 Set · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 208 | 150 | 150 | 117567 Clan · event 16 |
| 13 | 53002 Hit · Partially implemented. Missing fighting target falls back to the event recipient in the shared character executor. | 132 | 118 | 118 | 43145 Attack of the Snake · event 0 |
| 14 | 53051 CastNano · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 118 | 105 | 105 | 224360 Unredeemed Catcher of Souls · event 3 |
| 15 | 53016 Teleport · Partially implemented. Placement row requires canonical dynel join and portal or static-event admission. | 349 | 104 | 348 | 100 placement resource · event 0 |
| 16 | 53162 ResistNanoStrain · Silently ignored. No general production caller for this authored event. Specialized world policies are separate. | 240 | 40 | 40 | 202920 Control Tower - Clan · event 24 |
| 17 | 53051 CastNano · Silently ignored. No general production caller for this authored event. Specialized world policies are separate. | 31 | 31 | 31 | 162451 Shadow Rift of the Bear · event 18 |
| 18 | 53026 Set · Silently ignored. No general production caller for this authored event. Specialized world policies are separate. | 21 | 21 | 21 | 95698 Mongo's Troll · event 28 |
| 19 | 53002 Hit · Silently ignored. No general production caller for this authored event. Specialized world policies are separate. | 10 | 10 | 10 | 211002 Central Controller · event 15 |
| 20 | 53076 AttractorEffect2 · Client-only presentation. Presentation is separately owned. No authoritative mutation credited. | 15,116 | 15,111 | 15,111 | 44007 Generic Monster Distance Weapon · event 10 |
| 21 | 53039 Texture · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 7,808 | 5,460 | 5,460 | 21793 Augmented Nano Armor Sleeves · event 14 |
| 22 | 53139 SetFlag · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 668 | 230 | 230 | 116646 Map - Full Athen Shire · event 0 |
| 23 | 53220 DelayedSpawnNpc · Partially implemented. NPC equipment death and nano termination have separate eligibility and ownership. | 1,540 | 216 | 216 | 249104 Wearable: AI_Fighter Pilot_Jaax_Uri_001 · event 20 |
| 24 | 53104 NpcSayRobotSpeech · Completely unsupported. No matching effect execution route for this descriptor. | 225 | 110 | 112 | 269992 Bane of Ice · event 0 |
| 25 | 53016 Teleport · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 144 | 98 | 98 | 117567 Clan · event 16 |
| 26 | 53083 TeleportProxy2 · Partially implemented. Placement row requires canonical dynel join and portal or static-event admission. | 190 | 73 | 183 | 505 placement resource · event 0 |
| 27 | 53226 SpawnQuest · Completely unsupported. No matching effect execution route. Alternate authored policies have separate identities. | 138 | 72 | 73 | 155683 Bundle of Nano-Tubes · event 0 |
| 28 | 53083 TeleportProxy2 · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 71 | 69 | 69 | 31388 Grid Phreak · event 0 |
| 29 | 53064 SpawnItem · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 231 | 58 | 58 | 117567 Clan · event 16 |
| 30 | 53063 SpawnMonster2 · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 150 | 57 | 57 | 220309 One Monster Spawner - 2 meter Radius · event 3 |
| 31 | 53051 CastNano · Partially implemented. Missing fighting target falls back to the event recipient in the shared character executor. | 112 | 44 | 44 | 70612 Blessed with Thunder · event 0 |
| 32 | 53002 Hit · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 33 | 33 | 33 | 26052 Adventurers' Campfire · event 3 |
| 33 | 53185 DrainHit · Partially implemented. Missing fighting target falls back to the event recipient in the shared character executor. | 33 | 33 | 33 | 206201 Bloodslave Ring · event 0 |
| 34 | 53230 KnockBack · Completely unsupported. No matching effect execution route. Alternate authored policies have separate identities. | 42 | 31 | 31 | 259783 Laser Targetting Designator · event 5 |
| 35 | 53130 DestroyItem · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 30 | 30 | 30 | 206369 Inner Sanctum · event 4 |
| 36 | 53083 TeleportProxy2 · Partially implemented. World or item-on-target caller requires owning dynel, criteria and typed dispatch. | 21 | 17 | 17 | 95350 Enter The Grid · event 4 |
| 37 | 53051 CastNano · Partially implemented. Placement row requires canonical dynel join and portal or static-event admission. | 113 | 12 | 113 | 100 placement resource · event 0 |
| 38 | 53026 Set · Completely unsupported. No matching canonical state-machine entry row. | 2 | 2 | 2 | 8 state resource · event -1 |
| 39 | 53139 SetFlag · Incorrectly implemented. Server rejects the bit index. Native client shifts by the low five bits when its stat is present. | 1 | 1 | 1 | 118128 Dummy questbooth startup noselect use · event 0 |
| 40 | 53075 AttractorEffect1 · Client-only presentation. Presentation is separately owned. No authoritative mutation credited. | 6,998 | 6,998 | 6,998 | 44007 Generic Monster Distance Weapon · event 10 |
| 41 | 53065 AttractorEffect · Client-only presentation. Presentation is separately owned. No authoritative mutation credited. | 8,134 | 6,167 | 6,167 | 44007 Generic Monster Distance Weapon · event 10 |
| 42 | 53100 EquipMonsterWeapon · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 2,071 | 2,071 | 2,071 | 120636 Equip_MetapetCombatLeftfist · event 14 |
| 43 | 53100 EquipMonsterWeapon · Partially implemented. Specialized NPC consumer requires a confirmed equipment binding. | 1,327 | 1,276 | 1,276 | 42705 Equip Generic Innate Weapon · event 14 |
| 44 | 53035 HeadMesh · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 6,306 | 951 | 951 | 21813 Augmented Nano Armor Helmet · event 14 |
| 45 | 53182 AddAction · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 516 | 516 | 516 | 210843 Assassin · event 14 |
| 46 | 53037 BackMesh · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 3,414 | 515 | 515 | 28734 High-Quality Medium Tank Armor · event 14 |
| 47 | 53110 ChangeVariable · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 1,755 | 425 | 425 | 28876 Fists of Fire · event 0 |
| 48 | 53068 RestrictAction · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 350 | 344 | 344 | 42110 Malaise of Movement · event 0 |
| 49 | 53054 ChangeBodyMesh · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 336 | 336 | 336 | 21797 Augmented Nano Armor Cloak · event 14 |
| 50 | 53038 Shouldermesh · Partially implemented. Scoped consumer. Operand, eligibility, recipient or lifecycle coverage is incomplete. | 1,929 | 273 | 273 | 28734 High-Quality Medium Tank Armor · event 14 |

## Reproduction and checks

The permanent Python comparator is [effect_conformance_census.py](../../Tools/tests/effect_conformance_census.py) and the production-path witnesses are [EffectCoverageAuditTests.cs](../../AORebirth/Server/ZoneEngine_New.Tests/EffectCoverageAuditTests.cs). The comparator uses the existing 001/002 MessagePack readers and manifest verifier. Select this checkout's verified `GameData` through the existing `AO_REBIRTH_GAMEDATA_PATH` setting for the test process and remove any inherited override on that process. The harness records its effective root. When run with `--occurrences`, it emits each original row with the retained locator/criteria/arguments and canonical template projection. Sort by `native_ordinal` to reproduce original order across sources. The optional full row export stays in ignored scratch. The committed [affected content inventory](../Audits/EffectConformance/AFFECTED_CONTENT.csv) uses one row per typed owner. [Canonical binding rows](../Audits/EffectConformance/EFFECT_CONTENT_BINDINGS.csv) carry the exact role-specific joins by `(type,id)`. NPC level lists are grouped without replacing exact discrete bands. [Context rows](../Audits/EffectConformance/EFFECT_CONTEXT_MATRIX.csv) identify routing, target selectors, counts, intervals and conditions. [Conversion differences](../Audits/EffectConformance/EFFECT_CONVERSION_DIFFERENCES.csv) record the seven ApplyOn witnesses. These are review outputs only.

Run the census from the audited worktree with the pinned Python and a monitored reservation. Use a new ignored output directory for each run. The original root is opened for reading only.

```text
python -B Tools/tests/effect_conformance_census.py --evidence-root "E:/AO stripdown" --output .local/effect-audit/run --occurrences
python -B -m unittest discover -s Tools/tests -p test_effect_conformance_census.py
cmd /d /c Tools\windows_release_contract.cmd run-feature-validation -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj --filter FullyQualifiedName~EffectCoverageAuditTests
cmd /d /c Tools\validate_local.cmd --base 18ff3a72a5b915cd509686a992bebccb9249cf29
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
```

- **Corpus and deterministic output PASS.** Three Python unit tests passed. Two independent final runs produced identical checksums for all five CSVs and the summary. The files contain 241 opcode rows, 1,063 context rows, 39,410 affected or reviewable typed owner rows, 168,734 binding rows and seven conversion witnesses. The optional replay reconstructed all 429,835 ordered occurrence records. The independent production placement histogram matched all 49 native event/opcode buckets.
- **Deployment-baseline comparison.** Across the exact baseline selection plus eight new audit cases, **1,227 passed, 37 inherited failures and 11 inherited skips**. All eight audit cases passed. The first correctly pinned run returned 1,210 passes, 37 failures and 28 skips. All 17 additional skips were rerun and passed with `AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT` set to this checkout's verified canonical GameData. The 37 failure identities and recorded error signatures matched. Zero new regression failures remained.
- **Validation setup corrections.** The unfiltered suite reached its 1,200-second limit while generating unrelated mission geometry. Its Job was cleaned up. The first matched-filter attempt inherited a host GameData setting that pointed at older content. It reported 135 failures, including the baseline's 37 and the first fighting-target fixture. Pinning the child to this checkout's verified GameData removed the stale-data failures. The fixture now tests the protected and PvP-eligible branches separately. No global environment settings changed.
- **Architecture, policy and catalog PASS** against `18ff3a72a5b915cd509686a992bebccb9249cf29`. The standard gate passed 45 architecture mutations, 19 catalog checks, seven catalog admission/source checks and 15 focused Windows fixtures. It introduced zero architecture findings. The tested candidate was `55d25e923f54fa2b6a200986bf9c4de775ed99d4`. The final amendment records results and report refinements only.
- **Canonical and Git integrity PASS.** All 480 packed meshes verified. The tracked runtime and packed GameData trees match the deployment baseline byte for byte. Git diff and connectivity checks passed. All 170 unrelated status entries matched their original checksum, the integration checkout is clean, and Progression 001 remains at `55352d35cd75ead4b5584f499eceba21b1095631` outside this branch's ancestry. The worktree is retained for review. Superseded disposable census copies and the temporary Ghidra project were retired through the existing ownership boundaries. The audit and its receipts remain local.

## Unresolved authority

The evidence does not recover the original server’s damage and heal resolution, complete target/recipient expansion, probability, resource ownership, durable quest or inventory settlement, every event binding, or how every capable client should render the effect. Placement parse totals do not prove that each native record has a reachable live world placement. NPC and quest joins are typed catalog relationships and do not establish gameplay activation. The runtime evidence spans real server handlers with controlled actors and sessions. No live client, production database or external tester session was used. Repairs and deployment are outside this audit.
