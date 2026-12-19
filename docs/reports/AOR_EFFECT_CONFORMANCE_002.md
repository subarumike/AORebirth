# AOR-EFFECT-CONFORMANCE-002 — Effect recipient selection and event admission

The implementation starts at **03f19e6582e5948756970c7562d2b0e5b5b6ba05**. This implements milestone 1 of the [effect roadmap](../Audits/EffectConformance/IMPLEMENTATION_ROADMAP.md). Results below distinguish original code evidence, server behavior measured through production owners with controlled actors, and behavior that still needs original server or official-client evidence.

## Original evidence and execution boundaries

| Boundary | Evidence and decision |
| --- | --- |
| Character selection | **PROVEN** in original 18.8.62_EP1 Gamecode +26d0 (Stripdown 024). ApplyOn 2 uses the source reference, 3 uses the supplied peer, and 14 follows the fighting link of the source actor. If 2 or 3 cannot bind, the native wrapper stops that list. The native 14 and 23 cases skip the row when their lookup fails. The reversed path at this wrapper can select the supplied actor's fighting link. AORebirth's explicit periodic and removal owners retain their recorded roles. |
| Saved selection | **PROVEN locally** in 024, 025, 037 and 051. N3Msg_SelectedTarget (+17790) writes a distinct selection component later copied into the saved pair read by case 23. Current AORebirth LookAt has no proven bridge to that saved pair. The census found zero canonical ApplyOn 23 rows. A row explicitly asking for that unavailable role cannot use the supplied peer. |
| Requirements and ordering | **PROVEN locally** at +a6011 and the 050 caller ledger. The row's unqualified criteria see its resolved receiver. Explicit source/caster/user and supplied-target criteria retain distinct roles. +4ecb4's optional whole-list filter only governs that caller. The generic executor keeps individually admitted rows in authored order and retains the existing shared random state. |
| Passive and retained events | **PROVEN locally** in 024/050. Equip/unequip list 14 and identity-selected Effects list 8 have callers that bypass the generic selector. Metadata word 35 is a list key at +25f7 for state attachment. The audit also identified +5060e landing and conditional 4/0/20/28 removal dispatch. Existing wear, passive modifiers, active nano, expiration, and static-source scheduling remain with their existing owners. |
| Expanded targets and world objects | **BOUNDED** to the existing typed gameplay rules. Hostile and friendly eligibility, team and raid filtering, pet ownership, and static source/peer identities remain separately validated. The existing area-trigger source-list abort and detached world cleanup remain in place. There is no proved server-side static remote-chain bridge or generic ApplyOn expansion for these actors. |

Original evidence is in E:/AO stripdown/Docs/evidence/AO_GAMEPLAY_TARGETS_024.md, AO_ACTION_CONTEXTS_050.md, AO_REQUIREMENT_SUBJECTS_051.md and the cited caller investigations. Effect 001 independently compared 2,353 instructions from 15 Ghidra decompilations with Gamecode.dll SHA-256 654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726. The available instruction windows resolve the repairs in this milestone. The saved-selection records establish a local client state model, with the authoritative server bridge still unverified.

## Gameplay and admission

| Production path | Baseline behavior | Corrected behavior and verification |
| --- | --- | --- |
| Machete Slice (266726), character effect executor | With no fighting link, the canonical ApplyOn 14 Hit could damage an independently supplied, PvP-eligible player. | The missing link rejects this one-row use. With three distinct same-instance actors, only the registered fighting opponent takes damage. Removing that opponent invalidates admission without modifying the casting actor's combat link in the check. |
| Inventory item request and queue | A mixed list could be refused when only its fighting-target row lacked an actor. A queued request could complete under a replacement InPlay session on the same Player object. | An unresolved row is skipped while valid siblings execute in authored order. A request with no bound rows refuses before charge consumption or use notification. Replacement-session completion unlocks the item and leaves its charge, health and notification state unchanged. Genuine empty OnUse remains a successful no-op. Existing distinct-item queue and start-time ToUse semantics are covered. |
| Immediate nested effects | Landing could send a cast notification even when no child row could bind. Several handlers performed another ApplyOn lookup after row criteria had passed. | Landing checks the child's own context before sending notifications. Timed effects, text, locks and chance casts use the parent row's resolved recipient. Area casting uses the resolved center and still evaluates each candidate's normal eligibility. The controlled child test binds three actors and checks the reported caster and exact recipient stat change. Sector 7 Glory retains self ownership, expiry and the original weapon proc behavior on all sixteen authored weapons (288283–288298). |
| Placed world object events | A player-only row addressed to a static owner could be executed on the invoker after a successful owner selection. | The already selected owner must support the effect. A scheduled static control publishes only the invoker-bound text. Supported owner stat/appearance changes and detached world actions keep their original route. Retained player feedback remains scoped to the original bound session. |
| Item-on-item and static interaction | The existing consume-first path ignored the result of an eligible DestroyItem, allowing the payout branch after an inventory refusal. | When eligible destruction fails, the payout stops and the item remains in place. The Thrak Statue (222955) shaped gate verifies matching and nonmatching branches and a successful retry. Static item-on-item lookup uses the live playfield reference. Travel and award transaction semantics after a successful consume remain outside this repair. |

