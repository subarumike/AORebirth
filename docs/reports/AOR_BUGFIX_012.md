# AOR-BUGFIX-012 — Multiplayer visibility after zoning

The deployed baseline was 18ff3a72a5b915cd509686a992bebccb9249cf29. The repair ties remote player snapshots to the destination player's world-readiness acknowledgment and to the transport that owns the receiving actor. It applies to local playfield redirects, true reconnects and World transfer envelopes. The team roster, private-instance policy and cell-neighbor eligibility are independent of this correction.

## Proven failure

In the deployed server, destination registration precedes socket reattachment. A resident snapshot can discover another arrival whose transport is still being replaced. The world-entry handler then publishes peer SimpleCharFullUpdate and CharInPlay to a new recipient as soon as the server has queued the self snapshot. The recipient's own CharInPlay is processed later. Locality marks the peer visible when its packets are queued. When that peer finishes entering, the recorded edge can suppress a new actor introduction. The old inbound CharInPlay handler also broadcasts activation by cell adjacency, which can reach recipients before their own world is ready and can send a second activation without a new actor.

The installed native paths explain the failure. SimpleCharFullUpdate readiness at Gamecode.dll RVA 77f6a returns 2 for a missing or flagged field or an actor being retired, so N3 can defer that snapshot. CharInPlay readiness at RVA 4017 always returns 1. Activation at RVA 72b96 does a subject lookup and returns without enabling visibility when the actor is absent. A FIFO network stream therefore does not guarantee FIFO activation across those two message types. The team window uses separate roster messages and can remain correct throughout. Read-only source evidence is Stripdown 026 actor publication and dispatch, 039 world entry, 021 world streaming, 030 team and raid, and 033 transportation. Read-only disassembly independently confirmed the three Gamecode branches. The evidence does not identify the exact first failing frame in the tester's live session.

The six-character reproduction kept destination world readiness behind the first transaction. It exercised real source departure, registration, old redirect consumption, destination reconnect and the incoming CharInPlay handler. An independent reader examined N3 type, subject and ordering directly in bytes. It then applied the documented native readiness rule to replay the selected delay. The deployed server marked all 30 directed edges visible, but sent all 30 appearances early. The replay counted 45 activations without an actor and 15 missing targetable peers after all acknowledgments. With the patch the same schedule recorded 30 introductions and zero early appearances, unresolved activations, or untargetable peers.

## Runtime correction

- Playfield locality keeps a transferred player out of new peer introductions until the destination acknowledges the player's active world. Early self, vending and non-player world initialization retain their existing order. Initial login without a transfer envelope keeps its existing peer admission.
- The readiness message validates the exact attached transport, character and current authoritative actor. Its reply activates the controlled actor only. Peers receive one activation through the locality snapshot that introduced the actor to that observer. Repeated or stale readiness messages cannot create another peer snapshot.
- The destination accepts input into its owner queue before sending the final readiness block. This closes the window where a fast acknowledgment could be dropped due to the old server-side session state. Owner-tick serialization still orders gameplay after initialization.
- The existing movement-readiness deadline also releases a pending peer snapshot once for a session that never acknowledges. There are no periodic full-character refreshes or changes to the movement gate. Peer announcements and removals use the exact transport prepared for that visibility edge.
- Recovery keeps the existing transfer rollback and ordinary disconnect paths. A replacement socket never inherits the previous socket's visibility ledger. Cell range, concealment, real corpse and pet behavior, instance identity and all normal source-side removal rules still apply. No data, database, runtime topology or movement network/storage work was added.

## Verification

Across 1,000 six-character round trips, both builds used 2,000 forward or return legs and 12,000 normal actor handoffs. The schedule alternated serial and concurrent starts and varied destination acknowledgment order, including arrivals while earlier peers were still initializing. Every eligible observer-to-actor direction was checked separately.

| Wire or runtime measure | Deployed baseline | Corrected |
| --- | ---: | ---: |
| Directed appearances | 60,000 | 60,000 |
| Premature appearances | 60,000 | 0 |
| Remote activations | 159,690 | 60,000 |
| Activations without a resolvable actor | 99,690 | 0 |
| Untargetable directed relationships at end of handoff | 30,000 | 0 |
| Asymmetric pairs | 30,000 | 0 |
| Missing server visibility edges | 0 | 0 |
| Source removal messages | 30,000 | 30,000 |
| Stale or wrong registrations | 0 | 0 |

