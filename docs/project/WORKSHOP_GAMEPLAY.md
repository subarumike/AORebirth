# Santa Leet’s Workshop • PF6028

## Evidence and scope

**Observed.** The [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/santa-leets-workshop) describes a solo visit with one of five activities, an optional commander, and timers of 24 hours, 60 minutes and 10 minutes. The original Meetmedere door tests the active codes `8HQ8` or `15UR` and selects destination 71564. The original navigation exit leads to 1560 / 32 / 2719 in PF565. Client record 294541 names `5YOV` when neither prerequisite is active. The script is distinct from the two entrance permissions.

**Observed and reconstructed.** The two visits establish the windows. Dialogue wording, early exit policy and unobserved failures are reconstructed. `8HQ8` is the 24-hour assignment, `15UR` is the optional 60-minute commander step starting when the activity gift is delivered, and `5YOV` is the 600-second cleanup on departure after activity success. The active return opportunity survives exit. A new pull after cleanup gives up an unfinished return opportunity. An earned, undelivered gift blocks replacement. A completion-time minimum also covers a server restart without a departure callback.

## Runtime and persistence

The existing private playfield registry uses character ownership for the solo policy. The seasonal category and actual quest journal gate admission. The original doors and all nine material stations retain their original locations. No packet replay, new tables or external content inputs are involved.

`Quests.json` owns room geometry, wave counts, thresholds, links and choices. `Knubot/Workshop*.json` supplies the nine dialogue scripts. Only the active actor and room may advance the objective. The quest store encodes selection and progress in contiguous disjoint intervals. Zero is undecided. The current intervals are 1–11 for gallery, 12–17 for wrapping, 18–21 for sorting, 22–28 for rescue and 29–30 for escort. Terminal counts 31–35 preserve the original floor when the DAO marks an objective earned, including an unpaid claim. The follow-up carries the selected ordinal. Keep these intervals stable across active assignments. Each reward uses the existing mission DAO and inventory transaction. Closed steps cannot be claimed a second time.

Reconnect to a retained instance keeps its simulation. A cold login returns outside and requires the original entrance. Completed hits, safe deliveries and waves survive via the journal. In-flight packages, combat health, escorts, incomplete prison groups and unlooted corpses do not persist across instance destruction. A pending claim retries through normal login and inventory handling. The offer uses the real UTC clock and the client's journal time base.

## Reconstruction details

| Objective | Guide or client evidence | Provisional decisions |
| --- | --- | --- |
| Gallery | Five minutes, ten consecutive hits, static appearances in five lanes, mistakes clear the score without another conversation | Random lanes and target mix with 6.22 seconds between appearances |
| Wrapping | 294130 on 294126 makes 294127. Use it on 294144 to produce WRPR 294131. Five deliveries | Dialogue submits one main-inventory package to the belt. Each shipment has a configurable 12% infestation chance. Kill the hostile and restart the batch |
| Sorting | Ten minutes, simultaneous groups of one, two and three, no ordinary packages observed | Follow the journal’s one-escape rule. Return path and delay between groups remain provisional |
| Rescue | 294208 references six. Attack prison, defeat Jaax’Sinuh and avoid the eight KCME mines | Six prison positions and one reinforcement per attacked prison, credit after all defenders die |
| Storage | North-east hiding place, escort to lift, ambushes, survival | One patrol, six waypoints, two ambush points. A lost escort resets |
| Transportation | Shared optional boss, Heavy Strike, surviving adds, three observed gift identities and positions | Threshold allocation, remaining corner, renewal and corpse rates |

See [actor evidence](WORKSHOP_ACTORS.md) for the combat and loot profiles. Each activity pays one QL1 Wrapped Gift 301742 with the original two FIUN selections. Sorting also offers crystal 294023. Normal Unique handling skips an already owned crystal. Both captured commander runs paid through the corpse only.

## Evidence limits

Guide-based Wrapping, Factory and Storage retain the existing reconstruction. No additional room-exclusive prize was established. Neither recording measured an actual Sorting escape, a helper timeout or the fourth corner gift. The original fourth site remains provisional.
