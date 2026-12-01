# Team coordination and roster compatibility

[Funcom's game guide](https://www.az-net.at/wp-content/uploads/2014/05/gameguide.pdf#page=72)
describes teams of up to six and a separate Team Level. New teams start at 1,
the maximum is 5, and a member leaving or being kicked lowers the level by one.
The guide says reaching level 5 takes several hours. It does not give exact
intervals, kill thresholds, or enough information to reproduce combat bonuses.
The [17.10 update notes](https://www.moddb.com/games/anarchy-online/downloads/patch-17-9-3-to-17-10-0-1)
describe raids with up to six subgroups and support assigning and moving members.

AORebirth's compatibility policy grants one coordination level per hour after
formation, up to four hours from 1 to 5. Time belongs to the authoritative team
roster, including normal zoning and the existing link-dead grace period. An actual
departure deducts one level, with a minimum of 1, and restarts the current
interval. Joining, changing characters' levels, converting to a raid, and moving
within it have no coordination adjustment. The raid retains its team's existing
coordination rank. WorldEngine advances ranks for connected zones. A standalone
ZoneEngine advances ranks only for its own locally owned teams. If WorldEngine
recovers a team from a ZoneEngine mirror after a World restart, it restores the
last published rank and begins a fresh interval. The exact retail progression
cadence, raid policy and combat bonuses remain unverified. Character-level
eligibility calculations continue to use the existing character levels.

An invitation into a raid fills the first subgroup with an open seat. Historical
oversized teams keep their membership and can no longer grow within a full group.
Their client-facing view reserves a seat for the viewer and leader, then fills the
remaining slots in roster order. An explicit conversion can distribute excess
ordinary-team seats across raid subgroups. No recovery step converts or splits
an existing team.

Client publication uses the existing CharacterAction `0x1B` and puts the rank
in `Target.Instance`. The retained client analysis identifies team event `0x10`
and `TeamViewModule_c` as the consumer. Retail captures already referenced in the
team service cover ordinary joins (PF665, `20261103-163434`), raid moves, and
zoning with raid subgroup state (`20261104T005758Z`). They support the existing
TeamMember and TeamMemberInfo ordering and the `FullCharacter` subgroup layout.
They do not establish retail progression intervals or reproduce the reported
simultaneous multibox crash.
