# Adonis focused runtime validation

## Scope and evidence boundary

This continuation preserves the existing Abyss water policy, native corpse body
defaults, Dryad boss textures, faction-specific garden exits and Dreams fixed-QL
loot repair. It adds diagnostic fixtures, not new runtime mechanics. No canonical
dataset, running engine, production database or legitimate player was changed.

The research diagnosis and exact missing Artyomis snapshot are recorded separately
in `ADONIS_LEVEL220_RESEARCH_DIAGNOSIS.md`. Thirty-three new research cases pass,
including actual teammate kills, all fourteen professions and recipient payload
recovery. These add forty-six real NPC damage/death events to the earlier
thirty-eight. Artyomis's own failure remains unproven without his recipient state.

## Underwater movement

`AdonisContinuousTraversalTests.cs` bakes actual PF4873 terrain, static collision,
placements, item definitions, collision spheres and travel definitions. Only the
water-policy root differs between baseline and candidate. The fixture copies the
small water input and policy, and delegates unchanged catalogs to the same store.

The old bake has eleven save-point water volumes; the corrected bake has none.
Every non-water trigger's identity, destination and bounds remain identical.
More than ten thousand consecutive 0.25-m inbound movement steps are admitted by
the ordinary, non-GM movement validator, including floor-height snapping. Routes
run both ways from Clan Lament Lagoon (2232,56,1522) toward NW/N/NE, and from
Dalja Sanctuary's landing (1961,1.2,2460) through the native SLIT neighborhoods
(1591.4233,4.700873,3195.889 and 1447.7607,1.2702783,3394.8748), then north toward
the original Penumbra gate at (1895.5,40.8,3953.4543), stopping before activation.
No step selects a save-point water trigger. Legitimate surface and garden water
exits remain active in the existing policy regression.

This proves server admission and trigger behavior against real geometry. It does
not prove that those interpolated routes are walkable through the original
client's horizontal collision, slopes, jumps or underwater equipment handling.
No original-client traversal was performed in this continuation. No movement
guard was disabled and fixture placement is not a gameplay teleport workaround.

## Appearance and loot

`AdonisAppearanceWireTests.cs` spawns all nine Dryad boss hashes at 140/150/160:
LRDR, LRDY, SIDY, SKDY, SKDA, MODY, MODA, SADR and STDY. Each actual character
spawn message is serialized and decoded through the production SCFU serializer.
All twenty-seven messages retain body 209068 and one extended material override:
`Swampy_tpage`, texture 208953, unknown fields 0/1, with a fully decoded tail.
This is wire serialization evidence; original-client blue rendering is unverified.
All twenty-seven existing loot tables retain their exact baseline values.

Harmony/MSOR and Elements/MLOE spawn from their actual level-210 profiles with
empty item tables, no carried loot and no equipment OnWear SpawnItem source.
Their empty GM dump sections are missing responses, not retail empty-table proof.
The private evidence audit retains eight unique Heckler kills after removing
duplicate simultaneous recordings, with supported item endpoints and QLs. Their
per-NPC pool probabilities remain unproven; none are invented here. The independent
Dreams/MSOD QL repair and its five existing rolls remain valid.

## Spirit and Dredge spawning

`AdonisSpawnLifecycleTests.cs` loads the canonical PF4872 placements and exercises
actual hash-spawn actor creation with normal brains, ownership tracking, sleep
despawn, wake restoration, the production death callback and respawn deadlines.
All fourteen definitions pass:

| NPC | Hashes | Body |
| --- | --- | --- |
| Corrupt Spirit | AXIS, CUSP | 217019 |
| Vile Spirit | VSSP, VESI | 217019 |
| Iniquitous Spirit | IQSI | 217019 |
| Delinquent Spirit | DQSI | 217019 |
| Gashing Soul Dredge | GHSD | 209215 |
| Scratching Soul Dredge | SGSR | 209215 |
| Snatching Soul Dredge | SISD | 209215 |
| Tearing Soul Dredge | TESU | 209215 |
| Sinful Soul Dredge | SNSD, SFSD | 209215 |
| Wicked Soul Dredge | WCSU, WKSO | 209215 |

All have authored 80% probability and 1500-second respawn windows, corroborated
against original district records. Initial creation is guaranteed for a positive
chance; later deaths wait for the deadline and then roll the authored chance.
Rejected rolls schedule the next window. Sleeping preserves the living actor's
roll and deadline. An independent real heat-scheduler control proves no spawn
callback while asleep and callback activation with connected-player heat at each
placement. Tests do not wait out natural timers or claim a sampled distribution.
The death callback is invoked directly here; actual combat is covered separately.

No unresolved template or lifecycle failure reproduced. A claim that spirits must
always respawn, or Dredges should use 90%, lacks stronger evidence than the original
80% records. No probabilities were changed and no NPC abilities were disabled.

## Validation and integration

New focused checks: 33 research, 9 appearance (27 bands), 2 missing equipment loot,
14 spawn lifecycle, 1 locality and 1 continuous movement. Ten existing water,
corpse, garden and Heckler regressions pass after fixture expansion. The nine
private generator/data checks are reused because all their runtime and generator
inputs remain identical. Architecture enforcement introduces zero findings;
206 inherited findings remain visible.

The five existing repairs remain independently mergeable. Artyomis's missing state,
unproven Harmony/Elements probabilities and original-client traversal/rendering
must not be represented as accepted gameplay or block unrelated verified fixes.