| Two-leg fixture | Directed relationships | Result |
| --- | ---: | --- |
| Public fields 500 and 501, two characters | 4 | Every direction introduced and activated once |
| Inferno and Albtraum, six characters | 60 | Every direction introduced and activated once |
| Inferno and the Redeemed garden, six characters | 60 | Every direction introduced and activated once |
| Outside the Temple and Temple of Three Winds, six characters | 60 | Every direction introduced and activated once |
| Pandemonium resources, twelve characters | 264 | Every direction introduced and activated once |
| Pandemonium resources, thirty-six characters | 2,520 | Every direction introduced and activated once |

The private-instance test allocated two separate Pandemonium raids using the production resolver. Four authorized directed edges were observed. Both crossings retained native redirect and login processing. Complete Healing restored the eligible teammate's health and Instinctive Control added 200 NanoC Initiative with the correct caster as buff owner. The independent byte reader verified the health delta, nano duration and subsequent movement from the caster on the teammate's transport. A cross-instance healing request failed without spending nano. The other raid saw none of the three updates. Exact spawn and observer equipment/vitals propagation also passed. [Complete Healing](https://www.aoindex.com/item/28650) · [Instinctive Control](https://www.aoindex.com/item/28669)

Server cases covered real teleport/redirect and destination inbound queues, native Pandemonium and Albtraum portal and raid controls, both Fixer aura arrival orders, genuine zone reconnects, rejected transfers, a late old socket, death and source cleanup. The larger visibility matrix also exercises public-world, Shadowlands garden and ordinary dungeon destination resources with controlled fixture geometry. The World envelope tests exercise receiving-zone initialization, including health, aura and map state. They do not run two networked engine processes. The independent reader verifies the outgoing appearance, activation and removal sequence. The controlled client model does not implement the retail renderer.

The original-client live scenario remains to be exercised by testers. In particular, verify a simultaneous raid crossing after a Zodiac, rapid legal returns, two local observers with different loading speeds, and selecting, healing and buffing the same teammate from both directions. Native retirement after a remote despawn remains separate from the proven loading-order race.

## Local integrity

| Check | Result |
| --- | --- |
| Matched regression | **1,229 passed, 37 inherited failures, 11 inherited skips.** The deployment candidate used the same runtime and test tree as public 18ff3a72a5b915cd509686a992bebccb9249cf29, with only its report differing. The unchanged failure identities, error signatures, first stack frames and skip set match the original selection. The test runner exits failed for the inherited tests. |
| Architecture and catalog | Passed with zero introduced architecture findings. This included 19 catalog checks, seven catalog intake/source tests and 15 runtime catalog fixtures. The receipt validated `23601119e1590da1ea9687370055864b73cce496`. The commit amendment updates this report only. |
| Four-engine Windows compilation | Chat, Login, World and ZoneEngine_New passed the governed local feature build. |
| Canonical data | 480 packed navigation meshes and 9,725,113,168 bytes verified. GameData and GameData.Packed trees match the starting commit. The verified feature manifest is 57e73fb11cfd657875207d99370e9798607bb3b6b174270e3b2f7ca9a942897e. |
| Git scope | Whitespace and connectivity checks passed. The separate Effect Conformance and Progression refs and all 170 original checkout status entries were preserved. |

The validation used the existing monitored process and storage leases. The main commands were:

~~~powershell
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Program Files\dotnet\dotnet.exe' test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj --filter <recorded-deployment-selection-or-focused-cases>
py -3.13 -B Tools/windows_release_contract.py run-feature-validation -- 'C:\Windows\System32\cmd.exe' /d /c '<owning-checkout>\NewZoneEngineBuild\build.cmd'
py -3.13 -B Tools/canonical_gamedata.py verify
py -3.13 -B Tools/validate_local.py --base 18ff3a72a5b915cd509686a992bebccb9249cf29 --receipt <owned-receipt>
git diff --check
git fsck --connectivity-only --no-dangling
~~~
