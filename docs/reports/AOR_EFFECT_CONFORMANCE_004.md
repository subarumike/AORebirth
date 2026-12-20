# AOR-EFFECT-CONFORMANCE-004 — Action metadata and execution

## Scope and integration

Local integration on `codex/aor-effect-conformance-001`. Effect 003 `c055a42e66f8b481810b72ce663091768b7b8a73` and deployed master `070a9e03c3cdd9c7602b98bf175d16f855d60191` are parents of `43a3d0da6a233b4a6235578fab2e49dc651fbdec`. Progression 001 is outside the history. No gameplay content, manifests, player databases or production services changed.

**Observed integration defect.** Git merged the inventory files without a textual conflict. Compilation then failed with three CS7036 errors in the selected-summon path. Deployment 005's specialized static-target transaction still called the older validation signatures. The integration repair captures the requesting session and shares slot, instance, hydration and use-gate checks. The specialized transaction keeps its static target and final site check. Ordinary uses retain the separate character effect-context check.

**Observed combined baseline.** With that build repair alone the matched selection had 1,292 passes, 29 failures and 11 skips. Deployment 005 had 1,266/37/11. The combined selection includes 18 additional cases from the effect audits and travel work. Nine delayed-use cases corrected in Effect 002 still passed. All 28 Effect 003 failure names and first error lines matched. The extra failure was the Effect 001 reader assertion expecting 425,868 instead of 425,863 rows. The reader and offline comparison now account explicitly for Bugfix 016.

## Evidence and decisions

Evidence was read from AO Stripdown's original gameplay archive, original action opcode exports and the following investigations. These are local inspection and automated server results. No original server code or new live-client session was available. Existing disassembly resolves the relevant client operations. It cannot supply otherwise absent original server rules.

| Evidence | What it establishes |
| --- | --- |
| 024 Gameplay Actions, Items and Triggers | Action 3 Use, action 6 Wear, field 4 skill vectors and field 2 event lists belong to different namespaces. The 89,536 action groups carry criteria. Spell events 0, 10, 14 and 28 identify use, initialization, equip and cancellation. All 530 AddAction key-88 references resolve to item templates. |
| 027 GUI Gameplay, 028 Inventory Cursor and Equipment, 041 Inspection Windows | Drag, combine, interaction and inspection have separate callers. For example GUI +cc855 includes the combination branch to Gamecode +28707. A displayed item or inspection selection cannot authorize a second activation. |
| 050 Action Operands, 052 Stat Modifiers | Gamecode +a6194 to +a50d3 operates on DummyItemBase. +81625/+827cd resolve action keys 1–199 and replace the first equal pair key or append, retaining later duplicates. +821b1/+8229d read attack and defense. +81cc6 inspects keys in vector 32 for lock presence. +4845c uses vector 3 for lock presentation. +80de5 through +80f15 prepare the loaded SkillTime recipient. |
| 025 Combat Specials, 052 | +216de through +2172d format times. Received selectors 20 and 170 and the actor lock list have separate handling. These traces do not establish a new authoritative timer formula. |
| 046 Alien Research, 054 Perk Runtime | 53182's ordinary local branch returns. Selector 180 publishes the template and key/hash. +3f67b removes the first current key for 182. +42a2a through +42a7f submit both key and hash for 179. The original server producer is unknown. The implementation uses the existing AORebirth grant mapping, corroborated by the authored template links and nano descriptions. |
| 045 Environmental Hazards and the canonical static state machine | Feedback can accompany damage, be the only action, or belong to a specific state transition. Retain the existing world event owner. |

### 53028 AddSkill

**Proven.** The positional converter format `2n,4x` supplies action and stat. The same serialized RDB event and occurrence still have the value at key 39. The runtime mapper now matches opcode, event length, position, action and stat before restoring the third signed argument. No GameData rewrite is needed. The census checks all three words against native arguments. The observed values are 1 on 5,745 rows, zero on 13, 1,200 on five and 500 on one.

The loader retains noncombat SkillPst vectors including RKMR Shopping Terminal 297805's (27,100). The existing attack and defense readers remain in charge of keys 12 and 13. Initialization projects unconditional vectors once and defers an entire conditional vector until a holder is available, preserving source order without sharing actor state. Of 5,757 Init rows, 14 have conditions on eight owners. No key-32 vector was found. A button's key-3 pair supplies neither a duration nor an extra permission gate. No new packet or character bonus is inferred.

