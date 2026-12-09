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

Keep capture manifests, observations and reviewed private catalog values in the
owning ignored workspace. Stage the resulting edits through the existing
GameData reconciliation and validation workflow.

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
