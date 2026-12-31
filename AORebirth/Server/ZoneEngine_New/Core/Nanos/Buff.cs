namespace ZoneEngine_New.Core.Nanos
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;

    /// <summary>Why an active buff left NCU. Only <see cref="Cancelled"/> comes from the owner.</summary>
    public enum BuffRemovalReason
    {
        Expired,
        Cancelled,
        Death,

        /// <summary>A spell removed the buff. Ignores <see cref="ItemTemplate.CanCancel"/>.</summary>
        Stripped,
    }

    /// <summary>Result of asking a character to drop one buff.</summary>
    public enum BuffRemovalOutcome
    {
        Removed,
        NotFound,
        NotCancellable,
    }

    /// <summary>
    /// One applied instance of a <see cref="NanoSpell"/>. Expiry is a UTC deadline, never a
    /// countdown, so a stalled or skipped tick cannot extend a buff.
    /// </summary>
    public sealed class Buff : NanoSpell
    {
        /// <summary>Legacy duration ceiling (100 hours in centiseconds).</summary>
        public const int MaxDurationCentiseconds = 36000000;

        readonly List<PeriodicEffect> _periodic = new();

        Buff(NanoSpell spell, Identity source, int nanoInstance, DateTime expiresAtUtc)
            : base(spell)
        {
            Source = source;
            NanoInstance = nanoInstance;
            ExpiresAtUtc = expiresAtUtc;
        }

        /// <summary>Hits and nano casts: the OnUse functions a buff can repeat or delay from its NCU entry.</summary>
        internal static bool IsTimedFunction(ItemSpell spell)
            => spell.Is(FunctionType.Hit) || spell.Is(FunctionType.SpecialHit)
                || spell.Is(FunctionType.DrainHit) || IsLaunch(spell);

        internal static bool IsVitalHit(ItemSpell row)
            => (row.Is(FunctionType.Hit) || row.Is(FunctionType.SpecialHit) || row.Is(FunctionType.DrainHit))
                && row.TryReadInt(0, out int stat)
                && stat is (int)CharacterStat.Health or (int)CharacterStat.CurrentNano or (int)CharacterStat.NanoPool;

        internal static bool NeedsDamageSource(ItemSpell row)
            => row.Is(FunctionType.DrainHit) || row.Is(FunctionType.AreaHit) || IsHealthDamage(row);

        static bool IsHealthDamage(ItemSpell row)
            => IsVitalHit(row) && row.TryReadInt(0, out int stat) && stat == (int)CharacterStat.Health
                && row.TryReadInt(1, out int low) && low < 0;

        internal static bool IsLaunch(ItemSpell spell)
            => (FunctionType)spell.FunctionType is FunctionType.CastNano or FunctionType.CastOnPets or FunctionType.CastChance
                or FunctionType.TeamCastNano or FunctionType.AreaCastNano or FunctionType.PlayfieldNano
                or FunctionType.CastNanoIfPossible or FunctionType.NpcCastNanoIfPossible
                or FunctionType.CastNanoIfPossibleOnFightTarget or FunctionType.NpcCastNanoIfPossibleOnFightTarget;

        // Some nanos have an immediate effect AND a recurring copy. Do not admit the
        // recurring copy on landing as well. Preserve different arguments and conditions.
        internal static bool HasImmediateSibling(ItemSpell row, List<ItemSpell> rows)
        {
            if (row.TickCount <= 1 || row.TickInterval == 0 || !(IsLaunch(row) || IsVitalHit(row)))
                return false;

            return rows.Exists(other => other.TickCount == 1 && other.TickInterval == 0
                && other.FunctionType == row.FunctionType && other.Target == row.Target
                && other.Arguments.SequenceEqual(row.Arguments)
                && other.Requirements.Select(Key).SequenceEqual(row.Requirements.Select(Key)));

            static (int, int, int, int, int) Key(ItemRequirement r)
                => (r.Target, r.StatNumber, r.Value, r.Operator, r.ChildOperator);
        }

        /// <summary>
        /// One tick after a delay (TickCount 1, TickInterval N): runs once, N centiseconds after landing, and not at the
        /// land. Proc buffs refresh this way: Soothing Herbs 263341 lasts 50 s and recasts itself at 45 s.
        /// </summary>
        internal static bool IsDelayedOnce(ItemSpell spell)
            => spell.TickCount == 1 && spell.TickInterval > 0 && IsTimedFunction(spell);

        /// <summary>
        /// Repeated hits and child-nano casts use their data-defined count and interval (centiseconds).
        /// Landing runs the first application; the rest run only while the parent buff remains active.
        /// A delayed single tick (<see cref="IsDelayedOnce"/>) is not run by the land; it falls due one interval
        /// after <paramref name="landedUtc"/>.
        /// </summary>
        void SchedulePeriodic(DateTime nowUtc, DateTime landedUtc, bool restoring = false)
        {
            _periodic.Clear();
            if (!SpellList.TryGetValue(EventType.OnUse, out List<ItemSpell>? spells))
                return;

            for (int i = 0; i < spells.Count; i++)
            {
                ItemSpell spell = spells[i];
                if (IsScheduledModifier(spell))
                {
                    long period = ModifierIntervalTicks(spell);
                    long first = FirstDelayTicks(spell);
                    int remaining = spell.TickCount;
                    if (first == 0)
                    {
                        remaining--;
                        first = period;
                    }
                    // The stored deadline bounds the remaining budget. Do not replay
                    // missed attempts or give a spent one-shot another condition check.
                    long elapsed = restoring ? Math.Max(0, (nowUtc - landedUtc).Ticks) : 0;
                    int spent = period == 0 || elapsed < first ? 0
                        : (int)Math.Min(remaining, 1 + (elapsed - first) / period);
                    if (spent < remaining)
                        _periodic.Add(new PeriodicEffect(spell, remaining - spent,
                            period == 0 ? nowUtc : landedUtc.AddTicks(first + period * spent)));
                    continue;
                }

                if (IsDelayedOnce(spell))
                {
                    DateTime deadline = landedUtc.AddMilliseconds(spell.TickInterval * 10.0);
                    if (!restoring || !(IsLaunch(spell) || IsVitalHit(spell)) || deadline > nowUtc)
                        _periodic.Add(new PeriodicEffect(spell, 1, deadline));
                    continue;
                }

                if (!IsTimedFunction(spell) || spell.TickCount <= 1 || spell.TickInterval == 0)
                    continue;

                long intervalTicks = spell.TickInterval * 10L * TimeSpan.TicksPerMillisecond;
                // A distinct opener has already paid the landing hit. The recurring
                // row can spend all its attempts after that, up to the NCU deadline.
                int limit = spell.TickCount;
                if (limit < int.MaxValue && IsVitalHit(spell) && HasImmediateSibling(spell, spells))
                    limit++;
                int nextIndex = 1;
                DateTime nextUtc = nowUtc.AddTicks(intervalTicks);
                if (restoring && (IsVitalHit(spell) || IsLaunch(spell)))
                {
                    // A teammate's child still has its original expiry. Resume from the parent's
                    // original cadence so a zone transfer cannot postpone its next refresh.
                    // Skip elapsed attempts and retain the authored count for both kinds of pulse.
                    long elapsedTicks = Math.Max(0, (nowUtc - landedUtc).Ticks);
                    nextIndex = (int)Math.Min(limit, elapsedTicks / intervalTicks + 1);
                    if (nextIndex >= limit)
                        continue;
                    nextUtc = landedUtc.AddTicks(intervalTicks * nextIndex);
                }

                _periodic.Add(new PeriodicEffect(spell, limit - nextIndex, nextUtc));
            }
        }

        /// <summary>A native recurring positive health or nano hit on the buff recipient.</summary>
        internal static bool IsPositivePeriodicVitalHit(ItemSpell effect)
            => effect.Is(FunctionType.Hit) && effect.Target == (int)ItemTarget.Target
                && effect.TickCount > 1 && effect.TickInterval > 0 && effect.Requirements.Count == 0
                && effect.TryReadInt(0, out int stat) && stat is (int)CharacterStat.Health or (int)CharacterStat.CurrentNano
                && effect.TryReadInt(1, out int minimum) && minimum > 0
                && effect.TryReadInt(2, out int maximum) && maximum >= minimum;

        /// <summary>
        /// Periodic functions due by <paramref name="nowUtc"/>. A tick that would land at or after expiry
        /// is dropped. Each returned entry is one tick.
        /// </summary>
        public void CollectDueTicks(DateTime nowUtc, List<ItemSpell> due)
        {
            ArgumentNullException.ThrowIfNull(due);
            for (int i = 0; i < _periodic.Count; i++)
            {
                PeriodicEffect effect = _periodic[i];
                if (IsScheduledModifier(effect.Spell))
                {
                    // +2fc7 attempts a row only once per update. A late update cannot catch up missed applications.
                    if (effect.Remaining > 0 && effect.NextUtc <= nowUtc && nowUtc < ExpiresAtUtc)
                    {
                        due.Add(effect.Spell);
                        effect.Remaining--;
                        effect.NextUtc = nowUtc.AddTicks(ModifierIntervalTicks(effect.Spell));
                    }
                    continue;
                }

                if (IsLaunch(effect.Spell))
                {
                    // Retain the original pulse phase but never replay missed casts in a burst.
                    if (effect.Remaining > 0 && effect.NextUtc <= nowUtc && nowUtc < ExpiresAtUtc)
                    {
                        long interval = effect.Spell.TickInterval * 10L * TimeSpan.TicksPerMillisecond;
                        int elapsed = (int)Math.Min(effect.Remaining, 1 + (nowUtc - effect.NextUtc).Ticks / interval);
                        effect.Remaining -= elapsed;
                        effect.NextUtc = effect.NextUtc.AddTicks(elapsed * interval);
                        due.Add(effect.Spell);
                    }
                    continue;
                }

                while (effect.Remaining > 0 && effect.NextUtc <= nowUtc && effect.NextUtc < ExpiresAtUtc)
                {
                    due.Add(effect.Spell);
                    effect.Remaining--;
                    effect.NextUtc = effect.NextUtc.AddMilliseconds(effect.Spell.TickInterval * 10.0);
                }
            }
        }

        internal bool HasPendingHealthDamage()
        {
            foreach (var effect in _periodic)
                if (effect.IsPendingHealthDamage && effect.NextUtc < ExpiresAtUtc)
                    return true;
            return false;
        }

        internal sealed class PeriodicEffect(ItemSpell spell, int remaining, DateTime nextUtc)
        {
            internal bool IsPendingHealthDamage => Remaining > 0 && IsHealthDamage(Spell);

            public ItemSpell Spell { get; } = spell;

            public int Remaining { get; set; } = remaining;

            public DateTime NextUtc { get; set; } = nextUtc;
        }

        /// <summary>Caster identity. Kept so buffs can be attributed and audited.</summary>
        public Identity Source { get; }

        /// <summary>Per-character NCU entry id the client uses to address this buff.</summary>
        public int NanoInstance { get; }

        // A self-applied, validated death program holds its native NCU duration until corpse swap.
        internal Action<NpcCharacter>? DeathEffect { get; set; }

        public DateTime ExpiresAtUtc { get; private set; }

        /// <summary>
        /// Brings the end forward by <paramref name="amount"/> (ReduceNanoStrainDuration). The caller removes a buff
        /// this runs out; periodic ticks already stop at the expiry (<see cref="CollectDueTicks"/>).
        /// </summary>
        internal void Shorten(TimeSpan amount)
        {
            if (amount > TimeSpan.Zero)
                ExpiresAtUtc -= amount;
        }

        // One running entry owns these amounts. Never change the shared template rows.
        // Rebase and offline projections replay the admitted rows, not their original
        // percentage or their admission test. Removing the entry drops its whole share.
        List<ItemSpell>? _appliedModifiers;

        internal static bool IsScheduledModifier(ItemSpell row)
            => (row.TickInterval != 0 || row.TickCount > 1) && row.TickCount > 0
                && (row.Is(FunctionType.Modify) || row.Is(FunctionType.Skill) || IsAbsorbAssignment(row));

        // AC layers spend damage points. A weapon shield spends one charge per
        // connecting attack of its own class. Both are owned by the NCU entry.
        internal static bool IsAbsorbPool(CharacterStat stat)
            => DamageCalculator.IsAbsorbStat(stat)
                || stat is CharacterStat.AttackShield or CharacterStat.SpecialAttackShield;

        static bool IsAbsorbAssignment(ItemSpell row)
            => row.Is(FunctionType.ChangeVariable) && row.TryReadInt(0, out int key)
                && IsAbsorbPool((CharacterStat)key);

        // +a5f4b uses signed centiseconds. INT_MIN remains negative on x86
        // so even a zero elapsed time passes the comparison.
        internal static long ModifierIntervalTicks(ItemSpell row)
        {
            int signed = unchecked((int)row.TickInterval);
            return signed == int.MinValue ? 0 : Math.Abs(signed) * 10L * TimeSpan.TicksPerMillisecond;
        }

        internal static long FirstDelayTicks(ItemSpell row)
        {
            long period = ModifierIntervalTicks(row);
            return row.TickCount > 1 && unchecked((int)row.TickInterval) > 0
                ? period % TimeSpan.TicksPerSecond : period;
        }

        static bool ConditionalControl(ItemSpell row)
            => row.Requirements.Count != 0 && (FunctionType)row.FunctionType is FunctionType.RestrictAction
                or FunctionType.Stun or FunctionType.Fear or FunctionType.Pacify or FunctionType.MindControl;

        static bool NeedsSnapshot(ItemSpell row)
            => ConditionalControl(row) || row.Is(FunctionType.ModifyCurrentPercentage) || row.Is(FunctionType.ScalingModify)
                || IsScheduledModifier(row) || (IsAbsorbAssignment(row) && row.Requirements.Count != 0)
                || ((row.Is(FunctionType.Modify) || row.Is(FunctionType.Skill))
                    && (row.TickCount < 0 || row.Requirements.Exists(r => (Operator)r.Operator
                        is Operator.HasRunningNano or Operator.HasNotRunningNano or Operator.OnUser)
                        || row.TryReadInt(0, out int key) && key == (int)CharacterStat.MaxHealth
                            && row.TryReadInt(1, out int amount) && amount < 0));

        internal bool BonusesApplied { get; set; }

        internal bool ReadsPriorBonuses()
        {
            foreach (var row in ModifierSpells)
                if (NeedsSnapshot(row) && (row.Is(FunctionType.ModifyCurrentPercentage)
                    || row.Requirements.Count != 0 || row.Is(FunctionType.Modify) || row.Is(FunctionType.Skill)))
                    return true;
            return false;
        }

        internal bool NeedsModifierSnapshot()
        {
            foreach (var row in ModifierSpells)
                if (NeedsSnapshot(row))
                    return true;
            return false;
        }

        internal void BindModifiers(Character owner)
        {
            var rows = ModifierSpells;
            _appliedModifiers = new List<ItemSpell>(rows.Count);
            foreach (var row in rows)
            {
                // Control is a property of this NCU entry. Admit the marker on
                // the holder once, before it can interrupt a cast or stop motion.
                if (ConditionalControl(row))
                {
                    Character? source = Source == owner.Identity ? owner : null;
                    if (source == null && owner.Playfield?.GetService<Playfield.DynelRegistry>() is { } registry
                        && registry.TryGet(Source, out var found) && found is Character caster
                        && ReferenceEquals(owner.Playfield, caster.Playfield))
                        source = caster;
                    var context = EffectContext(owner, source, owner, null, row.Requirements);
                    if (EvaluateProgram(row.Requirements, context) == true)
                        _appliedModifiers.Add(row);
                    continue;
                }
                // Pure stat conditions (including live mission masks) continue to
                // re-evaluate in order. Mutually conditional alternatives to a
                // cached scaled amount must make the same admission decision.
                if (!NeedsSnapshot(row) && !IsScaleAlternative(row, rows))
                    _appliedModifiers.Add(row);
                else if (row.TickCount >= 0 && (!IsScheduledModifier(row) || FirstDelayTicks(row) == 0))
                    AdmitModifier(owner, row);
            }
        }

        static bool IsScaleAlternative(ItemSpell row, IReadOnlyList<ItemSpell> rows)
        {
            if (!row.Is(FunctionType.Modify) || row.Requirements.Count == 0 || !row.TryReadInt(0, out int key))
                return false;
            foreach (var other in rows)
                if (other.Is(FunctionType.ScalingModify) && other.Requirements.Count != 0
                    && other.TryReadInt(0, out int scaled) && scaled == key)
                    return true;
            return false;
        }

        internal static bool CanBindScaled(ItemTemplate template, Character target)
        {
            if (!template.SpellList.TryGetValue(EventType.OnUse, out var rows))
                return true;
            foreach (var row in rows)
            {
                if (row.Is(FunctionType.ModifyCurrentPercentage)
                    && (template is not NanoSpell { IsBuff: true } || !TryScaleCurrent(row, target.Stats, out _)))
                    return false;
                if (row.Is(FunctionType.ScalingModify) && template is NanoSpell { IsBuff: true }
                    && StatCollection.IsUnset(target.Stats.Get(CharacterStat.Level, StatDetail.Base)))
                {
                    // An inactive sibling does not require a level. Both authored gates
                    // are deterministic family comparisons on the recipient.
                    var self = new RequirementSubject(stat => target.Stats.Get(stat), target.ResolveRequirement,
                        stat => target.Stats.Get(stat, StatDetail.Base));
                    if (EvaluateProgram(row.Requirements, new(self, self, self, LiteralVisualProfession: true)) != false)
                        return false;
                }
            }
            return true;
        }

        // +a8e44 stores the factor as float before multiplying the signed mode-0
        // value. The product itself is not rounded to float before truncation.
        internal static bool TryScaleCurrent(ItemSpell row, StatCollection stats, out int delta)
        {
            delta = 0;
            if (row.Target != (int)ItemTarget.Target || row.TickCount != 1 || row.TickInterval != 0
                || !row.TryReadInt(0, out int key) || !row.TryReadInt(1, out int percent)
                || !stats.TryGetValue((CharacterStat)key, out int current) || StatCollection.IsUnset(current))
                return false;
            double product = (double)current * (float)(percent / 100d);
            if (Math.Truncate(product) is < int.MinValue or > int.MaxValue)
                return false;
            delta = (int)product;
            return true;
        }

        internal bool AdmitModifier(Character owner, ItemSpell row)
        {
            if (_appliedModifiers == null || !row.TryReadInt(0, out int key) || !row.TryReadInt(1, out int amount))
                return false;
            if (row.Requirements.Count != 0)
            {
                var self = new RequirementSubject(s => owner.Stats.Get(s), owner.ResolveRequirement,
                    s => owner.Stats.Get(s, StatDetail.Base));
                if (EvaluateProgram(row.Requirements, new(self, self, self, LiteralVisualProfession: true)) != true)
                    return false;
            }

            if (row.Is(FunctionType.ChangeVariable))
            {
                if (row.Requirements.Count == 0)
                    _appliedModifiers.Add(row);
                else
                {
                    var admitted = row.Copy();
                    admitted.Requirements.Clear();
                    _appliedModifiers.Add(admitted);
                }
                return true;
            }

            if (row.Is(FunctionType.ModifyCurrentPercentage))
            {
                if (!TryScaleCurrent(row, owner.Stats, out amount))
                    return false;
            }
            else if (row.Is(FunctionType.ScalingModify))
            {
                int level = owner.Stats.Get(CharacterStat.Level, StatDetail.Base);
                if (StatCollection.IsUnset(level))
                    return false;
                amount = StatModifierSpells.ScaleByLevel(amount, level);
            }

            amount = StatModifierSpells.LimitLifeChange(owner.Stats, (CharacterStat)key, amount);
            var applied = row.Copy();
            applied.FunctionType = (int)FunctionType.Modify;
            applied.Arguments[1] = amount;
            applied.Requirements.Clear();
            applied.TickCount = 1;
            applied.TickInterval = 0;
            _appliedModifiers.Add(applied);
            return true;
        }

        /// <summary>
        /// Buff functions the target runs while the nano is up. Reapplied by every rebase,
        /// so a removed buff needs no inverse operation.
        /// </summary>
        public IReadOnlyList<ItemSpell> ModifierSpells
        {
            get
            {
                if (_appliedModifiers != null)
                    return _appliedModifiers;
                if (SpellList.TryGetValue(EventType.OnUse, out List<ItemSpell>? use))
                    return use;
                return SpellList.TryGetValue(EventType.OnWear, out List<ItemSpell>? wear) ? wear : [];
            }
        }

        /// <summary>
        /// The absorb layers this buff grants: ChangeVariable on an Absorb AC stat (238-246; 273386 gives 1334 to each of
        /// Projectile through Poison). The stat is the pool of damage of that type still absorbed. The owner adds the grant
        /// when the buff lands and takes back what is left of it when the buff leaves.
        /// </summary>
        public IEnumerable<(CharacterStat Stat, int Amount)> AbsorbGrants
        {
            get
            {
                IReadOnlyList<ItemSpell> spells = ModifierSpells;
                // ChangeVariable assigns a pool. Repeated assignments on one source
                // do not confer multiple independently spendable grants.
                HashSet<CharacterStat>? granted = null;
                for (int i = spells.Count - 1; i >= 0; i--)
                {
                    ItemSpell spell = spells[i];
                    if (!spell.Is(FunctionType.ChangeVariable)
                        || !spell.TryReadInt(0, out int statId) || !spell.TryReadInt(1, out int amount))
                        continue;

                    var stat = (CharacterStat)statId;
                    if (amount > 0 && IsAbsorbPool(stat) && (granted ??= new()).Add(stat))
                        yield return (stat, amount);
                }
            }
        }

        /// <summary>What is left of this buff's grant to <paramref name="stat"/>.</summary>
        public int AbsorbLeft(CharacterStat stat)
            => _absorbLeft != null && _absorbLeft.TryGetValue(stat, out int left) ? left : 0;

        internal void SetAbsorbLeft(CharacterStat stat, int left)
        {
            _absorbLeft ??= new Dictionary<CharacterStat, int>();
            _absorbLeft[stat] = Math.Max(0, left);
        }

        /// <summary>Takes up to <paramref name="amount"/> off what this buff has left for <paramref name="stat"/>; returns what it took.</summary>
        internal int SpendAbsorb(CharacterStat stat, int amount)
        {
            int left = AbsorbLeft(stat);
            int spent = Math.Min(left, amount);
            if (spent > 0)
                _absorbLeft![stat] = left - spent;
            return spent;
        }

        /// <summary>What is left of each absorb layer this buff granted, by stat. Null until it grants one.</summary>
        Dictionary<CharacterStat, int>? _absorbLeft;

        /// <summary>Functions to run once when the buff leaves NCU.</summary>
        public IReadOnlyList<ItemSpell> TerminateSpells
            => SpellList.TryGetValue(EventType.OnTerminate, out List<ItemSpell>? spells) ? spells : [];

        public static Buff Create(NanoSpell spell, Identity source, int nanoInstance, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(spell);

            if (!spell.IsBuff)
            {
                throw new InvalidOperationException(
                    "Nano " + spell.Id + " is not a buff and cannot occupy NCU.");
            }

            var buff = new Buff(spell, source, nanoInstance, ExpiryFrom(spell, nowUtc));
            // The land runs the initial hit.
            buff.SchedulePeriodic(nowUtc, nowUtc);
            return buff;
        }

        /// <summary>
        /// Rebuilds a persisted buff. The stored deadline is kept as-is, so time spent offline
        /// counts against the buff instead of being refunded on login.
        /// </summary>
        public static Buff Restore(NanoSpell spell, Identity source, int nanoInstance, DateTime expiresAtUtc)
        {
            ArgumentNullException.ThrowIfNull(spell);
            var buff = new Buff(spell, source, nanoInstance, expiresAtUtc);
            // Infer the cast time from the persisted expiry. Vital hits and child casts keep
            // their original phase and budget. Do not replay elapsed one-shot launches.
            DateTime landedUtc = expiresAtUtc.AddMilliseconds(-ClampedDuration(spell) * 10L);
            buff.SchedulePeriodic(DateTime.UtcNow, landedUtc, restoring: true);
            return buff;
        }

        internal static DateTime ExpiryFrom(NanoSpell spell, DateTime landedUtc)
            => landedUtc.AddMilliseconds(ClampedDuration(spell) * 10L);

        static int ClampedDuration(NanoSpell spell) => Math.Clamp(spell.DurationCentiseconds, 1, MaxDurationCentiseconds);

        public bool IsExpired(DateTime nowUtc) => DeathEffect == null && nowUtc >= ExpiresAtUtc;

        /// <summary>Remaining lifetime in centiseconds, floored at 0.</summary>
        public int RemainingCentiseconds(DateTime nowUtc)
        {
            if (DeathEffect != null)
                return ClampedDuration(this);
            double remaining = (ExpiresAtUtc - nowUtc).TotalMilliseconds / 10.0;
            if (remaining <= 0)
                return 0;

            return remaining >= MaxDurationCentiseconds ? MaxDurationCentiseconds : (int)remaining;
        }

        /// <summary>
        /// True when this buff may leave for <paramref name="reason"/>. Only an owner-driven
        /// cancel can be refused; expiry, replacement, death and playfield exit always win.
        /// </summary>
        public bool TryCancel(BuffRemovalReason reason)
            => reason != BuffRemovalReason.Cancelled || CanCancel;
    }
}
