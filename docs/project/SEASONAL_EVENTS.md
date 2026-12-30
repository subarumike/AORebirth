# Seasonal activation and content inventory

## Operation

Edit the effective `Config/Gameplay.json` in the installation. Under `events.seasonal` each master takes one `mode`.

* `off` closes automatic placements.
* `manual` opens eligible placements regardless of date.
* `automatic` requires distinct `startUtc` and `endUtc` in annual `MM-dd HH:mm` UTC. Start is inclusive and end exclusive. A window can cross New Year. Both dates must exist every year.

Keep the categories you want set to true. Missing switches fail closed. A placement tagged with multiple categories needs all of them. A master-only placement uses only the master. The original `active` flags on placement tags are an independent eligibility check. Never turn them all on by rote.

The explicit `halloween_all` schedule takes precedence over `events.halloween.enabled`. When migrating an enabled legacy installation, select manual explicitly before adding the schedule. With no schedule for Halloween the original boolean applies to all eligible Halloween placements. The supplied file keeps Halloween and Anniversary off and Christmas manual with its four categories enabled. No calendar dates are supplied.

Zone checks the file timestamp every five seconds. Only a completely validated settings file replaces the event snapshot. Loaded fields reconcile on the owning tick after a settings change or a UTC minute change. Reopening uses ordinary cell population and existing death timers. Closing removes members owned by the closed placements, leaving deferred deaths to the existing corpse path. The existing Father Time world scheduler uses the same gate. Quest instance admission checks `Instance.Season` and `Instance.Category`. Keep existing quests, instance progress, earned items, shop stock, recipes, pet summons and corpse loot independent of automatic population. Authorized `.spawn <hash> <level>` uses real templates via SpawnCommand. It does not enable a calendar.

## Evidence and scope

At public base `aa0fe42763780da1032558f23c242bf8f39e1868`, 3,020 placements carry 67 distinct seasonal hashes. In `GameData/Playfields/<id>/Spawns.json`, use `extensions.events` for exact tags and the placement for the original XYZ, levels, chance and timers. Matching the retained client records in `docs/generated/playfields/placements` by field, hash, both level bounds and each coordinate within 0.001, consuming each record once, accounts for 3,019. The remaining placement has its own [Father Time evidence](WORLD_ENCOUNTER.md). A placement proves neither a missing actor's identity nor its loot.

### Halloween

1,186 rows. The master is `halloween_all`. The original `halloween2019_all` is also a master alias. Exact tag matching leaves unrelated events alone.

| Tags in addition to master | Placements and bindings | Dependencies or unresolved evidence |
| --- | --- | --- |
| halloween_uph | UNPU ×747 | Uncle Pumpkin-Head. NPC loot roots 4C0K, JN64. |
| halloween_pvp_uph | GRUC ×95 | Griefing Uncle Pumpkin-Head. TXO7, 4C0K, KMJ6. |
| halloween_decor | AUPU ×98 (301382), BRSK ×20 (301385), CXNP ×5 (301384), KELE ×48 (301387), PJUQ ×4 (301383), SLHD ×46 (301386) | 221 explicit static bindings. |
| halloween_decor and halloween_pvp_uph | PPOA ×95 (301392) | One placement per row, both gates required. |
| halloween_buttons | TEIA (292862), THII (277441), THIL | First two use static items in PF800. THIL has no verified template. |
| halloween_quests | DRAC ×4, RANK ×4 | Level 1 Draculeet and Frankenleet exist. PF540/566/710/800 lack a verified quest or dialogue chain for these rows. Leave dormant. |
| halloween_pvp_uph_boss | GAUL ×7 | PF6300–6306. Missing NPC definition. |
| halloween_fc_shop | PEBH, PSWU, PFWR, PSGO, FWIT, PFLG, PHCK, PTBS | First four are Phasefront display matches. Remaining four lack verified bindings. |
| master alone | TLHE, TLHW | PF595. TLHW carries the 2019 tag. Both lack templates. |

The 151 bands of each pumpkin NPC retain their own chances and repeats. Three JN64 children (SLDC, SDWB, WLHE) lack item definitions. Preserve the original lists pending evidence. The 3W64 companion family uses ACUL, ANKE and GHOU, distinct from quest actors. No separate Halloween recipe was established. Seasonal mission chest exclusions remain unconditional.

### Christmas

820 rows under `christmas_all`.

