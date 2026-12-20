# AOR-EFFECT-CONFORMANCE-003 — Apartment, city, recall and world-instance routing

This milestone starts at 8d4ac4148ce00bf6360e7efcd062727fc6654bc6. The delivered implementation covers Shadowlands team anchor and recall inside one ZoneEngine and rejects the Orbital Apartment claim before its promotional award when apartment ownership cannot be established. Apartment and organization city allocation remain blocked by the missing authority described below.

## Original behavior and evidence

**PROVEN in authored data.** The six Shadowlands nanos each have a single operand-free anchor or recall row. Shadowland Anchor (233839), Shadowland Safeguard (233841) and Shadowland Soul Fetter (233847) set an anchor. Initiate Shadowland Recall (233843), Impel Shadowland Recall (233845) and Awaken Shadowland Soul Memory (233849) recall an anchored teammate. Their authored caster requirements include Shadowlands and the relevant profession, skills and level. Four of the six also independently set the caster's CurrentNano to 1. The original nano descriptions establish a nearby team when anchoring, recall by a teammate near the anchor, and refusal after team recreation or re-anchoring. [Engineer nano descriptions](https://aoguide.org/nano/engineer) · [Meta-Physicist recall data](https://www.aogalaxy.com/_items/item.php?aoid=233849)

**PROVEN in the installed client.** Independent read-only x86 disassembly of Gamecode.dll, SHA-256 654969a6b65946cb161f0e60aed8589260fc5eca1795488f66bb56f8fff73726, confirmed that both recall-family wrappers (RVAs a98d8 and a98ed) call 12d7f2, which immediately returns. The CreateApartment entry a806b and OrganizationGrid entry a8d08 likewise return directly. The EnterApartment and InstancedPlayerCity entries a8071 and a944a reach StartTeleportTry at 19002 after client-side eligibility checks. None resolves a server-owned instance or its landing. Source investigations were 033, 036, 050 and the six restored operands from Conformance 001. Stripdown stayed read-only.

## Gameplay behavior

| Path | Previous behavior | Production behavior after this change |
| --- | --- | --- |
| Shadowlands anchor | The anchor instruction had no execution route. A later setter could still reduce nano energy. | A successful cast records the caster's authoritative pose and the current team ID. It anchors eligible teammates in range on the same playfield. The existing authored range is used for the proximity checks. |
| Shadowlands recall | Canonical Awaken Shadowland Soul Memory reported immediate execution without an anchor. The selected teammate could be replaced with the caster by the default self-only projection. | The explicit teammate must still have the same anchor and team. The caster must be near the saved location. Local recall uses the existing soft teleport. Recall from another playfield on this ZoneEngine uses its normal authorized transfer, redirect and reconnect path. The caster pays the normal authored cost and any separate CurrentNano setter applies to the caster. |
| Refusals | The generic path could announce a successful cast or run a sibling setter even when the travel effect could not execute. | Missing anchors, stale team/anchor context, missing actor and invalid session fail before travel-specific cost, recharge and success publication. Scheduled transfers recheck membership and anchor ownership before departure and arrival. An accepted transfer that later fails follows the ordinary transfer recovery path. |
| Orbital Apartment claim | The OnUseItemOn program lists promotional text and vehicle creation ahead of unsupported apartment creation. There was no required-ownership route gate for the program. | The entire apartment claim refuses before a promotional reward, feedback about delivery, or entitlement mutation. Canonical template 281160 and original offered item 281835 were used in the acceptance test. |

The implementation uses the existing cast, item admission, player pose and transfer owners. [Nano runtime](../../AORebirth/Server/ZoneEngine_New/Core/Nanos/NanoRuntime.cs) · [Anchor and recall](../../AORebirth/Server/ZoneEngine_New/Core/Nanos/NanoTravelAnchor.cs) · [Item admission](../../AORebirth/Server/ZoneEngine_New/Core/Inventory/ItemTemplate.cs) · [Production-path tests](../../AORebirth/Server/ZoneEngine_New.Tests/WorldTravelEffectTests.cs)

