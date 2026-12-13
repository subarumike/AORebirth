# Native faction acquisition

Base: b713940d2bb93218871fec89905d0d68afd7e9b1. This runtime repair is independent
of the prepared Adonis DATA_ONLY release, which retains runtime6569039d.

**PROVEN:** The prior NPC death path awarded XP/SK and AXP without faction.
FunctionType.Faction53189 also had no executor. Existing faction persistence
and the alignment-to-SK counter mapping were already correct. The progression
calculator and XP-to-SK formula are unchanged.

The new registered Faction content module declares its optional compatibility
input, schema and existing NPC-catalog dependency. A supplied policy must define
all 13 native counters, explicit boundaries, exact NPC hash/body/level bindings,
signed changes, sharing, order and evidence. Unknown fields, unresolved native
identities, overlapping bands and invalid amounts reject the snapshot. Missing
policy preserves the pre-feature behavior for older data selections.

The existing damage/group qualification and nearby living team selection supply
faction recipients independently of XP grey status, XP suppression and research.
NPC-specific relationships and numbers are private editable GameData. Player
kills and pets do not select a faction NPC binding. The selected policy controls
playfield expansion and raid admission. It does not award Unredeemed for Hecklers.

Faction results join the existing frozen WorldKillXpMutation after experience.
The same queue, transaction, acknowledgement, predecessor projection, character
ownership and recovery path persist signed standings with research/SK. Ordinary
faction-bearing NPC kills enter that same asynchronous queue, even without an
overlapping XP award. No new table, migration, reward queue or synchronous SQL
in combat/movement was introduced. Publication uses the existing dirty-stat
flush and FullCharacter representation.

The native Faction instruction selects only an authored allowed set value and
counter. Original RDB instructions observed on seven application/cleanup item
templates reset six sided counters to zero. The private policy admits only that
observed zero reset. Native resets defer behind pending progression through the
existing character save state; they do not race a frozen reward projection.

**PROVEN VALIDATION:** 79 focused faction/progression checks pass, including28
faction checks with actual NPC damage/death,
all native counters, signed wire publication, normal-team personal rolls,
XP-disabled/grey controls, rejected reloads, native reset ordering and overlapping
frozen projections. With approved private policy, Omni, Clan and Neutral each
earn standing through32 actual NPC kills, then an eligible Heckler kill. At220,
SK remains14935041 while research progresses. The resulting33 real combat
mutations per character were serialized as inputs to the real MySQL DAO check.

The MySQL check verifies all exact persisted stat values and research, empty
pending queues, rejected duplicate consumption and repeated recovery. Owned
consumer processes are terminated before queue read, during consumption and
after COMMIT before acknowledgement; recovered faction is neither lost nor
duplicated. Location persistence is round-tripped4872/4873 without altering the
progression. This is headless combat plus DAO/process-loss validation, not a new
original-client rendering or connected four-engine acceptance campaign.

**APPROVED PROVISIONAL POLICY:** Mike approved the initial Adonis Heckler and
Gilthar ceilings, full personal normal-team rolls, and the capture-compatible
Cama-El ceiling. Exact retail NPC ceilings, low-level bird scaling, faction
modifiers, raid distribution and unobserved NPC relationships remain unresolved.
No NPC associations are inferred from names alone. The mechanism supports every
native counter; the initial private policy deliberately binds five reviewed
NPC/level identities, not all creatures in the game.

The sampled retail wire stream publishes experience before faction. The selected
AfterExperience policy follows that order; it does not prove the retail server's
internal same-kill SK calculation order. Native counter and progression formulas
remain distinct. No legitimate player or production database was modified.

Windows acceptance of Adonis and a future faction CODE_PATCH release remain
separate gates. Faction.json must travel with its reviewed runtime; it is not
part of the five-path Adonis DATA_ONLY selection.

## Shadowlands coverage review, 2026-12-13

The five bindings above describe the initial policy. This follow-up expands
the private catalog using the same schema. It changes only tests and this
report in the public tree. No runtime, SQL, client, or release inputs change
in this review step. The private audit records per-level identity, coverage
and the distinction between measured changes and provisional balancing.

**Verified in the headless runtime.** All 16 final cases passed with the
expanded input. Every bound level resolved through the real NPC catalog,
including rejection of the wrong body or expansion. Ten playfields covered
actual damage, death, frozen plans and publication for distinct matching
point-spawn hashes. This does not exercise every district spawn in combat.
The normal-team policy was exercised in the earlier 23-case run. The final
raid control excluded both members after conversion to a raid.

At level 219, a neutral character killed the same Heckler twice. Control
kills at the opening and increased standings produced different SK amounts.
The first kill matched the opening control. The second matched the increased
control even before publication of the first award. This directly tests
predecessor projection and same-kill ordering. Paired retail observations
also favor opening standing, though retail's internal order remains inferred.

The three zero-standing level-220 research journeys reproduced all 99
previously checked mutations exactly. Only the policy digest differed in
the serialized journey inputs. The prior persistence and recovery results
therefore apply to these journeys. No new database or original-client run
is claimed. The deployment boundary above is unchanged.
