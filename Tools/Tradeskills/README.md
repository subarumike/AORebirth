# Tradeskills

Live keeps tradeskill recipes on the server only: nothing in the RDB says what two items make. ZoneEngine_New
(`Core/Tradeskills`) combines items from one GameData file, `GameData/Tradeskills.json`. It holds the CellAO
tradeskill table, converted once and unverified; captured and hand-checked recipes, each with `Provenance` and
`Evidence`, replace its entries. Explicit `Priority` rows compete by descending priority and then file order.
For rows without priority, the first matching pair remains the only candidate.

Recipes carry no XP. `Config/Gameplay.json` owns the optional recipe-independent award. When
`xp.tradeskillGrantsXp` is enabled, the award uses the explicitly configured `xp.tradeskillXpPerQl` rate.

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
  "Skills": [{ "Stat": 125, "Percent": 400, "QlBasis": "Target", "Rounding": "Ceiling" }],
  "Provenance": "cellao-arete-captures", "Evidence": "capture 20260721-001538: Screwdriver kept, Robot Junk used" }
```

- `Source` and `Target` match an item's low or high template ID. Set `AnyOrder` explicitly. Each input's `Consume`
  flag declares whether it is used up. Omitted quantities select whole-item handling with the existing one-item slot
  semantics. An explicit quantity allows counted input stacks or sets the output amount. An omitted result amount
  uses the item's ordinary template mint count.
- `MinSourceQl`, `MaxSourceQl`, `MinTargetQl` and `MaxTargetQl` are inclusive bounds. A `RelativeQl` entry names
  the constrained `Input`, its minimum `Percent` of the other input, and the integer `Rounding` method.
- `Skills` supplies a fixed `Value` or a `Percent` of the specified `QlBasis`, with explicit `Rounding`.
  A positive `PerBump` contributes one quality point for each full interval of surplus skill. Eligibility-only
  skills omit `PerBump` or set it to zero. Contributing skills require `BumpAggregation` (`Minimum`, `Maximum`
  or `Sum`) and a cap from `MaxBump`, a named `BumpProfile`, or both.
- A `BumpProfile` references `BumpProfiles` in the same file. Each profile supplies its input `Basis` and ascending
  `Tiers` with inclusive `MinQl` and `MaxBump`. Of the matching tiers, the highest minimum supplies the cap.
- Specify `ResultQl` as `Target` (target QL plus skill bumps), `Source`, or `Fixed` with `FixedQl` and
  `ClampFixedQl`. An explicit `QualityFormula` defines a percentage and offset of an input with a rounding method
  and optional bounds.

To migrate an older catalog, run `python -B Tools/Tradeskills/migrate_explicit_rules.py <source> <new-output>`.
Use `--check` to compare an existing output against the deterministic migration. Keep private inputs, outputs and
receipts in the owning ignored workspace. The runtime only accepts the explicit schema.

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
