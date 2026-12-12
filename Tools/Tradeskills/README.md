# Tradeskills

Live keeps tradeskill recipes on the server only: nothing in the RDB says what two items make. ZoneEngine_New
(`Core/Tradeskills`) combines items from one GameData file, `GameData/Tradeskills.json`. It holds the CellAO
tradeskill table, converted once and unverified; captured and hand-checked recipes, each with `Provenance` and
`Evidence`, replace its entries. When two recipes match the same items, the earlier one in
the file wins.

Recipes carry no XP. A combine gives the result's QL x `xp.tradeskillXpPerQl` (5) XP, and only while
`xp.tradeskillGrantsXp` is on in `Config/Gameplay.json` (off by default).

## Getting a recipe in

1. Play the combine live with SessionDump injected (archive on). It records every attempt, from the tradeskill
   window or by dragging one item onto another, in `capture\tradeskills\<source>_<target>_*.json`: the items,
   what was made and at what QL, which inputs were used up, skill requirements, XP, feedback, and the player's
   tradeskill skills per attempt.
2. Run `Tools/CaptureToGameData/capture_to_gamedata.py --playfield <pf> --write`. Recipes that made something at
   least once become `Tradeskills.json` entries. A key that already has a hand-checked recipe is left alone and
   reported, so compare the two and fix the hand-checked one if the capture disagrees.

A combine also completes active `Assemble` quests whose `Objective.SpecItem` is an item hash covering the item it
made (`QuestService.OnItemAssembled`).

## Recipe fields

```json
{ "Key": "150922>42620", "Source": [150922], "Target": [42620, 42619], "AnyOrder": true,
  "Result": { "LowId": 150923, "HighId": 150924 }, "ResultQl": "Target",
  "ConsumeSource": false, "ConsumeTarget": true,
  "Skills": [{ "Stat": 125, "Percent": 400, "PerBump": 0 }],
  "Provenance": "cellao-arete-captures", "Evidence": "capture 20260721-001538: Screwdriver kept, Robot Junk used" }
```

<<<<<<< Updated upstream
- `Source` / `Target`: template ids; an item matches by its low or high id. `AnyOrder` accepts the items either way.
- `ResultQl`: `Target` (target QL plus skill bumps, capped by `MaxBump`; implants also by QL tier), `Source`, or
  `Fixed` with `FixedQl`.
- `Skills`: needed skill is `Percent`/100 x target QL; every `PerBump` points above it adds a result QL.
- `MinTargetQl`, `QlRangePercent` (source QL may be this % below the target's; 1 = at least the target's QL),
  `Implant` as in CellAO.
=======
- `Source` and `Target` match an item's low or high template ID. Set `AnyOrder` explicitly. Each input's `Consume`
  flag declares whether it is used up. Omitted quantities select whole-item handling with the existing one-item slot
  semantics. An explicit quantity allows counted input stacks or sets the output amount. An omitted result amount
  uses the item's ordinary template mint count. `SourceQuantity` and `TargetQuantity` are required amounts; their
  corresponding `Consume` flags still decide whether those amounts are deducted. The inventory changes are committed
  together; a partial input stack does not free its slot for the result.
- `MinSourceQl`, `MaxSourceQl`, `MinTargetQl` and `MaxTargetQl` are inclusive bounds; zero means no bound.
  A `RelativeQl` entry names the constrained `Input`, its minimum `Percent` of the other input, and the integer
  `Rounding` method. For example, `{"Input":"Source","Percent":82,"Rounding":"Ceiling"}` requires a source
  of at least 82% of the target QL, rounded up.
- `Skills` supplies a positive fixed `Value` or a `Percent` of the specified `QlBasis`, with explicit `Rounding`.
  A positive `Value` takes precedence over `Percent`. Decimal percentages are supported: `322.5` means 3.225 times
  the chosen input QL. `Rounding` is `Ceiling`, `Floor`, or `Nearest` (midpoints away from zero).
- A positive `PerBump` contributes one quality point for each full interval of surplus skill, including for a fixed
  `Value`. Eligibility-only skills omit `PerBump` or set it to zero. Contributing skills require `BumpAggregation`
  (`Minimum`, `Maximum` or `Sum`) and a cap from `MaxBump`, a named `BumpProfile`, or both. To make only Nano
  Programming contribute, give it `PerBump` and leave the other skills eligibility-only; the engine does not infer
  this from the item type.
