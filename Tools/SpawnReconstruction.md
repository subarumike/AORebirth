# Capture-backed hash-spawn reconstruction

Run the production inspector against the GameData version under review. Use
`-Playfield` for a detailed point inventory or omit it for a summary of all
file-backed playfields. The reader uses an isolated process and does not create
actors, start servers, or contact the game database.

```cmd
Tools\InspectHashSpawnResolution.cmd -EngineDll <built-zone-dll> -GameData <root> -Overlay <overlay> -Playfield <id> -Output <ignored-report>
```

The evidence matcher accepts an inventory with placement keys, the original
Spawns.json, and a manifest of retained sources. Each source declares `id`,
`playfield` and `path`. ZIP inputs also declare `member_root`. Set
`instance_ids` when the session includes multiple wire playfield instances.
The matcher reads complete SCFU, matching static item projections, linked
respawns, and client surveys tied to one exact actor profile in the same
session. It reports competing anchors, level conflicts, and nearby evidence
without promoting those observations automatically.

```cmd
Tools\reconstruct_spawn_bindings.cmd match --audit <inventory> --spawns <Spawns.json> --captures <source-manifest> --output <ignored-evidence>
Tools\reconstruct_spawn_bindings.cmd stage --audit <inventory> --spawns <Spawns.json> --decisions <reviewed-decisions> --playfields-root <GameData\Playfields> --npc <NpcTemplates.json> --items <ItemTemplates.json> --output <ignored-plan>
```

Each decision records its hash, catalog, entry, and evidence by placement key.
A global alias requires support for every placement and a scan of the original
hash across playfields. Supply `--uses` to reuse a previously verified scan.
Placement-specific decisions keep native spawn attributes intact and
may refer to an authored NPC template, one static item template, or an exact
existing standalone shop. Supply `--playfield-npcs` to review standalone shop
ownership. Preserve known family structure when authoring a family. A capture
frequency alone does not establish an original branch weight.

Keep capture manifests, raw observations and draft plans in the owning ignored
workspace. Apply reviewed changes to the official repository's `GameData/`
catalogs. Validate and commit them with the corresponding playfield edits.

To inventory unresolved points across playfields, pass all playfields with
fallbacks to the production inspector with `-Playfield`. Then run the global
candidate index against the resulting detailed JSON.

```cmd
Tools\index_spawn_candidates.cmd --resolver <detailed-inspection> --game-data <root> --overlay <optional-overlay> --realm-corpus <capture-realm-corpus> --capture-root <retained-root> --official-population <optional-RDB-population> --presentation-registry <optional-registry> --output <ignored-report>
```

Omit optional inputs when unavailable. Repeat `--capture-root` to include
additional directories. The index records original anchor provenance,
cross-playfield uses, candidate observations and confidence for every fallback.
The index joins SCFU packet realms to capture metadata with matching resource
and wire IDs. Multiple or unresolved realms restrict matching to packets with
their own scoped context. Raw captures without appearance projections are
inventoried for offline decoding. Derived projections can record original
packet and decoder provenance in their capture metadata.

Review the resulting candidates before passing supported bindings to the
`stage` command.

## Passive original-client collection

Prepare a plan from a reviewed inventory. Repeat `--playfield` to select
several resources. An omitted playfield filter includes every pending
eligible placement. Provide `--health-level MONSTERDATA=LEVEL` to prioritize
an exact missing health sample for an established identity.

```cmd
Tools\observe_spawn_evidence.cmd plan --inventory <reviewed-inventory> --playfield <resource> --health-level <identity=level> --output <ignored-plan>
Tools\observe_spawn_evidence.cmd collect --plan <ignored-plan> --game-data <root> --overlay <optional-overlay> --capture-root <authorized-capture-root> --after <UTC-with-offset> --wait-seconds 120 --output <ignored-report>
```

Use the existing [authorized capture startup](../docs/ai/WORKFLOW.md#aosharp-live-capture-startup)
with an authenticated original AO client in the approved test environment.
Capture must cover the target vicinity so the host client can observe that
population. The collection command reads the capture outputs in a separate
process. No NPC targeting or interaction is required. When a session ends
or rotates, the collector reads its finalized SCFU, raw packet sink, current
viewport snapshot and visibility projections. Set `--session <folder>` to
audit an explicit finalized session or add `--realm-corpus <capture-realm-corpus>`
for verified historical wire-realm associations.

The capture wait has a caller-supplied timeout. The collection process also
enforces a watchdog covering the wait and file processing. Increase
`--processing-timeout-seconds` for larger retained capture batches. The report
records a missing session, missing projection or unresolved playfield context
when applicable. Raw-verified inbound SCFU provides the name, MonsterData,
level, position and available appearance and health. The matched native
anchor provides the district. Viewport samples and client visibility changes
retain their own provenance. The collector attaches AOSharp max and current
health reads to the same client snapshot and keeps those readings separate
from transmitted health. In a fully scoped single-playfield session,
matching item stat projections also produce static candidates linked to their
packet sequence. When a placement lacks a unique native anchor, observations
near its measured runtime coordinates are grouped as provisional area evidence
and excluded from exact identity candidates. A visibility loss alone cannot
establish death or destruction. A unique raw-verified candidate still needs
corroboration before it enters staging.

In `NpcTemplates.json`, a reviewed `IdentityOnly` entry represents a known
placement identity whose active actor profile is pending. It records identity,
appearance, stats, behavior and loot evidence separately. The production
inspector reports the retained placement and its identity. The global index
keeps these placements available for stat and appearance collection. Use
active `Templates` only after validating the actor profile.

When one established actor name has several observed MonsterData variants at
the same spawn group, use `ObservedMonsterData` in the pending record in place
of the single `MonsterData` field. These IDs record observations. The record
stays dormant while the variant pool, eligibility and weights are investigated.

## Completing identified profiles from existing donors

Use the canonical NPC catalog to inventory exact MonsterData and family
matches. Review combat archetype, level bands, and native weapon equipment
before selecting a donor that matches the receiver's role.

```cmd
Tools\complete_npc_profiles.cmd find --npc <NpcTemplates.json> --name "<actor name>" --monster-data <id> --family <id> --level <level> --output <ignored-donor-inventory>
Tools\complete_npc_profiles.cmd complete --npc <NpcTemplates.json> --rules <MonsterCombatRules.json> --requests <reviewed-donors> --output <ignored-profile-plan>
```

Each reviewed request names the pending `target`, `archetype`, `levels`
(inclusive bounds), `donor`, and `donor_reason`. Supply `observed_bands`
using the NPC template's presentation and stat fields, and include only
reviewed native weapon items in `approved_equipment`. A different weapon
donor requires `equipment_donor` and `equipment_reason`. Use `stat_donors`
to select a different approved donor for a named stat and `combat_rules`
for reviewed ordinary features or faction hostility. `extrapolate_levels`
explicitly bounds any linear donor extrapolation outside measured bands.
Use `noncombat_reason` with empty equipment for an established blue-name
actor. A directly corroborated ordinary weapon may use `receiver_weapon`
with its canonical weapon hash, `--weapon-catalog` and a reviewed
`--item-audit` of the equipper and its weapon endpoints.

The tool emits proposed catalog entries and per-level provenance without
changing GameData. Receiver observations take priority. The tool inherits
only ordinary combat fields, and donor quests, loot, special nanos and pet
commands are excluded. A pending group requires a profile for each observed
variant. Each completed child appears once in the existing resolver's family
list when retail weights are unknown. Review the plan and validate the
isolated production resolver, combat and lifecycle before applying it.
