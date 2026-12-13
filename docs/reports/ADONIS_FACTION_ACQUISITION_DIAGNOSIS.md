# Adonis faction acquisition diagnosis

Source inspected: `168b077a4cb5aa9b1071ca4b1b8f1e5a4f74f6a7`.
This is diagnostic evidence, not a faction gameplay repair or release acceptance.

## Proven findings

Two isolated actual-NPC kill controls reproduce missing faction acquisition:

| Native NPC | Hash | Level | Counter tested | Actual result |
| --- | --- | --- | --- | --- |
| Heckler of Harmony | MSOR | 210 | GOS (566) | Ordinary XP awarded; faction remains zero; no faction StatMessage |
| Redeemed Gilthar | REGI | 170 | OTUnredeemed (569) | Ordinary XP awarded; faction remains zero; no faction StatMessage |

The disposable Omni character is level 170 and starts with zero faction.
The diagnostic tests intentionally assert the reproduced absence; their passing
result must not be reported as successful retail faction acquisition.

`Character.CaptureKillXpAttribution` and its reward evaluation deliver XP/SK and
alien XP. There is no faction award in that path. `FunctionType.Faction` (53189)
exists as an enum but has no runtime executor. This establishes an acquisition
gap independently of the progression calculator. The existing Omni SK mapping
selects OTUnredeemed correctly. No SK formula was changed.

Three separate controls show that an existing GOS, OTUnredeemed or ClanRedeemed
value survives the real checkpoint projection and PlayerHydrator, and appears
with its exact value in FullCharacter. They emulate database upsert semantics:
unchanged stored rows remain alongside the changed checkpoint rows. Rehydration
uses both Adonis playfield identities (4872 and 4873). These are component/wire
controls, not a live database reconnect, client rendering test or earned-faction
acceptance. No legitimate player state was changed.

## Retail distinction and remaining work

[AO-Universe's faction guide](https://www.ao-universe.com/guides/shadowlands/gameplay-guides-5/the-faction-system)
documents Guardian faction from Hecklers/Horrors and Unredeemed faction from
killing Redeemed NPCs. Heckler kills must not be made to grant Omni Unredeemed
standing merely to make SK positive.

The per-NPC faction ceilings/award quantities, loss rules and team distribution
policy are not established by these controls. Restoring acquisition needs
evidence-backed editable policy and a durable reward application path; assigning
an arbitrary faction amount or minimum SK reward would conceal the missing
mechanic. Actual earned-faction persistence, immediate client updates and
research after legitimate acquisition remain unverified until that repair.

Validation: two kill diagnosis cases and three checkpoint/hydration/publication
controls pass. Previously completed progression combat controls are reused.
