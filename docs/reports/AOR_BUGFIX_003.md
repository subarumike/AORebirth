# AOR-BUGFIX-003 — Pandemonium raid instances and progression

Starting revision `b9babd9511a539398a0cb6047c5e893700570dbf`, deployed public master at task start. Work ran on `codex/aor-bugfix-003` in the existing clean integration worktree.

## Tester findings

| Defect | Root cause at the deployed revision | Correction |
| --- | --- | --- |
| Ordinary enemies respawn in about five minutes | Of the 209 ordinary PF4389 placements, 197 used 240 seconds and 12 used 60, 300, 400 or 500 seconds. The scheduler used each authored delay. | All 209 become eligible after 600 seconds before progression. Existing cell activity and placement limits still apply. The 12 specialized placements keep their exact timers. |
| An RI can enter but never locks | The altar required a Raid Interface. Transfers used a shared world without a raid owner or a character lock ledger. | First entry allocates a private world for the stable raid ID. A qualifying kill locks eligible characters to that instance for four hours. The Beast has a separate nine-hour lock. |
| Ordinary enemies return after the first Zodiac | The spawn lifecycle had no progression signal. Pending schedules and later cell activation could repopulate cleared areas. | The first qualifying kill cancels pending ordinary respawns. Living and untouched placements retain their state. Tagged placements retire on later deaths. Independent raids retain separate progression. |
| Zodiacs leave their positions | The 11 resolved named Zodiac leaves had no encounter-specific movement restriction. Some share movable native body profiles. | The named Zodiacs spawn at their authored anchors. AI and motor omit pursuit, wandering and displacement while retaining facing, targeting, combat and death. |

The ten-minute timer and instance-wide stop after the first qualifying kill are requested AORebirth behavior. The retail guide describes different respawns by route. [AO Universe Pandemonium guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2)

## Original evidence