The exact original server radius, recall timing during death and resurrection, persisted anchors after a server restart, raid subgroup eligibility and cross-engine recall remain unverified. Current admission requires a living, connected recipient in Shadowlands. The recorded anchor is scoped to the current player object, team ID and live playfield instance. A recycled playfield ID cannot stand in for an expired anchor.

## Apartment and city route authority

The [apartment placement ledger](../Audits/EffectConformance/EFFECT_APARTMENT_PLACEMENTS.csv) joins 575 original placements across 136 exterior resources to their authored door, mask, matching card and restored destination. It preserves each source pose. An exterior position is not a landing pose inside the apartment.

| Door | Apartment | Card | Destination | Placements |
| ---: | --- | ---: | ---: | ---: |
| 118262 | Omni-Tek | 32535 | 1406 | 300 |
| 118263 | Neutral | 32535 | 1407 | 69 |
| 118264 | Clan | 32535 | 1405 | 196 |
| 225624 | Jobe | 226250 | 4327 | 3 |
| 225625 | Jobe Luxury | 226251 | 4534 | 3 |
| 281160 | Orbital | 281129 | 6001 | 4 |

The first five doors order creation ahead of entry and carry the allowed/owned masks, the authored free-slot condition and the additional stat gate. The Orbital claim has separate item-on-door content with a same-name entitlement distinct from the issued access card. Public gameplay sources establish main-inventory key checks, owner-first entry for teamed guests, and the distinction between the chosen exterior entrance and the interior template. Those sources do not identify the six exact original arrival poses or the server state needed to resolve durable ownership and the paired return. The 036 observation index has no zone proxy observations for the six apartment resources. Its selected housing travel rows include alternate Grid and internal routes, without the owner-linked normal exterior return. The current repository has no authoritative rental assignment store tying a character and key to a particular exterior door and private interior across restart. Enabling entry by resource ID would send characters into a shared map or an unproven landing. [Original Rubi-Ka guide](https://www.az-net.at/wp-content/uploads/2014/05/gameguide.pdf#page=58) · [Jobe Apartments](https://www.ao-universe.com/guides/shadowlands/gameplay-guides-5/jobe-apartments) · [Apartment ownership and Orbital claim](https://wiki.aodb.us/wiki/Apartments)

The 036 city export contains 279 controllers, 6,537 zone masks and 85 building templates. It identifies structure and socket geometry and 18 interior references. The [world travel instruction ledger](../Audits/EffectConformance/EFFECT_WORLD_TRAVEL_SCOPE.csv) lists the six milestone opcodes and records each canonical instruction or original placement-resource instruction. The three original ICC shuttle placements in PF655 carry city operands 5002, 5001 and 6010 with localizer references 70538, 70537 and 71546. The separate Organization City Door template 281586 points to 6010 with 71546. Grid's PF152 Exit to Controller 95351 has an operand-free 53176. Public documentation describes city purchases, the organization's Grid exit, and guest tickets. No authoritative organization-to-purchased-plot assignment, lease, guest entitlement, or ownership-scoped entrance and return binding exists in the current runtime catalog. Completion requires an identity-linked original entrance and return witness for each private destination, plus a reviewed durable owner/key or organization/plot authority that the receiving zone can enforce. A city template alone cannot authorize entry to a specific organization's instance. The existing public and authored raid/team routes are preserved. [Player City Building Guide](https://www.ao-universe.com/guides/alien-invasion/tradeskill-guides-3/general-crafting-2/player-city-building-guide) · [Funcom 18.6 release notes](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2739&table=CONTENT&template=content)

## Corpus coverage

| Measure | Effect 002 | Effect 003 |
| --- | ---: | ---: |
| Used opcodes | 134 | 134 |
| Direct item-dispatch handlers | 53 | 53 |
| Candidate-complete programs | 99,890 | 99,896 |
| Absent or ignored instructions | 8,660 | 8,654 |
| Programs with an absent or ignored instruction | 7,087 | 7,081 |
| Templates with an absent or ignored instruction | 6,799 | 6,793 |
| Environment resources with an absent or ignored instruction | 60 | 60 |

The milestone ledger has 52 instructions across 14 templates and 27 supplemental environment resources. It contains 34 EnterApartment, six CreateApartment, one OrganizationGrid, four SetAnchor, three RecallToAnchor and four InstancedPlayerCity rows. Six nano rows gained a scoped production route for 53208/53209 through NanoRuntime. Test Item Bind 233472 remains unsupported because it has no established player or team ownership contract. None of the 53109, 53137, 53176 or 53233 rows count as implemented. The orbital guard changes rejection behavior, with no entry route credited. GameData and packed meshes remain identical.

## Validation

| Check | Result |
| --- | --- |
| Before correction | Canonical Awaken Shadowland Soul Memory returned success through immediate execution without an anchor. The unchanged baseline failed the new negative test at its first assertion. |
| Focused server gameplay | **32/32 passed** across WorldTravelEffectTests and PlayfieldTransferTests. The three new cases cover missing-anchor refusal, Orbital claim rejection, and a real team cast through departure, redirect and receiving-zone activation. The latter verifies an outsider, negative effective range, distance, and an interruption with unchanged caster nano and recharge. Successful recall moves only the selected teammate and retains its anchor on reconnect. An independent byte reader verifies coordinates, heading and the destination in the cross-playfield teleport and confirms a subsequent local recall has no zone change. The existing playfield suite also verifies Albtraum team and Pandemonium raid isolation. |
| Matched regression | **1,246 passed, 28 inherited failures, 11 inherited skips.** The 28 retained failure names, first-line error signatures and 11 skip names match Effect 002. The suite returns a failing exit status for the inherited failures. |
| Offline coverage | Three census unit tests passed. Two complete regenerations yielded identical bytes for all eight CSVs and the summary. All checked-in inventories match those generated files. |
| Canonical GameData | `verify` passed with 480 packed navigation meshes and 9,725,113,168 unpacked bytes. The verified feature-build manifest is 57e73fb11cfd657875207d99370e9798607bb3b6b174270e3b2f7ca9a942897e. Both Git content trees match the start of this task. |
| Four-engine Windows build | Passed for ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New through the development feature wrapper and existing build entrypoint. |
| Architecture and runtime catalog | Passed the local content-boundary gate with zero introduced architecture findings, 19 catalog contract tests, seven catalog admission/source tests and 15 catalog fixtures. The receipt validates 25d87993352c8bf1d0d9810bb346922154996d83. The documentation-only amendment records the result. |
| Git and scope | Git whitespace and connectivity checks passed. The original checkout retained the same 170 status entries with the same fingerprint. Progression 001 stayed at 55352d35cd75ead4b5584f499eceba21b1095631. |

Commands ran under the owning worktree's monitored Windows development lease. The matched filter reuses the Effect 002 selection and includes `WorldTravelEffectTests`. Automated server verification used the actual production runtime and canonical templates with a controlled server clock. Official-client gameplay was not exercised.

~~~powershell
py -3.13 -B Tools/tests/test_effect_conformance_census.py
py -3.13 -B Tools/tests/effect_conformance_census.py --evidence-root 'E:/AO stripdown' --output <owned-output>
py -3.13 -B Tools/canonical_gamedata.py verify
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter <matched-or-focused-selection> --environment DOTNET_TieredCompilation=0
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning-checkout>\NewZoneEngineBuild\build.cmd'
py -3.13 -B Tools/validate_local.py --base 8d4ac4148ce00bf6360e7efcd062727fc6654bc6 --receipt <owned-receipt>
git diff --check 8d4ac4148ce00bf6360e7efcd062727fc6654bc6 HEAD
git fsck --connectivity-only --no-dangling
~~~

## Next milestone

The next roadmap milestone separates action-table metadata from executed item effects. It covers 53028, 53033, 53182 and 53044 with the existing action readers and admission rules. [Effect implementation roadmap](../Audits/EffectConformance/IMPLEMENTATION_ROADMAP.md)
