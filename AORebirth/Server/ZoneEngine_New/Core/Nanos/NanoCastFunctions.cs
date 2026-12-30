namespace ZoneEngine_New.Core.Nanos
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Playfield.Locality;
    using ZoneEngine_New.Core.Teams;

    /// <summary>
    /// Instant item/nano functions that land a child nano without touching cast state.
    /// </summary>
    internal static class NanoCastFunctions
    {
        const int MaxDepth = 8;

        // Gameplay execution is synchronous. Track only the current branch, so siblings,
        // independent recipients and later periodic refreshes do not suppress each other.
        [ThreadStatic] static Launch? _current;
        sealed record Launch(Character Caster, Character Recipient, int NanoId, Launch? Parent);

        public static bool TryExecute(
            Character target,
            Character? source,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime? effectUtc = null,
            SpellCriteria? criteria = null,
            bool weaponHit = false)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(spell);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(inventory);

            Character caster = source ?? target;
            if (!ReferenceEquals(caster.Playfield, target.Playfield))
                return false;
            DateTime nowUtc = effectUtc ?? DateTime.UtcNow;
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;
            Launch? parent = _current;
            int depth = 0;
            for (Launch? link = parent; link != null; link = link.Parent)
                if (++depth >= MaxDepth || (link.NanoId == nanoId && ReferenceEquals(link.Caster, caster)
                    && ReferenceEquals(link.Recipient, target)))
                    return false;

            _current = new(caster, target, nanoId, parent);
            try
            {
                return ((FunctionType)spell.FunctionType) switch
                {
                    FunctionType.CastChance => CastChance(caster, target, spell, nanoId, items, inventory, nowUtc, criteria, weaponHit),
                    FunctionType.CastNano => CastNano(caster, target, spell, items, inventory, nowUtc),
                    FunctionType.CastNanoIfPossible => CastNanoIfPossible(caster, target, spell, items, inventory, nowUtc),
                    FunctionType.NpcCastNanoIfPossible => CastNanoIfPossible(caster, target, spell, items, inventory, nowUtc),
                    FunctionType.CastNanoIfPossibleOnFightTarget => CastNanoOnFightTarget(caster, spell, items, inventory, nowUtc),
                    FunctionType.NpcCastNanoIfPossibleOnFightTarget => CastNanoOnFightTarget(caster, spell, items, inventory, nowUtc),
                    FunctionType.AreaCastNano => AreaCastNano(caster, target, spell, items, inventory, nowUtc),
                    FunctionType.TeamCastNano => TeamCastNano(caster, target, spell, items, inventory, nowUtc),
                    FunctionType.PlayfieldNano => PlayfieldNano(caster, spell, items, inventory, nowUtc),
                    FunctionType.CastOnPets => CastOnPets(caster, spell, items, inventory, nowUtc),
                    _ => false
                };
            }
            finally
            {
                _current = parent;
            }
        }

        // Weapon OnHit uses a 1..100 roll (and the shared Rnd/LastRnd context).
        static bool CastChance(Character caster, Character target, ItemSpell spell, int nanoId, IItemBuilder items,
            IInventoryRepository inventory, DateTime nowUtc, SpellCriteria? criteria, bool weaponHit)
        {
            if (!spell.TryReadInt(1, out int chance))
                return false;
            if (chance <= 0)
                return true;
            if (target.IsDead || target.IsEvading || !TryResolveChild(items, nanoId, out var child) || child == null)
                return false;
            if (chance < SpellCriteria.RollMaxInclusive
                && (criteria ?? new SpellCriteria()).Resolve(CharacterStat.Rnd, static _ => 0) > chance)
                return true;

            if (weaponHit && caster is NpcCharacter npc && npc.MobTemplate?.TeamWeaponNano == nanoId)
                return TeamCastNano(caster, target, spell, items, inventory, nowUtc);

            return NanoRuntime.ApplyChild(caster, target, child, items, inventory, nowUtc,
                weaponProc: weaponHit && spell.Target == (int)ItemTarget.Fightingtarget);
        }

        static bool CastNano(
            Character caster,
            Character target,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;

            return NanoRuntime.TryApplyImmediate(caster, target, nanoId, items, inventory, nowUtc);
        }

        /// <summary>
        /// Same nano id as <see cref="FunctionType.CastNano"/>. A child that cannot land
        /// does not fail the parent event.
        /// </summary>
        static bool CastNanoIfPossible(
            Character caster,
            Character target,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;

            NanoRuntime.TryApplyImmediate(caster, target, nanoId, items, inventory, nowUtc);
            return true;
        }

        /// <summary>
        /// Same nano id as <see cref="FunctionType.CastNano"/>, aimed at the caster's fighting target.
        /// No current target is a successful no-op.
        /// </summary>
        static bool CastNanoOnFightTarget(
            Character caster,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;

            Character? fightTarget = caster.TryResolveFightingTarget();
            if (fightTarget != null)
                NanoRuntime.TryApplyImmediate(caster, fightTarget, nanoId, items, inventory, nowUtc);
            return true;
        }

        static bool AreaCastNano(
            Character caster,
            Character target,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;
            if (!spell.TryReadInt(1, out int radius) || radius < 0)
                return false;
            if (!TryResolveChild(items, nanoId, out NanoSpell? child) || child == null)
                return false;

            // The parent row already bound its center. The child still owns area eligibility.
            Character center = target;
            Playfield? playfield = center.Playfield;
            DynelRegistry? registry = playfield?.GetService<DynelRegistry>();
            if (registry == null)
            {
                if (AcceptsRecipient(caster, center, child, area: true))
                    NanoRuntime.ApplyChild(caster, center, child, items, inventory, nowUtc, areaSpread: true);
                return true;
            }

            List<Identity>? landed = spell.PublishAreaRecipients ? [] : null;
            foreach (Dynel dynel in registry.Dynels())
            {
                if (dynel is not Character candidate)
                    continue;
                if (!ReferenceEquals(candidate.Playfield, playfield))
                    continue;
                if (center.Distance3D(candidate) > radius)
                    continue;
                if (!AcceptsRecipient(caster, candidate, child, area: true))
                    continue;
                // The area spreads from its centre only to what that centre can see: a wall or a closed door between
                // them shelters the candidate (area nukes such as 100198).
                if (!center.HasLineOfSightTo(candidate))
                    continue;
                if (ResistsArea(caster, center, candidate, child))
                    continue;

                if (NanoRuntime.ApplyChild(caster, candidate, child, items, inventory, nowUtc,
                    areaSpread: true, aggregateArea: landed != null))
                    landed?.Add(candidate.Identity);
            }

            if (landed is { Count: > 0 })
                center.Cell?.Announce(new AreaFormulaMessage
                {
                    Identity = center.Identity,
                    Unknown1 = landed.ToArray(),
                    Unknown2 = nanoId,
                    Unknown3 = caster.Identity
                });

            return true;
        }

        /// <summary>
        /// A hostile area child rolls each caught character's own nano defense (Nano Resist + Add All Def.) against the
        /// child's attack skills, as a cast on that character does. The centre of a target-centred area is skipped: it
        /// is the character the parent nano was cast on, which rolled already. A self-centred area (Active Distributed
        /// Entanglement 85222, child 82905) never rolls its caster.
        /// </summary>
        static bool ResistsArea(Character caster, Character center, Character candidate, NanoSpell child)
        {
            if (!child.IsHostile || ReferenceEquals(candidate, caster)
                || (ReferenceEquals(candidate, center) && !ReferenceEquals(center, caster)))
                return false;

            return !DamageCalculator.ResolveNanoLand(caster, candidate, child, out _, out _, out _);
        }

        /// <summary>
        /// Casts the child on the team of the character the function applies to, still from
        /// <paramref name="caster"/>. A self-cast team nano names its caster (User / Wearer); one aimed at a
        /// Target, such as 90449 (child 90445), buffs that target's team. Without a team only that character
        /// gets it.
        /// </summary>
        static bool TeamCastNano(
            Character caster,
            Character recipient,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;
            if (!TryResolveChild(items, nanoId, out NanoSpell? child) || child == null)
                return false;

            foreach (var candidate in TeamRecipients(recipient))
                if (!candidate.IsDead && child.MeetsRecipientRequirements(caster, candidate))
                    NanoRuntime.TryApplyTeamChild(caster, candidate, child, items, inventory, nowUtc);
            return true;
        }

        // A consumed team gift must never evict a teammate's existing overflow item.
        // Check the child before any sibling (including DestroyItem) is dispatched.
        internal static bool CanDeliverRolledGift(Player caster, Character target, Item item, IItemBuilder items)
        {
            static bool RolledReward(ItemSpell grant) => grant.Is(FunctionType.SpawnItem)
                && grant.TryReadInt(4, out int flags) && (flags & 1) != 0
                && grant.Requirements.Exists(req => req.StatNumber == (int)CharacterStat.Rnd);

            static bool HasRoom(Player player)
            {
                var inventory = player.Inventory;
                return player.Session != null && !player.IsPersistenceQuarantined && inventory.IsHydrated
                    && (inventory.Inventory.FindFreeSlot() >= 0 || inventory.Overflow.FindFreeSlot() >= 0
                        && inventory.Overflow.Content.Count < OverflowGrants.Capacity(player));
            }

            if (!item.SpellList.TryGetValue(EventType.OnUse, out var rows))
                return true;
            // Check before the reusable tool takes its skill lock and again when its use completes.
            if (item.Definition.UsePolicy == ItemUsePolicy.ReusableInventoryGrant)
                return HasRoom(caster);
            if (item.Can(CanFlags.Consume) && rows.TrueForAll(row => row.Is(FunctionType.SpawnItem))
                && rows.Exists(RolledReward))
                return HasRoom(caster);
            if (!rows.Exists(row => row.Is(FunctionType.TeamCastNano))
                || !rows.Exists(row => row.Is(FunctionType.DestroyItem)))
                return true;
            foreach (var row in rows)
            {
                if (!row.Is(FunctionType.TeamCastNano))
                    continue;
                if (!row.TryReadInt(0, out int id) || !TryResolveChild(items, id, out var child) || child == null)
                    return false;
                if (!child.SpellList.TryGetValue(EventType.OnUse, out var grants)
                    || !grants.Exists(RolledReward))
                    continue;
                if (caster.Playfield?.GetService<IGameData>() is not { } data
                    || SpawnHashCheck.TryFindMissingHash(child, data, out _))
                    return false;
                bool any = false;
                foreach (var candidate in TeamRecipients(row.Target == (int)ItemTarget.Wearer ? caster : target))
                {
                    if (candidate is not Player mate || mate.IsDead || !child.MeetsRecipientRequirements(caster, mate))
                        continue;
                    if (!HasRoom(mate))
                        return false;
                    any = true;
                }
                if (!any)
                    return false;
            }
            return true;
        }

        static IEnumerable<Character> TeamRecipients(Character recipient)
        {
            if (recipient is not Player player)
            {
                yield return recipient;
                yield break;
            }

            Playfield? playfield = player.Playfield;
            TeamService? teams = playfield?.GetService<TeamService>();
            PlayfieldManager? manager = playfield?.GetService<PlayfieldManager>();
            // A raid group is its own team here: team buffs, heals and aura pulses never cross into other raid groups.
            TeamSnapshot? team = teams?.GetImmediateTeam(player);
            if (team == null || manager == null)
            {
                yield return player;
                yield break;
            }

            // Only teammates the team's centre can see: on its playfield and in its client's cell visibility
            // (PlayfieldLocality). The centre itself always gets it.
            PlayfieldLocality? locality = playfield?.GetService<PlayfieldLocality>();
            for (int i = 0; i < team.MemberIds.Count; i++)
            {
                if (!manager.FindPlayer(team.MemberIds[i], out Player? mate) || mate == null)
                    continue;
                if (!ReferenceEquals(mate, player)
                    && (!ReferenceEquals(mate.Playfield, playfield) || locality == null || !locality.IsVisibleTo(mate, player)))
                    continue;

                yield return mate;
            }
        }

        static bool PlayfieldNano(
            Character caster,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;
            if (!TryResolveChild(items, nanoId, out NanoSpell? child) || child == null)
                return false;

            Playfield? playfield = caster.Playfield;
            DynelRegistry? registry = playfield?.GetService<DynelRegistry>();
            if (registry == null)
            {
                if (AcceptsRecipient(caster, caster, child))
                    NanoRuntime.ApplyChild(caster, caster, child, items, inventory, nowUtc);
                return true;
            }

            foreach (Dynel dynel in registry.Dynels())
            {
                if (dynel is not Character candidate)
                    continue;
                if (!ReferenceEquals(candidate.Playfield, playfield))
                    continue;
                if (!AcceptsRecipient(caster, candidate, child))
                    continue;

                NanoRuntime.ApplyChild(caster, candidate, child, items, inventory, nowUtc);
            }

            return true;
        }

        /// <summary>
        /// CastOnPets [nano id]: the child nano lands on each of the caster's living pets whose stats meet the child's
        /// ToUse criteria (Channel Rage 227693's tiers 227683-227692: NPCFamily = 97, the Metaphysicist's demon). With no
        /// such pet it does nothing, successfully.
        /// </summary>
        static bool CastOnPets(
            Character caster,
            ItemSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
        {
            if (!spell.TryReadInt(0, out int nanoId) || nanoId <= 0)
                return false;
            if (!TryResolveChild(items, nanoId, out NanoSpell? child) || child == null)
                return false;

            NpcCharacter[] pets = [.. caster.OwnedPets.All];
            foreach (NpcCharacter pet in pets)
            {
                if (pet.IsDead || !ReferenceEquals(pet.Playfield, caster.Playfield)
                    || !ReferenceEquals(pet.PetOwner, caster))
                    continue;
                if (!child.MeetsRecipientRequirements(caster, pet))
                    continue;

                NanoRuntime.ApplyChild(caster, pet, child, items, inventory, nowUtc);
            }

            return true;
        }

        internal static bool RequiresChild(ItemSpell row)
            => (FunctionType)row.FunctionType is FunctionType.CastNano or FunctionType.TeamCastNano
                or FunctionType.AreaCastNano or FunctionType.PlayfieldNano or FunctionType.CastOnPets
                || (row.Is(FunctionType.CastChance) && row.TryReadInt(1, out int chance)
                    && chance >= SpellCriteria.RollMaxInclusive);

        internal static bool TryResolveChild(IItemBuilder items, int nanoId, out NanoSpell? spell)
        {
            spell = null;
            if (nanoId <= 0)
                return false;
            ItemTemplate template = items.CreateTemplate(nanoId, nanoId, quality: 1);
            // ItemBuilder also returns the requested id for an unknown item placeholder.
            if (template.Id != nanoId || (template is not NanoSpell && !template.IsNanoProgram))
                return false;

            spell = NanoSpell.From(template);
            return true;
        }

        /// <param name="area">
        /// An AreaCastNano spread: a hostile child catches only what its caster could attack
        /// (<see cref="IsCaughtByHostileArea"/>); a friendly child checks each recipient's own criteria.
        /// </param>
        internal static bool AcceptsRecipient(Character source, Character candidate, NanoSpell child, bool area = false)
        {
            if (candidate.IsDead || !ReferenceEquals(source.Playfield, candidate.Playfield))
                return false;

            CanFlags can = ReadCan(child);
            bool self = ReferenceEquals(source, candidate);
            if (child.IsHostile && !self && IsSparedByNpcArea(source, candidate))
                return false;
            if (area)
            {
                bool hostileRecipient = IsCaughtByHostileArea(source, candidate);
                if (child.IsHostile)
                    return hostileRecipient && ((!child.CheckAreaRecipient && !HasNativeFamilyTarget(child))
                        || child.MeetsRecipientRequirements(source, candidate));

                return !hostileRecipient && child.MeetsRecipientRequirements(source, candidate);
            }
            if ((can & (CanFlags.ApplyOnSelf | CanFlags.ApplyOnFriendly | CanFlags.ApplyOnHostile)) == 0)
            {
                // Area nukes such as Volcanic Eruption store Can as 0 and IsHostile on the child.
                if (child.IsHostile)
                    return CombatRules.CanAttack(source, candidate);

                return self;
            }

            bool accepted;
            if (self)
                accepted = (can & CanFlags.ApplyOnSelf) != 0;
            else if (candidate.IsPlayer)
                accepted = (can & CanFlags.ApplyOnFriendly) != 0;
            else
                accepted = candidate is NpcCharacter npc
                    && npc.Attackable
                    && (can & CanFlags.ApplyOnHostile) != 0;

            return accepted && (!child.IsHostile || CombatRules.CanAttack(source, candidate))
                && child.MeetsRecipientRequirements(source, candidate);
        }

        // A native single-family selector qualifies the caught actor. Other hostile area programs keep their existing routing.
        static bool HasNativeFamilyTarget(NanoSpell child)
            => child.Actions.Find(action => action.ActionType == (int)ActionType.ToUse)?.Requirements is
                [{ StatNumber: (int)CharacterStat.NPCFamily, Operator: (int)Operator.EqualTo, Value: > 0 }];

        /// <summary>
        /// A hostile area effect catches only what its source could attack (<see cref="CombatRules.CanAttack"/>: never
        /// the source, its team or raid, players it may not fight by PvP flags, gas or level range). Pets owned by the
        /// source or its team/raid, NPCs that cannot be attacked, and the NPCs an NPC source leaves alone
        /// (<see cref="IsSparedByNpcArea"/>) are spared too. Each candidate is judged against the source, not the
        /// area's centre, so a target-centred area never reaches the caster's allies around that target.
        /// </summary>
        internal static bool IsCaughtByHostileArea(Character source, Character candidate)
            => !ReferenceEquals(source, candidate)
                && candidate is not NpcCharacter { Attackable: false }
                && !IsFriendlyPet(source, candidate)
                && !IsSparedByNpcArea(source, candidate)
                && CombatRules.CanAttack(source, candidate);

        /// <summary>Pet affiliation follows its owner; a raid uses the existing team membership rules.</summary>
        internal static bool IsFriendlyPet(Character source, Character candidate)
        {
            if (candidate is not NpcCharacter { PetOwner: Character owner })
                return false;

            Character sourceOwner = source is NpcCharacter { PetOwner: Character casterOwner } ? casterOwner : source;
            if (ReferenceEquals(sourceOwner, owner))
                return true;

            return sourceOwner is Player sourcePlayer && owner is Player ownerPlayer
                && (sourcePlayer.Playfield ?? ownerPlayer.Playfield)?.GetService<TeamService>()
                    ?.AreTeammates(sourcePlayer, ownerPlayer) == true;
        }

        /// <summary>
        /// An NPC's hostile area nano leaves other NPCs alone unless it is fighting that NPC.
        /// Players' pets are fair game: they fight for their master. NPC-owned pets are spared.
        /// </summary>
        static bool IsSparedByNpcArea(Character source, Character candidate)
        {
            if (source.IsPlayer || candidate is not NpcCharacter npc)
                return false;
            if (IsPlayerPet(npc))
                return false;

            return source.FightingTarget != npc.Identity;
        }

        static bool IsPlayerPet(NpcCharacter npc)
        {
            int master = npc.Stats.GetOrZero(CharacterStat.PetMaster);
            if (master == 0)
                return false;

            PlayfieldManager? manager = npc.Playfield?.GetService<PlayfieldManager>();
            return manager != null && manager.FindPlayer(master, out _);
        }

        static CanFlags ReadCan(NanoSpell child)
        {
            if (!child.Stats.TryGetValue(CharacterStat.Can, out int value) || StatCollection.IsUnset(value))
                return 0;

            // Bit 31 (ApplyOnFightingTarget) is negative as a signed int. Keep the flag word.
            return (CanFlags)(uint)value;
        }
    }
}
