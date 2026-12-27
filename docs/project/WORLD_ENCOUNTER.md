# Father Time · Southern Fouls Hills

## Evidence

**OBSERVED in documentation.** The [AO Universe guide](https://www.ao-universe.com/guides/classic-ao/holiday-encounters/father-time) describes the current location, announcement, level, spawn protection, area nukes, hostile control of teammates, PvP flags, corpse access and nine hours between a kill and the next appearance. Earlier roaming sites are historical. [Funcom announced a spawn change in 2021](https://forums.funcom.com/t/winter-event-2021-december-15-january-7/184407). There is no direct retail combat measurement for this encounter.

**PROVEN in native data.** The global notice directs players to 2900 × 300. The single [PF615 placement](../../GameData/Playfields/615/Spawns.json) has its original center at 2853.7139 / 13 / 283.8478, radius one, level 220, 32400-second respawn and 100 percent chance. Keep that surveyed placement separate from the rounded directions. [FATM](../../GameData/NpcTemplates.json) retains MonsterData 296486, 1574354 health, costume 296475 and equipment 304310, 304313, 304316, 304319, 304322. Equipment 306202 casts the protection buff 306203. Its native duration is 90000 centiseconds. Both global notices come from that nano.

## Runtime contract

* [MonsterCombatRules](../../GameData/MonsterCombatRules.json) opts one master-event placement into the existing world lifecycle. The owning Zone requests its field through World after registration and on the normal empty-world sweep. World routes the announcement across Zones. The playfield advances only that encounter while the cell sleeps. Inactive seasons release the field to normal idle retirement.
* The existing versioned world spawn DAO identifies the phase by playfield, instance and placement. Pending successor means protection is counting down toward an attackable incarnation of the same hash and level. The same physical actor survives the transition. The active phase records health and attribution. Death commits the rolled corpse, award claims and UTC cooldown through the existing transaction. No migration or secondary timer store is required.
* Rehydration restores the current phase without repeating its notice. An overdue respawn ages from its persisted deadline. Closing a season retires a living cycle without drops and retains a pending death cooldown. World announcements are best effort after commit. A failed announcement is logged and never retried as a new incarnation.

## Reconstructed decisions

**INFERRED.** The following tunables are provisional. The current evidence establishes the effects and possible rewards. It does not establish their rates.

* The existing timed attack rule casts 304323 every 24 seconds in combat. This comparable level-220 seasonal area spell invokes 304324 in radius ten with 8 percent cold damage. Existing recipient, visibility and nano rules apply.
* The simple native control effect 284263 lasts ten seconds. The configured attempt interval is 45 seconds. The current opponent or its player owner can be turned against a nearby member of its immediate team. Both characters need active PvP flags and compatible levels. The server chooses the target. Only ordinary weapon swings can override team protection, under the live controller and buff. Client-targeted attacks, specials, pets and nanos retain their ordinary restrictions.
* [NPC loot](../../GameData/NpcTemplates.json) uses two independent provisional 50 percent rolls. A successful costume roll issues six separate QL1 items of 296475. A successful Inert Reaper of Time roll issues two of 304223. Existing independent repeat rolls remain the default for other tables. Two distinct QL1 extras are selected uniformly from 259904, 304220, 289557, 294192, 259943, 294529, 289433, 274003 and 274002. Use ordinary corpse rights, inventory restrictions and the normal take transaction.
* Preserve conditional anti-mech hits, drains and area debuffs on the native weapons. The compelled attack and area nuke are separate combat rules.

## Acceptance scope

The focused tests cover native references, placement, both announcements and all reward choices. The connected father scenario uses three ordinary accounts and offline versioned time adjustments in a disposable database. It includes a full-health fight, restored damage and a separately staged wounded checkpoint for the last blow. This tests delivery and lifecycle behavior. It does not establish full-raid balance, retail drop odds or official-client appearance.
