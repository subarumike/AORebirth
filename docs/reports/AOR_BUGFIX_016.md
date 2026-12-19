# AOR-BUGFIX-016 — Albtraum Pocket Boss crystals

Starting revision `77859b79bc01e416783279434d570324f4e185b9` on `codex/aor-bugfix-012`. Bugfixes 006, 007, 007B, 010, 011 and 012 are ancestors. This work uses the integration checkout created for Bugfix 012.

## Original evidence and baseline

**Observed.** The retail guide identifies five ready-to-use Xan Essence crystals and the glowing statue at the north end of the one-team instance. The contemporary test-server report calls it the Altar of Summoning. Neither specifies a use radius, a precise landing or the retail loot chances. [AO Universe Albtraum](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum) · [17.3 Albtraum preview](https://athenpaladins.org/forums/viewtopic.php?t=2571)

**Proven from resources.** The read-only AO Stripdown `rebuild/exports/original_gameplay_effects/{index.jsonl,definitions.bin}` binds all five QL250 crystals to template 267791 through the same requirement program, `OnTarget` then `ACGItemTemplateID == 267791`. There are no ToUse skill or mission requirements. Native OnUse is ordered spawn (53063), destroy the used crystal (53130), and unconditionally lock Nano Programming (53033, native operands `[3,160,300]`). The separate OnActivate metadata is 53028. The altar uses mesh 210784 and its own item-on-object action only emits the mismatch text. [AO Galaxy altar](https://www.aogalaxy.com/_items/item.php?aoid=267791)

**Proven from the production handler.** On the starting commit, using the canonical Sister Merciless crystal with the real, published altar selected produced zero NPCs and a 300-second Nano Programming lock. The ordinary inventory route bound the effect's target to the player. The selected-object criteria for spawn and destruction therefore failed, but the unconditional lock still executed successfully. The existing 53063 handler is `SpawnMonster2`. Its character-based path spawns at the supplied character and does not provide the selected-static, private-instance transaction this program requires.

The original opcode descriptor identifies the third normalized argument as `TimeExist` (`original_action_opcode_semantics/semantics.json`, ctor `0x10267`). Each crystal carries raw value 1200, NPC level 300 and zero relative offsets. The original descriptor also contains an unresolved operand 81, 80013 for four crystals and 80089 for Summoned Terror. Those source words remain intact. Treat the 20-minute interpretation as the AORebirth encounter lifetime. No original server execution trace establishes its unit for these rows.

## Content and behavior

The unchanged PF4337 `AOOU` placement resolves to Altar of Summoning 267791. Its native center is (405.44305, 30.841757, 595.1072), in server X,Y,Z order, with placement radius 1 m and heading 178°. The authored policy uses 8 m of reach, unobstructed line of sight and a ground-checked arrival at (405.44305, 30.841757, 589.0) facing 180°. Reach and landing are provisional. The placed object's registry identity is local to its private instance.

| Crystal (QL250) | Canonical NPC hash | Level | MonsterData | Max HP | Scale | Boss-specific ring |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| Sister Merciless 267799 | SSME | 300 | 252056 | 2,850,000 | 175 | 267907 / RSOM |
| Divided Loyalty 267800 | DILO | 300 | 209215 | 3,166,667 | 233 | 267905 / RF15 |
| Sister Pestilence 267880 | SEPI | 300 | 267779 | 2,850,350 | 175 | 267909 / 8W49 |
| Summoned Terror 267892 | SNTE | 300 | 213208 | 3,166,667 | 117 | 267911 / 2S80 |
| Gruesome Misery 267904 | GRMS | 300 | 247728 | 1,400,000 | 342 | 267906 / 1ATI |

The five existing level-300 profiles supply each boss's body, equipment, armor, initiative, modifiers and attacks. They retain their existing fight, targeting and threat behavior. Read-only resource records identify Merciless's Fire Breeze 252034, Viper Staff poison 154861 and Banishing Eye defensive proc 267758, Loyalty's Meatshield and attack slots, Pestilence's Tainted Earth 267783 proc on its equipped 267784–267785, Terror's level-250 Terror Offspring `TOOP` from equipped creation item 267890–267891 and Misery's three original weapon slots, including the 10% Incubating Horror 267894 proc. The sisters' shared spin includes a 10% Stunned 204604 proc. Existing gear, AI, pet and proc machinery runs these effects. Test coverage and remaining retail uncertainties are listed below. [Merciless crystal](https://www.aogalaxy.com/_items/item.php?aoid=267799) · [Loyalty crystal](https://www.aogalaxy.com/_items/item.php?aoid=267800) · [Pestilence crystal](https://www.aogalaxy.com/_items/item.php?aoid=267880) · [Terror crystal](https://www.aogalaxy.com/_items/item.php?aoid=267892) · [Misery crystal](https://www.aogalaxy.com/_items/item.php?aoid=267904)

Each boss uses one 100% ring roll and four optional rolls, from `V67W` (75%, two rolls), `R30E` (50%, one roll) and `CRMR` (25%, one roll). All use the existing `LevelMod=25` and normal item resolution. Four NPCs already had these pools. Merciless had an empty table. Its own ring and the same three shared pools restore a complete AORebirth loot table under the sister encounter's established distribution. This is provisional tuning. Corpse ownership uses the actual damage winner and existing team-rights machinery.

- `V67W` resolves the Inactive Ancient Medical Device 267735, Crystalised Memories of a Mechanic 267701, of a Sniper 267704, Inactive Ancient Bracer 267746, Dormant Ancient Circuit 267794, Inactive Ancient Engineering Device 267748, Crystalised Memories of an Archer 267708, Empty Ancient Device 267709, and Crystalised Memories of an Instructor 267710, of a Defender 267711 and of a Surgeon 267728.
- `R30E` resolves the Ancient Speed and Vision Preservation Units 267625 and 267626.
- `CRMR` resolves Crystalised Memories of a Technician 267698. Every listed pool leaf and ring resolves to QL250.

## Runtime and transaction

- `LookAt` records a selection. Right-click `GenericCmd Use` resolves the carried source. The existing use queue reads the matched two-row program and resolves the selected static in the owning registry. The selected template, canonical placement, visibility, range, line of sight and current team ownership have to agree. A delayed use revalidates the exact source and target.
- The existing spawn path constructs the NPC before payment. The existing inventory transaction validates and retires the exact single item and then publishes the actor, use notification and inventory deletion. If persistence rejects before commit, neither consumption nor publication takes effect. Replaying the same source can only see the pending locked item or the empty slot. Distinct valid activations can coexist. The legacy request carries a slot rather than an item-instance nonce, so a newly placed crystal constitutes a new usable source.
- A living summon expires on the owner tick. Death goes through normal corpse creation and loot. A temporary encounter's proc-spawned child honors the positive native lifetime operand without outliving its parent encounter deadline. NPC combat pets use existing ownership and death/despawn cleanup. Both routes remain in the same private instance.
- Removed only the five executable LockSkill rows. Each deleted lock occupied the last row in both the executable and serialized source event lists. Removing both occurrences preserves positional mapping for the ten remaining spawn and consume rows. All five OnActivate rows and the original AO Stripdown evidence were preserved. The full 131,807-template comparison verified byte identity of all unrelated definitions. The NPC catalog comparison covered 6,248 hash groups, with one changed loot table. The corpus has 382 templates with OnUse 53063, including 181 with the ordinary Incarnator 227466 predicate. Those ordinary programs have independent QL, target and side effects and keep the preexisting route and original rows. The 53063 character-path recipient limitation also merits separate verification for those records.

## Validation

| Gate | Measured result |
| --- | --- |
| Focused baseline | Actual Sister Merciless crystal, published altar, zero spawns, 300-second Nano Programming lock. |
| Focused candidate | 22 passed across the selected-summon, NPC combat-pet and hash-spawn/death suites. |
| Production-path playthrough | All five spawned at the authored combat landing, were published to the activating team, took controlled player combat damage, formed corpses and transferred their matching QL250 rings. The other team received no spawn frame and did not acquire corpse loot. The test decoded the NPC identity from the raw outgoing frame. |
| Encounter effects | The loaded Sister Merciless profile uploaded Fire Breeze. A deterministic connecting weapon-hit proc created Tainted Earth and the owner tick removed it at 25 seconds. The existing combat-pet controller produced level-250 Terror Offspring and the boss's death dismissed it. Tests retained the normal mission and secondary-spirit regressions. |
| Ownership and integrity | Absent, wrong, distant and foreign targets were refused. An injected pre-commit storage failure published nothing and preserved the item. Concurrent duplicate requests produced one boss per consumed item. A prior Nano Programming lock retained its original deadline. Both teams had independent living actors. Reentry with a teammate resident preserved the existing boss. The owner tick expired the encounters. Abandonment invalidated reentry and disposal removed that instance's actors while the other remained active. |
| Matched regression | 1,232 passed, 37 inherited failures, 11 inherited skips. Reconciled the baseline-matched run with its four directly affected reruns against the final item file. All remaining failure names, error messages, first stack frames and skip names matched Bugfix 012. Validation caught the old SpellData count and then the positional pairing between the two serialized event lists. The final data removes the five mirrored lock rows as well, retaining metadata 9 on each surviving effect. The catalog contains 425,863 executable rows, 425,853 with metadata 9. |
| Architecture and catalog | Passed the repository content-boundary gate. The runtime architecture guard reported zero introduced findings. |
| Four-engine Windows development build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New built successfully. The governed build and final focused-test receipts selected identical GameData. |
| Canonical GameData | Manifest `fb685fa5d5ee3d71427df4839ccf86291d4285e1fafe5db892ecaeb75376a7c9`. All 480 packed navigation meshes and 9,725,113,168 restored bytes verified. All 131,807 item and nano definitions were compared. Exactly the five Albtraum crystals matched the new route. |
| Git integrity | Whitespace and connectivity checks passed. The original checkout retained the exact 170-path status fingerprint. The Effect Conformance and Progression branch tips matched intake. |

Commands used the existing monitored reservation and subprocess ownership runner.

~~~powershell
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter '<recorded test selectors>'
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning checkout>\NewZoneEngineBuild\build.cmd'
python -B Tools/validate_local.py --base 77859b79bc01e416783279434d570324f4e185b9 --receipt '<owned receipt>'
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
~~~

Process deadlines were 600 seconds for focused tests, 1,050 seconds for matched regression, 1,000 seconds for the four-engine build, 780 seconds for architecture and 850 seconds for canonical verification. The baseline-matched suite ran at `b46a47e734c237c466d806559509fe7e32d7d2f9`. The focused item and selected-summon rerun, the four-engine build, catalog/architecture gate and canonical verification ran at `9b58bdade44711de68d932259065d787bc919130`. The corpus comparison preserves the previous suite's inputs outside the five records, and all four directly affected cases were rerun. The final amendment contains only report updates. Review evidence remains under the owning worktree's ignored `.local/bugfix-016/` directory.

## Remaining uncertainty

Official-client appearance and retail balance remain unverified. The retained capture references in Bugfix 007 and the local capture indexes supplied no identity-linked recording of the optional summon through loot. The reports and resources support the named actor profiles and documented abilities. They do not resolve original per-boss proc rotations, all bespoke phases, the unknown operand 81, exact use range, original spawn coordinates or retail drop weights. The exact-identity, server-side inventory and instance behavior is covered by the production-path tests.