Simple First-Aid Kit 23314 retains (3,123,1). Tests replace the first of two 123 pairs and preserve the later duplicate, then append absent pairs. The kit's ToUse criteria still gate the use. Initialization does no healing and creates no lock. On use, the kit heals 10–12, spends one charge and locks First Aid. A locked retry spends nothing.

Outside Init, the six Use descriptors are Emotional Sponge 152031, Thugs notebooks, Volume 1 156602, Pure Carbon Fragment 163844 and 163845, Crucible of an Old Faith 164105 and Path of Light 215482. The Mojo Cloak 248209 carries the Wear descriptor. The Sponge's (3,162,1) is distinct from its 720-second lock. The cloak’s (6,156,500) describes a wear action and grants no +500 stat bonus. These seven records remain readable as metadata. No independent mutation or new event caller is established. Metadata alone cannot satisfy item use.

### 53033 LockSkill

**Proven against all 5,748 canonical locks.** The loaded destination is 3 when stat 371 is nonzero and 2 otherwise. The seven conversions in [the differences inventory](../Audits/EffectConformance/EFFECT_CONVERSION_DIFFERENCES.csv) are correct. First Aid Syringe 55695 changes 2 to 3. Bio-Tech Reaction Enhancer 248798/248799, Bio-Tech Coordination Enhancer 248807/248808 and Viral Targeting Enhancer Kit 248811/248812 change 3 to 2. Each test locks the wrong actor first, applies the canonical use, checks the actual lock owner, then tests one tick before and exactly at expiry.

**Corrected.** Preflight previously refused an item for a lock on an ineligible branch. There are 28 conditional lock records on 22 templates. The check now skips a definitively false predicate, with Dreadloch Endurance Booster – Nanomage Edition 267167 as a witness. It never advances random state for this check. Unresolved predicates are not treated as successful execution. Display time, lock scaling and exemptions remain unchanged.

The five QL250 Xan Essence crystals 267799, 267800, 267880, 267892 and 267904 retain their action metadata. The offline comparison admits only the verified removal of the last unconditional 53033 [3,160,300] after 53063/53130 on each crystal. The native ordinals remain intact. No other omission is allowed.

### 53182 AddAction

**Observed before repair.** Only the equipped perk/research/Shadowbreed path supplied actions. Applying Wrath successfully to each side produced no special. The incoming handler discarded the key and the queue rechecked only the hash. Comparing before/after arrays by membership did not model the client's first-key removal.

**Corrected.** Equipped grants and current NCU grants now contribute to the same held action list. The owner evaluates conditional rows. Hydration rebuilds without an early delta and FullCharacter publishes once. Changes retain matching suffixes for repeated keys, remove old heads first, and append the required grants in order. The network entrypoint requires the selected key and hash. The queued use retains the whole grant for revalidation. A missing action program, a missing or different fighting recipient for an unconditional fighting hit, and an active applicable skill lock prevent a spurious successful use. Ranks 1019 and 1039 keep their actual keys 10019 and 11039. No reconstructed rank arithmetic overrides the item.

| Active nano | Granted action template and key | Evidence and limit |
| --- | --- | --- |
| Fury 210730 | Clan 210894/20000, Omni 210895/20001 | Description and side criteria exclude neutral. The linked templates contain no OnUse program. Publication does not establish damage. |
| Wrath 272374 | Clan 272375/20008, neutral 272383/20009, Omni 272391/20010 | Three independent activation/removal packet checks. Righteous Wrath also exercised the production tier resolver, NPC combat, lock and retry. |
| Bane of Elyn 230405, Eldini 230407, Farzad 230409 | 230400/20002, 230401/20003, 230402/20004 | Timed specials with child target restrictions. Elyn restoration, expiration and removal exercised. |
| Bane of Jareck 230411, Nadira 230413, the Challenger 230416, the Giseleh 289801 | 230403/20005, 230404/20006, 230415/20007, 289800/110001 | Authored time-limited grants. Individual monster encounters remain unverified. |
| Gravity Shift 285164 | 285165/20000 | Can share key 20000 with Fury. The location-specific child has no OnUse program. |

516 equipped links comprise 345 perk and 166 personal research links in 054 plus five other wear rows. The remaining item, Phat Lewt – A Marius Doll 211296, requests a target grant without a lifetime. The resource calls it a test item. It has no established owner or revocation rule and cannot create an enduring grant. The 13 timed rows are owned by ten nanos. Their child actions are independent programs. Empty Fury and Gravity Shift children reject execution.