Regression controls also passed for NPC hostile nano notification ownership, Crusade 6 team recipient ownership, equipment cast and rebase behavior, and Pandemonium combat and corpse handling.

Local validation exercised server dispatch, item admission, inventory state, casts, buffs, combat proc selection, retained world actions and typed outgoing notifications. The three-actor Machete Slice witness starts at the shared executor and rejects an otherwise valid peer in a separate runtime playfield. Live perk-button admission and official-client presentation remain unverified.

## Corpus reconciliation

The census matches all **131,807** templates, **425,868** template effects and **3,967** supplemental effects (23 state rows and 3,944 placement rows), or **429,835** effects overall. The complete [context matrix](../Audits/EffectConformance/EFFECT_CONTEXT_MATRIX.csv), [opcode matrix](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv) and [remaining affected content](../Audits/EffectConformance/AFFECTED_CONTENT.csv) distinguish existing routes, semantic corrections and absent routes.

| Measure | Effect 001 | Effect 002 |
| --- | ---: | ---: |
| Used effect opcodes | 134 | 134 |
| Direct item dispatch handlers for used opcodes | 53 | 53 |
| Nonempty programs with a candidate route for every row | 99,890 | 99,890 |
| Absent or ignored rows | 8,660 | 8,660 |
| Programs with an absent or ignored row | 7,087 | 7,087 |
| Templates and environment resources with an absent or ignored row | 6,799 and 60 | 6,799 and 60 |
| Rows classified partially implemented | 70,005 | 69,155 |
| Programs with a classified implementation gap | 32,988 | 32,683 |

The [recipient inventory](../Audits/EffectConformance/EFFECT_RECIPIENT_SCOPE.csv) lists source, typed identity, effect ordinal, event, selector and condition presence for **8,772 distinct records** in **7,444 templates and 44 environment resources** across overlapping review scopes. It inventories exposure at a shared boundary. The independent measured cases establish gameplay changes.

- **889** ApplyOn 14 rows in **459** templates. **850** rows on traced server routes lose the old wrong-recipient classification. The remaining 38 presentation rows and one unresolved opcode row (53243) retain their previous classification. The selectors occur in OnUse, OnHit and OnTerminate.
- **30** item-on-item DestroyItem rows in **30** templates. These include Garden and Sanctuary statues, Inner Sanctum, faction teleporters and conditional component interactions.
- **8,180** chance or area-cast rows in **7,193** templates audited for nested binding. This includes 7,421 CastChance and 759 AreaCastNano rows.
- **124** static owner rows in **44** resources audited against the typed static route. The synthetic owner-to-player text fixture represents an invalid combination with zero canonical placement occurrences.
- Template selectors 1, 2, 3, 8 and 14 occur **42,088**, **347,831**, **35,059**, **1** and **889** times. The lone selector 8 row is an unsupported delayed 53230 effect. Supplemental selectors 0, 1, 2, 3 and 6 occur **21**, **98**, **3,839**, **4** and **5** times. Ten template metadata-35 variants remain preserved. No GameData or packed mesh bytes changed.

## Validation

