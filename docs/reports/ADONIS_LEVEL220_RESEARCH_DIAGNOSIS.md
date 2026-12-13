# Level-220 research: recipient-state diagnosis

Reported by Mike: Artyomis receives no visible research from level-210 Adonis
Hecklers in a **normal team**. Whether teammates received rewards is not known.
Artyomis is absent from the available local development database. No production
database was accessed and no real character was modified.

## Proven reproductions and controls

Thirty new focused state cases use the real canonical NPC damage/death path,
the configured gameplay rules, canonical faction policy and NPC-family exclusions,
and the real team invitation/acceptance service. Three additional cases cover
all 14 canonical professions' highest unfinished research tier and recoverable
normal-team recipient payloads with XP enabled and disabled.

- Normal teams with two or six members award research to a level-220 recipient
  when a teammate kills the NPC, including an XP-disabled recipient. A teammate's
  faction does not replace the recipient's faction.
- Clan/Redeemed, Omni/Unredeemed and neutral/GOS mappings work. A zero effective
  faction or sufficiently small positive faction reproduces no research: XP-to-SK
  conversion rounds down before the research allocation. A high value in another
  alignment's faction does not qualify the recipient.
- An unselected goal, zero personal allocation, completed selected tier, missing
  predecessor, wrong profession, missing research catalog or missing Shadowlands
  expansion bit reproduces no personal research. Global-only allocation does not
  allocate personal research.
- An effective XP modifier of -100% reproduces no earned reward. XP-disabled
  flags alone do not prevent research.
- The non-damaging recipient shares at 100 m from the victim, but not at 101 m.
  These are server center distances; a teammate can receive rewards while an
  out-of-range recipient receives nothing.
- Adonis City/Abyss classify as Shadowlands. The Rubi-Ka control does not feed
  research under the current canonical policy. Excluded NPC family 219 grants
  none; the actual Hecklers' family 171 is eligible.
- Stored partial research completes, trains the finished tier, and selects its
  next eligible tier in a normal team. Actual teammate kills produce research
  mutations that retain exactly the expected remaining XP after serialization
  and the existing recovery/publication path.

These are proven ways to reproduce the symptom, **not an established cause for
Artyomis**. The earlier 38-kill controls and five completed repairs remain valid.
No calculation defect was demonstrated, so the progression calculator and
production gameplay policy were not rewritten.

## Exact missing information

An existing client/admin snapshot or separately authorized read-only extraction
should provide these values for **one identifiable kill**, with a before/after
pair where relevant. A name alone cannot select among the reproductions above.

1. Character identity, level, profession, side and Expansion bitmask; Redeemed,
   Unredeemed and GOS values; effective XPModifier including equipment/buffs.
2. PersonalResearchGoal ID, PersonalResearchLevel percentage and global research
   settings; selected tier's remaining XP, completion flag and predecessor's
   trained state. Include the client-selected line/tier and displayed progress.
3. Playfield ID and XYZ of Artyomis and the victim; normal-team roster, member
   levels/playfields/positions, who dealt damage, and any NPC/guard contribution.
4. Kill timestamp and victim identity/hash, level and family. State whether any
   teammate's XP/SK/research changed on the same kill.
5. If those values qualify but the server records still do not change: pending
   world-kill operation IDs and last delivery error, persistence quarantine and
   ownership/session state, and the effective runtime source/content/config
   identities. These separate uncommitted or undeliverable rewards from arithmetic.
6. If stored research changes but the display does not: the matching PerkUpdate
   and research-feedback messages. This separates client display from lost awards.

This document does not authorize a production database read or correction.
The diagnostic fixtures are independently mergeable and do not block the
verified content repairs.

## Subsequent authorized read-only diagnosis

The owner later authorized inspection of the affected production recipient.
The earlier no-production-access statement describes the initial phase only.
No production character or database was modified in either phase.

The observed recipient has an eligible unfinished research selection, positive
allocation, expansion entitlement and enabled XP. Its alignment's SK faction
counter is absent and therefore reads zero. No pending kill delivery is present.
The live progression and research catalogs match the canonical inputs used by
the fixtures. The calculator converts earned XP using that faction before
allocating research; zero faction consequently supplies zero research XP.

`AdonisObservedStateTests.cs` reconstructs the private snapshot in disposable
characters and uses actual teammate combat kills against all three Hecklers.
The observed state grants no research; changing only the matching faction in
the disposable control restores research while preserving level220 and SK.
Additional controls rebuild worn equipment, trained perks and valid persisted
buffs through the actual item catalog and passive-stat machinery. Their positive
effective XP modifier does not remove the zero-faction gate.

This establishes a sufficient cause in the inspected stored state, rather than
an error in normal-team sharing or the level220 cap. Why the historical faction
was never populated is not established. No faction value is invented, no
progression formula is changed and no historical character correction is applied.
Private rows, character balances and connection details remain outside public Git.