- Funcom’s 17.10 notes distinguish RI ownership at creation from a character lock created by a key event. The original client’s `cd_image/text/help/RaidCommands.html` and `RaidWindow.html` describe active character locks. The raid guide documents four hours for Zodiacs, portal guards and The Night Heart, with a separate nine-hour Beast lock. [Funcom 17.10 patch notes mirror](https://www.moddb.com/games/anarchy-online/downloads/patch-17-9-3-to-17-10-0-1), [AO Universe raid guide, sections 1–3](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/pandemonium/pandemonium-2)
- Stripdown’s `Docs/AO_REQUIREMENT_OPERATOR_121.md` and `Docs/evidence/AO_TRANSPORT_REQUIREMENTS_033.md` identify Caina’s altar in PF4328, statel `0xc00410e8`, its RI requirement, and the failed entry response. The original destination is resource 4389 and localizer 528677. `Docs/evidence/AO_REQUIREMENT_OPERATORS_051.md` establishes the timer and playfield-name reader for RaidIIR’s `0x3b3b2878` row. Other identity words remain unresolved. The lock is server-enforced and has no new RaidIIR packet.
- The original 024 export `rebuild/exports/original_gameplay_effects/` contains instance-lock opcode `53231` at decoded byte 467 in each of `245407`, `245410` and `245411`. Their global offsets are 2277123614, 2277124125 and 2277124636. These PF4389 termination programs have a separate portal spawn at byte 391. The native client has an empty operand schema and no local lock evaluator. The lock wear item `275628` links named encounters and The Night Heart. Its referenced nano `275629` is missing from the canonical corpus. Beast room marker item `281964` and nano `281968` establish a separate scope.
- PF4390 has 60 original one-way To The Beast vicinity statels targeting PF4391. Four PF4389 `TeleportProxy2` vicinity pads target lines 4, 9, 12 and 13 within the same playfield. The private runtime ID now survives those pad moves. The client receives the original playfield resource ID for geometry.
- Named Zodiac leaves share different native body profiles. Funcom describes a general Pandemonium return-to-spawn rule. The fixed-position requirement here applies to the named encounters. Exact retail displacement exceptions remain unverified. [Funcom 18.6 patch notes](https://archive.anarchy-online.com/wsp/anarchy/frontend.cgi?func=publish.show&func_id=2739&table=CONTENT&template=content)

## Affected encounter content

| Ordinary enemy | Hash | PF4389 placements |
| --- | --- | ---: |
| Corrupted Xan-Len | LDOT | 60 |
| Corrupted Hiisi Berserker | RASI | 56 |
| Corrupted Xan-Kuir | RGGU | 40 |
| Corrupted Xan-Cur | TWHR | 53 |

The row comparison matched all 221 positions, flags, hashes and order. The 12 specialized placements retain every field. These are three `YTGO` dog placements (28,800 seconds each), four Zodiac groups (21,600), three portal guards (1,800), The Night Heart (21,600) and one `JHBL` static placement (30). The Beast’s 32,400-second timer and all non-instanced spawns are unchanged. Bugfix 001’s Corrupted Xan-Len protection retains its existing finite grace and wake behavior.

| Zodiac placement group | PF4389 anchor (X, Y, Z, rounded) | Stationary leaves |
| --- | --- | --- |
| PAZD | 400.91, 25.90, 385.58 | Scorpio VGTX, Capricorn TRWK, Sagittarius AGIT |
| PAZO | 480.12, 25.28, 147.24 | Cancer MBSB, Aquarius BLKJ, Gemini PSYO |
| PNZD | 390.02, 25.20, 254.59 | Taurus RTRF, Pisces WQYF, Libra VBDQ |
| PNZO | 150.63, 14.11, 281.90 | Aries CHHJ, Virgo JDDI |

The original guide names Leo. The canonical groups have no resolved Leo leaf. Scope covers all 11 resolved named leaves and four authored Zodiac placements.

| Progression kill | Vortex hash | Exact template | Authored route |
| --- | --- | ---: | --- |
| Timid Spectral Scourge | EGVR | 281487 | Public PF4328 to PF4329, or a raid midpoint in PF4389 |
| Senior Subjugator | ENVT | 281501 | Public PF4329 to PF4330, or a raid midpoint in PF4389 |
| The Pandemonium Subjugator | EYVR | 281513 | Public PF4330 route, or raid transit PF4390 |
| The Beast | EEVR | 245371 | Temple of Home, PF1404 |

Each vortex hash previously shared the same 20 candidate templates. The corrected aliases select the exact original template for each route. No other item-alias keys changed. `MonsterCombatRules.json` adds only the 11 fixed-position leaves. PF4389, PF4390 and PF4391 metadata add only their typed raid policies. Navigation inputs and `GameData.Packed/` are unchanged.

For gameplay scope, the four ordinary hashes also have 294 placements in public PF4328, PF4329 and PF4330. Those public timers retain their prior authoring. A complete placement-hash scan found the four Zodiac groups once each in PF4328 and once each in PF4389, with no other named or grouped placements. The fixed-position rule applies to those named encounters in both resources.

## Ownership, lockouts and persistence

The ZoneEngine that owns the entrance allocates private worlds through the existing World lease service. The raid ID survives leader changes. An ordinary team, a different raid’s portal and an incompatible live lock all fail before transfer. A member who joins later can enter if eligible and receives a lock only at a later qualifying kill. The empty transit links to the same raid and shares the parent lock. The Beast Lair has an independent lock ledger and still requires that raid’s transit.

The character snapshot stores the private runtime ID. Client travel and the login character list use the resource ID for geometry and display. A short reconnect can resume under the current RI or an exact active personal lock. Full logout uses the existing RI departure behavior. A character with a matching lock can reopen the same retained playfield. Expired, unknown or ineligible saved instances return through the authored exterior landing. This landing is a safe server recovery position near the exterior garden statue.

Progression is immediate at accepted player-credited combat death, before the existing delayed corpse publication. Ordinary 600-second clocks start at the existing corpse publication boundary. Progression, scheduled suppression and personal locks last in the owning Zone process. Locked playfields are retained even while empty, and expire through normal idle retirement after their retention eligibility ends. Restarting or losing that process retires its private playfields and in-memory locks. The stale character position goes through the exterior fallback. Database schema and player inventories are untouched.

## Validation

Validation used the repository’s monitored Windows feature runner. Test and build stages were bounded to 800–1,320 seconds per phase with process-tree cleanup. The test client was the existing server-side fixture and packet reader.

| Check | Result |
| --- | --- |
| Candidate focused suite | 83 passed and eight inherited failures. The tests exercised two RI-owned worlds, leader transfer, late entry, rejected reconnect after leaving the RI, save-point respawn, accepted reconnect, independent lock expiry and abandonment. A credited encounter kill locked both present characters and canceled a pending ordinary respawn before corpse swap, while the same deadline still repopulated the second raid. Eight vortex deaths published their expected world items. The native parser resolved all 64 vicinity routes, production spawn tests covered all four canonical Zodiac groups, and the Corrupted Xan-Len grace checks passed. |
| Exact deployed baseline for supplementary movement and mission fixtures | 1 passed, 8 failed. The same eight names, messages and first frames reproduced at `b9babd9511a539398a0cb6047c5e893700570dbf`. Five are standalone path-motor expectations and three stop in the existing Subway vendor fixture. These classes are outside the established 1,085-test passing baseline. |
| Established gameplay regressions | 1,085 passed, 37 inherited failures and 11 skips. Every failure name, message and first stack frame matched the established regression run. The skipped case names also matched. |
| Vortex baseline replay | Replaying the deployed four aliases in the same production death path produced item 245058 in all eight cases. With the corrected aliases, all eight published the exact destination item and authored lifetime. The replay restored canonical input byte-for-byte. |
| Architecture, governance and runtime catalog | Passed. Zero introduced architecture findings, 206 inherited open findings, 19 catalog contract tests, seven admission and source tests, and 15 Windows runtime fixtures passed. Both local governance guards passed. |
| Four-engine Windows build | Passed. The governed Windows development build compiled and verified ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New. The build verified 480 restored navigation meshes. The receipt is development-only. |
| Git and scope integrity | Diff whitespace and Git connectivity checks passed. The integration branch contains one scoped commit. The original checkout retained its 103 pre-existing status entries. The GameData row and key comparisons above match the canonical Git diff. |

The focused selector covered `RaidPlayfieldRegistryTests`, `HashSpawnDeathSpawnTests`, `CorruptedXanProtectionTests`, `PlayfieldTransferTests`, `PandemoniumRaidContentTests`, `CharacterMotorPathTests`, `LoginMovementHydrationTests`, `WorldLinkShutdownTests`, `PlayerDeathRespawnTests`, `MissionNpcCombatPolicyTests` and `CombatRulesTests`. Executed commands used `tools\windows_release_contract.cmd run-feature-validation -- "<dotnet>" test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj -m:1 --filter "<selector>"`, `Tools\validate_local.cmd --base b9babd9511a539398a0cb6047c5e893700570dbf --receipt .local\aor-bugfix-003\architecture-gate.json` and the governed `NewZoneEngineBuild\build.cmd` wrapper.

The in-world fixture drove raid formation, actor transfers and the actual reconnect queue. It verified the private saved identity, decoded the native resource identity in the teleport and SCFU messages, and checked the Full Character packet type. It also drove the production death grace and save-point return with a three-second tick. A separate kill fixture exercised damage attribution and the real death notification into the raid and spawn owners.

The private worktree’s focused, baseline, regression, architecture and build evidence is retained under `.local/aor-bugfix-003/`. The monitored checks ran with the existing storage reservations and free-space reserves.

## Known limits

The controlled tests exercise production server code and serialized client messages. Official-client movement, raid-window display and a live multizone raid still need tester observation. The exact retail policy for kicking a member from a live encounter and the grace after leaving the RI in the Beast Lair remain unverified. The original client evidence does not resolve all raid-lock display fields. Leo remains absent from the available authored groups. The owning Zone process retains lockouts and progression for its live instances, so an engine restart ends that state and uses the exterior fallback for affected saved positions.
