# AOR-CONFORMANCE-004 · Equipment requirements and swaps

**Implemented locally.** [Roadmap](../Audits/GhidraConformance/AOREBIRTH_IMPLEMENTATION_ROADMAP.md) rank 4, REQ-EQUIP. This follows [001](AOR_CONFORMANCE_001.md), [002](AOR_CONFORMANCE_002.md), [002B](AOR_CONFORMANCE_002B.md) and [003](AOR_CONFORMANCE_003.md). Parent `03da72a49f60259ed66d920100b5fb58ff52acd2`. The code changes cover the four equipment operators and their interpolated operands. No GameData, persistence schema, handler, movement, engine topology or later roadmap work changed.

## Gameplay results

**OBSERVED in automated server paths.** With real OFAB stock, the old use check admitted **16 high-only matches**. It now rejects all 16 and still accepts all 16 low-word matches. Two controlled travel cases now reach their intended fallback destinations. An item in the wrong class can no longer enable a heal or boots activation. Four controlled negative move checks now allow an equip that used to be blocked, and four corresponding false admissions are rejected. Those eight isolate a single operand with a test-only HUD item. They measure the move resolver independently of content availability.

**UNVERIFIED in live play.** No live AO client, connected transfer, real database commit, deployment or shop purchase was exercised. The stock is real catalog output. No matching 273554 vendor placement was found in the 12,627 records of 630 canonical Dynels files. This does not rule out other ways to obtain the items. There is no verified count of newly obtainable player actions. Raw placement and deliberately paired IDs below distinguish the gate from ordinary equip legality and acquisition. In particular a TESTLIVEITEM route is a measured server result, with no claim of retail availability.

### Results at production boundaries

| GameData and action | Before on the same checkout | Corrected result and evidence boundary |
|---|---|---|
| 273554 Ofab Accessories, VTUU bracers of types 1–4 | All 32 shop lines passed the worn gate and the rest of ToUse with qualifying stats. | ShopStock and HashItemMinter expand 16 pairs at QL100/210. At QL100 the first word matches. At QL210 the worn entry retains its lower ID and the program demands its higher ID. 16 pass, 16 reject. All families and operands are listed below. |
| 272536/272537 OFAB Melee Debuff Bracer - type 1 | A mixed pair at QL155 and 210 incorrectly started delayed use. QL155 also selected 272536 in Zone. | Both now refuse before queue, lock, use notification, NCU, buff, charge, health or nano change. QL100 mixed and QL210 single-ID controls still finish. Verified debuff cast completion 272579/272647, user buff and duration 272590/272658, one Use notification and unlocked bracer. The hostile program has random follow-up branches. No particular roll is promised. |
| 305995 Boots of Gridspace Distortion | An implant placement actually executed use. | Implant, social and weapon placements refuse without effects or state cost. Feet activation produces 305996 Gridspace Emissary, duration notification, RunSpeed lock and one Use. Illegal placements are injected controls. |
| 302907 Fountain of Life | With 302728 on the HUD the incomplete set started a cast. | Missing armor returns RequirementsNotMet at 4,000 nano and 40 health, no start message, pending cast, NCU or recharge. Correct helmet and either sleeve 302723/302724 complete the real program including repeated 302730. Heal reaches the 100 cap, nano falls to 3,000, recharge starts and FinishNanoCasting reports success. |
| 234073 Tap Notum Vein, Nascence | An unrelated first ID with only 226824 or 226994 in the high word passed the start check. | Armor and high-only placements refuse before charge. HUD low Aban/Thrak with the other garden in the high word produces exactly one transfer request to PF4676/PF4677 at the floor-adjusted authored landing. Each spends 150 nano, starts recharge, retains its key and clears return-door state. Mixed garden pairs are controlled probes. |
| 283496 TESTLIVEITEM CoT Transporter | A high-only Aban still routed toward the key destination after the real key left the HUD. Both fallback tests reached a missing destination in the single-destination test manager. | The ordinary key route still selects PF4676. With the high-only key and a worn 283498, the ring route now selects PF4328. Move the ring off armor and the final branch reaches PF4107 door 6 with heading. Each requests one transfer at the resolved landing, clears the return door, unlocks the transporter and retains the stack and nano. The old null reference was a harness symptom of wrong selection. A live crash is unverified. |
| 267560/267561 Jayde's Odyssey ring | Valid one-only programs already named both IDs. | Equip, deny second ring, change fingers, replace in place and remove. AMS bonus progresses +1, +1, +1, +20, 0. Re-equipping restores +1. |
| 85907/85908 Flurry of Blows and 70254/70251 Damage Shield Projector | Valid paired programs already enforce exclusivity. | Utility equip gives +23 MeleeInit at QL95. A duplicate refuses. A displaced shield fails at Riposte 999 and swaps at 1,000, preserving +15 ShieldProjectileAC. Removal clears only the removed bonus. A QL200 Flurry gives +50. Carried use refuses, utility use sends one Use and locks AggDef, immediate repeat refuses. |
| 260670 Wen-Wen of Fortitude | The old lookup would have counted a high-only pair. This is inferred from the reproduced leaf defect. This additional action probe ran after correction. | With a carried device and only a controlled high-word match on the utility page, use is admitted and sends the authored 53044 warning without buffs, NCU, skill lock or nano cost. Wielding the device instead applies 260666 and 260665 with a single Use. The active blocker denies an immediate repeat. |
| 260669 Wen-Wen of Insignificance | Additional subject probe, no before/after claim. | With the correct device in Util1, the gate binds for a second player. An attackable NPC has no player equipment view. Binding fails for its target-side 260677 cast, so admission refuses without cost, target damage or cooldown. No substitution of the user's equipment for the target. |
| 259103 Shadowlands Recall Beacon | Key present alone did not establish eligibility. | Still blocked. A valid 226824 in HUD cannot answer operator 123 under NOT. The beacon stays in place, unlocked and unconsumed. No GOS lock, transfer, door change or nano cost. |

**PROVEN source of the stock cases.** The vendor's OBAC and VTUU entries in `ItemTemplates.json` (394991 and 612197–612214) supply fixed QL100 and QL210 bands. `ShopStock.EnsureFreshFromShopInventory` expands the catalog, `HashItemCatalog.TrySelectIds` retains the endpoints and the purchase path in `TradeService` passes both through. The test builds items from the generated stock lines and calls the production gate. It exercises both single and paired identity controls through delayed use on one family. The QL155 case is a boundary probe between the two stocked qualities. The pairs 85907/85908 and 70253/70252 in `Loot/MissionChestRKAllowlist.json` (6815–6819 and 152938–152942) correspond to templates that explicitly name both operands in OR presence and AND absence checks. A changed leaf need not change the whole expression.

### Limits and downstream findings

- **OBSERVED** Casting with a real 226824 initially in the HUD and moving it to inventory before completion leaves the original 150 start cost spent, with no second charge, transfer, door change, NCU or recharge. This is a mid-cast change after admission. The rejection checks above measure initial denial. The server debits at start and rechecks on completion. No evidence here establishes a retail refund or authorizes changing that policy.
- **PROVEN** [002B](AOR_CONFORMANCE_002B.md) records no authoritative duel-state source for 123. It also records the missing general journal binding for 117, present before the 295603 check on 296452. Item 295603 itself requires 208018. Both occupy right-hand slot 6, so a displaced cutter cannot supply the prospective requirement under the existing swap rules. These special programs have additional gates. Their full acquisition and execution remain unverified.
- **PROVEN by source and data** Weapon, Looting Armor and Belt Mission Reminder (292330, 292473, 292475) conditionally request 53229 SolveQuest. The [action audit](../Audits/GhidraConformance/AOREBIRTH_ACTION_OPCODE_MATRIX.csv) lists that operation as missing. `ItemUseFunctions.TryExecute` has no such handler and its ordinary default logs the unhandled function and returns false. Companion 117 gates can also fail prebinding. Passing the equipment predicate alone cannot complete these quests.
- **PROVEN by source and test** 260669 has the sole ApplyOn 3 equipment check. `NpcCharacter.ResolveRequirement` delegates 33 to `Character.ResolveRequirement`, which has no equipment binding. Passing the wearer's own predicates cannot resolve this target check. Whether another server-side inventory source should satisfy the NPC branch is unverified.
- **OBSERVED in data** Combat Assist Wen-Wen 305975 guards its cast and warning separately. Its lock (53033) and eight modifiers have no such condition. A false per-effect check does not reject the whole use or disable unguarded siblings. This is distinct from preflight failure and gives no evidence for introducing a new whole-item restriction.
- **UNVERIFIED** No live-client handling of notifications, post-zone arrival, production persistence, server-side retail swap scheduling, or general availability of artificially mixed items was inferred from the harness. No new independent handler failure was established in the corrected successful cases.

