namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;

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
            Relations = other.Relations;
            ShopInventory = other.ShopInventory;
            CanCancel = other.CanCancel;
            ExcludedNanoStackingLine = other.ExcludedNanoStackingLine;
        }

        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public int Quality { get; init; }

        public int Flags { get; init; }

        public int ItemType { get; init; }

        public int DynelType { get; init; }

        internal bool IsNanoProgram { get; init; }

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
        /// also be a Martial Artist). Null reads those checks from <paramref name="getStat"/>.
        /// </param>
        public bool MeetsActionRequirements(Func<CharacterStat, int> getStat, ActionType actionType,
            Func<ItemRequirement, bool?>? resolve = null, Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);

            ItemAction? action = null;
            foreach (ItemAction candidate in Actions)
            {
                if (candidate.ActionType == (int)actionType)
                {
                    action = candidate;
                    break;
                }
            }

            return action == null || MeetsRequirements(action.Requirements, getStat, resolve, getTargetStat, resolveTarget);
        }

        /// <summary>
        /// Checks of <paramref name="actionType"/> that fail, each with the value it read and whether it read the
        /// target (an OnTarget leaf). Empty when the action passes or is missing; also empty when the expression fails
        /// without any single failing check.
        /// </summary>
        public IReadOnlyList<UnmetRequirement> UnmetActionRequirements(Func<CharacterStat, int> getStat, ActionType actionType,
            Func<ItemRequirement, bool?>? resolve = null, Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);

            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            if (action == null || MeetsRequirements(action.Requirements, getStat, resolve, getTargetStat, resolveTarget))
                return [];

            var unmet = new List<UnmetRequirement>();
            bool onTarget = false;
            foreach (ItemRequirement requirement in action.Requirements)
            {
                // A selector holds until the next selector (see TryEvaluatePostfix).
                if (IsRequirementLinkOperator(requirement))
                    continue;
                if (IsSubjectSelector(requirement))
                {
                    onTarget = (Operator)requirement.Operator is Operator.OnTarget or Operator.OnFightingTarget
                        && getTargetStat != null;
                    continue;
                }

                bool leafOnTarget = onTarget && !IsEventCriterion(requirement);
                Func<CharacterStat, int> reader = leafOnTarget ? getTargetStat! : getStat;
                if (!EvaluateLeaf(requirement, reader, leafOnTarget ? resolveTarget ?? resolve : resolve))
                    unmet.Add(new UnmetRequirement(requirement, reader((CharacterStat)requirement.StatNumber), leafOnTarget));
                if (requirement.ChildOperator != 0)
                    onTarget = false;
            }

            return unmet;
        }

        /// <summary>
        /// Legacy requirement expression fold (Events / Criteria):
        /// <list type="bullet">
        /// <item><see cref="IsRequirementLinkOperator"/> rows (And/Or/Not) are structural markers;
        /// <see cref="Operator.Not"/> inverts the accumulated result.</item>
        /// <item>Leaf rows are compared via <see cref="EvaluateRequirement"/> and combined with
        /// <see cref="ItemRequirement.ChildOperator"/> (<see cref="Operator.Or"/> or And).</item>
        /// </list>
        /// </summary>
        public static bool MeetsRequirements(
            IReadOnlyList<ItemRequirement> requirements,
            Func<CharacterStat, int> getStat,
            Func<ItemRequirement, bool?>? resolve = null,
            Func<CharacterStat, int>? getTargetStat = null,
            Func<ItemRequirement, bool?>? resolveTarget = null)
        {
            ArgumentNullException.ThrowIfNull(getStat);

            return MeetsRequirements(
                requirements,
                new RequirementSubject(getStat, resolve),
                user: null,
                target: getTargetStat != null ? new RequirementSubject(getTargetStat, resolveTarget ?? resolve) : null);
        }

        /// <summary>
        /// Same fold with a subject per selector: OnUser / OnCaster read <paramref name="user"/>, OnTarget reads
        /// <paramref name="target"/>, OnSelf and leaves without a selector read <paramref name="self"/>. A missing subject
        /// falls back to <paramref name="self"/>. Each subject brings its own resolver for leaves a stat value cannot
        /// answer (HasRunningNano, HasRunningNanoLine, HasPerk, ...).
        /// </summary>
        public static bool MeetsRequirements(
            IReadOnlyList<ItemRequirement> requirements,
            RequirementSubject self,
            RequirementSubject? user,
            RequirementSubject? target)
            => MeetsRequirements(requirements, self, user, target, targetOnly: false);

        /// <summary>Checks the target side of an outside service's authored use expression.</summary>
        internal bool MeetsTargetActionRequirements(ActionType actionType, RequirementSubject target)
        {
            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            return action == null || MeetsRequirements(action.Requirements, target, user: null, target: target, targetOnly: true);
        }

        internal bool MeetsTravelActionRequirements(ActionType actionType, RequirementSubject subject,
            Predicate<ItemRequirement> omitRequirement)
        {
            ItemAction? action = Actions.Find(candidate => candidate.ActionType == (int)actionType);
            return action == null || MeetsRequirements(action.Requirements, subject, user: subject, target: null,
                targetOnly: false, omitRequirement);
        }

        static bool MeetsRequirements(IReadOnlyList<ItemRequirement> requirements,
            RequirementSubject self, RequirementSubject? user, RequirementSubject? target, bool targetOnly,
            Predicate<ItemRequirement>? omitRequirement = null)
        {
            ArgumentNullException.ThrowIfNull(requirements);
            ArgumentNullException.ThrowIfNull(self.GetStat);

            int count = requirements.Count;
            if (count == 0)
                return true;

            if (TryEvaluatePostfix(requirements, self, user, target, targetOnly, omitRequirement, out bool expression))
                return expression;

            bool result = true;
            bool hasReal = false;
            RequirementSubject? subject = null;
            bool targetSelected = false;
            for (int i = 0; i < count; i++)
            {
                ItemRequirement requirement = requirements[i];

                if (IsRequirementLinkOperator(requirement))
                {
                    if (hasReal && (Operator)requirement.Operator == Operator.Not)
                        result = !result;
                    continue;
                }

                if (IsSubjectSelector(requirement))
                {
                    subject = SelectSubject(requirement, self, user, target);
                    targetSelected = IsTargetSelector(requirement);
                    continue;
                }

                RequirementSubject reader = subject ?? self;
                subject = null;
                bool applies = !targetOnly || (targetSelected && !IsEventCriterion(requirement));
                targetSelected = false;
                if (!applies || omitRequirement?.Invoke(requirement) == true)
                    continue;
                bool pass = EvaluateLeaf(requirement, reader.GetStat, reader.Resolve);

                if (!hasReal)
                {
                    result = pass;
                    hasReal = true;
                    continue;
                }

                if ((Operator)requirement.ChildOperator == Operator.Or)
                    result |= pass;
                else
                    result &= pass;
            }

            return !hasReal || result;
        }

        // AODB exports Criteria as postfix leaves and link operators. Older data can instead
        // carry ChildOperator on leaves; retain that representation's existing fold above.
        static bool TryEvaluatePostfix(IReadOnlyList<ItemRequirement> requirements,
            RequirementSubject self, RequirementSubject? user, RequirementSubject? target, bool targetOnly,
            Predicate<ItemRequirement>? omitRequirement, out bool result)
        {
            result = false;
            bool hasLeaf = false;
            bool hasLink = false;
            foreach (ItemRequirement requirement in requirements)
            {
                if (IsRequirementLinkOperator(requirement))
                    hasLink = true;
                else if (!IsSubjectSelector(requirement))
                {
                    if (requirement.ChildOperator != 0)
                        return false;
                    hasLeaf = true;
                }
            }
            // A link-only placeholder and the older leaf fold are not postfix expressions.
            if (!hasLeaf || !hasLink)
                return false;

            var values = new Stack<bool?>();
            RequirementSubject? subject = null;
            bool targetSelected = false;
            foreach (ItemRequirement requirement in requirements)
            {
                if (IsSubjectSelector(requirement))
                {
                    subject = SelectSubject(requirement, self, user, target);
                    targetSelected = IsTargetSelector(requirement);
                    continue;
                }

                if (!IsRequirementLinkOperator(requirement))
                {
                    bool eventCriterion = IsEventCriterion(requirement);
                    RequirementSubject reader = eventCriterion ? self : subject ?? self;
                    values.Push((targetOnly && (!targetSelected || eventCriterion)) || omitRequirement?.Invoke(requirement) == true
                        ? null
                        : EvaluateLeaf(requirement, reader.GetStat, reader.Resolve));
                    continue;
                }

                // A selector holds until the next selector; links do not reset it (Gamecode.dll 0x100065d8 case 0x12
                // sets the subject and only another selector changes it). Instill With Malign Intent 116814:
                // [..., OnTarget, Breed = 7, And, NPCFamily = 97, And] reads both from the target.
                if (values.Count == 0)
                    return true;
                bool? right = values.Pop();
                if ((Operator)requirement.Operator == Operator.Not)
                    values.Push(!right);
                else
                {
                    if (values.Count == 0)
                        return true;
                    bool? left = values.Pop();
                    // An omitted caster branch is irrelevant to the projected recipient expression.
                    values.Push(left == null || right == null ? left ?? right
                        : (Operator)requirement.Operator == Operator.Or ? left.Value || right.Value : left.Value && right.Value);
                }
            }

            if (values.Count == 1)
                result = values.Pop() ?? true;
            return true;
        }

        /// <summary>
        /// Event criteria (Rnd, LastRnd, SecondaryItemTemplate) come from the event, not a character, so they
        /// always read the default subject even inside a selector's group.
        /// </summary>
        static bool IsEventCriterion(ItemRequirement requirement)
            => IsStatComparison(requirement)
                && (CharacterStat)requirement.StatNumber is CharacterStat.Rnd or CharacterStat.LastRnd
                    or CharacterStat.SecondaryItemTemplate;

        static bool IsStatComparison(ItemRequirement requirement)
            => (Operator)requirement.Operator is Operator.EqualTo or Operator.Unequal or Operator.GreaterThan
                or Operator.LessThan or Operator.BitAnd or Operator.NotBitAnd;

        /// <summary>
        /// OnTarget / OnFightingTarget / OnSelf / OnUser / OnCaster rows select the subject for the following check group;
        /// they are not checks themselves (Fists of Stellar Harmony ToUse: caster skills, caster VisualProfession 2,
        /// OnTarget, VisualProfession 2).
        /// </summary>
        public static bool IsSubjectSelector(ItemRequirement requirement)
        {
            ArgumentNullException.ThrowIfNull(requirement);

            return (Operator)requirement.Operator is Operator.OnTarget or Operator.OnFightingTarget or Operator.OnSelf
                or Operator.OnUser or Operator.OnCaster;
        }

        static bool IsTargetSelector(ItemRequirement requirement)
            => (Operator)requirement.Operator is Operator.OnTarget or Operator.OnFightingTarget;

        // OnFightingTarget reads the target subject: a hostile action's target is the character being fought
        // (Pistol Mastery's follow-up needs "Affected by Quick Shot" 209924 running on it).
        static RequirementSubject SelectSubject(ItemRequirement selector, RequirementSubject self,
            RequirementSubject? user, RequirementSubject? target)
            => (Operator)selector.Operator switch
            {
                Operator.OnTarget or Operator.OnFightingTarget => target ?? self,
                Operator.OnUser or Operator.OnCaster => user ?? self,
                _ => self
            };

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
        /// Optional source for damage attribution (nano caster). Defaults to <paramref name="target"/>.
        /// </param>
        public bool ExecuteOnUseSpells(
            Character target,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            bool skipPassiveModifiers = false,
            Character? source = null,
            SpellCriteria? criteria = null,
            IReadOnlySet<ItemSpell>? committedProgression = null)
            => ExecuteSpells(
                EventType.OnUse,
                target,
                inventoryRepository,
                items,
                criteria,
                skipPassiveModifiers,
                source,
                committedProgression);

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
            IReadOnlySet<ItemSpell>? committedProgression = null)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(inventoryRepository);
            ArgumentNullException.ThrowIfNull(items);

            if (!SpellList.TryGetValue(eventType, out List<ItemSpell>? spells) || spells.Count == 0)
                return eventType == EventType.OnUse;

            if (eventType is EventType.OnUse or EventType.OnUseItemOn
                && TryFindActiveSkillLock(eventType, target, source, DateTime.UtcNow, out int lockedStat, out TimeSpan remaining))
            {
                (source ?? target).SendSkillLocked(lockedStat, remaining);
                return false;
            }

            criteria ??= new SpellCriteria();
            bool executed = false;
            // An item used on a target is used up before anything it pays out: a reward or teleport that ran first could
            // otherwise land while the DestroyItem after it found the item gone or moved, keeping both. The caller has
            // checked the item is still in its slot and unlocked, so a DestroyItem that runs first only fails on its criteria.
            bool consumeFirst = eventType == EventType.OnUseItemOn && criteria.Subject != null;
            if (consumeFirst)
            {
                foreach (ItemSpell spell in spells)
                {
                    if (spell.Is(FunctionType.DestroyItem))
                        executed |= ExecuteSpell(target, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria);
                }
            }

            foreach (ItemSpell spell in spells)
            {
                if (committedProgression?.Contains(spell) == true)
                    continue;
                if (consumeFirst && spell.Is(FunctionType.DestroyItem))
                    continue;
                executed |= ExecuteSpell(target, source, spell, inventoryRepository, items, skipPassiveModifiers, criteria,
                    weaponHit: eventType == EventType.OnHit);
            }

            return executed;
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

                TimeSpan left = ResolveApplyOn(target, source, spell).SkillLocks.Remaining(stat, nowUtc);
                if (left <= TimeSpan.Zero)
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

        internal Character ResolveApplyOn(Character target, Character? source, ItemSpell spell)
            => UserIsRecipient && spell.Target is (int)ItemTarget.User or (int)ItemTarget.Wearer or (int)ItemTarget.Self
                ? target
                : ItemUseFunctions.ResolveApplyOn(target, source, spell);

        /// <summary>Executes one retained static action after its owner-specific scheduling and requirement gate.</summary>
        internal bool ExecuteStaticSpell(ItemSpell row, Player player, SpellCriteria criteria,
            bool requirementsAlreadyChecked = false, Predicate<ItemRequirement>? omitRequirement = null)
            => ExecuteSpell(criteria.TriggerContext?.ExecutionTarget as Character ?? player,
                criteria.TriggerContext?.Source as Character ?? player, row,
                player.Playfield!.GetRequiredService<IInventoryRepository>(),
                player.Playfield.GetRequiredService<IItemBuilder>(), false, criteria,
                 skipRequirements: requirementsAlreadyChecked, omitRequirement: omitRequirement);

        bool ExecuteSpell(
            Character target,
            Character? source,
            ItemSpell spell,
            IInventoryRepository inventoryRepository,
            IItemBuilder items,
            bool skipPassiveModifiers,
            SpellCriteria criteria,
            bool isTick = false,
            bool skipRequirements = false,
            bool weaponHit = false,
            Predicate<ItemRequirement>? omitRequirement = null)
        {
            // Each function names who it applies to (User / Wearer / Self: whoever used the item or cast the
            // nano; Target: the event target). A nano cast on someone else can still act on its caster, e.g. a
            // pet summon. Unselected requirement leaves are checked against that same character; OnUser / OnCaster
            // leaves read the user and OnTarget leaves the event target, so staged functions (Ritual of Devotion
            // 225317: stage 1 while no line-495 nano runs on the user, each later stage while the previous one runs)
            // pick exactly one branch.
            Character eventTarget = target;
            Character user = source ?? target;
            // A timed nano transfer attached to another character (Escrow, Rigid Liquidation) acts on the original
            // buff owner and caster. Fightingtarget must not follow a later fight, and a missing caster gets no restore.
            bool transferredNano = this is Nanos.NanoSpell && !UserIsRecipient && spell.TickCount > 1
                && spell.TickInterval > 0 && spell.Is(FunctionType.Hit)
                && spell.TryReadInt(0, out int hitStat) && hitStat == (int)CharacterStat.CurrentNano
                && (this is Nanos.Buff buff ? buff.Source != eventTarget.Identity
                    : source != null && !ReferenceEquals(source, eventTarget));
            if (transferredNano && spell.Target is (int)ItemTarget.User or (int)ItemTarget.Wearer or (int)ItemTarget.Self
                && (source == null || source.IsDead || !ReferenceEquals(source.Playfield, eventTarget.Playfield)))
                return false;

            target = transferredNano && spell.Target == (int)ItemTarget.Fightingtarget
                ? eventTarget : ResolveApplyOn(target, source, spell);
            Character applyOn = target;
            if (!skipRequirements && !ItemTemplate.MeetsRequirements(
                    spell.Requirements,
                    new RequirementSubject(stat => criteria.Resolve(stat, id => applyOn.Stats.Get(id)), applyOn.ResolveRequirement),
                    new RequirementSubject(stat => user.Stats.Get(stat), user.ResolveRequirement),
                    new RequirementSubject(stat => eventTarget.Stats.Get(stat), eventTarget.ResolveRequirement),
                    targetOnly: false, omitRequirement))
                return false;

            if (IsStatBuffEffect(spell))
            {
                if (skipPassiveModifiers)
                    return true;

                StatModifierSpells.Apply([spell], target.Stats);
                return true;
            }

            if (skipPassiveModifiers && IsDeferredBuffEffect(spell))
                return true;

            return ItemUseFunctions.TryExecute(Id, target, source, spell, inventoryRepository, items, criteria,
                isTick: isTick,
                templateDamageType: Stats.TryGetValue(CharacterStat.DamageType, out int damageType) ? damageType : 0,
                sourceTemplate: this,
                weaponHit: weaponHit);
        }

        static bool IsStatBuffEffect(ItemSpell spell)
            => spell.Is(FunctionType.Modify) || spell.Is(FunctionType.ScalingModify) || spell.Is(FunctionType.Skill)
                || spell.Is(FunctionType.ModifyPercentage) || spell.Is(FunctionType.MonsterShape)
                || spell.Is(FunctionType.CanFly);

        // These effects are represented by the active buff, including delayed single ticks.
        internal static bool IsDeferredBuffEffect(ItemSpell spell)
            => IsStatBuffEffect(spell) || spell.Is(FunctionType.SetFlag) || spell.Is(FunctionType.ChangeActionRestriction)
                || spell.Is(FunctionType.ChangeVariable) || spell.Is(FunctionType.HeadMesh) || Nanos.Buff.IsDelayedOnce(spell);

        internal bool ExecutePeriodicSpell(Character target, Character? source, ItemSpell spell,
            IInventoryRepository inventoryRepository, IItemBuilder items)
            => ExecuteSpell(target, source, spell, inventoryRepository, items,
                skipPassiveModifiers: false, new SpellCriteria(), isTick: true);

        /// <summary>
        /// One requirement leaf against the character. A VisualProfession requirement also passes on the
        /// real Profession, so a disguise (False Profession) never locks a character out of its own nanos.
        /// </summary>
        public static bool EvaluateLeaf(ItemRequirement requirement, Func<CharacterStat, int> getStat,
            Func<ItemRequirement, bool?>? resolve = null)
        {
            ArgumentNullException.ThrowIfNull(requirement);
            ArgumentNullException.ThrowIfNull(getStat);

            if (resolve?.Invoke(requirement) is bool resolved)
                return resolved;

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
        /// <c>IsSameAs, Not</c> pair ("not on yourself": Deprive Skills, Red Tape). No target is never the user.</item>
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
                Operator.IsSameAs => ReferenceEquals(user, target),
                Operator.MustBeCastersPet => target is NpcCharacter { Pet: { } pet } && ReferenceEquals(pet.Owner, user),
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
                Operator.BitAnd => (statValue & required) != 0,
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

    /// <summary>Whose stats and character state a requirement leaf reads (see <see cref="ItemTemplate.MeetsRequirements(IReadOnlyList{ItemRequirement}, RequirementSubject, RequirementSubject?, RequirementSubject?)"/>).</summary>
    /// <summary>A failing requirement leaf, the value it read and whether it read the target.</summary>
    public readonly record struct UnmetRequirement(ItemRequirement Requirement, int Have, bool OnTarget);

    public readonly record struct RequirementSubject(Func<CharacterStat, int> GetStat, Func<ItemRequirement, bool?>? Resolve = null);
}
