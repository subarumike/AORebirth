# AOR-BUGFIX-017 — Albtraum loot table completion and drop rates

Starting revision `89883782f0b93b40863e40e011777b59373ce712` in the Bugfix 012 integration worktree. Bugfix 016 is the direct baseline. Prior encounter, visibility and summoning fixes are retained.

## Evidence and findings

- **Observed.** The original Albtraum guide places the three minibosses in the same reward tier and groups the five crystals as optional Pocket Boss summons. It documents four copies of each bomb component. The contemporary player guide, AODB tradeskill recipe and item records identify the materials and their uses. The public references do not provide a per-miniboss breakdown for the requested Memories or Inert Knowledge Crystal, or retail odds for these rewards. [AO Universe Albtraum](https://www.ao-universe.com/guides/shadowlands/quests-guides-2/inferno/albtraum) · [Contemporary loot and tradeskill guide](https://athenpaladins.org/forums/viewtopic.php?t=2655) · [AODB Ancient Engineering Device](https://wiki.aodb.us/wiki/Ancient_Engineering_Device)
- **Proven from original resources.** The AO Stripdown read-only `original_gameplay_effects` index and raw definitions verify the item identities and QL250 for all listed requested drops. The bomb components are QL1. The investigation 057 identity export establishes the limits of client placement and spawn evidence. Those resources and the retained capture references from Bugfixes 006, 007 and 007B supplied no kill-to-corpse evidence identifying the missing rewards on a specific original miniboss or proving retail rates. The 358-row AOSharp index contained no PF4337 session. The 383-session combat inventory contained no match by the five names in 34,306 NPC generations and no PF4337 profile among 1,759 profile keys. The 36-row retained evidence index provided no additional named lead. [Inert Knowledge Crystal](https://www.aogalaxy.com/_items/item.php?aoid=267737) · [Inactive Ancient Bracer](https://www.aogalaxy.com/_items/item.php?aoid=267746) · [Scientist Memory](https://www.aogalaxy.com/_items/item.php?aoid=267713) · [Dormant Ancient Circuit](https://www.aogalaxy.com/_items/item.php?aoid=267794)
- **Proven from the baseline catalog and generator.** Vengeful Anima (`VOHR`, level 260) had two independent rolls, 20% and 10%, on `YB7Y`. The bracer occupied one of its 24 equal QL250 tickets. The chance of at least one bracer was `1 − (1 − 0.20/24)(1 − 0.10/24)`, or 1.2465%. The chance of two was 0.00347%. The baseline produced 3,142 bracers across 3,133 corpses, including nine with two copies.
- **Proven from the baseline catalog and generator.** Vengeful Spirit (`VNSI`, level 260) already made one 1% roll on `GJKC`, whose five equally eligible leaves have a 0.2% chance each. Bugfix 011's demonstrated Gruesome Misery drop belongs to that existing pool. Both bindings were preserved.
- **Proven from the baseline catalog and generator.** The three reported miniboss crystals were already available through the bindings below. Dormant Ancient Circuit already occupied one of the five `6Y0Q` device tickets on Wings and Horror. All five requested Memories and Inert Knowledge Crystal were absent from the three miniboss tables. The established `418K` pool contains different Memories and Energy Infused Crystal.

## Corrections and full authored rolls

Anima's two broad rolls now use `ABVEX`. It preserves all 24 ticket positions and replaces the old bracer leaf with `ABVNO`, a corpse-specific zero-acceptance ticket. No retry occurs when that ticket is drawn. This keeps the other 23 tickets' weights and the old broad roll probabilities unchanged. One direct 1% `ICAC` roll supplies the bracer (maximum one). The shared `YB7Y` category and `ICAC` definitions stay unchanged. The zero-acceptance alias makes 267746 non-unique for reverse item-hash lookup. The sole consumer of the reverse lookup is legacy vendor stock correlation, and the catalog has no such offer for that item.

The new miniboss assignments are **provisional AORebirth tuning**. Existing Albtraum group evidence supports the tier. The specific assignments are split across the three bosses to provide distinct sources and a chance comparable to the established 3–5% effective rates in their shared Memories pool. The Inert Knowledge Crystal is a rarer 2% direct roll on Eremite. These authored choices have no claim to original per-boss retail allocation or probability.

| NPC | Level | Existing rolls retained | New or substituted rolls |
| --- | ---: | --- | --- |
| Vengeful Anima `VOHR` | 260 | `0RH8` 80% and 10%, `418K` 25% | `ABVEX` replaces `YB7Y` at 20% and 10%, `ICAC` 1% |
| Vengeful Spirit `VNSI` | 260 | `GJKC` 1%, `0RH8` 75% | None |
| Mutant Shadow Eremite `ABME` | 280 | `PICG` four 100% rolls, `XNES` 8%, `XSES` 9%, `0RH8` 75%, `418K` 25%, `CJLT` 5% | `ABEMM` 8% split equally, `IEKN` 2% |
| Wings of Despair `ABWD` | 285 | `NOFU` four 100% rolls, `XAES` 9%, `XEES` 8%, `0RH8` 75%, `418K` 25%, `6Y0Q` 1%, `CJLT` 5% | `ABWMM` 8% split equally |
| Overwhelming Horror `ABOH` | 290 | `SPDE` four 100% rolls, `XNEE` 11%, `XEES` 8%, `0RH8` 75% and 10%, `418K` 15%, `6Y0Q` 1%, `CJLT` 5% | `CIMR` 4% |

Existing rolls keep their order. The tables use the existing QL-window and weighted hash resolution. The new rewards each have a single route per miniboss. Existing independent rolls for distinct crystals on a boss and pre-existing overlaps for unrelated items remain possible. AORebirth preserves unrelated drop probabilities and quantities.

## Requested rewards

Percentages are per eligible kill. The table covers the five audited enemies and includes Anima's existing broad-pool sources for the materials. Other encounters' established bindings, including the optional summon rewards, remain unchanged.

| Reward | ID | Source | Expected per kill | Measured before → after | Binding |
| --- | ---: | --- | ---: | ---: | --- |
| Inactive Ancient Bracer | 267746 | VOHR | 1.2465% → 1% | 1.2532% → 1.0192% | Dedicated bracer roll |
| Sister Merciless crystal | 267799 | VNSI | 0.2% | 0.1948% → 0.1948% | Existing shared crystal pool |
| Sister Merciless crystal | 267799 | ABWD | 9% | 9.1196% → 8.8876% | Existing direct boss roll |
| Divided Loyalty crystal | 267800 | VNSI | 0.2% | 0.1940% → 0.1940% | Existing shared crystal pool |
| Divided Loyalty crystal | 267800 | ABME | 8% | 7.9356% → 7.9208% | Existing direct boss roll |
| Sister Pestilence crystal | 267880 | VNSI | 0.2% | 0.2104% → 0.2104% | Existing shared crystal pool |
| Sister Pestilence crystal | 267880 | ABWD | 8% | 7.8740% → 8.0408% | Existing direct boss roll |
| Sister Pestilence crystal | 267880 | ABOH | 8% | 7.9116% → 8.0300% | Existing direct boss roll |
| Summoned Terror crystal | 267892 | VNSI | 0.2% | 0.2072% → 0.2072% | Existing shared crystal pool |
| Summoned Terror crystal | 267892 | ABOH | 11% | 10.8656% → 11.0768% | Existing direct boss roll |
| Gruesome Misery crystal | 267904 | VNSI | 0.2% | 0.2064% → 0.2064% | Existing shared crystal pool |
| Gruesome Misery crystal | 267904 | ABME | 9% | 8.9564% → 9.0604% | Existing direct boss roll |
| Crystalised Memories of an Instructor | 267710 | ABWD | 0% → 4% | 0.0000% → 3.9608% | Provisional |
| Crystalised Memories of a Sniper | 267704 | ABWD | 0% → 4% | 0.0000% → 4.0148% | Provisional |
| Crystalised Memories of a Scientist | 267713 | ABME | 0% → 4% | 0.0000% → 4.0224% | Provisional |
| Crystalised Memories of a Mechanic | 267701 | ABME | 0% → 4% | 0.0000% → 3.9796% | Provisional |
| Crystalised Memories of a Surgeon | 267728 | ABOH | 0% → 4% | 0.0000% → 3.9576% | Provisional |
| Inert Knowledge Crystal | 267737 | ABME | 0% → 2% | 0.0000% → 2.0156% | Provisional |
| Dormant Ancient Circuit | 267794 | ABWD | 0.2% | 0.2000% → 0.2004% | Existing shared device pool |
| Dormant Ancient Circuit | 267794 | ABOH | 0.2% | 0.2000% → 0.1952% | Existing shared device pool |
| Crystalised Memories of an Instructor | 267710 | VOHR | 1.2465% | 1.2260% → 1.2752% | Existing broad pools, unchanged |
| Crystalised Memories of a Sniper | 267704 | VOHR | 1.2465% | 1.2364% → 1.2456% | Existing broad pools, unchanged |
| Crystalised Memories of a Scientist | 267713 | VOHR | 1.2465% | 1.2496% → 1.2768% | Existing broad pools, unchanged |
| Crystalised Memories of a Mechanic | 267701 | VOHR | 1.2465% | 1.2208% → 1.2280% | Existing broad pools, unchanged |
| Crystalised Memories of a Surgeon | 267728 | VOHR | 1.2465% | 1.2408% → 1.2644% | Existing broad pools, unchanged |
| Inert Knowledge Crystal | 267737 | VOHR | 1.2465% | 1.2148% → 1.2204% | Existing broad pools, unchanged |
| Dormant Ancient Circuit | 267794 | VOHR | 1.2465% | 1.2012% → 1.2400% | Existing broad pools, unchanged |

## Production simulations

Each revision generated 250,000 loot tables per enemy, 1.25 million per revision and 2.5 million total. Tests instantiated the real NPC profiles and called the production equipment and corpse-table rolls in their production order. Random seeds were 170250 for corpse rolls and 170251 for hash leaf selection. A fixed seed isolates input differences and gives a reproducible sample. Changed paths can consume draws differently, so observed counts for surviving independent rows can vary within sampling error. The authored rates and each unchanged pool binding are the source for exact odds. Across 93 unchanged item-to-NPC outcomes, the largest observed count difference was 2.87 pooled standard deviations.

| NPC | Empty corpses before | Empty corpses after | At least one crystal before | At least one crystal after | Total copies before → after |
| --- | ---: | ---: | ---: | ---: | ---: |
| VOHR | 24,184 (9.6736%) | 24,685 (9.8740%) | 0 (0.0000%) | 0 (0.0000%) | 361,812 → 361,179 |
| VNSI | 61,817 (24.7268%) | 61,817 (24.7268%) | 2,532 (1.0128%) | 2,532 (1.0128%) | 190,109 → 190,109 |
| ABME | 0 (0.0000%) | 0 (0.0000%) | 40,419 (16.1676%) | 40,625 (16.2500%) | 1,304,280 → 1,329,827 |
| ABWD | 0 (0.0000%) | 0 (0.0000%) | 40,610 (16.2440%) | 40,563 (16.2252%) | 1,307,108 → 1,326,893 |
| ABOH | 0 (0.0000%) | 0 (0.0000%) | 44,767 (17.9068%) | 45,510 (18.2040%) | 1,311,564 → 1,322,069 |

All three bosses produced exactly four matching QL1 components per kill in both runs, one million per boss per revision. Every audited crystal, dedicated bracer, restored miniboss material and miniboss circuit produced at most one copy of that specific item per corpse on the candidate. Vengeful Spirit emitted at most one crystal of any kind and its entire corpus matched the baseline exactly. The bracer fell on 2,548 of 250,000 candidate corpses (1.0192%), with exactly 2,548 copies.

### Complete observed drop matrix

Each value counts corpses with the item **before → after**, using 250,000 kills per column per revision. Each bomb component row yielded four copies on every matching corpse. No observed corpse reached the 20-item limit.

| Item / QL | Anima | Spirit | Eremite | Wings | Horror |
| --- | ---: | ---: | ---: | ---: | ---: |
| 260525 / 1 | — | — | 250,000 → 250,000 | — | — |
| 260526 / 1 | — | — | — | 250,000 → 250,000 | — |
| 260527 / 1 | — | — | — | — | 250,000 → 250,000 |
| 267677 / 250 | 34,147 → 34,211 | 26,560 → 26,560 | 26,633 → 26,619 | 26,554 → 26,630 | 29,732 → 29,700 |
| 267679 / 250 | 34,490 → 34,510 | 26,822 → 26,822 | 26,797 → 26,916 | 26,970 → 26,868 | 30,062 → 29,994 |
| 267697 / 250 | 15,597 → 15,488 | — | 12,580 → 12,640 | 12,766 → 12,582 | 7,492 → 7,546 |
| 267701 / 250 | 3,052 → 3,070 | — | 0 → 9,949 | — | — |
| 267704 / 250 | 3,091 → 3,114 | — | — | 0 → 10,037 | — |
| 267708 / 250 | 15,181 → 15,484 | — | 12,373 → 12,459 | 12,520 → 12,571 | 7,467 → 7,464 |
| 267709 / 250 | 3,169 → 3,154 | — | — | 462 → 507 | 476 → 454 |
| 267710 / 250 | 3,065 → 3,188 | — | — | 0 → 9,902 | — |
| 267711 / 250 | 3,005 → 3,084 | — | — | — | — |
| 267713 / 250 | 3,124 → 3,192 | — | 0 → 10,056 | — | — |
| 267714 / 250 | 15,552 → 15,400 | — | 12,298 → 12,358 | 12,360 → 12,405 | 7,491 → 7,413 |
| 267725 / 250 | — | — | — | 447 → 501 | 497 → 508 |
| 267726 / 250 | 15,455 → 15,319 | — | 12,422 → 12,304 | 12,333 → 12,466 | 7,440 → 7,503 |
| 267728 / 250 | 3,102 → 3,161 | — | — | — | 0 → 9,894 |
| 267735 / 250 | 3,117 → 3,116 | — | — | 502 → 525 | 535 → 523 |
| 267737 / 250 | 3,037 → 3,051 | — | 0 → 5,039 | — | — |
| 267741 / 250 | 34,529 → 34,487 | 26,871 → 26,871 | 26,753 → 26,723 | 26,611 → 26,697 | 29,969 → 30,021 |
| 267742 / 250 | 34,439 → 34,378 | 27,090 → 27,090 | 26,782 → 26,847 | 26,934 → 26,822 | 30,147 → 30,051 |
| 267743 / 250 | 34,369 → 34,412 | 26,859 → 26,859 | 26,630 → 26,905 | 26,654 → 26,713 | 29,915 → 30,022 |
| 267744 / 250 | 34,553 → 34,479 | 26,695 → 26,695 | 26,737 → 26,616 | 26,629 → 26,689 | 29,938 → 29,877 |
| 267745 / 250 | 34,641 → 34,390 | 26,680 → 26,680 | 26,833 → 26,813 | 26,907 → 26,644 | 29,856 → 29,907 |
| 267746 / 250 | 3,133 → 2,548 | — | — | — | — |
| 267748 / 250 | 3,073 → 3,046 | — | — | 546 → 511 | 502 → 487 |
| 267749 / 250 | 15,382 → 15,294 | — | 12,737 → 12,415 | 12,541 → 12,532 | 7,397 → 7,502 |
| 267794 / 250 | 3,003 → 3,100 | — | — | 500 → 501 | 500 → 488 |
| 267799 / 250 | — | 487 → 487 | — | 22,799 → 22,219 | — |
| 267800 / 250 | — | 485 → 485 | 19,839 → 19,802 | — | — |
| 267880 / 250 | — | 526 → 526 | — | 19,685 → 20,102 | 19,779 → 20,075 |
| 267892 / 250 | — | 518 → 518 | — | — | 27,164 → 27,692 |
| 267904 / 250 | — | 516 → 516 | 22,391 → 22,651 | — | — |
| 284962 / 1 | — | — | 12,475 → 12,715 | 12,388 → 12,469 | 12,466 → 12,255 |

## Gameplay verification

- The server test placed the actual NPC profiles in a private PF4337 instance. It applied player damage, checked kill credit and corpse rights, generated a corpse through `SpawnService`, verified visibility and opened it via the production `GenericCmd Use` handler. It independently decoded the published corpse `InventoryUpdate` item ID and QL and verified ownership and transfer through `ClientMoveItemToInventoryMessageHandler`. It exercised the bracer, each of the six restored material sources, both circuit sources and every existing miniboss crystal binding.
- The integrated test selected each of the five tickets on separate actual Vengeful Spirit kills. Each QL250 crystal moved from the corpse to the winner's inventory and was right-clicked with the published altar selected. It summoned its matching level-300 boss, published the boss to the teammate, consumed one crystal and directly verified no Nano Programming lock. The selected-object program admits exactly the spawn and consume instructions and its completion path has no skill-lock operation. No item was directly granted or injected into inventory.
- Full catalog comparison preserved all 67,092 previous item hashes. Four new aliases are used in six loot-table bands across four of the 6,248 NPC hash groups. All NPC fields outside those six loot tables matched exactly. The complete item payload, packed navigation source, encounter placement, retirement, repeated activation, spawn weights, appearance, Keeper and Bugfix 016 policies were unchanged.
- These are server production-path tests with deterministic inputs. Official-client rendering and player-observed drop rates remain outside the verification performed here.

## Validation

| Gate | Observed result |
| --- | --- |
| Baseline reproduction | 1.25 million rolls. Vengeful Spirit passed. The bracer and all three miniboss availability assertions reproduced the baseline defects. |
| Focused gameplay and simulation | 15 passed in the initial focused run. The final matched gate repeated every simulation with identical distributions and verified all 15 miniboss or Anima corpse transfers and all five Spirit crystal summons. |
| Matched regression | 1,239 passed, 37 inherited failures, 11 inherited skips. Seven new cases passed. The 37 failure names, messages and top stack frames, and all skip names matched the retained Bugfix 012 suite that established the Bugfix 016 baseline. |
| Adjacent loot and hash reload regression | 60 passed across the Pocket Boss pattern, Inferno and Adonis loot balance, and ItemTemplates reload suites. |
| Architecture and catalog | Content-boundary, catalog contract, governance and runtime catalog fixtures passed. Zero introduced runtime architecture findings. |
| Four-engine Windows build | ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New passed under feature validation. |
| Canonical GameData | The matched run, adjacent tests and build selected the same complete manifest `01730ed65f22b58f7b2d8a756010846888b12eafe22f7c681d74d38f4e781e6c`. Canonical verification checked 480 packed navigation meshes and 9,725,113,168 restored bytes. |
| Git | Whitespace and connectivity passed. The original checkout's 170-entry status fingerprint, the packed mesh tree and separate Effect Conformance and Progression branch tips matched intake. |

Build, matched and adjacent regression, catalog and canonical checks ran at `72085dbd3bcaa170c950cc2644cb4195966bd43d`. The final amendment records these validation results only. Compressed logs, manifests and count evidence are retained in the integration worktree's ignored `.local/bugfix-017/` directory.

The checks use the existing monitored development reservation and subprocess-tree runner. Process deadlines are 600 seconds for focused tests, 1,050 seconds for matched regression, 1,000 seconds for four-engine builds, 780 seconds for architecture and 850 seconds for canonical GameData verification.

~~~powershell
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter '<recorded selectors>'
python -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning checkout>\NewZoneEngineBuild\build.cmd'
python -B Tools/validate_local.py --base 89883782f0b93b40863e40e011777b59373ce712 --receipt '<owned receipt>'
python -B Tools/canonical_gamedata.py verify
git diff --check
git fsck --connectivity-only --no-dangling
~~~