## Original behavior and implementation

**PROVEN from the original client.** Read-only evidence revision `8ad87fab7106cacd4942e741a982482c5183d6c3`. Two supplementary Ghidra headless passes over a disposable project copy (`-readOnly -noanalysis`, 300 s limit per pass) decompiled 13 and 9 functions. Gamecode.dll SHA-256 `654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726`. Addresses below are RVAs. No capture data or reverse-engineering tools enter the runtime.

1. `Docs/evidence/AO_GAMEPLAY_REQUIREMENTS_024.md` line 79 and G+65d8 branches +7400, +7466, +741c, +7482. For the selected actor the interpreter reads inventory at +1b8. G+47390 scans 0 through 63, calls +2a53a to check occupancy and +2aaea to address entry+c, compares the **first word** with B and checks +46fb7's category. Category 3 is armor placements 16–31. Category 7 is weapon placements 0–15 including HUD, utility and deck. Neither class includes implants, social or bags. 31 and 33 test presence, 32 and 34 invert the same search. No high word, interpolated definition ID, active bonus, lock, or particular hand test.
2. `AO_NETWORK_INVENTORY_026.md` lines 15–18 and 24–25 connect entry+c to the sparse inventory row at +16. GD+e9d7 decodes low ID, high ID, QL and auxiliary word, with zero high normalized to low. GD+e9a7 emits the stored fields and a zero. This pins the word independently of the displayed QL. `ItemBuilder.Create` retains both IDs and `PlayerInventory.BuildInventorySlots` publishes them. Regression probes compare the wire values and the captured and live answers even at maximum quality.
3. `AO_REQUIREMENT_CONTEXTS_051.md` lines 11–30 and 48, G+960d, +81693, +81d5f and +81ed7 establish caller selection. A wear or wield gate checks the acting character. A reached effect uses its selected tick subject. Every shipped occurrence has A=0 and the initial subject, with no selector overriding it. `AO_GAMEPLAY_TARGETS_024.md` lines 12–28 trace ApplyOn 2 through the receiver's +3c link (+28b3) and 3 through the other Beholder (+295d). G+a6011 passes the selected subject to criteria. All 173 OnUse words were checked. 172 use ApplyOn 2 and one uses 3, the first cast of 260669. `ItemTemplate.CanBindUseRequirements` and `ExecuteSpell` both resolve the apply-on actor before `EffectContext`. The runtime keeps its existing subject frame. A separate two-player test reverses OnTarget to detect accidental reads of the initiator. A native null cached actor can reach the negative constant. It does not establish absence in a partially loaded server inventory. Zone propagates unknown through negation and fails the program. Full Core rejects either polarity on untrusted inventory. NPCs without a bound inventory resolver get no fabricated player gear.
4. `AO_INVENTORY_EQUIPMENT_028.md` lines 11–18 and 51–52 and G+4bd28 show old effects removed at +4ce5e, candidate tested at +4ce6d and effects restored at +4ce8c before the result is tested. This establishes temporary effect removal. It does not prove physical slot removal or the retail server's reverse-swap scheduling. AORebirth still checks both directions with mover and displaced **instances** excluded, leaving any other duplicate visible. Removal no longer supplies a match once committed. The regression covers both refusal and successful replacement with live bonuses.
5. G+7d26c, +cc7c7 and +cbfc8 lead to the paired criterion walks at +cbe10 and +cbe8b. In a matching 12-byte criterion the operand at +4 is interpolated by +cb909. `AO_GAMEPLAY_ACTIONS_024.md` line 43 documents the native smaller-endpoint plus truncated positive offset with 0.5 added. In the OFAB 272536/272537 pair, (155−100)/(210−100) is exactly one half. This selects **272537** as B. It does not change the worn entry's low word. The two IDs answer different questions. No claim of general parity for unrelated stat interpolation, mismatched template shapes or arbitrary custom pairs.

### Production changes and callers

| Path | Root cause and correction |
|---|---|
| Zone `Inventory/PlayerInventory.cs` → `Entities/Player.cs` and `Inventory/InventoryMoveService.cs` | The worn check iterated all bonus pages, and both checks matched low or high. A missing inventory looked empty. `IsEquipped` now uses the corresponding trusted page, global placement and low ID. A nullable answer preserves missing context even under NOT. Existing player and prospective move callers share this path. Bonus enumeration is unchanged. |
| Zone `Entities/Player.WorldKillXp.cs` | Its separate projection searched all equipment for worn and both IDs. It now captures readiness and applies the same class/word predicate to the captured slots. Removing the item later cannot change the captured answer. |
| Zone `Inventory/ItemBuilder.cs` | The regular ties-to-even blend chose the lower even ID at the midpoint. Matching equipment words in action and effect lists now round the positive half-step upward. Stat, argument and other requirement rounding is unchanged. |
| Full Core `Requirements/EquipmentRequirementChecks.cs`, `Requirements/RequirementLambdaCreator.cs` | Worn counted implant and social, high IDs matched, and external inversion turned missing state into absence. All four expression cases now check aggregate and page hydration, page, global slot, first ID and polarity. This is a separate assembly path. Its expression results are counted separately from Zone gameplay. |
| Full Core `Items/Item.cs` | Integer division discarded fractional QL before blending. The matching equipment operands use the fractional ratio and native positive midpoint rule for both actions and events. Non-equipment behavior is left intact. |

**Trace.** The production catalog decodes `GameData/items.dat` into action and per-effect requirements. `ItemTemplate.MeetsRequirements` consumes the existing ordered program with the caller's resolver. Tests exercise the following boundaries.

- Equipment sends a `ClientMoveItemToInventoryMessage` into `InventoryMoveService.Handle`. Page and slot validation precede `MeetsEquipRequirements` on candidate and applicable reverse move. The service queues and locks, then ticks into the existing persistence and bonus paths. Tests verify both placements, one persistence call and one ContainerAddItem notification on success. Rejection keeps the prior occupants, locks and bonuses, with zero commits or success messages.
- `GenericCmdMessageHandler` delegates ordinary use to `ItemUseService.TryBegin`. Tests enter this service, check `Item.CanBeginUse`, tick delayed uses and observe `Item.ExecuteUse` and `ItemTemplate.ExecuteSpell`. ToUse governs admission. Conditional OnUse effects read their live recipient when executed. A recorder replaces the session transfer boundary. Playfield geometry and the door landing resolver use real GameData.
- `CharacterActionMessageHandler` delegates casts to `NanoRuntime.TryStartCast`. The tests enter there, then tick through completion, check resource changes and observe server messages or transfer requests. The action and effect paths preserve separate checks. No direct 31–34 criteria were found in removal, PlayShift or standalone perk groups. Generic item, nano, perk and interaction callers retain the existing interpreter. No new perk or world unlock is claimed.

## Technical coverage

The 051 replay joined all 131,807 definitions (120,842 items and 10,965 nanos), 566,242 criteria and 23,602 operator/operand combinations. The 1,022 scoped records consist of 949 item and 73 nano checks. 849 action rows occur in 181 programs and 173 event rows in 93 programs. Totals by operator overlap in OnUse effects 22 and 23 of 283496, yielding **274 distinct programs**. B resolves to 106 armor and 108 weapon-page definitions. All referenced classes agree with the opcode.