| Category | Placements | Dependencies |
| --- | --- | --- |
| christmas_leets | 2CIE ×644 | XMSANT and XMSICE use XMSGIFTS. XMSICE also uses XMSICEPARTS. |
| christmas_decor | CAGF ×4, CIGI ×3, CMGF ×4, CMGI ×4, CMGT ×3, CSGI ×3, GBBO ×3, GIYO ×4, GTBX ×3, JRES ×14, QPZR ×19, RXKL ×36, SMIG ×10, SNDC ×5, SWLR ×36 | 151 static bindings. |
| christmas_quests | SALE ×3, GFLE, GERL, SEGI, SLGT, SOGF, SOGT, STGF, STGI, DEZI ×4, EYBO ×4, GGWP | 20 actors and props. See below. |
| christmas_fc_shop | PFPO, PNCM, PSSW, PFSL | Four displays in PF9041. |
| master alone | FATM | PF615. MonsterCombatRules, shield 306203, 32,400-second death timer, XMS296475, XMS304223 and nine distinct-item candidates. |

* [Outdoor missions](CHRISTMAS_MISSIONS.md) use Knubot SantaLeet, GiftWrappedLeet and Gingerleet. NB35 uses the six gift props and rewards 284567 and 289481. OQTF leads to GERL. SALE loot uses MOPA, CLCR, GGUN, CH14 and ARAOXL. The shared PERL child is unresolved.
* [Workshop](WORKSHOP_ACTORS.md) uses 8HQ8, 15UR and 5YOV in PF6028. Knubot WorkshopEscort/Express/Factory/Gallery/Master/Santa/Sorting/Transport/Wrapping bind W6SC, EXEL, W6FS, SDEL, ENEL, W6SA, W6FO, EXEE and W6AL respectively. Other actors are W6CP, W6EG, W6EW, W6FE, W6GR, W6HG, W6JA, W6NG, W6PG, W6PR and W6WG. Reward 301742 and roots W6BC, W6BG.
* [Slush](SLUSH_ACTORS.md) uses H03B and S7CD in PF8070. S7AD, S7CR, S7DB, S7DO, S7FF, S7GS, S7IG, S7IS, S7LS, S7ME and S7UI keep their 18 configured loot roots.
* [Skroog](SKROOG_GAMEPLAY.md) uses 1YRS and S8CD in PF8080. S8CO, S8DE, S8FA, S8GE, S8HG, S8SE, S8SL and S8SP retain direct items and S8LIST, S8NOSE and S8SOC. All three instance policies reference christmas_all and christmas_quests.
* [Shopping](CHRISTMAS_SHOPS.md) keeps N046/EDSH and STJE/STJN available all year. No verified seller for CHIT. [Crafting](CHRISTMAS_CRAFTING.md) records the 52 existing recipe directions. [Item behavior](CHRISTMAS_ITEMS.md) covers toys, gifts, transformations, etchers and companion summons including HFLC and 4P1D. These paths do not create automatic world populations.

### Anniversary

1,014 rows. `birthday_all` maps to the `anniversary_all` schedule without changing placement names.

| Tags | Placement hashes | Evidence |
| --- | --- | --- |
| birthday_desert_nomads | DSNA ×1,000 | PF560/565/570/665. No matching NPC template. |
| anniversary_all and birthday_all | DTND ×7 | PF6300–6306. No matching NPC template. |
| birthday_raid | CZCT, OMCI, SSAW | PF540/710/800 respectively. No matching NPC templates. |
| birthday_fc_shop | PESD, PEPM, PTPM, YACI | Only PESD has a corresponding named display. |

Neither the main nor retained mission NPC catalog supplies the missing actors. No verified loot, quest, vendor or recipe assignment follows from these hashes. In particular, a Desert Nomad Puko Rider name hint does not establish DSNA. No substitute actors or probabilities were added.

## PF9041 binding review

The existing five level-1 display positions match the retained resource 1000014 rows and same-hash named NPC bands. PEBH (Banshee - Deathrider), PSWU (Wraith - Skull Box), PFWR (Wraith - Nosferatu), PSGO (Ghost - Harvest Oni) and PESD (Spectre - Red Star) have MonsterData 273461, 277420, 283944, 277844 and 287287 respectively. The client hints identify bike or board models. Use explicit NPC bindings like the four Christmas displays, preserving the original positions, flags, tag names and level range. This makes four Halloween displays and one Anniversary display eligible when enabled. It does not establish a vendor interaction or add stock.

## Missing data diagnostics

An unresolved seasonal NPC must never become the ordinary AAAA diagnostic actor. An absent explicit static binding is skipped. The THII family is separately required by the generated mission chest exclusion policy. That reader returns an unavailable policy on an invalid reference. At startup the engine also validates weighted NPC loot, encounter references, scripts and mission content. Retain those checks. The operator's original exception, exact catalog revisions and missing key are required to attribute a startup failure.
