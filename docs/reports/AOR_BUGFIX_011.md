# AOR-BUGFIX-011 — Albtraum secondary enemy scale and spawn accounting

Starting revision `1f7854d642b583605c561e3e34f8307516e0b1e5` in the existing integration worktree. The four involved NPC definitions, both equipment-death bindings, physical placements and relevant spawn and corpse code match deployed public revision `d9693b1c837144c50fe2d6a4b05d71377a29deab`. [Death-trigger implementation](AOR_BUGFIX_006.md) · [Keeper encounter](AOR_BUGFIX_007B.md) · [Hunt population transition](AOR_BUGFIX_010.md)

## Size and corpse visibility

The deployed NPC templates set Scale (stat 360) to 9, 10 and 12 at levels 1, 150 and 300. Level 260 resolves to 11. The initial SimpleCharFullUpdate carries that effective scale. Combat retains it and corpse construction copies it into the CorpseFullUpdate stat array. The publisher reproduces the undersized template input through both paths.

| Parent and living model | Secondary and ghost model | Scale bands before → after | Level 260 spawn and corpse before → after |
| --- | --- | --- | --- |
| Soul Stealer KGBP, 30260 | Vengeful Spirit VNSI, 260524 | 9/10/12 → 90/100/117 | 11 → 112 |
| Voracious Horror VAHO, 214973 | Vengeful Anima VOHR, 260513 | 9/10/12 → 90/100/117 | 11 → 112 |

Read-only export 022 `monsters.jsonl` links each original living model and its ghost variant. Each pair shares all 17 appearance-group mappings, the stat 421 key and vertex count. CAT rows 49/312 have 708 vertices and virtually equal first header floats. Rows 238/311 have 2,817 vertices and virtually equal first header floats. The ghost variants retain their own CAT and material references. The AORebirth adult curve comes from the two corresponding parents at the same levels. Exact retail adult scale and the reported three-to-five-second growth animation remain unverified. The corrected value is published immediately when the delayed actor appears.

Original appearance and gameplay exports 022 and 024 expose no scale stat write in the equipped records. The Voracious Horror’s periodic gaze action reaches nano 268174, which modifies four other stats. The native delayed-spawn rows retain their original hash, level interpolation, zero offset and eight-second delay. The existing ghost models, equipment, loot aliases and source bindings stay in place. The change touches six Scale values in two canonical template families.

The per-playfield audit found two delayed parents here, Lord Ghasap’s two ordered successor types and the two Inferno portal-only bindings. Ghasap’s elites and Reborn Lord Ghasap have ordinary scale ranges (148–157 and 228–242). The separate Dreadloch durable successors LAM2 and LIMO use 137 at level 300. The Keeper's level-205 `ABSS` add uses the Vengeful Spirit model and a provisional scale 13. It is summoned by a different authored encounter and lacks a verified adult size for its own role. Its existing value and the Keeper progression were preserved.

## Spawn probability and production accounting

The eligible hash-spawn parent must confirm a combat death and carry the exact original wearable endpoints. The callback claims the death once, draws once, validates the native program and enqueues an eight-second request in its owning playfield. The spawn tick consumes the request and publishes an independent child through the local visibility system. Ordinary cell sleeping controls the original hash placements. The child is a death-event spawn with its own identity and survives that control. Instance shutdown intentionally discards pending requests in that instance. A fresh instance has its own queue.

| Stage | Soul Stealer → Vengeful Spirit | Voracious Horror → Vengeful Anima |
| --- | ---: | ---: |
| Production probability function, 100,000 seeded draws | 25,124 (25.124%) | 24,953 (24.953%) |
| Eligible parent deaths | 10,000 | 10,000 |
| Probability evaluations | 10,000 | 10,000 |
| Successful draws | 2,515 | 2,557 |
| Delayed requests scheduled | 2,515 | 2,557 |
| Cancelled or discarded within the admitted instance run | 0 | 0 |
| NPC creations completed | 2,515 | 2,557 |
| Registered in the correct instance | 2,515 | 2,557 |
| Spawn notifications delivered to each of two eligible sessions | 2,515 each | 2,557 each |
| Alive, attached and attackable after another five seconds | 2,515 | 2,557 |
| Effective rate per eligible parent death | 25.15% | 25.57% |