| Op | Meaning | ToUse | ToWear | ToWield | OnUse | Rows | Owners | Programs | Distinct B |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 31 | Worn | 52 | 0 | 0 | 3 | 55 | 45 | 46 | 53 |
| 32 | Not worn | 0 | 620 | 0 | 2 | 622 | 55 | 55 | 55 |
| 33 | Wielded | 71 | 0 | 2 | 117 | 190 | 42 | 110 | 58 |
| 34 | Not wielded | 0 | 0 | 104 | 51 | 155 | 64 | 65 | 85 |

**Controlled leaf replay.** Dispatch remains 4/4. Each real row is evaluated through the player resolver with no gear, then the same ID in armor, weapon, implant, social and inventory. Of 6,132 decisions, 4,778 were correct before (77.92%) and 6,132 after (100%). The 1,354 discrepancies were two wrong pages for each of 677 worn rows. This same-ID replay cannot measure high-only defects. Separate mixed-endpoint probes check both polarities across qualities, frozen snapshots and the actual move gate. These counts describe isolated decisions. They do not assert 274 executable actions.

| Input or result | SHA-256 |
|---|---|
| items.dat, identical to parent | `55d6c46c487e84d75221e19414a69cc35c5f6c4e316fe07c734a215d5c363e9b` |
| Original gameplay effects manifest | `cf8fb29940af0903b646322f3235126d7ae063339a13f1ae3ea0cb87d0744b87` |
| 051 replay manifest | `3f21964714773851b59c7e4c070b300d81472cc0e2e84b8fcecfdc19be6732a2` |
| Full program stream | `4c7c24072baf4fa8b26b1a8ee5db80512b8437ae754f1e4756e5950b0a237511` |
| Full inventory CSV | `8c01bcd6f0927acf2ed1e14677a76d8e6039a2bfe19d641402d0bb65a90423c1` |
| Operand CSV | `74f68a8f7a6211ed00ed26ad8f256b628c3694f32bda63b016acff283177e970` |

## Regression results

All production files were unchanged for the initial red run. The same checkout and canonical catalog were used throughout. There were 170 pre-existing working-tree entries, including 67 modified files and 103 untracked paths. None of the scoped production paths carried a prior edit. This is validation of the integrated working checkout, with no clean-checkout or release claim.

| Check | Result |
|---|---|
| Original focused red run after fixture calibration | 41 cases, 28 failed, 13 passed. One exhaustive replay failure represents 1,354 wrong decisions. Other failures covered six mixed-ID cases, missing inventory, selected subject/exclusions, two garden keys, two sleeves, two fallback routes, stock, midpoint, two bracer uses, boots and eight move checks. |
| Focused corrected run | 42/42 including a new raw-slot and page-readiness test. A later run with notification assertions, WorldKillXpPlanTests and ShopStockTests passed 61/61. The final run with both Wen-Wen cases and ApplyOn counts passed **63/63**, comprising 44 Task 004 cases and 19 adjacent checks. |
| Applicable wider suite | 781 total, **728 passed, 40 failed, 13 skipped**. Task 003 recorded 685 passed, 40 failed, 13 skipped (738). This run adds its last separate placement case and the first 42 Task 004 cases. The two final Wen-Wen probes ran separately with the focused suite. Same production code throughout post-change validation. |
| Failure comparison | 40/40 identical by test name including parameters, first 310 diagnostic characters and first Zone frame without line numbers. No new, changed or missing failure. Includes buff lifecycle, casting, targeting, inventory and item use, NPC equipment, perk and Wetlands cases. These still limit assurance. |
| Architecture | 43/43 guard mutations. Enforcement passed against the parent, 216 inherited open, 0 introduced and 0 resolved. The source guard reported no authoritative GameData argument. The independent census and runtime tests checked the data. |
| Four-engine development build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs all verified. No publish or production acceptance. |
| Full Core expressions | Before 12/32 wrong, 2/4 unknown grants, 3/6 wrong QL. After 0/32, 0/4, 0/6. Also rejected a failed armor page while retaining known-empty weapons. Core SHA-256 `CC657D9E020546DA1946814FA914AD8BAE75BE860B4EEE904A3F50571ABAA5C9` → `3955D519B455295BEC7610389298142D6A9434DD71EF609988D08A4AC05DAC94`. |
| Existing governance discrepancy | Rechecked all three policy SHA-256 values in [audit validation](../Audits/GhidraConformance/AOREBIRTH_AUDIT_VALIDATION.json). Unchanged. The recorded failure at `Tools/tests/test_patch_mode_governance.py:147` concerns a storage paragraph at `docs/project/BUILD_RELEASE_CONTRACT.md:202–205` missing in the working AGENTS.md block. Recorded once per policy, no unrelated rerun or policy change. |

The committed fixtures are `EquipmentPredicateTests.cs`, `EquipmentPredicateUseTests.cs`, `EquipmentPredicateTravelTests.cs` and `ProspectiveEquipmentMoveTests.cs` under `AORebirth/Server/ZoneEngine_New.Tests`. Baseline failures were left in place. In particular, nine first frames are Playfield.GetRequiredService, ten are Playfield.QueueRebase, four are Playfield.FightModeOf and one is Playfield.TryAcquireAdmission. These frames locate the first observed failure in Zone. They do not establish causes.

### How to reproduce

Use the repository storage preflight (C growth 2 GiB, D growth 8 GiB) and the documented monitored development runner in the owning checkout. Feature commands run on a `codex/` branch through the development contract, 2048 MiB with a 720 s limit per command. Run the CMD commands through `cmd /d /c`. The paths below are relative to the root. Expand `<checkout>` to its absolute path. The application and test code were exercised with the pre-existing working changes in place. Tests do not confer release acceptance.

```cmd
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~EquipmentPredicate|FullyQualifiedName~ProspectiveEquipmentMove"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~EquipmentPredicate|FullyQualifiedName~ProspectiveEquipmentMove|FullyQualifiedName~WorldKillXpPlanTests|FullyQualifiedName~ShopStockTests"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "C:\Program Files\dotnet\dotnet.exe" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "FullyQualifiedName~Requirement|FullyQualifiedName~ConditionalSpellEvent|FullyQualifiedName~InventoryAction|FullyQualifiedName~FriendlyItemUse|FullyQualifiedName~ItemUse|FullyQualifiedName~CastNano|FullyQualifiedName~NanoCast|FullyQualifiedName~Buff|FullyQualifiedName~Perk|FullyQualifiedName~SkillLock|FullyQualifiedName~FightingOpponent|FullyQualifiedName~LosslessItemConversion|FullyQualifiedName~ItemsDatCompression|FullyQualifiedName~ShadowlandsTravel|FullyQualifiedName~AreaTrigger|FullyQualifiedName~VicinityTeleport|FullyQualifiedName~TeleportProxy|FullyQualifiedName~Accumulator|FullyQualifiedName~ItemEncounter|FullyQualifiedName~HitProc|FullyQualifiedName~WearCast|FullyQualifiedName~PetSummons|FullyQualifiedName~TeamServiceTests|FullyQualifiedName~StatModifier|FullyQualifiedName~TriggerTest|FullyQualifiedName~Playshift|FullyQualifiedName~Equipment|FullyQualifiedName~TradeSkill|FullyQualifiedName~CryptDoorIntegrationTests|FullyQualifiedName~ScheolVicinityTrapTests|FullyQualifiedName~NotumRingNanoEligibilityTests|FullyQualifiedName~TeleportFunctionTests|FullyQualifiedName~SectorSamplingTests|FullyQualifiedName~KnubotProtocolTests|FullyQualifiedName~KnubotTeleportTests|FullyQualifiedName~SectorNetworkTests.CoreSlotRejectsComponentActivatesOnceAndSupportsFightAndRewards"
tools\windows_release_contract.cmd run-feature-validation --disposable-growth-mib 2048 --operation-timeout 720 -- "%ComSpec%" /d /c "<checkout>\NewZoneEngineBuild\build.cmd"
```

The remaining read-only checks use the existing local runner and its monitored reservation. Substitute a read-only evidence root, new disposable CSV paths and the checkout path. Census timeout 265 s (240 s internal), guard build and self-test 180 s each, enforcement 390 s and full Core expression probe 55 s. The runner owns subprocess cleanup and temporary outputs.

