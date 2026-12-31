namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;

    /// <summary>
    /// Shared item definition shape (catalog entry or builder-baked effective def).
    /// Derived views (<see cref="Nanos.NanoSpell"/>) reinterpret the same stat map.
    /// </summary>
    public class ItemTemplate
    {
        public ItemTemplate()
        {
        }

        /// <summary>
        /// Reinterpretation copy for derived views. Collections are shared, not cloned:
        /// catalog templates are read-only after load.
        /// </summary>
        protected ItemTemplate(ItemTemplate other)
        {
            ArgumentNullException.ThrowIfNull(other);

            Id = other.Id;
            UsePolicy = other.UsePolicy;
            Name = other.Name;
            Quality = other.Quality;
            Flags = other.Flags;
            ItemType = other.ItemType;
            DynelType = other.DynelType;
            IsNanoProgram = other.IsNanoProgram;
            MultipleCount = other.MultipleCount;
            Stats = other.Stats;
            Attack = other.Attack;
            Defend = other.Defend;
            SpellList = other.SpellList;
            Actions = other.Actions;
            ActionSkills = other.ActionSkills;
            Relations = other.Relations;
            ShopInventory = other.ShopInventory;
            CanCancel = other.CanCancel;
            ExcludedNanoStackingLine = other.ExcludedNanoStackingLine;
            ReplacesNanoOnEntry = other.ReplacesNanoOnEntry;
            SpawnAura = other.SpawnAura;
            CheckAreaRecipient = other.CheckAreaRecipient;
            IsNcuExemptServiceNano = other.IsNcuExemptServiceNano;
        }

        public int Id { get; init; }


        internal bool ReplacesNanoOnEntry { get; set; }
        internal NpcSpawnAura? SpawnAura { get; set; }
        internal bool CheckAreaRecipient { get; set; }


        internal ItemUsePolicy UsePolicy { get; set; }

        public string Name { get; init; } = string.Empty;

        public int Quality { get; init; }

        public int Flags { get; init; }

        public int ItemType { get; init; }

        public int DynelType { get; init; }

        internal bool IsNanoProgram { get; init; }

        internal bool IsNcuExemptServiceNano { get; set; }

        public int MultipleCount { get; init; }

        public Dictionary<CharacterStat, int> Stats { get; init; } = new();

        public Dictionary<CharacterStat, int> Attack { get; init; } = new();

        public Dictionary<CharacterStat, int> Defend { get; init; } = new();

        public Dictionary<EventType, List<ItemSpell>> SpellList { get; init; } = new();

        internal IEnumerable<int> UploadedNanoIds()
        {
            foreach (List<ItemSpell> spells in SpellList.Values)
            {
                if (spells == null)
                    continue;
                foreach (ItemSpell spell in spells)
                {
                    if (spell.Is(FunctionType.UploadNano) && spell.TryReadInt(0, out int nanoId))
                        yield return nanoId;
                }
            }
        }

        public List<ItemAction> Actions { get; init; } = new();

        internal readonly record struct ActionSkill(int Key, int Value);
        internal IReadOnlyDictionary<int, ActionSkill[]>? ActionSkills { get; init; }

        internal static bool NeedsActionHolder(List<ItemSpell> init)
            => init.Exists(row => row.Is(FunctionType.AddSkill) && row.Requirements.Count != 0);

        // The client constructs an item-local vector. Do not edit the catalog,
        // substitute a character stat bonus or infer a new use requirement.
        internal IReadOnlyList<ActionSkill> GetActionSkills(int action, Character? holder = null)
        {
            var result = ActionSkills != null && ActionSkills.TryGetValue(action, out var initial)
                ? new List<ActionSkill>(initial) : new List<ActionSkill>();
            if (SpellList.TryGetValue(EventType.OnActivate, out var init) && NeedsActionHolder(init))
            {
                foreach (var row in init)
                {
                    if (!row.Is(FunctionType.AddSkill) || !row.TryReadInt(0, out int key) || key != action)
                        continue;
                    if (row.Requirements.Count != 0 && (holder == null || BindSpell(holder, holder, row, new SpellCriteria()) == null))
                        continue;
                    ApplyActionSkill(result, row);
                }
            }
            return result;
        }

        internal static void ApplyActionSkill(List<ActionSkill> pairs, ItemSpell row)
        {
            if (!row.Is(FunctionType.AddSkill) || !row.TryReadInt(0, out int action) || action is < 1 or > 199
                || !row.TryReadInt(1, out int stat) || !row.TryReadInt(2, out int value))
                return;
            var pair = new ActionSkill(stat, value);
            int index = pairs.FindIndex(p => p.Key == stat);
            if (index < 0)
                pairs.Add(pair);
            else
                pairs[index] = pair;
        }

        /// <summary>
        /// A shop's stock list as the client's item record carries it (items.dat ShopInventory): one line per item hash
        /// with its QL band and how many of it the shop stocks. Empty for anything that is not a shop.
        /// </summary>
        public IReadOnlyList<ShopInventoryEntry> ShopInventory { get; init; } = Array.Empty<ShopInventoryEntry>();

        public List<int> Relations { get; init; } = new();

        /// <summary>False when the owner may not dismiss the effect from NCU.</summary>
        public bool CanCancel { get; init; } = true;

        /// <summary>Optional authored line to omit from stacking. The underlying nano strain is unchanged.</summary>
        internal int ExcludedNanoStackingLine { get; set; }

        /// <summary>
        /// The count a freshly minted item starts with: MaxEnergy when set, otherwise MultipleCount, otherwise 1.
        /// Only a new mint takes it; a stored item keeps its own (possibly spent) count. A weapon's MaxEnergy is
        /// its clip size, not a count (see <see cref="IsClipWeapon"/>).
        /// </summary>
        public int MintStackCount
            => !IsClipWeapon && Stats.TryGetValue(CharacterStat.MaxEnergy, out int maxEnergy) && maxEnergy > 0 ? maxEnergy
                : Stats.TryGetValue(CharacterStat.MultipleCount, out int multipleCount) && multipleCount > 0 ? multipleCount
                : 1;

        /// <summary>
        /// A non-stackable weapon that fires ammo: its MaxEnergy is the clip size. Given that as its count the
        /// client sees a stack and will neither loot nor equip it. Ammo carries an AmmoType too, but ItemClass 0
        /// (every "Ammo:" box; weapons are 1), and its MaxEnergy is the rounds in the box (50000 in Box of Energy
        /// Weapon Ammo; retail's box read 49650 after a few clips).
        /// </summary>
        public bool IsClipWeapon
            => Stats.TryGetValue(CharacterStat.AmmoType, out int ammoType) && ammoType >= 1
                && Stats.TryGetValue(CharacterStat.ItemClass, out int itemClass) && itemClass > 0
                && !(Stats.TryGetValue(CharacterStat.Can, out int can) && ((CanFlags)(uint)can & CanFlags.Stackable) != 0);

        /// <summary>
        /// The client's weapon type bitmask (Gamecode.dll 0x1009c8e1, weapon object +0x1F0), which feeds the
        /// EquippedWeapons / EquippedRHWeapon criteria stats: 0x02 when the weapon takes no ammo (melee), then one
        /// pair of bits per Attack skill carrying at least half the weight (ranged skills at 50%, melee and gun
        /// skills above 50%), e.g. 2H Blunt 0x102, Pistol 0x404.
        /// </summary>
        public int GetWeaponTypeFlags()
        {
            int flags = Stats.TryGetValue(CharacterStat.AmmoType, out int ammoType) && ammoType >= 1 ? 0 : 0x02;
            foreach ((CharacterStat skill, int percent) in Attack)
            {
                flags |= (int)skill switch
                {
                    111 when percent >= 50 => 0x0C,     // Bow
                    114 when percent >= 50 => 0x14,     // MG / SMG
                    133 when percent >= 50 => 0x4004,
                    134 when percent >= 50 => 0x04,
                    110 when percent >= 50 => 0x10004,  // Heavy weapons
                    109 when percent >= 50 => 0x8004,   // Grenade
                    103 when percent > 50 => 0x22,      // 1H Edged
                    102 when percent > 50 => 0x42,      // 1H Blunt
                    105 when percent > 50 => 0x82,      // 2H Edged
                    107 when percent > 50 => 0x102,     // 2H Blunt
                    104 when percent > 50 => 0x4002,    // Melee energy
                    106 when percent > 50 => 0x202,     // Piercing
                    112 when percent > 50 => 0x404,     // Pistol
                    116 when percent > 50 => 0x804,     // Assault rifle
                    113 when percent > 50 => 0x1004,    // Rifle
                    115 when percent > 50 => 0x2004,    // Shotgun
                    _ => 0
                };
            }

            return flags;
        }

        /// <summary>
        /// Combat style from InitiativeType; handedness from MultiMelee/MultiRanged presence.
        /// </summary>
        public WeaponFlags GetWeaponFlags()
        {
            if (!Stats.TryGetValue(CharacterStat.InitiativeType, out int initiativeType)
                || initiativeType <= 0)
                return WeaponFlags.None;

            WeaponFlags flags;
            if (initiativeType == (int)CharacterStat.MeleeInit)
                flags = WeaponFlags.Melee;
            else if (initiativeType == (int)CharacterStat.RangedInit)
                flags = WeaponFlags.Ranged;
            else if (initiativeType == (int)CharacterStat.PhysicalInit)
                flags = WeaponFlags.Unarmed;
            else
                return WeaponFlags.None;

            if (HasMultiHandStat())
                flags |= WeaponFlags.OneHanded;
            else
                flags |= WeaponFlags.TwoHanded;

            return flags;
        }

        bool HasMultiHandStat()
            => HasPresentStat(CharacterStat.MultiMelee) || HasPresentStat(CharacterStat.MultiRanged);

        bool HasPresentStat(CharacterStat stat)
        {
            if (Attack.TryGetValue(stat, out int attackValue) && attackValue != 0)
                return true;
            return Stats.TryGetValue(stat, out int statValue) && statValue != 0;
        }

        /// <summary>
        /// True when <paramref name="actionType"/> is missing, or the action's requirement
        /// expression passes (legacy Events fold: leaf compares + And/Or/Not links).
        /// </summary>
        /// <param name="resolve">
        /// Optional character context for leaves a stat value cannot answer (HasPerk, IsPerkLocked,
        /// HasNotRunningNano): returns the leaf's result, or null to compare the stat as usual.
        /// </param>
        /// <param name="getTargetStat">
        /// The action's target, for checks an OnTarget marker aims at it (Fists of Stellar Harmony: the target must
        /// also be a Martial Artist). A missing selected target aborts evaluation.
        /// </param>
        public bool MeetsActionRequirements(Func<CharacterStat, int> getStat, ActionType actionType,
            Func<ItemRequirement, bool?>? resolve = null, Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null, Identity? activeSlot = null,
            RequirementSubject? fightingTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);
            return MeetsActionRequirements(new RequirementSubject(getStat, resolve), actionType,
                getTargetStat == null ? null : new RequirementSubject(getTargetStat, resolveTarget), activeSlot, fightingTarget);
        }

        internal bool MeetsActionRequirements(RequirementSubject actor, ActionType actionType,
            RequirementSubject? target, Identity? activeSlot, RequirementSubject? fightingTarget = null)
        {
            var action = Actions.Find(row => row.ActionType == (int)actionType);
            return action == null || EvaluateProgram(action.Requirements, new(actor, actor, target,
                Auxiliary: this, ActiveSlot: activeSlot, LiteralVisualProfession: IsNanoProgram && actionType == ActionType.ToUse,
                FightingTarget: fightingTarget)) == true;
        }

        // GenericCmd 5 calls the source's virtual +54. +81c30 and +88486 start
        // a fresh group-5 frame on each item, both with the same initial actor.
        internal bool MeetsItemPairRequirements(ItemTemplate destination, RequirementSubject actor)
            => MeetsActionRequirements(actor, ActionType.UseItemOnItem, null, null)
                && destination.MeetsActionRequirements(actor, ActionType.UseItemOnItem, null, null);

        // +8a3c0 uses the character as initial subject and this item as auxiliary.
        internal bool MeetsVicinityRequirements(Player actor, StaticDynel? owner = null)
        {
            var action = Actions.Find(row => row.ActionType == (int)ActionType.ToTriggerTargetInVicinity);
            if (action == null)
                return true;
            var subject = new RequirementSubject(stat => actor.Stats.Get(stat), actor.ResolveRequirement,
                stat => actor.Stats.Get(stat, StatDetail.Base));
            return EvaluateProgram(action.Requirements, new(subject, subject, subject,
                Auxiliary: this, PlacedOwner: owner)) == true;
        }

        // Child nano gates start on the recipient but retain the parent caster.
        internal bool MeetsRecipientRequirements(Character caster, Character recipient)
        {
            var action = Actions.Find(row => row.ActionType == (int)ActionType.ToUse);
            if (action == null)
                return true;
            var target = new RequirementSubject(stat => recipient.Stats.Get(stat),
                WithActionTarget(recipient.ResolveRequirement, caster, recipient));
            var origin = new RequirementSubject(stat => caster.Stats.Get(stat), caster.ResolveRequirement);
            return EvaluateProgram(action.Requirements, new(target, origin, target, origin,
                SecondarySubject(recipient, action.Requirements), LiteralVisualProfession: IsNanoProgram)) == true;
        }

        /// <summary>
        /// Checks of <paramref name="actionType"/> that fail, each with the value it read and whether it read the
        /// target (an OnTarget leaf). Empty when the action passes or is missing; also empty when the expression fails
        /// without any single failing check.
        /// </summary>
        public IReadOnlyList<UnmetRequirement> UnmetActionRequirements(Func<CharacterStat, int> getStat, ActionType actionType,
            Func<ItemRequirement, bool?>? resolve = null, Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null, RequirementSubject? fightingTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);

            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            if (action == null)
                return [];

            var actor = new RequirementSubject(getStat, resolve);
            var context = new RequirementContext(actor, actor,
                getTargetStat == null ? null : new RequirementSubject(getTargetStat, resolveTarget), Auxiliary: this,
                LiteralVisualProfession: IsNanoProgram && actionType == ActionType.ToUse, FightingTarget: fightingTarget);
            var unmet = new List<UnmetRequirement>();
            return EvaluateProgram(action.Requirements, context, failures: unmet) == true ? [] : unmet;
        }

        /// <summary>Evaluate native postfix criteria using only the supplied actor and target.</summary>
        public static bool MeetsRequirements(
            IReadOnlyList<ItemRequirement> requirements,
            Func<CharacterStat, int> getStat,
            Func<ItemRequirement, bool?>? resolve = null,
            Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);
            var actor = new RequirementSubject(getStat, resolve);
            return MeetsRequirements(requirements, actor, user: null,
                target: getTargetStat == null ? null : new RequirementSubject(getTargetStat, resolveTarget));
        }

        /// <summary>Selectors always resolve from the initial binding, never from the last selection.</summary>
        public static bool MeetsRequirements(
            IReadOnlyList<ItemRequirement> requirements,
            RequirementSubject self,
            RequirementSubject? user,
            RequirementSubject? target,
            RequirementSubject? caster = null,
            RequirementSubject? secondaryItem = null)
            => EvaluateProgram(requirements, new(self, user, target, caster, secondaryItem)) == true;

        /// <summary>Checks the target side of an outside service's authored use expression.</summary>
        internal bool MeetsTargetActionRequirements(ActionType actionType, RequirementSubject source, RequirementSubject target)
        {
            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            return action == null || EvaluateProgram(action.Requirements, new(source, source, target,
                LiteralVisualProfession: IsNanoProgram && actionType == ActionType.ToUse), targetOnly: true) == true;
        }

        internal bool MeetsTravelActionRequirements(ActionType actionType, RequirementSubject subject,
            Predicate<ItemRequirement> omitRequirement)
        {
            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            return action == null || EvaluateProgram(action.Requirements, new(subject, subject, null, Auxiliary: this),
                omitRequirement: omitRequirement) == true;
        }

        // Gamecode +21ff -> +1fba resolves 1/2/3/4 from the initial subject. Role 14
        // returns no object in the ordinary resolver. Perk use supplies its live fighting opponent
        // explicitly for chained actions such as Find the Flaw. Effect dispatch has a different target table.
        internal readonly record struct RequirementContext(RequirementSubject Initial,
            RequirementSubject? User, RequirementSubject? Target, RequirementSubject? Caster = null,
            RequirementSubject? SecondaryItem = null, ItemTemplate? Auxiliary = null,
            Identity? ActiveSlot = null, StaticDynel? PlacedOwner = null,
            bool LiteralVisualProfession = false, RequirementSubject? FightingTarget = null)
        {
            internal RequirementSubject? Select(Operator selector) => selector switch
            {
                Operator.OnSelf => Initial,
                Operator.OnUser => User,
                Operator.OnTarget => Target,
                Operator.OnSecondaryItem => SecondaryItem,
                Operator.OnCaster => Caster,
                Operator.OnFightingTarget => FightingTarget,
                _ => null
            };
        }

        // Gamecode +65d8. null as a program result is an abort. On the operand stack
        // null only represents a deliberately omitted leaf in a projected expression.
        internal static bool? EvaluateProgram(IReadOnlyList<ItemRequirement> requirements, RequirementContext context,
            bool targetOnly = false, List<UnmetRequirement>? failures = null, bool bindingsOnly = false,
            Predicate<ItemRequirement>? omitRequirement = null)
        {
            ArgumentNullException.ThrowIfNull(requirements);
            ArgumentNullException.ThrowIfNull(context.Initial.GetStat);
            if (requirements.Count == 0)
                return true;

            // The authored child-link representation combines leaves in order. It
            // must never be used as recovery after a malformed native expression.
            bool childLinks = false;
            foreach (var row in requirements)
                if (row.ChildOperator != 0 && !IsRequirementLinkOperator(row) && !IsSubjectSelector(row))
                {
                    if ((Operator)row.ChildOperator is not (Operator.And or Operator.Or))
                        return null;
                    childLinks = true;
                }

            var values = new Stack<bool?>();
            RequirementSubject selected = context.Initial;
            bool onTarget = false;
            foreach (var row in requirements)
            {
                Operator op = (Operator)row.Operator;
                if (IsSubjectSelector(row))
                {
                    onTarget = op is Operator.OnTarget or Operator.OnFightingTarget;
                    if (context.Select(op) is not { GetStat: not null } subject)
                        return null;
                    selected = subject;
                    continue;
                }

                if (IsRequirementLinkOperator(row))
                {
                    if (!values.TryPop(out bool? right))
                        return null;
                    if (op == Operator.Not)
                        values.Push(!right);
                    else if (!values.TryPop(out bool? left))
                        return null;
                    else
                        values.Push(Combine(left, right, op));
                    continue;
                }

                bool eventValue = IsEventCriterion(row);
                bool? value = null;
                if ((!targetOnly || (onTarget && !eventValue)) && omitRequirement?.Invoke(row) != true)
                {
                    var reader = eventValue ? context.Initial : selected;
                    value = ReadProgramLeaf(row, reader, context, bindingsOnly);
                    if (value == null)
                        return null;
                    if (!value.Value && failures != null)
                        failures.Add(new UnmetRequirement(row, reader.GetStat((CharacterStat)row.StatNumber), onTarget && !eventValue));
                }
                // Outside services waive caster skill thresholds. An unknown
                // predicate is not a threshold and must still abort before payment.
                else if (targetOnly && !IsScalar(row) && ReadProgramLeaf(row, selected, context, true) == null)
                    return null;

                if (childLinks)
                {
                    if (values.TryPop(out bool? previous))
                        value = Combine(previous, value, (Operator)row.ChildOperator);
                    selected = context.Initial;
                    onTarget = false;
                }
                values.Push(value);
            }

            // +9147 combines all residual operands. No early Boolean shortcut
            // may hide a later unsupported instruction or failed selection.
            return !values.Contains(false);

            static bool? Combine(bool? left, bool? right, Operator link)
                => left == null || right == null ? left ?? right
                    : link == Operator.Or ? left.Value || right.Value : left.Value && right.Value;
        }

        /// <summary>
        /// Event criteria (Rnd, LastRnd, SecondaryItemTemplate) come from the event, not a character, so they
        /// always read the default subject even inside a selector's group.
        /// </summary>
        static bool IsEventCriterion(ItemRequirement requirement)
            => IsStatComparison(requirement)
                && (CharacterStat)requirement.StatNumber is CharacterStat.Rnd or CharacterStat.LastRnd
                    or CharacterStat.SecondaryItemTemplate;

        internal static bool IsStatComparison(ItemRequirement requirement)
            => (Operator)requirement.Operator is Operator.EqualTo or Operator.Unequal or Operator.GreaterThan
                or Operator.LessThan or Operator.BitAnd or Operator.NotBitAnd;

        static bool? ReadProgramLeaf(ItemRequirement row, RequirementSubject reader,
            RequirementContext context, bool bindingsOnly)
        {
            Operator op = (Operator)row.Operator;
            if (bindingsOnly && IsScalar(row))
                return true;

            // Unlike selectors, operand B here resolves a role for this leaf
            // only. In the installed corpus these predicates start on the
            // initial character, except 138 which compares the user to role 3.
            if (op is Operator.IsNpc or Operator.IsFlying or RequirementPredicates.NpcFamilyOrFlag
                or RequirementPredicates.NoEquipment or Operator.MustBeAbleToTeleport or RequirementPredicates.SameTeam)
            {
                RequirementSubject? role = row.Value switch
                {
                    1 => reader,
                    2 => context.User,
                    3 => context.Target,
                    _ => null
                };
                if (role is not { GetStat: not null } selected)
                    return null;
                if (op == RequirementPredicates.SameTeam)
                {
                    int ours = (reader.StoredStat ?? reader.GetStat)(CharacterStat.Team);
                    int theirs = (selected.StoredStat ?? selected.GetStat)(CharacterStat.Team);
                    if (StatCollection.IsUnset(ours) || StatCollection.IsUnset(theirs))
                        return null;
                    return theirs != 0 && ours == theirs;
                }
                return selected.Resolve?.Invoke(row);
            }

            if (op == Operator.UseLocation)
                return RequirementPredicates.Location(context.ActiveSlot, row.Value);
            if (op == RequirementPredicates.DifferentSide)
            {
                if (context.Auxiliary == null)
                    return null;
                int side = context.PlacedOwner != null
                    ? context.PlacedOwner.Stats.Get(CharacterStat.Side, StatDetail.Base)
                    : context.Auxiliary.Stats.GetValueOrDefault(CharacterStat.Side, (int)CharacterStat.Unset);
                if (StatCollection.IsUnset(side))
                    return false;
                int actorSide = (reader.StoredStat ?? reader.GetStat)(CharacterStat.Side);
                return StatCollection.IsUnset(actorSide) ? null : actorSide != side;
            }
            if (op == RequirementPredicates.LandControlDistrict && context.Auxiliary == null)
                return null;
            // +4fe7d (nano group 3) and +a6011 (effect criteria) pass both
            // rewrite and filter off. A disguise is the current visual profession.
            // Any real-profession alternative must occur in the program itself.
            if (context.LiteralVisualProfession && row.StatNumber == (int)CharacterStat.VisualProfession
                && op is Operator.EqualTo or Operator.Unequal or Operator.LessThan or Operator.GreaterThan)
            {
                int visual = reader.GetStat(CharacterStat.VisualProfession);
                return StatCollection.IsUnset(visual) ? null : EvaluateRequirement(visual, row);
            }
            return ReadLeaf(row, reader.GetStat, reader.Resolve);
        }

        static bool IsScalar(ItemRequirement row)
            => IsStatComparison(row) || (Operator)row.Operator is Operator.TestNumPets or Operator.True or Operator.False;

        /// <summary>Subject selectors do not push an operand, even when they occur at the end.</summary>
        public static bool IsSubjectSelector(ItemRequirement requirement)
        {
            ArgumentNullException.ThrowIfNull(requirement);
            return (Operator)requirement.Operator is Operator.OnTarget or Operator.OnFightingTarget or Operator.OnSelf
                or Operator.OnUser or Operator.OnCaster or Operator.OnSecondaryItem;
        }

        // This path runs before an invocation that could spend a charge or nano.
        // Check dispatch and actor availability without rolling Rnd or judging
        // ordinary false conditions. Conditional siblings still execute in order.
        internal bool CanBindUseRequirements(Character target, Character? source, EventType eventType = EventType.OnUse,
            Identity? activeSlot = null)
        {
            if (!SpellList.TryGetValue(eventType, out var rows))
                return true;
            // Apartment creation has to settle the entitlement and the accompanying grants together.
            // Until the ownership route exists, refuse the item-on-door program before it pays out.
            if (eventType == EventType.OnUseItemOn && rows.Exists(row => row.Is(FunctionType.CreateApartment)))
                return false;
            if (eventType == EventType.OnUse && !Nanos.Buff.CanBindScaled(this, target))
                return false;

            // No owner exists for an instantaneous item registration. A lone
            // unresolved alternate cast or direct synchronous self-loop cannot pay out.
            if (eventType == EventType.OnUse && rows.Count == 1)
            {
                var only = rows[0];
                if (only.Is(FunctionType.CastNano2)
                    || ((only.Is(FunctionType.AddDefProc) || only.Is(FunctionType.AddOffProc))
                        && this is not Nanos.NanoSpell { IsBuff: true })
                    || (this is Nanos.NanoSpell && only.Is(FunctionType.CastNano)
                        && only.TickInterval == 0 && only.TryReadInt(0, out int self) && self == Id))
                    return false;
            }

            bool hasRecipient = rows.Count == 0;
            foreach (var row in rows)
            {
                if (row.Is(FunctionType.AddSkill) || (row.Is(FunctionType.AddAction) && this is not Nanos.NanoSpell { IsBuff: true }))
                    continue;
                if (ResolveApplyOn(target, source, row) is not { } initial)
                    continue;
                hasRecipient = true;
                if (row.Requirements.Count == 0)
                {
                    // Check mandatory references before item consumption, skill locks or nano payment.
                    // Conditional and "if possible" programs keep their own per-row admission.
                    if (Nanos.NanoCastFunctions.RequiresChild(row)
                        && (source ?? target).Playfield?.GetService<IItemTemplateCatalog>() is { } catalog
                        && (!row.TryReadInt(0, out int id) || !catalog.TryGet(id, out var child)
                            || (!child.IsNanoProgram && child is not Nanos.NanoSpell)))
                        return false;
                    continue;
                }
                var context = EffectContext(initial, source, target, null, row.Requirements) with
                {
                    ActiveSlot = activeSlot
                };
                if (EvaluateProgram(row.Requirements, context, bindingsOnly: true) == null)
                    return false;
            }
            return hasRecipient;
        }

        internal static RequirementSubject? SecondarySubject(Dynel initial, IReadOnlyList<ItemRequirement> rows)
        {
            if (initial is not Character actor)
                return null;
            foreach (var row in rows)
            {
                if ((Operator)row.Operator != Operator.OnSecondaryItem)
                    continue;
                // Gamecode +1fba role 4. A template number or the object a
                // player clicked is insufficient. Both identity words must resolve.
                int type = actor.Stats.GetOrZero(CharacterStat.SecondaryItemType);
                int instance = actor.Stats.GetOrZero(CharacterStat.SecondaryItemInstance);
                if (type == 0 || instance == 0 || actor.Playfield is not { } field
                    || field.GetService<Playfield.DynelRegistry>() is not { } registry
                    || !registry.TryGet(actor.Identity, out var current) || !ReferenceEquals(current, actor))
                    return null;
                var identity = new Identity { Type = (IdentityType)type, Instance = instance };
                if (!registry.TryGet(identity, out var item) || item is not (StaticDynel or Door or LootableDynel)
                    || !ReferenceEquals(item.Playfield, field) || item.Identity != identity)
                    return null;
                return new RequirementSubject(stat => item.Stats.GetOrZero(stat));
            }
            return null;
        }

        internal static RequirementContext EffectContext(Character initial, Character? source, Character target,
            SpellCriteria? criteria, IReadOnlyList<ItemRequirement> rows)
        {
            Func<ItemRequirement, bool?> Resolver(Character actor) => criteria?.CheckActiveQuest == true
                ? requirement => RequirementPredicates.ResolveActiveQuest(actor, requirement)
                : actor.ResolveRequirement;
            RequirementSubject Actor(Character actor) => new(stat => actor.Stats.Get(stat), Resolver(actor),
                stat => actor.Stats.Get(stat, StatDetail.Base));
            RequirementSubject? origin = source == null ? null : Actor(source);
            var self = criteria == null ? Actor(initial) : new RequirementSubject(
                stat => criteria.Resolve(stat, id => initial.Stats.Get(id)), Resolver(initial),
                stat => initial.Stats.Get(stat, StatDetail.Base));
            return new(self, origin, Actor(target), origin, SecondarySubject(initial, rows),
                ActiveSlot: criteria?.Subject == null ? null : criteria.SubjectSlot, LiteralVisualProfession: true);
        }

        /// <summary>
        /// And/Or/Not rows are expression-tree link operators, not stat checks.
        /// Authored criteria sometimes leave a compared stat on the link (item 222955's
        /// OnUseItemOn Or nodes carry stat 273); the operator is what makes it a link.
        /// </summary>
        public static bool IsRequirementLinkOperator(ItemRequirement requirement)
        {
            ArgumentNullException.ThrowIfNull(requirement);

            return (Operator)requirement.Operator is Operator.And or Operator.Or or Operator.Not;
        }

        /// <summary>
        /// Runs every <see cref="EventType.OnUse"/> function on this template.
        /// An empty OnUse list is a successful no-op; only present but unhandled functions fail.
        /// </summary>
        /// <param name="skipPassiveModifiers">
        /// When true, Modify, ScalingModify, MonsterShape, SetFlag and HeadMesh are skipped because
        /// rebase already supplies the stats and appearance from active buffs.
        /// </param>
        /// <param name="source">
        /// Optional source for damage attribution. Caster criteria require an explicit source.
        /// </param>
        public bool ExecuteOnUseSpells(
            Character target,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            bool skipPassiveModifiers = false,
            Character? source = null,
            SpellCriteria? criteria = null,
            IReadOnlySet<ItemSpell>? committedProgression = null,
            DateTime? effectUtc = null)
            => ExecuteSpells(
                EventType.OnUse,
                target,
                inventoryRepository,
                items,
                criteria,
                skipPassiveModifiers,
                source,
                committedProgression,
                effectUtc);

        /// <summary>
        /// Runs every function on <paramref name="eventType"/>. An empty OnUse list is a successful
        /// no-op; any other empty list does nothing. Criteria see <paramref name="criteria"/>
        /// (random roll, item used on the target) and otherwise the character's stats.
        /// </summary>
        public bool ExecuteSpells(
            EventType eventType,
            Character target,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            SpellCriteria? criteria = null,
            bool skipPassiveModifiers = false,
            Character? source = null,
            IReadOnlySet<ItemSpell>? committedProgression = null,
            DateTime? effectUtc = null)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(inventoryRepository);
            ArgumentNullException.ThrowIfNull(items);

            if (!SpellList.TryGetValue(eventType, out List<ItemSpell>? spells) || spells.Count == 0)
                return eventType == EventType.OnUse;

            // Held field modifiers require a live, registered source. A caller
            // naming a list must never write an unowned bonus onto an invoker.
            if (eventType is EventType.PersonalModifier or EventType.OnFriendlyInVicinity or EventType.OnEnemyInVicinity)
                return false;

            if (eventType is EventType.OnUse or EventType.OnUseItemOn
                && TryFindActiveSkillLock(eventType, target, source, DateTime.UtcNow, out int lockedStat, out TimeSpan remaining))
            {
                (source ?? target).SendSkillLocked(lockedStat, remaining);
                return false;
            }

            if ((eventType is EventType.OnUse or EventType.OnUseItemOn) && !CanBindUseRequirements(target, source, eventType,
                criteria?.Subject == null ? null : criteria.SubjectSlot))
                return false;

            // The deferred path owns the complete scaled list. A standalone
            // invocation cannot run just the successful siblings without an undo owner.
            if (!skipPassiveModifiers && spells.Exists(row => row.Is(FunctionType.ModifyCurrentPercentage)))
                return false;

            criteria ??= new SpellCriteria();
            if (eventType == EventType.OnUse && UsePolicy == ItemUsePolicy.InventoryBundle)
                return TryExchangeInventoryBundle(spells, target, source, criteria);
            if (eventType == EventType.OnUse && ReferenceEquals(criteria.Subject?.Definition, this)
                && TryExecuteInventoryExchange(spells, target, source, criteria) is { } exchanged)
                return exchanged;

            // A spent pet shell must actually summon its pet or start the timed build.
            // The auxiliary Set row or a returned shell cannot make a rejected summon succeed.
            ItemSpell? required = null;
            if (eventType == EventType.OnUse && criteria.Subject is { } shell
                && ReferenceEquals(shell.Definition, this) && source is Player owner
                && shell.Can(CanFlags.Consume)
                && Actions.Exists(a => a.ActionType == (int)ActionType.ToUse
                    && a.Requirements.Exists(row => row.Operator == (int)Operator.TestNumPets)))
            {
                required = spells.Find(row => row.Is(FunctionType.SummonPet) || row.Is(FunctionType.CastNano));
                if (required != null && !shell.CanBeginUse(owner, target, criteria.SubjectSlot))
                    return false;
            }
            // A fixed item-on-target conversion spends the supplied item, not the stationary template.
            // Never fall through to separate consumption and delivery if the exchange is refused.
            if (eventType == EventType.OnUseItemOn && spells is [var grant, var spend]
                && grant.Is(FunctionType.SpawnItem) && spend.Is(FunctionType.DestroyItem)
                && grant.Requirements is [{ StatNumber: (int)CharacterStat.SecondaryItemTemplate, Operator: (int)Operator.EqualTo }]
                && grant.TryReadInt(3, out int lifetime) && lifetime is -1 or 0)
                return criteria.Subject is { } input && criteria.SecondaryItemTemplate == input.LowId
                    && TryExecuteInventoryExchange(spells, target, source, criteria, lifetime) == true;

            bool executed = false;
            // An item used on a target is used up before anything it pays out: a reward or teleport that ran first could
            // otherwise land while the DestroyItem after it found the item gone or moved, keeping both. The caller has
            // checked the item earlier. Rejection at the inventory boundary must still stop the payout.
            bool consumeFirst = eventType == EventType.OnUseItemOn && criteria.Subject != null;
            if (consumeFirst)
            {
                foreach (ItemSpell spell in spells)
                {
                    if (!spell.Is(FunctionType.DestroyItem)
                        || BindSpell(target, source, spell, criteria) is not { } recipient)
                        continue;
                    if (!ApplySpell(recipient, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria))
                        return false;
                    executed = true;
                }
            }

            foreach (ItemSpell spell in spells)
            {
                if (committedProgression?.Contains(spell) == true)
                    continue;
                if (consumeFirst && spell.Is(FunctionType.DestroyItem))
                    continue;
                if (skipPassiveModifiers && eventType == EventType.OnUse && Nanos.Buff.HasImmediateSibling(spell, spells))
                    continue;
                // Finite item pulses have no NCU owner. Bind once, including the fighting
                // link, and retain only the remaining attempts of an admitted first hit.
                if (eventType == EventType.OnUse && this is not Nanos.NanoSpell && source != null
                    && spell.TickCount > 1 && unchecked((int)spell.TickInterval) > 0
                    && spell.Requirements.Count == 0 && spell.Is(FunctionType.Hit) && Nanos.Buff.IsVitalHit(spell))
                {
                    if (BindSpell(target, source, spell, criteria) is { } holder
                        && ApplySpell(holder, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria,
                            effectUtc: effectUtc))
                    {
                        holder.ScheduleItemHits(this, spell, source, effectUtc ?? DateTime.UtcNow);
                        executed = true;
                    }
                    continue;
                }
                bool applied = ExecuteSpell(target, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria,
                    weaponHit: eventType == EventType.OnHit, effectUtc: effectUtc);
                if (!applied && (ReferenceEquals(required, spell)
                    || UsePolicy == ItemUsePolicy.TemporaryToy && spell.Is(FunctionType.SpawnMonster2)))
                    return false;
                executed |= applied;
            }

            return executed;
        }

        // Resolve the applicable native branches before consuming the package. A rejected operand,
        // occupied slot or stale source must not leave half a set or run the trailing DestroyItem.
        bool TryExchangeInventoryBundle(List<ItemSpell> spells, Character target, Character? source, SpellCriteria criteria)
        {
            if (source is not Player player || !ReferenceEquals(target, player) || player.Playfield is not { } field
                || criteria.Subject is not { } item || !ReferenceEquals(item.Definition, this)
                || criteria.SubjectSlot is not { Type: IdentityType.Inventory or IdentityType.Backpack } slot)
                return false;

            var rewards = new List<Item>();
            var minter = field.GetRequiredService<HashItemMinter>();
            int count = item.Can(CanFlags.Consume) ? spells.Count : spells.Count - 1;
            for (int index = 0; index < count; index++)
            {
                var grant = spells[index];
                bool? matches = EvaluateProgram(grant.Requirements, EffectContext(player, player, player, criteria, grant.Requirements));
                if (matches == false)
                    continue;
                if (matches == null || !grant.TryReadInt(3, out int lifetime)
                    || !ItemUseFunctions.TryReadInventoryExchangeReward(grant, out string hash, out int quality, lifetime))
                    return false;
                int before = rewards.Count;
                if (minter.GetEquipmentLootMembers(hash) is { } pool)
                {
                    // The grant supplies the pool center. Preserve family quality and weight
                    // rules and reject the whole exchange when no family is eligible.
                    if (!minter.TryRollEquipmentLoot(pool, quality, quality, Random.Shared,
                            out int low, out int high, out int rolled))
                        return false;
                    rewards.Add(minter.CreateWithNewInstance(low, high, rolled, ItemSource.Other));
                }
                else
                    minter.MintHighestUpToSpawns(hash, quality, ItemSource.Other, rewards);
                if (rewards.Count != before + 1)
                    return false;
            }
            var actions = field.GetRequiredService<InventoryActionService>();
            return count == 1
                ? rewards.Count == 1 && actions.TryExchangeUsedItem(player, slot, item, rewards[0])
                : actions.TryExchangeBundle(player, slot, item, rewards);
        }

        // A reward with the same gate on SpawnItem and DestroyItem is one inventory exchange
        // when it resolves to one fixed template. Keep other event programs on their existing dispatch path.
        static bool? TryExecuteInventoryExchange(List<ItemSpell> spells, Character target, Character? source,
            SpellCriteria criteria, int expectedLifetime = 0)
        {
            if (source is not Player player || !ReferenceEquals(target, player) || criteria.Subject is not { } item
                || criteria.SubjectSlot is not { Type: IdentityType.Inventory or IdentityType.Backpack } slot
                || item.Can(CanFlags.Consume) || spells.Count != 2)
                return null;

            ItemSpell reward = spells[0];
            ItemSpell consume = spells[1];
            if (!reward.Is(FunctionType.SpawnItem) || !consume.Is(FunctionType.DestroyItem)
                || reward.Target != (int)ItemTarget.Wearer || consume.Target != reward.Target
                || reward.TickCount != 1 || consume.TickCount != 1 || reward.TickInterval != 0 || consume.TickInterval != 0
                || consume.ArgumentCount != 0 || !SameExchangeRequirements(reward, consume)
                || !ItemUseFunctions.TryReadInventoryExchangeReward(reward, out string hash, out int quality, expectedLifetime))
                return null;

            var playfield = player.Playfield;
            if (playfield == null || playfield.GetService<IGameData>() is not { } data)
                return false;
            if (data.IsSpawnAllItemHash(hash))
                return null;

            var leaves = new List<HashInstance>();
            data.CollectHashLeafInstances(hash, leaves);
            if (leaves.Count == 0)
                return false;
            if (leaves.Count != 1 || leaves[0].TemplateIds.Length != 1)
                return null;
            if (EvaluateProgram(reward.Requirements, EffectContext(player, player, target, criteria, reward.Requirements)) != true)
                return false;

            var results = new List<Item>(1);
            playfield.GetRequiredService<HashItemMinter>().MintHighestUpToSpawns(hash, quality, ItemSource.Other, results);
            return results.Count == 1 && playfield.GetRequiredService<InventoryActionService>()
                .TryExchangeUsedItem(player, slot, item, results[0]);
        }

        static bool SameExchangeRequirements(ItemSpell reward, ItemSpell consume)
        {
            if (reward.Requirements.Count == 0 || reward.Requirements.Count != consume.Requirements.Count)
                return false;
            for (int index = 0; index < reward.Requirements.Count; index++)
            {
                var first = reward.Requirements[index];
                var second = consume.Requirements[index];
                if (first.StatNumber is (int)CharacterStat.Rnd or (int)CharacterStat.LastRnd
                    || first.Operator != second.Operator || first.ChildOperator != second.ChildOperator
                    || first.Target != second.Target || first.StatNumber != second.StatNumber || first.Value != second.Value)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// A LockSkill in <paramref name="eventType"/> whose stat is still locked on the character it
        /// would lock. Such a use is refused outright: none of its functions run.
        /// </summary>
        public bool TryFindActiveSkillLock(
            EventType eventType,
            Character target,
            Character? source,
            DateTime nowUtc,
            out int statId,
            out TimeSpan remaining)
        {
            ArgumentNullException.ThrowIfNull(target);

            statId = 0;
            remaining = TimeSpan.Zero;
            if (!SpellList.TryGetValue(eventType, out List<ItemSpell>? spells))
                return false;

            foreach (ItemSpell spell in spells)
            {
                if (!spell.Is(FunctionType.LockSkill) || !ItemUseFunctions.TryReadSkillLock(spell, out int stat, out _))
                    continue;

                if (ResolveApplyOn(target, source, spell) is not { } recipient)
                    continue;
                TimeSpan left = recipient.SkillLocks.Remaining(stat, nowUtc);
                if (left <= TimeSpan.Zero)
                    continue;
                // A conditional lock which cannot run does not block its siblings.
                // Never roll or consume a preceding random result during preflight.
                if (spell.Requirements.Count != 0
                    && !spell.Requirements.Exists(r => r.StatNumber is (int)CharacterStat.Rnd or (int)CharacterStat.LastRnd)
                    && EvaluateProgram(spell.Requirements, EffectContext(recipient, source, target, null, spell.Requirements)) == false)
                    continue;

                statId = stat;
                remaining = left;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Runs OnTerminate functions when a timed nano leaves NCU. <paramref name="source"/> is its caster while it is
        /// still there: as on landing and on each tick, User functions act on the caster and a Hit is the caster's.
        /// </summary>
        public bool ExecuteTerminateSpells(
            Character target,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            Character? source = null)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(inventoryRepository);
            ArgumentNullException.ThrowIfNull(items);

            return ExecuteSpells(
                EventType.OnTerminate,
                target,
                inventoryRepository,
                items,
                source: source);
        }

        /// <summary>True when User / Wearer / Self functions act on the character running this template, not its source.</summary>
        protected virtual bool UserIsRecipient => false;

        internal Character? ResolveApplyOn(Character target, Character? source, ItemSpell spell)
        {
            // A timed nano transfer stays with its attached owner and original caster across combat changes.
            bool transferredNano = this is Nanos.NanoSpell && !UserIsRecipient && spell.TickCount > 1
                && spell.TickInterval > 0 && spell.Is(FunctionType.Hit)
                && spell.TryReadInt(0, out int hitStat) && hitStat == (int)CharacterStat.CurrentNano
                && (this is Nanos.Buff buff ? buff.Source != target.Identity
                    : source != null && !ReferenceEquals(source, target));
            if (transferredNano && spell.Target == (int)ItemTarget.Fightingtarget)
                return target;

            switch ((ItemTarget)spell.Target)
            {
                case ItemTarget.User:
                case ItemTarget.Wearer:
                case ItemTarget.Self:
                    if (UserIsRecipient)
                        return target;
                    if (transferredNano)
                        return source != null && !source.IsDead && ReferenceEquals(source.Playfield, target.Playfield)
                            ? source : null;
                    // A detached buff still has a wearer, but cannot supply a different caster.
                    if (source == null && this is Nanos.Buff { } attached && attached.Source != target.Identity)
                        return null;
                    return source ?? target;
                case ItemTarget.Fightingtarget:
                    if (source?.Playfield is not { } field || !ReferenceEquals(field, target.Playfield)
                        || source.FightingTarget.Instance == 0
                        || field.GetService<Playfield.DynelRegistry>() is not { } registry
                        || !registry.TryGet(source.FightingTarget, out var found) || found is not Character fighting
                        || fighting.IsDead || !ReferenceEquals(fighting.Playfield, field))
                        return null;
                    return fighting;
                case ItemTarget.Selectedtarget:
                    // The native saved selection and the ordinary look-at target have separate lifetimes.
                    return null;
                default:
                    return target;
            }
        }

        /// <summary>Executes one retained static action after its owner-specific scheduling and requirement gate.</summary>
        internal bool ExecuteStaticSpell(ItemSpell row, Player player, SpellCriteria criteria,
            bool requirementsAlreadyChecked = false, Predicate<ItemRequirement>? omitRequirement = null)
        {
            var playfield = player.Playfield!;
            if (criteria.TriggerContext is { } context)
            {
                return requirementsAlreadyChecked && context.ExecutionTarget is Character recipient
                    && ApplySpell(recipient, context.Source as Character, row,
                        playfield.GetRequiredService<IInventoryRepository>(),
                        playfield.GetRequiredService<IItemBuilder>(), false, criteria);
            }
            return ExecuteSpell(player, player, row, playfield.GetRequiredService<IInventoryRepository>(),
                playfield.GetRequiredService<IItemBuilder>(), false, criteria, omitRequirement: omitRequirement);
        }

        // A lifecycle owner has committed the event. Publish its one-shot
        // messages only, without replaying application or scheduled siblings.
        internal void SendEventText(Player owner, EventType trigger)
        {
            if (SpellList.TryGetValue(trigger, out var rows))
                foreach (var row in rows)
                    if (row.Is(FunctionType.SystemText))
                        SendEventText(owner, row);
        }

        internal void SendEventText(Player owner, ItemSpell row)
        {
            if (row.Is(FunctionType.SystemText) && row.TickCount == 1 && row.TickInterval == 0
                && BindSpell(owner, owner, row, new SpellCriteria()) is Player recipient)
                ItemUseFunctions.SystemText(recipient, row);
        }

        // A one-shot wear or cancellation assignment belongs to the holder.
        // Never fold it into the rebuildable bonus list or replay its siblings.
        internal bool ApplyHolderSet(Character owner, ItemSpell row)
            => row.Is(FunctionType.Set)
                && BindSpell(owner, owner, row, new SpellCriteria()) == owner
                && ItemUseFunctions.Set(owner, row);

        internal Character? BindSpell(Character target, Character? source, ItemSpell spell, SpellCriteria criteria,
            Predicate<ItemRequirement>? omitRequirement = null)
        {
            Character? recipient = ResolveApplyOn(target, source, spell);
            if (recipient != null && (spell.Requirements.Count == 0 || EvaluateProgram(spell.Requirements,
                    EffectContext(recipient, source, target, criteria, spell.Requirements), omitRequirement: omitRequirement) == true))
                return recipient;
            return null;
        }

        bool ExecuteSpell(
            Character target,
            Character? source,
            ItemSpell spell,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            bool skipPassiveModifiers,
            SpellCriteria criteria,
            bool isTick = false,
            bool weaponHit = false,
            Predicate<ItemRequirement>? omitRequirement = null,
            DateTime? effectUtc = null)
            => !(source == null && this is Nanos.Buff buff && buff.Source != target.Identity
                    && (Nanos.Buff.IsLaunch(spell) || Nanos.Buff.NeedsDamageSource(spell)))
                && !spell.Is(FunctionType.AddSkill) && !spell.Is(FunctionType.AddAction)
                && BindSpell(target, source, spell, criteria, omitRequirement) is { } recipient
                && ApplySpell(recipient, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria,
                    isTick, weaponHit, effectUtc);

        bool ApplySpell(Character target, Character? source, ItemSpell spell, IInventoryRepository inventoryRepository,
            IItemBuilder items, bool skipPassiveModifiers, SpellCriteria criteria, bool isTick = false,
            bool weaponHit = false, DateTime? effectUtc = null)
        {
            if (IsStatBuffEffect(spell))
            {
                if (skipPassiveModifiers)
                    return true;

                StatModifierSpells.ApplyEvaluated(spell, target.Stats);
                return true;
            }

            if (skipPassiveModifiers && IsDeferredBuffEffect(spell))
                return true;

            return ItemUseFunctions.TryExecute(Id, target, source, spell, inventoryRepository, items, criteria,
                isTick: isTick,
                templateDamageType: Stats.TryGetValue(CharacterStat.DamageType, out int damageType) ? damageType : 0,
                sourceTemplate: this,
                weaponHit: weaponHit,
                effectUtc: effectUtc);
        }

        static bool IsStatBuffEffect(ItemSpell spell)
            => spell.Is(FunctionType.Modify) || spell.Is(FunctionType.ScalingModify) || spell.Is(FunctionType.Skill)
                || spell.Is(FunctionType.ModifyPercentage) || spell.Is(FunctionType.MonsterShape)
                || spell.Is(FunctionType.CanFly);

        // These effects are represented by the active buff, including delayed single ticks.
        internal static bool IsDeferredBuffEffect(ItemSpell spell)
            => IsStatBuffEffect(spell) || spell.Is(FunctionType.ModifyCurrentPercentage)
                || spell.Is(FunctionType.SetFlag) || spell.Is(FunctionType.ChangeActionRestriction)
                || spell.Is(FunctionType.ChangeVariable) || spell.Is(FunctionType.HeadMesh) || Nanos.Buff.IsDelayedOnce(spell);

        internal bool ExecutePeriodicSpell(Character target, Character? source, ItemSpell spell,
            IInventoryRepository inventoryRepository, IItemBuilder items, DateTime? effectUtc = null)
            => ExecuteSpell(target, source, spell, inventoryRepository, items,
                skipPassiveModifiers: false, new SpellCriteria(), isTick: true, effectUtc: effectUtc);

        /// <summary>
        /// A context-free leaf retains the real-profession retry. Nano admission and effect
        /// programs select literal VisualProfession reads in their requirement context.
        /// </summary>
        public static bool EvaluateLeaf(ItemRequirement requirement, Func<CharacterStat, int> getStat,
            Func<ItemRequirement, bool?>? resolve = null)
        {
            ArgumentNullException.ThrowIfNull(requirement);
            ArgumentNullException.ThrowIfNull(getStat);

            return ReadLeaf(requirement, getStat, resolve) == true;
        }

        static bool? ReadLeaf(ItemRequirement requirement, Func<CharacterStat, int> getStat,
            Func<ItemRequirement, bool?>? resolve)
        {
            Operator op = (Operator)requirement.Operator;
            if (op is Operator.True or Operator.False)
                return op == Operator.True;
            if (op == Operator.IsPlayerOrPlayerControlledPet)
                return null; // +9267 is an exit, including under NOT, regardless of any supplied resolver.
            if (op is RequirementPredicates.StatEqual or RequirementPredicates.StatLess
                or RequirementPredicates.StatGreater or RequirementPredicates.StatUnequal)
            {
                int left = getStat((CharacterStat)requirement.StatNumber);
                int right = getStat((CharacterStat)requirement.Value);
                return StatCollection.IsUnset(left) || StatCollection.IsUnset(right)
                    ? null : RequirementPredicates.CompareStats(op, left, right);
            }
            if (op == Operator.TestNumPets)
                return Pets.PetTypes.TestNumPets(StatCollection.Normalize(getStat(CharacterStat.Pets)), requirement.Value);
            // Both client literal outcomes can grant through composition. Keep
            // unsupported server predicates distinct from invertible false.
            if (RequirementPredicates.ClientLiteral(op).HasValue)
                return resolve?.Invoke(requirement);
            if (resolve?.Invoke(requirement) is bool resolved)
                return resolved;

            if (!IsScalar(requirement))
            {
                RejectUnimplemented(requirement);
                return null;
            }

            // A stat the character does not hold reads as 0 (the Unset sentinel would fail "MonsterData EqualTo 0",
            // the not-morphed check on Holiday Hologram Blast, and pass any GreaterThan).
            var stat = (CharacterStat)requirement.StatNumber;
            if (EvaluateRequirement(StatCollection.Normalize(getStat(stat)), requirement))
                return true;

            return stat == CharacterStat.VisualProfession
                && EvaluateRequirement(StatCollection.Normalize(getStat(CharacterStat.Profession)), requirement);
        }

        /// <summary>
        /// Adds the action's target to <paramref name="resolve"/> for leaves that compare the user with it:
        /// <list type="bullet">
        /// <item>IsSameAs: <paramref name="user"/> is <paramref name="target"/>. Every IsSameAs in items.dat is a ToUse
        /// <c>IsSameAs, Not</c> pair ("not on yourself": Deprive Skills, Red Tape). An absent target cannot establish identity.</item>
        /// <item>MustBeCastersPet: <paramref name="target"/> is a pet the user owns (Health and Nano Recharger 291082's
        /// alternative to a sitting non-NPC target; pet Trimmers).</item>
        /// </list>
        /// </summary>
        public static Func<ItemRequirement, bool?> WithActionTarget(Func<ItemRequirement, bool?>? resolve, object user,
            object? target)
        {
            ArgumentNullException.ThrowIfNull(user);
            return requirement => (Operator)requirement.Operator switch
            {
                Operator.IsSameAs when target != null && requirement.StatNumber == 1 && requirement.Value == 3 => ReferenceEquals(user, target),
                Operator.MustBeCastersPet when target != null => target is NpcCharacter { Pet: { } pet } && ReferenceEquals(pet.Owner, user),
                _ => resolve?.Invoke(requirement)
            };
        }

        public static bool EvaluateRequirement(int statValue, ItemRequirement requirement)
        {
            ArgumentNullException.ThrowIfNull(requirement);

            int required = requirement.Value;
            return (Operator)requirement.Operator switch
            {
                Operator.EqualTo => statValue == required,
                Operator.GreaterThan => statValue > required,
                Operator.LessThan => statValue < required,
                // Gamecode +717a requires every mask bit, including for the empty mask.
                Operator.BitAnd => (statValue & required) == required,
                Operator.NotBitAnd => (statValue & required) == 0,
                Operator.Unequal => statValue != required,
                Operator.TestNumPets => Pets.PetTypes.TestNumPets(statValue, required),
                Operator.True => true,
                Operator.False => false,
                // Fail closed: a check nothing implements (not a comparison here, not answered by the character's
                // ResolveRequirement) must not pass. Links and subject selectors never reach this.
                _ => RejectUnimplemented(requirement)
            };
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> ReportedUnimplemented = new();

        static bool RejectUnimplemented(ItemRequirement requirement)
        {
            if (ReportedUnimplemented.TryAdd(requirement.Operator, 0))
                Utility.LogUtil.Debug(Utility.DebugInfoDetail.Engine,
                    "Requirement operator " + (Operator)requirement.Operator + " (" + requirement.Operator
                    + ") is not implemented; checks using it fail (stat " + requirement.StatNumber + ", value "
                    + requirement.Value + ").");
            return false;
        }
    }

    /// <summary>A failing requirement leaf, the value it read and whether it read the target.</summary>
    public readonly record struct UnmetRequirement(ItemRequirement Requirement, int Have, bool OnTarget);

    public readonly record struct RequirementSubject(Func<CharacterStat, int> GetStat, Func<ItemRequirement, bool?>? Resolve = null,
        Func<CharacterStat, int>? StoredStat = null);
}