The census rotated overlapping batches of 25 deaths through all 15 Soul Stealer and 25 Voracious Horror locations. It drove the production health damage, death confirmation, wearable processing, original random function, delayed spawn service and visibility publisher. It counted completed instantiations from the existing spawn log independently of the registry and each recipient's published identities. The two seeded streams use 68105 and 79607. The before-and-after saved runs have identical lifecycle counts. A separate shutdown case cancelled one queued spirit in its retiring instance while the other instance spawned its own spirit. The configured probability remains 25%.

AO Universe independently documents that both parents can produce spirits and advises waiting after a kill. The local runs measure admitted, observable server spawns. The reported live sighting rate could reflect the tiny size or players leaving the area before the eight-second spawn. The tester count by itself cannot separate those causes. [AO Universe Albtraum guide](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum)

## Gameplay and release validation

The focused run passed 38 tests. Independent byte readers measured Scale 11 on both baseline spawn and corpse packets and 112 on both corrected packets. They read the original MonsterData in the spawn frame, and the ghost CAT mesh and owner identity in the corpse's stat payload. After nonlethal damage and a five-second advance, both actors retained the same scale. The normal GenericCmd corpse-use handler denied the unrelated player and accepted the loot winner. The existing inventory handler moved the Vengeful Spirit’s Xan Essence Crystal – Gruesome Misery (267904) and the Vengeful Anima’s Inactive Ancient Medical Device (267735) on separate runs. Replaying the loot move caused no duplicate persistence mutation.

The Albtraum playthrough zoned the leader to Inferno while the batch was pending. Both ghost types appeared at full size for the retained instance, while a separate team received no death-event actor. The existing hunt retirement, repeatable miniboss waves, bomb replacement, Keeper, necklace and Wen-Wen checks passed. The focused run also covered Lord Ghasap’s two waves, local sleep and return, independent instance shutdown, and Corrupted Xan-Len healing The Night Heart.

| Check | Measured result |
| --- | --- |
| Deployed-equivalent reproduction | 2 packet and loot cases reproduced scale 11. Both baseline census cases fully reconciled. |
| Focused regression | 38 passed. |
| Combined regression | 1,219 passed, 37 inherited failures, 11 inherited skips. Every failure name, error message and first stack frame matched Bugfix 010. All skip names matched. |
| Architecture and runtime catalog | Passed. 45 architecture mutation tests, 19 catalog tests, seven catalog intake/source tests, and 15 runtime fixtures. The guard retained 206 inherited findings and reported zero new ones. |
| Windows four-engine build | Passed. Chat, Login, World and Zone outputs matched their recorded hashes. The build used the same complete GameData manifest as the focused and combined checks. |
| Canonical GameData | 6,917 runtime entries checked. Only `NpcTemplates.json` differs. The structural comparison of all 6,248 template keys found exactly six scale operands in two families. Manifest `57e73fb11cfd657875207d99370e9798607bb3b6b174270e3b2f7ca9a942897e`. |
| Git integrity | `git diff --check` and `git fsck --connectivity-only --no-dangling` passed. |

The implementation revision `dbefaee25b600ae51b1ebc414945981624619074` was validated before the report-only amendment. Runtime checks used the owning checkout’s `Tools/windows_release_contract.py run-feature-validation` with `dotnet test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj`. Architecture and catalog used `Tools/validate_local.py --base 1f7854d642b583605c561e3e34f8307516e0b1e5`. The four engines used the same feature wrapper with `NewZoneEngineBuild/build.cmd`. The checks used the monitored storage pool, bounded process deadlines and Job cleanup. The canonical manifest, packet evidence and validation receipts are retained in the integration worktree’s ignored local evidence.

Official-client transparency, on-screen selection and the live observation rate still need tester verification. Server checks used local sessions, canonical GameData and production handlers. This local commit is ready for Deployment 004 release validation.

Owned scratch was retired. The worktree retains 91,680 bytes of task logs and content evidence, 7,411,973 bytes of standard feature receipts and 93,141,637 bytes of reusable Windows Debug outputs. The existing 480 verified navigation meshes were reused.