```text
python -B -X faulthandler Tools/tests/requirement_conformance_census.py --evidence-root <evidence> --replay-051 --baseline-ref 03da72a49f60259ed66d920100b5fb58ff52acd2 --inventory <scratch>/inventory.csv --operands <scratch>/operands.csv
dotnet build Tools/NewEngineRuntimeContentGuard/NewEngineRuntimeContentGuard.csproj --configuration Release -m:1 /nr:false
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --doa-self-test <checkout>
dotnet Tools/NewEngineRuntimeContentGuard/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll --enforce <checkout> 03da72a49f60259ed66d920100b5fb58ff52acd2
git diff --cached --check
git diff --check
git diff HEAD^ HEAD --check
git fsck --connectivity-only --no-dangling
git status --porcelain=v1 --untracked-files=all
```

Full Core uses a distinct DLL. For the expression probe in a fresh compatible PowerShell process, construct a real inventory on an isolated character without starting persistence. Supply a two-word item, mark known pages hydrated and compare compiled expressions against the class and first-word truth table. The QL probe constructs minimal action records with the two real bracer operands. Before the change the missing-page assertion and final throw below are omitted to collect the mismatch totals.

```powershell
$ErrorActionPreference='Stop'
$lib=(Resolve-Path 'AORebirth/Built/Debug/AORebirth.Core.dll').Path
$asm=[Reflection.Assembly]::LoadFrom($lib)
$t=$asm.GetType('AORebirth.Core.Requirements.RequirementLambdaCreator',$true)
$charType=$asm.GetType('AORebirth.Core.Entities.Character',$true)
$actor=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($charType)
[GC]::SuppressFinalize($actor)
$bag=$asm.GetType('AORebirth.Core.Inventory.PlayerInventory',$true)
$actor.BaseInventory=$bag::new($actor)
$itemType=$asm.GetType('AORebirth.Core.Items.Item',$true)
$gear=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($itemType)
foreach ($name in @('templateLow','templateHigh')){
 $field=$itemType.GetField($name,[Reflection.BindingFlags]'Instance,NonPublic')
 $endpoint=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($field.FieldType)
 $endpoint.ID=if($name -eq 'templateLow'){267560}else{267561}
 $field.SetValue($gear,$endpoint)
}
$gear.Quality=300
$untrusted=0
foreach($op in 31..34){
 if($t::BuildExpression('Self',$op,0,267560).Compile().Invoke($actor)){$untrusted++}
}
Write-Output "UNKNOWN_GRANTS=$untrusted/4"
$actor.BaseInventory.MarkHydrated()
$bad=0
$count=0
foreach($row in @(@(101,6),@(102,29),@(103,33),@(115,49))){
 $page=$actor.BaseInventory.Pages[$row[0]]
 $page.List().Add($row[1],$gear)
 foreach($op in 31..34){
  foreach($id in @(267560,267561)){
   $match=$id -eq 267560 -and $row[0] -eq $(if($op -le 32){102}else{101})
   $want=$match -eq ($op % 2 -eq 1)
   $fn=$t::BuildExpression('Self',$op,0,$id).Compile()
   $actual=$fn.Invoke($actor)
   if ($actual -ne $want){$bad++}
   $count++
  }
 }
 $page.List().Clear()
}
$actor.BaseInventory.Pages[102].MarkHydrationFailed()
if ($t::BuildExpression('Self',32,0,267560).Compile().Invoke($actor)){throw 'unknown armor'}
if (-not $t::BuildExpression('Self',34,0,267560).Compile().Invoke($actor)){throw 'empty weapon'}
$templateType=$asm.GetType('AORebirth.Core.Items.ItemTemplate',$true)
$actionType=$asm.GetType('AORebirth.Core.Actions.AOAction',$true)
$rowType=$asm.GetType('AORebirth.Core.Requirements.Requirement',$true)
$badQL=0
foreach($ql in @(100,154,155,156,209,210)){
 $testItem=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($itemType)
 foreach($name in @('templateLow','templateHigh')){
  $field=$itemType.GetField($name,[Reflection.BindingFlags]'Instance,NonPublic')
  $endpoint=$templateType::new()
  $endpoint.ID=if($name -eq 'templateLow'){272536}else{272537}
  $endpoint.Quality=if($name -eq 'templateLow'){100}else{210}
  $action=$actionType::new()
  $action.ActionType='ToUse'
  $row=$rowType::new()
  $row.Operator='HasWornItem'
  $row.Value=$endpoint.ID
  $action.Requirements.Add($row)
  $endpoint.Actions.Add($action)
  $field.SetValue($testItem,$endpoint)
 }
 $testItem.Quality=$ql
 $got=$testItem.ItemActions[0].Requirements[0].Value
 if ($got -ne $(if($ql -lt 155){272536}else{272537})){$badQL++}
 Write-Output "QL $ql -> $got"
}
Write-Output "QL_ERRORS=$badQL/6 SHA=$((Get-FileHash $lib).Hash) MISMATCHES=$bad/$count"
if($untrusted -or $bad -or $badQL){throw 'equipment predicate regression'}
```

## All affected criteria by owner

The 189 rows below identify the 172 items and 17 nanos with direct checks. Use, Wear and Wield denote ToUse, ToWear and ToWield. OnUse[n]/function identifies the zero-based effect and function ID. Each entry gives the operator followed by zero-based criterion position → B. Read in position order within that program. Other words, including connectors, retain their original positions. Repeated operands are deliberate. Every A is zero. The last column counts uses of that owner as an operand anywhere in this set. A row identifies exposure, without implying a reachable defect or a completed action.