- A `BumpProfile` references `BumpProfiles` in the same file. Each profile supplies its input `Basis` and ascending
  `Tiers` with inclusive `MinQl` and `MaxBump`. Of the matching tiers, the highest minimum supplies the cap; below
  the first tier the cap is zero. When both profile and `MaxBump` are present, the lower limit applies.
- Specify `ResultQl` as `Target` (target QL plus skill bumps), `Source`, or `Fixed` with `FixedQl` and
  `ClampFixedQl`. An explicit `QualityFormula` instead defines a percentage and offset of an input with a rounding
  method and optional bounds. `MinResultQl`, when positive, refuses a result whose calculated maximum is below that
  value and otherwise raises the selectable minimum. For `Target`, the engine bounds the result to the item template
  range before this check; a template minimum can therefore raise a QL 99 target to 100 without a skill bump.
- A `Priority` selects explicit alternatives in descending priority, then file order. The engine tries the next
  candidate if a higher-priority one is ineligible; afterward it considers the first matching unprioritized recipe.
  Without explicit priorities, the first matching recipe remains the only candidate.

## Explicit schema and migration

The catalog format changed after the fixed-value and decimal-percentage patch. This is not a rollback: `Value`,
`Percent` and `MinResultQl` remain available, while bump and relative-QL rules are now authored in GameData.
The runtime rejects unknown fields, missing required fields, invalid rules and unresolved item templates instead
of silently dropping invalid recipes. A rejected reload retains the last accepted snapshot; startup requires a valid
catalog. The selected external GameData catalog must use the explicit schema; if still in the old format, migrate it
independently of the public catalog.

Every recipe must explicitly provide `AnyOrder`, `ResultQl`, `ConsumeSource` and `ConsumeTarget`; every skill must
provide `QlBasis` and `Rounding`, even for a fixed `Value`. `QlRangePercent` and `Implant` are obsolete and rejected.
The migration tool translates the old rules, including the special case `QlRangePercent: 1` (source at least 100%
of target); other positive values become `100 - QlRangePercent` percent. For example:

```json
{ "QlRangePercent": 18, "Implant": true,
  "Skills": [{ "Stat": 160, "Percent": 125, "PerBump": 100 }] }
```

becomes the following fields within the migrated recipe, with `implant-ql` defined in the catalog's `BumpProfiles`:

```json
{ "RelativeQl": [{ "Input": "Source", "Percent": 82, "Rounding": "Ceiling" }],
  "BumpProfile": "implant-ql", "BumpAggregation": "Minimum",
  "Skills": [{ "Stat": 160, "Percent": 125, "PerBump": 100,
               "QlBasis": "Target", "Rounding": "Ceiling" }] }
```

The migrated implant profile uses target QL thresholds 1, 50, 100, 150, 201 and 250 with maximum bumps 0, 1, 2,
3, 4 and 5 respectively. Migration preserves the previous contributing-skill rules by disabling `PerBump` where the
old engine ignored it. New recipes may explicitly choose different rules; do so only with supporting evidence.

From the repository root, migrate an older catalog to a **new, non-existing output**:

```cmd
python -B Tools\Tradeskills\migrate_explicit_rules.py <source> <new-output>
```

Use the same arguments with `--check` to compare an existing output byte-for-byte against the deterministic migration.
The tool reports source and output hashes and refuses to overwrite an existing destination. It is intended for an
unmigrated catalog, not for repeatedly migrating an already converted file. Keep private inputs, outputs and receipts
in the owning ignored workspace. Migration does not itself select the runtime file, authorize deployment or prove
retail behavior; validate the selected catalog and affected recipes through the normal workflow.
>>>>>>> Stashed changes

## Sources so far

- 40 Arete/Thrak recipes from the old CellAO engine's capture-backed rules (git `a1497a26`, captures 2026-07-18..26):
  Antonio Stacklund's Adaptation Factory, the Personalized Basic Robot Brain chain, Vernon Godfray's library hack,
  Dr. Mason's leg implant, Lorelei's pet cage, the Thrak garden key. Antonio's Adaptation Factory is kept as a
  tool, unlike the old rules: live hands out one, and a captured Range Meter run used it for two combines.
- The CellAO tradeskill table (101,095 recipes), converted once into `Tradeskills.json`; rows naming items the
  client data does not have were dropped. The SQL table and its converter are gone: edit `Tradeskills.json`.

## Not verified yet

The window protocol and the result packets follow CellAO's handler and the July captures of Arete combines. The next
capture with SessionDump's tradeskill recorder shows the live order and fields of the window replies (`Actions` in
each sample); check `TradeskillService` against it.