### 53044 SystemText

**Corrected.** Sending to an NPC with no player recipient had returned success without sending anything. It now returns false. The existing player FormatFeedback path remains responsible for text, including legitimate failure branches such as corroded crystals. Suppressing all text-only outcomes would change their consumption behavior.

* 34 equip messages now run in the existing one-shot wear path. These include Necromancer Cloak, Reanimator's Cloak, Penumbra Tuaq and 30 Cloaks of the Reanimated across six lines. No repeated message on stat rebase.
* Eight creation rows have a post-commit crafting route. Sealed Bioplast Folder 157341 has an actual recipe using 87814 and 157222. At skill 299 the combine failed without the message. At 300 exactly one result and one notice appeared. Replaying the request did not repeat the notice. The seven biotechnology templates 155688–155690 and 155718–155721 have no matching result ID in Tradeskills.json. No recipe was invented.
* Zazen Stance 287559's event 28 text runs once on successful owner cancellation. Expiration and repeat cancellation do not send it. Its separate periodic 53026 sibling is still outside this milestone. The ten nano resets remain unverified.
* Existing 5,189 Use, 113 item-on-target, 37 event-3, 42 enter, 16 terminate and two state-entry rows keep their event owners. Both supplemental messages belong to resource 200964. No blanket world dispatcher or ToClient override was added.

## Coverage

The four opcodes account for 5,764 AddSkill, 5,748 LockSkill, 530 AddAction and 5,442 SystemText rows. The [action scope](../Audits/EffectConformance/EFFECT_ACTION_SCOPE.csv) preserves each native ordinal, owner, event, original operands, positional data, criteria, recipient and route assessment. It contains 17,484 canonical records across 10,279 distinct templates and one environmental resource. [Opcode matrix](../Audits/EffectConformance/EFFECT_OPCODE_MATRIX.csv) and [affected owners](../Audits/EffectConformance/AFFECTED_CONTENT.csv) include overlapping roles.

| Measure | Synchronized | After |
| --- | ---: | ---: |
| Templates / template rows | 131,807 / 425,863 | 131,807 / 425,863 |
| Supplemental rows | 3,967 | 3,967 |
| Used opcodes / direct handlers | 134 / 53 | 134 / 53 |
| Candidate-complete programs | 99,896 | 99,954 |
| Client-only presentation rows | 32,343 | 32,343 |
| Partial routes | 69,156 | 69,212 |
| Metadata-only programs separately accounted | 0 | 5,745 |
| Unsupported / silently ignored | 6,638 / 2,016 | 874 / 1,960 |
| Combined absent or ignored rows | 8,654 | 2,834 |
| Programs containing those gaps | 7,081 | 1,277 |
| Templates / environment resources containing those gaps | 6,793 / 60 | 1,001 / 60 |
| Authority unresolved / incorrect | 523 / 1 | 523 / 1 |

The synchronized route counts match Effect 003 despite the five intentional deletions. The denominator remains 125,004 nonempty programs. 5,764 metadata rows leave the unsupported bucket. A further 56 rows gain a scoped route, consisting of 13 grant descriptors and 43 feedback instructions on 53 templates. These are partial routes. The 58 additional candidate-complete programs include six mixed programs freed by metadata classification and 52 with new routes. The 5,745 metadata-only programs count toward neither new execution nor candidate completeness. The remaining 2,834 route gaps include unresolved event ownership. Some still need evidence to establish a gameplay obligation. There is no measurement of live execution frequency.

## Validation record

**Before and after.** Eight new production-path witnesses failed on the synchronized code. They covered the missing third First-Aid Kit argument, conditional skill refusal, no cloak or folder feedback, false NPC feedback success and the three missing Wrath grants. All eight passed after repair. The expanded group has 25 passing cases. The first matched run found four additional failures in Ken Fi and friendly selection. Restricting the timing and recipient checks to the timed OnUse owner restored the independent equipped grant path. No existing perk test was changed.

**Command and evidence scope.** Windows development-only validation used pinned 64-bit CPython 3.13.14, checkout-owned inputs, the feature validation contract, process-tree deadlines, monitored reservations and isolated scratch. Both `GameData` and `GameData.Packed` Git trees match deployed master. The runtime reader also counted 630 playfield files, 12,627 dynels, 3,944 placed rows and eight current state-entry matches.