| ID | Kind | Template | QL | Program, operator and position → B | As B |
|---:|---|---|---:|---|---:|
| 41325 | Item | Dependency Item | 1 | Use **33** 13→208018 | 0 |
| 70251 | Item | Advanced Damage Shield Projector | 200 | Use **33** 0→70251, 1→70254<br>Wield **34** 0→70254, 1→70251 | 4 |
| 70252 | Item | Superior Deflection Shield | 200 | Use **33** 0→70253, 1→70252<br>Wield **34** 0→70253, 1→70252 | 4 |
| 70253 | Item | Deflection Shield | 10 | Use **33** 0→70253, 1→70252<br>Wield **34** 0→70253, 1→70252 | 4 |
| 70254 | Item | Damage Shield Projector | 20 | Use **33** 0→70251, 1→70254<br>Wield **34** 0→70254, 1→70251 | 4 |
| 85907 | Item | Flurry of Blows | 25 | Use **33** 0→85907, 1→85908<br>Wield **34** 0→85907, 1→85908 | 4 |
| 85908 | Item | Flurry of Blows | 200 | Use **33** 0→85907, 1→85908<br>Wield **34** 0→85907, 1→85908 | 4 |
| 152783 | Item | Hollow Orange Torch | 125 | Wield **34** 5→152783 | 1 |
| 227633 | Item | Metawater Repellent Spiritech Suit | 50 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→281267, 37→301133, 39→281264, 41→301132, 43→227633 | 19 |
| 231234 | Item | Hold Hell at Bay | 1 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→231234, 37→288204, 39→281267 | 17 |
| 231235 | Item | Lava Protection Boots and Skin Galvanizer | 1 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→281267, 37→281264, 39→257116, 41→231235 | 18 |
| 231236 | Item | Hyper-Radiation Protection Skin and Glasses | 1 | Wear **32** 5→281194, 7→281196, 9→281197, 11→281198, 13→281199, 15→281200, 17→281201, 19→281202, 21→281203, 23→281204, 25→281205, 27→281206, 29→281207, 31→281208, 33→281267, 35→301133, 37→281264, 39→257117, 41→231236 | 19 |
| 234068 | Nano | Channel Notum Vein: Elysium | 5 | OnUse[0]/53016 **33** 0→226987<br>OnUse[1]/53016 **33** 0→226993<br>OnUse[3]/53044 **33** 0→226987, 2→226993 | 0 |
| 234069 | Nano | Channel Notum Vein: Scheol | 5 | OnUse[0]/53016 **33** 0→226991<br>OnUse[1]/53016 **33** 0→226992<br>OnUse[3]/53044 **33** 0→226991, 2→226992 | 0 |
| 234070 | Nano | Channel Notum Vein: Adonis | 5 | OnUse[0]/53016 **33** 0→226989<br>OnUse[1]/53016 **33** 0→226986<br>OnUse[3]/53044 **33** 0→226989, 2→226986 | 0 |
| 234073 | Nano | Tap Notum Vein: Nascence | 5 | Use **33** 0→226824, 1→226994<br>OnUse[0]/53016 **33** 0→226824<br>OnUse[1]/53016 **33** 0→226994 | 0 |
| 234075 | Nano | Tap Notum Vein: Adonis | 30 | Use **33** 0→226989, 1→226986<br>OnUse[0]/53016 **33** 0→226989<br>OnUse[1]/53016 **33** 0→226986 | 0 |
| 234077 | Nano | Tap Notum Vein: Penumbra | 41 | Use **33** 0→226985, 1→226995<br>OnUse[0]/53016 **33** 0→226985<br>OnUse[1]/53016 **33** 0→226995 | 0 |
| 234079 | Nano | Tap Notum Vein: Inferno | 50 | Use **33** 0→226988, 1→226990<br>OnUse[0]/53016 **33** 0→226988<br>OnUse[1]/53016 **33** 0→226990 | 0 |
| 234082 | Nano | Tap Notum Vein: Elysium | 20 | Use **33** 0→226987, 1→226993<br>OnUse[0]/53016 **33** 0→226987<br>OnUse[1]/53016 **33** 0→226993 | 0 |
| 234084 | Nano | Tap Notum Vein: Scheol | 20 | Use **33** 0→226991, 1→226992<br>OnUse[0]/53016 **33** 0→226991<br>OnUse[1]/53016 **33** 0→226992 | 0 |
| 234993 | Nano | Channel Notum Vein: Elysium | 5 | Use **33** 0→226987, 1→226993 | 0 |
| 234994 | Item | Nano Crystal (Channel Notum Vein: Elysium) | 85 | Use **33** 0→226987, 1→226993 | 0 |
| 234995 | Nano | Channel Notum Vein: Scheol | 5 | Use **33** 0→226991, 1→226992 | 0 |
| 234996 | Item | Nano Crystal (Channel Notum Vein: Scheol) | 86 | Use **33** 0→226991, 1→226992 | 0 |
| 234997 | Nano | Channel Notum Vein: Adonis | 5 | Use **33** 0→226989, 1→226986 | 0 |
| 234998 | Item | Nano Crystal (Channel Notum Vein: Adonis) | 87 | Use **33** 0→226989, 1→226986 | 0 |
| 244690 | Item | Star of Fidelity | 250 | Wield **34** 5→281045, 7→280782 | 2 |
| 244691 | Item | Star of Equanimity | 250 | Wield **34** 5→281046, 7→280778 | 2 |
| 244692 | Item | Star of Ingenuity | 250 | Wield **34** 5→281047, 7→280775 | 2 |
| 244693 | Item | Star of Enterprice | 250 | Wield **34** 5→281048, 7→280776 | 2 |
| 244694 | Item | Star of Stealth | 250 | Wield **34** 5→281049, 7→280772 | 2 |
| 244695 | Item | Star of Freedom | 250 | Wield **34** 5→281050, 7→280771 | 2 |
| 244696 | Item | Star of Interchange | 250 | Wield **34** 5→281051, 7→280783 | 2 |
| 244697 | Item | Star of Management | 250 | Wield **34** 5→281052, 7→280773 | 2 |
| 244698 | Item | Star of Fortitude | 250 | Wield **34** 5→281053, 7→280774 | 2 |
| 244699 | Item | Star of Recovery | 250 | Wield **34** 5→281054, 7→280770 | 2 |
| 244700 | Item | Star of Ardency | 250 | Wield **34** 5→281055, 7→280780 | 2 |
| 244701 | Item | Star of Moral | 250 | Wield **34** 5→281056, 7→280779 | 2 |
| 244702 | Item | Star of Faith | 250 | Wield **34** 5→281057, 7→280777 | 2 |
| 244703 | Item | Star of Enticement | 250 | Wield **34** 5→281058, 7→280781 | 2 |
| 257116 | Item | De'Valos Lava Protection Ring | 1 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→281267, 37→281264, 39→257116, 41→231235 | 18 |
| 257117 | Item | De'Valos Radiation Protection Ring | 1 | Wear **32** 5→281194, 7→281196, 9→281197, 11→281198, 13→281199, 15→281200, 17→281201, 19→281202, 21→281203, 23→281204, 25→281205, 27→281206, 29→281207, 31→281208, 33→281267, 35→301133, 37→281264, 39→257117, 41→231236 | 19 |
| 259103 | Item | Shadowlands Recall Beacon | 1 | Use **33** 0→229058, 1→229062, 3→226994, 5→226992, 7→226986, 9→226993, 11→226995, 13→229064, 15→226990, 17→229063, 19→233407, 21→226824, 23→226987, 25→229059, 27→226991, 29→226989, 31→229061, 33→226985, 35→229057, 37→226988, 39→229060, 41→233406<br>OnUse[0]/53033 **33** 0→226994, 1→226993, 3→229062, 5→226992, 7→226986, 9→229058, 11→226995, 13→229064, 15→226990, 17→229063, 19→233407, 21→226824, 23→226987, 25→229059, 27→226991, 29→226989, 31→229061, 33→226985, 35→229057, 37→226988, 39→229060, 41→233406<br>OnUse[2]/53016 **33** 0→226824<br>OnUse[3]/53016 **33** 0→226987<br>OnUse[4]/53016 **33** 0→226991<br>OnUse[5]/53016 **33** 0→226989<br>OnUse[6]/53016 **33** 0→226985<br>OnUse[7]/53016 **33** 0→226988<br>OnUse[8]/53016 **33** 0→226994<br>OnUse[9]/53016 **33** 0→226993<br>OnUse[10]/53016 **33** 0→226992<br>OnUse[11]/53016 **33** 0→226986<br>OnUse[12]/53016 **33** 0→226995<br>OnUse[13]/53016 **33** 0→226990<br>OnUse[14]/53016 **33** 0→229059<br>OnUse[15]/53016 **33** 0→233406<br>OnUse[16]/53016 **33** 0→229061<br>OnUse[17]/53016 **33** 0→229057<br>OnUse[18]/53016 **33** 0→229060<br>OnUse[19]/53016 **33** 0→229062<br>OnUse[20]/53016 **33** 0→233407<br>OnUse[21]/53016 **33** 0→229058<br>OnUse[22]/53016 **33** 0→229064<br>OnUse[23]/53016 **33** 0→229063 | 0 |
| 260669 | Item | Wen-Wen of Insignificance | 205 | OnUse[0]/53051 **33** 0→260669<br>OnUse[1]/53051 **33** 0→260669<br>OnUse[2]/53044 **34** 0→260669 | 3 |
| 260670 | Item | Wen-Wen of Fortitude | 205 | OnUse[0]/53051 **33** 0→260670<br>OnUse[1]/53051 **33** 0→260670<br>OnUse[2]/53044 **34** 0→260670 | 3 |
| 260672 | Item | Wen-Wen Decoy | 205 | OnUse[0]/53051 **33** 0→260672<br>OnUse[1]/53051 **33** 0→260672<br>OnUse[2]/53044 **34** 0→260672 | 3 |
| 260673 | Item | Accurate Wen-Wen | 205 | OnUse[0]/53051 **33** 0→260673<br>OnUse[1]/53051 **33** 0→260673<br>OnUse[2]/53044 **34** 0→260673 | 3 |
| 260675 | Item | Subtle Wen-Wen | 205 | OnUse[0]/53051 **33** 0→260675<br>OnUse[1]/53051 **33** 0→260675<br>OnUse[2]/53044 **34** 0→260675 | 3 |
| 260676 | Item | Reciprocal Wen-Wen | 205 | OnUse[0]/53051 **33** 0→260676<br>OnUse[1]/53051 **33** 0→260676<br>OnUse[2]/53044 **34** 0→260676 | 3 |
| 267560 | Item | Jayde's Odyssey ring | 1 | Wear **32** 9→267560, 10→267561 | 2 |
| 267561 | Item | Jayde's Odyssey ring | 300 | Wear **32** 9→267560, 10→267561 | 2 |
| 267562 | Item | Sheffy's Micro Coil | 1 | Wear **32** 9→267562, 10→267563 | 2 |
| 267563 | Item | Sheffy's Micro Coil | 300 | Wear **32** 9→267562, 10→267563 | 2 |
| 267564 | Item | Band of Bravery | 1 | Wear **32** 9→267564, 10→267565 | 2 |
| 267565 | Item | Band of Bravery | 300 | Wear **32** 9→267564, 10→267565 | 2 |
| 267566 | Item | Rusty's Ring of Bolts | 1 | Wear **32** 9→267566, 10→267567 | 2 |
| 267567 | Item | Rusty's Ring of Bolts | 300 | Wear **32** 9→267566, 10→267567 | 2 |
| 267568 | Item | Fixers' Ring of Breaking | 1 | Wear **32** 9→267568, 10→267569 | 2 |
| 267569 | Item | Fixers' Ring of Breaking | 300 | Wear **32** 9→267568, 10→267569 | 2 |
| 267570 | Item | Knights' Ring of Honour | 1 | Wear **32** 9→267570, 10→267571 | 2 |
| 267571 | Item | Knights' Ring of Honour | 300 | Wear **32** 9→267570, 10→267571 | 2 |
| 267572 | Item | Engelen's Ring of Damage | 1 | Wear **32** 9→267572, 10→267573 | 2 |
| 267573 | Item | Engelen's Ring of Damage | 300 | Wear **32** 9→267572, 10→267573 | 2 |
| 267574 | Item | NTs' Ring of NanoTechnic | 1 | Wear **32** 9→267574, 10→267575 | 2 |
| 267575 | Item | NTs' Ring of NanoTechnic | 300 | Wear **32** 9→267574, 10→267575 | 2 |
| 267576 | Item | Shades' Ring of Shadows | 1 | Wear **32** 9→267576, 10→267577 | 2 |
| 267577 | Item | Shades' Ring of Shadows | 300 | Wear **32** 9→267576, 10→267577 | 2 |
| 267578 | Item | Soldiers' Ring of Focus | 1 | Wear **32** 9→267578, 10→267579 | 2 |
| 267579 | Item | Soldiers' Ring of Focus | 300 | Wear **32** 9→267578, 10→267579 | 2 |
| 267580 | Item | Baffle's Ring of Fling | 1 | Wear **32** 9→267580, 10→267581 | 2 |
| 267581 | Item | Baffle's Ring of Fling | 300 | Wear **32** 9→267580, 10→267581 | 2 |
| 267582 | Item | Agents' Ring of Aim | 1 | Wear **32** 9→267582, 10→267583 | 2 |
| 267583 | Item | Agents' Ring of Aim | 300 | Wear **32** 9→267582, 10→267583 | 2 |
| 267620 | Nano | Dr Blaze's Mutagenic Compound | 54 | Use **33** 7→267619, 8→267618, 10→267619, 11→280728, 14→280728, 15→267618 | 0 |
| 267907 | Item | Ring of Sister Merciless | 250 | Use **31** 0→267907 | 1 |
| 267909 | Item | Ring of Sister Pestilence | 250 | Use **31** 0→267909 | 1 |
| 268305 | Item | XtremTech's Ring of Casting | 1 | Wear **32** 9→268305, 10→268306 | 2 |
| 268306 | Item | XtremTech's Ring of Casting | 300 | Wear **32** 9→268305, 10→268306 | 2 |
| 268307 | Item | Bureaucrats' Ring of Order | 1 | Wear **32** 9→268307, 10→268308 | 2 |
| 268308 | Item | Bureaucrats' Ring of Order | 300 | Wear **32** 9→268307, 10→268308 | 2 |
| 268467 | Item | Alien Augmentation Device - Combat | 150 | Wield **34** 5→268467 | 1 |
| 268468 | Item | Alien Augmentation Device - Nano Technology | 150 | Wield **34** 5→268468 | 1 |
| 268469 | Item | Alien Augmentation Device - Defensive | 150 | Wield **34** 5→268469 | 1 |
| 268470 | Item | Alien Augmentation Device - Technical Knowledge | 150 | Wield **34** 5→268470 | 1 |
| 268471 | Item | Alien Augmentation Device - Medical | 150 | Wield **34** 5→268471 | 1 |
| 268472 | Item | Alien Augmentation Device - Insight | 150 | Wield **34** 5→268472 | 1 |
| 268473 | Item | Alien Augmentation Device - Protection | 150 | Wield **34** 5→268473 | 1 |
| 272536 | Item | OFAB Melee Debuff Bracer - type 1 | 100 | Use **31** 0→272536 | 1 |
| 272537 | Item | OFAB Melee Debuff Bracer - type 1 | 210 | Use **31** 0→272537 | 1 |
| 272661 | Item | OFAB Ranged Debuff Bracer - type 1 | 100 | Use **31** 0→272661 | 1 |
| 272662 | Item | OFAB Ranged Debuff Bracer - type 1 | 210 | Use **31** 0→272662 | 1 |
| 272663 | Item | OFAB Special Debuff Bracer - type 1 | 100 | Use **31** 0→272663 | 1 |
| 272664 | Item | OFAB Special Debuff Bracer - type 1 | 210 | Use **31** 0→272664 | 1 |
| 272667 | Item | OFAB Mixed Debuff Bracer - type 1 | 100 | Use **31** 0→272667 | 1 |
| 272668 | Item | OFAB Mixed Debuff Bracer - type 1 | 210 | Use **31** 0→272668 | 1 |
| 272669 | Item | OFAB Melee Debuff Bracer - type 2 | 100 | Use **31** 0→272669 | 1 |
| 272670 | Item | OFAB Melee Debuff Bracer - type 2 | 210 | Use **31** 0→272670 | 1 |
| 272671 | Item | OFAB Ranged Debuff Bracer - type 2 | 100 | Use **31** 0→272671 | 1 |
| 272672 | Item | OFAB Ranged Debuff Bracer - type 2 | 210 | Use **31** 0→272672 | 1 |
| 272673 | Item | OFAB Special Debuff Bracer - type 2 | 100 | Use **31** 0→272673 | 1 |
| 272674 | Item | OFAB Special Debuff Bracer - type 2 | 210 | Use **31** 0→272674 | 1 |
| 272677 | Item | OFAB Mixed Debuff Bracer - type 2 | 100 | Use **31** 0→272677 | 1 |
| 272678 | Item | OFAB Mixed Debuff Bracer - type 2 | 210 | Use **31** 0→272678 | 1 |
| 272679 | Item | OFAB Melee Debuff Bracer - type 3 | 100 | Use **31** 0→272679 | 1 |
| 272680 | Item | OFAB Melee Debuff Bracer - type 3 | 210 | Use **31** 0→272680 | 1 |
| 272681 | Item | OFAB Ranged Debuff Bracer - type 3 | 100 | Use **31** 0→272681 | 1 |
| 272682 | Item | OFAB Ranged Debuff Bracer - type 3 | 210 | Use **31** 0→272682 | 1 |
| 272683 | Item | OFAB Special Debuff Bracer - type 3 | 100 | Use **31** 0→272683 | 1 |
| 272684 | Item | OFAB Special Debuff Bracer - type 3 | 210 | Use **31** 0→272684 | 1 |
| 272687 | Item | OFAB Mixed Debuff Bracer - type 3 | 100 | Use **31** 0→272687 | 1 |
| 272688 | Item | OFAB Mixed Debuff Bracer - type 3 | 210 | Use **31** 0→272688 | 1 |
| 273737 | Item | OFAB Melee Debuff Bracer - type 4 | 100 | Use **31** 0→273737 | 1 |
| 273738 | Item | OFAB Melee Debuff Bracer - type 4 | 210 | Use **31** 0→273738 | 1 |
| 273739 | Item | OFAB Ranged Debuff Bracer - type 4 | 100 | Use **31** 0→273739 | 1 |
| 273740 | Item | OFAB Ranged Debuff Bracer - type 4 | 210 | Use **31** 0→273740 | 1 |
| 273741 | Item | OFAB Special Debuff Bracer - type 4 | 100 | Use **31** 0→273741 | 1 |
| 273742 | Item | OFAB Special Debuff Bracer - type 4 | 210 | Use **31** 0→273742 | 1 |
| 273745 | Item | OFAB Mixed Debuff Bracer - type 4 | 100 | Use **31** 0→273745 | 1 |
| 273746 | Item | OFAB Mixed Debuff Bracer - type 4 | 210 | Use **31** 0→273746 | 1 |
| 274696 | Item | Cloak of the Reanimated Ranger (5/5) | 100 | Use **31** 0→274696 | 1 |
| 274702 | Item | Cloak of the Reanimated Gladiator (5/5) | 100 | Use **31** 0→274702 | 1 |
| 274707 | Item | Cloak of the Reanimated Healer (5/5) | 100 | Use **31** 0→274707 | 1 |
| 274712 | Item | Cloak of the Reanimated Summoner (5/5) | 100 | Use **31** 0→274712 | 1 |
| 274717 | Item | Cloak of the Reanimated Illusionist (5/5) | 100 | Use **31** 0→274717 | 1 |
| 274722 | Item | Cloak of the Reanimated Jester (5/5) | 100 | Use **31** 0→274722 | 1 |
| 280770 | Item | Stellar Doctor Nanodeck | 1 | Wield **34** 3→244699, 5→281054 | 2 |
| 280771 | Item | Stellar Adventurer Nanodeck | 1 | Wield **34** 3→244695, 5→281050 | 2 |
| 280772 | Item | Stellar Agent Nanodeck | 1 | Wield **34** 3→244694, 5→281049 | 2 |
| 280773 | Item | Stellar Bureaucrat Nanodeck | 1 | Wield **34** 3→244697, 5→281052 | 2 |
| 280774 | Item | Stellar Enforcer Nanodeck | 1 | Wield **34** 3→244698, 5→281053 | 2 |
| 280775 | Item | Stellar Engineer Nanodeck | 1 | Wield **34** 3→244692, 5→281047 | 2 |
| 280776 | Item | Stellar Fixer Nanodeck | 1 | Wield **34** 3→244693, 5→281048 | 2 |
| 280777 | Item | Stellar Keeper Nanodeck | 1 | Wield **34** 3→244702, 5→281057 | 2 |
| 280778 | Item | Stellar Martial Artist Nanodeck | 1 | Wield **34** 3→244691, 5→281046 | 2 |
| 280779 | Item | Stellar Meta-Physicist Nanodeck | 1 | Wield **34** 3→244701, 5→281056 | 2 |
| 280780 | Item | Stellar Nano-Technician Nanodeck | 1 | Wield **34** 3→244700, 5→281055 | 2 |
| 280781 | Item | Stellar Shade Nanodeck | 1 | Wield **34** 3→244703, 5→281058 | 2 |
| 280782 | Item | Stellar Soldier Nanodeck | 1 | Wield **34** 3→244690, 5→281045 | 2 |
| 280783 | Item | Stellar Trader Nanodeck | 1 | Wield **34** 3→244696, 5→281051 | 2 |
| 281045 | Item | Stellar Fidelity | 250 | Wield **34** 5→244690, 7→280782 | 2 |
| 281046 | Item | Stellar Equanimity | 250 | Wield **34** 5→244691, 7→280778 | 2 |
| 281047 | Item | Stellar Ingenuity | 250 | Wield **34** 5→244692, 7→280775 | 2 |
| 281048 | Item | Stellar Enterprice | 250 | Wield **34** 5→244693, 7→280776 | 2 |
| 281049 | Item | Stellar Stealth | 250 | Wield **34** 5→244694, 7→280772 | 2 |
| 281050 | Item | Stellar Freedom | 250 | Wield **34** 5→244695, 7→280771 | 2 |
| 281051 | Item | Stellar Interchange | 250 | Wield **34** 5→244696, 7→280783 | 2 |
| 281052 | Item | Stellar Management | 250 | Wield **34** 5→244697, 7→280773 | 2 |
| 281053 | Item | Stellar Fortitude | 250 | Wield **34** 5→244698, 7→280774 | 2 |
| 281054 | Item | Stellar Recovery | 250 | Wield **34** 5→244699, 7→280770 | 2 |
| 281055 | Item | Stellar Ardency | 250 | Wield **34** 5→244700, 7→280780 | 2 |
| 281056 | Item | Stellar Moral | 250 | Wield **34** 5→244701, 7→280779 | 2 |
| 281057 | Item | Stellar Faith | 250 | Wield **34** 5→244702, 7→280777 | 2 |
| 281058 | Item | Stellar Enticement | 250 | Wield **34** 5→244703, 7→280781 | 2 |
| 281194 | Item | Sniper's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281196 | Item | Explorer's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281197 | Item | Dictator's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281198 | Item | Healer's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281199 | Item | Brute's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281200 | Item | Builder's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281201 | Item | Hacker's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281202 | Item | Protecter's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281203 | Item | Master's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281204 | Item | Worshipper's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281205 | Item | Techno Wizard's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281206 | Item | Spirit's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281207 | Item | Warrior's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281208 | Item | Merchant's Signet of The Apocalypse | 1 | Wear **32** 17→281194, 19→281196, 21→281197, 23→281198, 25→281199, 27→281200, 29→281201, 31→281202, 33→281203, 35→281204, 37→281205, 39→281206, 41→281207, 43→281208, 45→231234, 47→288204, 49→281267, 51→301133, 53→281264, 55→257116, 57→257117, 59→301132, 61→227633, 63→231236, 65→231235 | 25 |
| 281264 | Item | De'Valos Radiation, Water and Lava Protection Ring | 1 | Wear **32** 9→281194, 11→281196, 13→281197, 15→281198, 17→281199, 19→281200, 21→281201, 23→281202, 25→281203, 27→281204, 29→281205, 31→281206, 33→281207, 35→281208, 37→281267, 39→301133, 41→281264, 43→257116, 45→257117, 47→301132, 49→227633, 51→231236, 53→231235 | 23 |
| 281267 | Item | De'Valos Protection Ring | 1 | Wear **32** 13→281194, 15→281196, 17→281197, 19→281198, 21→281199, 23→281200, 25→281201, 27→281202, 29→281203, 31→281204, 33→281205, 35→281206, 37→281207, 39→281208, 41→231234, 43→281267, 45→301133, 47→281264, 49→257116, 51→257117, 53→301132, 55→227633, 57→231236, 59→231235, 61→288204 | 24 |
| 283496 | Item | TESTLIVEITEM: CoT Transporter | 1 | OnUse[0]/53016 **33** 0→226824<br>OnUse[1]/53016 **33** 0→226987<br>OnUse[2]/53016 **33** 0→229059<br>OnUse[3]/53016 **33** 0→226991<br>OnUse[4]/53016 **33** 0→226989<br>OnUse[5]/53016 **33** 0→229061<br>OnUse[6]/53016 **33** 0→226985<br>OnUse[7]/53016 **33** 0→229057<br>OnUse[8]/53016 **33** 0→226988<br>OnUse[9]/53016 **33** 0→229060<br>OnUse[10]/53016 **33** 0→233406<br>OnUse[11]/53016 **33** 0→226994<br>OnUse[12]/53016 **33** 0→226993<br>OnUse[13]/53016 **33** 0→229062<br>OnUse[14]/53016 **33** 0→226992<br>OnUse[15]/53016 **33** 0→226986<br>OnUse[16]/53016 **33** 0→229058<br>OnUse[17]/53016 **33** 0→226995<br>OnUse[18]/53016 **33** 0→229064<br>OnUse[19]/53016 **33** 0→226990<br>OnUse[20]/53016 **33** 0→229063<br>OnUse[21]/53016 **33** 0→233407<br>OnUse[22]/53016 **31** 43→283498 / **34** 0→226994, 1→226993, 3→229062, 5→226992, 7→226986, 9→229058, 11→226995, 13→229064, 15→226990, 17→229063, 19→233407, 21→226824, 23→226987, 25→229059, 27→226991, 29→226989, 31→229061, 33→226985, 35→229057, 37→226988, 39→229060, 41→233406<br>OnUse[23]/53083 **32** 43→283498 / **34** 0→226994, 1→226993, 3→229062, 5→226992, 7→226986, 9→229058, 11→226995, 13→229064, 15→226990, 17→229063, 19→233407, 21→226824, 23→226987, 25→229059, 27→226991, 29→226989, 31→229061, 33→226985, 35→229057, 37→226988, 39→229060, 41→233406 | 0 |
| 288204 | Item | Kyr'Ozch Nano Protection Ring | 1 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→231234, 37→288204 | 17 |
| 288281 | Item | Viral Communications Larvae | 1 | Use **33** 0→288281 | 1 |
| 292330 | Nano | Weapon Mission Reminder | 1 | OnUse[0]/53229 **33** 0→121564, 1→121565, 3→121567, 5→121568, 7→121569, 9→121571, 11→121570, 13→218395, 15→218403, 17→218404, 19→218405, 21→218406, 23→248339 | 0 |
| 292473 | Nano | Looting Armor Mission Reminder | 1 | OnUse[0]/53229 **31** 0→292235 | 0 |
| 292475 | Nano | Belt Mission Reminder | 1 | OnUse[0]/53229 **33** 0→292263 | 0 |
| 295603 | Item | Michizure's Boomstick! | 300 | Wield **33** 13→208018 | 1 |
| 296452 | Item | Michizure's +1 Hammer of Justice | 300 | Wield **33** 7→295603 | 0 |
| 301132 | Item | De'Valos Water Protection Ring | 1 | Wear **32** 7→281194, 9→281196, 11→281197, 13→281198, 15→281199, 17→281200, 19→281201, 21→281202, 23→281203, 25→281204, 27→281205, 29→281206, 31→281207, 33→281208, 35→281267, 37→301133, 39→281264, 41→301132, 43→227633 | 19 |
| 301133 | Item | De'Valos Radiation and Water Protection Ring | 1 | Wear **32** 9→281194, 11→281196, 13→281197, 15→281198, 17→281199, 19→281200, 21→281201, 23→281202, 25→281203, 27→281204, 29→281205, 31→281206, 33→281207, 35→281208, 37→281267, 39→301133, 41→281264, 43→257117, 45→301132, 47→227633, 49→231236 | 21 |
| 301679 | Item | Bracer of Brother Malevolence | 1 | Use **31** 0→301679 | 1 |
| 302499 | Item | Dependency Item | 1 | Use **33** 13→208018 | 0 |
| 302500 | Item | Dependency Item | 1 | Use **33** 13→208018 | 0 |
| 302907 | Nano | Fountain of Life | 1 | Use **31** 0→302723, 1→302724, 3→302730, 5→302725, 7→302726, 9→302727, 11→302728, 13→302729, 15→302730, 17→302722 | 0 |
| 303188 | Item | ICC Pacification Drone | 1 | Use **33** 3→303188 | 1 |
| 303189 | Item | ICC Surveillance Drone | 1 | Use **33** 3→303189 | 1 |
| 303192 | Item | ICC Arbitration Drone | 1 | Use **33** 3→303192 | 1 |
| 305975 | Item | Combat Assist Wen-Wen | 210 | OnUse[0]/53051 **33** 0→305975<br>OnUse[3]/53044 **34** 0→305975 | 2 |
| 305995 | Item | Boots of Gridspace Distortion | 1 | Use **31** 0→305995<br>OnUse[1]/53089 **31** 0→305995<br>OnUse[2]/53044 **32** 0→305995 | 3 |