| Check | Result |
| --- | --- |
| Baseline and focused gameplay | Reverting only the scoped production changes reproduced all seven defect witnesses. The final focused run passed **11/11**, including the missing-target charge control and all three Sector 7 Glory cases. |
| Matched regression | **1,243 passed, 28 inherited failures, 11 inherited skips, zero new failures**, combining the matched run with the focused fixture rerun. The matched run returned 1,240 passed, 31 failed and 11 skipped. The three additional failures were Sector 7 fixture checks that needed a bound combat target and the pending stat publication path. All three passed after fixture-only corrections. The production source diff was byte-identical across both runs. Nine of the original 37 failures were in the item-use fixture. The shared fixture now supplies the services required by production admission, and two old expectations were brought into line with the established queue and start-time requirement behavior. The other 28 failure identities and baseline error signatures matched. |
| Offline coverage | Three census unit tests passed. Two fresh generations produced identical digests for all six CSVs and the summary. The recipient inventory SHA-256 is bf57b30686f3cdad08b79f2f43e741488443807768e8ac463055828835e6a003. |
| Canonical GameData | Verified all 480 packed navigation meshes and 9,725,113,168 unpacked bytes. The tracked GameData and GameData.Packed trees equal the starting revision. |
| Four-engine Windows compilation | Passed. Verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New outputs with compiler observations for all four. |
| Architecture and runtime catalog | Passed the content-boundary gate with zero introduced architecture findings, 19 catalog checks, seven catalog admission/source checks and 15 Windows fixtures. The receipt binds to 63fb152d7693a2f10b6b815b45ca5b1631e7ca12. The final amendment records validation results in this report. |
| Git and scope | Git whitespace and connectivity checks passed. The original checkout retained its 170 status entries with an exact fingerprint match. Progression 001 remained at 55352d35cd75ead4b5584f499eceba21b1095631. |

The Windows tests used the repository's development feature wrapper with the owning checkout's GameData pinned for the runtime and catalog fixtures. The combined selection reused Effect 001's matched suite and included the 17 catalog fixtures. The same wrapper ran the focused gameplay cases and the existing four-engine build entrypoint.

~~~powershell
py -3.13 -B Tools/tests/test_effect_conformance_census.py
py -3.13 -B Tools/tests/effect_conformance_census.py --evidence-root 'E:/AO stripdown' --output <owned-output>
py -3.13 -B Tools/canonical_gamedata.py verify
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter <matched-or-focused-selection> --environment DOTNET_TieredCompilation=0
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning-checkout>\NewZoneEngineBuild\build.cmd'
py -3.13 -B Tools/validate_local.py --base 03f19e6582e5948756970c7562d2b0e5b5b6ba05 --receipt <owned-receipt>
git diff --check
git fsck --connectivity-only --no-dangling
~~~

Validation used the existing monitored project budget and process-tree timeouts. Initial storage admission refused a missing disposable Ghidra registration from Effect 001. The path was verified absent and unclaimed before retiring just that registration under the storage locks. The managed budget, reserve policy, and previous audit evidence were preserved. The inherited PATH measured 28,701 characters and CMD could not resolve Windows PowerShell. A bounded process-local PATH with the existing tool locations passed the command check. The next attempt identified missing packages.config inputs before the four engine compilations. The successful build used temporary managed links to 24 archive-verified pinned packages already present in the canonical checkout. The links were retired when the build lease ended. The worktree retains approximately 23 MiB of local validation evidence and census outputs.

## Remaining evidence gaps and next milestone

Saved selection has a proved original local storage path and no canonical ApplyOn 23 use or server-side bridge. Unsupported event families such as OnActivate 10 and PersonalModifier 26 still need demonstrated admission. Full original server eligibility for team, raid, pet, area and chained effects remains outside these measured cases. The outstanding original authority includes weapon and pet eligibility, conditional skill-lock admission, nano reversal and child retention when the original caster has departed. The inherited friendly-item tests still show disagreement about self-use when selection is missing or points at a world object. Current self-use policy is documented in the existing UseTargetRules and requires independently verified retail evidence for a change.

Milestone 2 is **Apt/City/Recall routing and world-instance ownership**. It covers authorized entry, original destination operands, ownership switches, reentry, safe failure on unavailable destinations and isolation.