| Check | Result |
| --- | --- |
| `Tools/tests/effect_conformance_census.py --evidence-root <read-only exports root> --output <fresh scratch>` | Independent runs, 240 s each. All nine CSVs and summary byte-identical. Action scope SHA-256 `85795840a4015985ec18be2be686e9c34c9332b9f68e2bb944d42df90513b3a1`. |
| `Tools/tests/test_effect_conformance_census.py` | 5/5 passed, 90 s budget. |
| `Tools/canonical_gamedata.py verify` | 480 meshes, 9,725,113,168 bytes verified, 540 s budget. |
| `Tools/windows_release_contract.py run-feature-validation -- dotnet test AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj -m:1 -p:UseSharedCompilation=false --filter <selection> --environment DOTNET_TieredCompilation=0` | Focused ActionMetadataTests 25/25, 540 s budget. Matched selection is Deployment 005 plus EffectCoverageAuditTests, WorldTravelEffectTests and ActionMetadataTests, 1,500 s budget. |
| Matched server regression at `d3bc6cf86c772c71d1b1e39563fa51b927c0b55f` | 1,357 cases. 1,318 passed, 28 inherited failures, 11 skipped. All 28 normalized error messages agree with the synchronized run. No new failure, changed failure or skip. The only resolved failure was the obsolete row-count assertion. |
| `Tools/validate_local.py --base 43a3d0da6a233b4a6235578fab2e49dc651fbdec --receipt <local receipt>` | Content boundary passed on the implementation commit, 780 s budget. Architecture found 206 inherited issues and zero introduced. Catalog contracts 19/19 and admission/source tests 7/7 passed. All 12 required paths verified, with no dependency changes. Both governance checks and 15/15 focused Windows fixtures passed. |
| `Tools/windows_release_contract.py run-feature-validation -- cmd /d /c <checkout>/NewZoneEngineBuild/build.cmd` | Four Windows outputs verified for ChatEngine, LoginEngine, WorldEngine and ZoneEngine_New, 1,000 s budget. The build reused 24 verified NuGet packages under the lease. Compiler warnings and NuGet NU1902–NU1904 warnings remain, including NU1904 for System.Drawing.Common 4.7.0. No dependency updates were made. |
| `git diff --check` and `git fsck --connectivity-only --no-dangling` | No whitespace or connectivity errors. The connectivity check had a 150 s deadline. |

**Deployment 005 controls.** Passing cases included 1,000 six-character round trips with symmetric visibility, all five looted Vengeful Spirit crystals activating their matching bosses, the altar's no-lock check, earned Albtraum mission progression and miniboss rewards, isolated Zodiac selection and post-kill stability, The Night Heart's ten-symbiant team looting and the underwater Slither exclusions. No protection or reward policy changed.

**Combat and publication.** A Clan character acquired the Righteous Wrath grant from the active nano. Missing combat context, the wrong action key and the wrong hash all refused the request without a lock. With the correct opponent and grant, the NPC lost health, skill 105 locked on the player, the NPC received no skill lock, and a retry was refused. The session recorded exactly one perk execution notice. Bane of Elyn restored from an active buff, published its grant and revoked it at the exact expiry time. Retrying the expired grant failed.

**Environment and inherited failures.** The production vicinity test in PF4873 retained its event owner and delayed reset. The static-owner case refused to send text through a different invoker. State entry still waited for its own later pulse. The 28 inherited failures include buff termination, periodic effects, target selection, combat, inventory, refusal feedback and travel. For example, `UnsupportedOnUseAloneDoesNotCountAsExecuted` passed the no-execution and no-message assertions, then failed at line 486 on the old expectation that an unknown requirement operator returns true. No eligibility rule was relaxed. The inherited selected-world-object stim assertion still observed execution where it expected rejection. These failures limit broader claims about unrelated effect routes.

**Limits.** Automated production-path and controlled tests, including serialized big-endian CharacterAction packet reads and text payload checks, were performed locally. No original client was launched. Individual client icon rendering, client input, all child attacks and retail server timing remain unverified. No release or deployment is authorized by these results.

**Next documented milestone.** Roadmap row 4 covers modifier ownership by event, especially PersonalModifier and vicinity, followed by the bit family. No work on that milestone is included here.