### Additional referenced items

These 51 items complete the 214 distinct B operands. The other 163 also own criteria above. Together the tables cover 240 distinct definitions.

| ID | Item | QL | Slot class | As B |
|---:|---|---:|---|---:|
| 121564 | Worn Baseball Bat | 1 | Weapon | 1 |
| 121565 | Worn Oak Bo | 1 | Weapon | 1 |
| 121567 | Solar-Powered Pistol | 1 | Weapon | 1 |
| 121568 | Solar-Powered Rifle | 1 | Weapon | 1 |
| 121569 | Solar-Powered Assault Rifle | 1 | Weapon | 1 |
| 121570 | Solar-Powered Shotgun | 1 | Weapon | 1 |
| 121571 | Solar-Powered Submachine Gun | 1 | Weapon | 1 |
| 208018 | Cuspidal Corpse Cutter | 150 | Weapon | 4 |
| 218395 | Worn Dagger | 1 | Weapon | 1 |
| 218403 | Worn Blade | 1 | Weapon | 1 |
| 218404 | Worn Sword | 1 | Weapon | 1 |
| 218405 | Solar-Powered Adventuring Pistol | 1 | Weapon | 1 |
| 218406 | Worn Hammer | 1 | Weapon | 1 |
| 226824 | The Key to the Garden of Aban | 1 | Weapon | 8 |
| 226985 | The Key to the Garden of Cama | 1 | Weapon | 8 |
| 226986 | The Key to the Garden of Dalja | 1 | Weapon | 12 |
| 226987 | The Key to the Garden of Enel | 1 | Weapon | 12 |
| 226988 | The Key to the Garden of Lord Galahad | 1 | Weapon | 8 |
| 226989 | The Key to the Garden of Gilthar | 1 | Weapon | 12 |
| 226990 | The Key to the Garden of Lord Mordeth | 1 | Weapon | 8 |
| 226991 | The Key to the Garden of Ocra | 1 | Weapon | 12 |
| 226992 | The Key to the Garden of Roch | 1 | Weapon | 12 |
| 226993 | The Key to the Garden of Shere | 1 | Weapon | 12 |
| 226994 | The Key to the Garden of Thrak | 1 | Weapon | 8 |
| 226995 | The Key to the Garden of Vanya | 1 | Weapon | 8 |
| 229057 | The Key to Cama's Sanctuary | 1 | Weapon | 6 |
| 229058 | The Key to Dalja's Sanctuary | 1 | Weapon | 6 |
| 229059 | The Key to Enel's Sanctuary | 1 | Weapon | 6 |
| 229060 | The Key to Lord Galahad's Sanctuary | 1 | Weapon | 6 |
| 229061 | The Key to Gilthar's Sanctuary | 1 | Weapon | 6 |
| 229062 | The Key to Shere's Sanctuary | 1 | Weapon | 6 |
| 229063 | The Key to Lord Mordeth's Sanctuary | 1 | Weapon | 6 |
| 229064 | The Key to Vanya's Sanctuary | 1 | Weapon | 6 |
| 233406 | The Key to Ocra's Sanctuary | 1 | Weapon | 6 |
| 233407 | The Key to Roch's Sanctuary | 1 | Weapon | 6 |
| 248339 | Worn Bow | 1 | Weapon | 1 |
| 267618 | Doctor's Left Hand of Grace | 300 | Weapon | 2 |
| 267619 | Doctor's Right Hand of Hope | 300 | Weapon | 2 |
| 280728 | Lust of the Xan | 300 | Weapon | 2 |
| 283498 | TESTLIVEITEM: CoT Protection Ring | 1 | Armor | 2 |
| 292235 | Razor's Polarized Specs | 1 | Armor | 1 |
| 292263 | Basic Belt Component Platform | 1 | Weapon | 1 |
| 302722 | Awakened Gauntlets of Deformation | 300 | Armor | 1 |
| 302723 | Awakened Sleeves of Senseless Violence | 300 | Armor | 1 |
| 302724 | Awakened Armplates of Elimination | 300 | Armor | 1 |
| 302725 | Awakened Shoulderplates of Sabotage | 300 | Armor | 1 |
| 302726 | Awakened Boots of Concourse | 300 | Armor | 1 |
| 302727 | Awakened Greaves of Malfeasance | 300 | Armor | 1 |
| 302728 | Awakened Helmet of Hypocrisy | 300 | Armor | 1 |
| 302729 | Awakened Cuirass of Obstinacy | 300 | Armor | 1 |
| 302730 | Awakened Burden of Competence | 300 | Armor | 2 |
