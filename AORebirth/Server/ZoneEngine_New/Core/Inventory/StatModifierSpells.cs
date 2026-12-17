namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;

    /// <summary>
    /// Applies passive stat and shape functions as stat bonuses.
    /// Shared by worn equipment and active nano buffs: both are declarative bonuses that
    /// a rebase recomputes from scratch, never incremental edits.
    /// </summary>
    public static class StatModifierSpells
    {
        /// <param name="overEquipLevel">The source item's over-equipped level (<see cref="Inventory.OverEquip"/>); it scales Modify only.</param>
        public static void Apply(IReadOnlyList<ItemSpell> spells, StatCollection stats, int overEquipLevel = 0,
            Func<ItemRequirement, bool?>? resolve = null)
            => ApplyCore(spells, stats, overEquipLevel, resolve, evaluated: false);

        // ExecuteSpell already evaluated this row with the live caster, target and event roll.
        // Replaying against stats alone would change its subjects and could discard a valid effect.
        internal static void ApplyEvaluated(ItemSpell spell, StatCollection stats)
            => ApplyCore([spell], stats, 0, null, evaluated: true);

        static void ApplyCore(IReadOnlyList<ItemSpell> spells, StatCollection stats, int overEquipLevel,
            Func<ItemRequirement, bool?>? resolve, bool evaluated)
        {
            if (spells == null || stats == null)
                return;

            var subject = new RequirementSubject(stat => stats.Get(stat), resolve);
            var context = new ItemTemplate.RequirementContext(subject, null, null, LiteralVisualProfession: true);
            // Each OnWear invocation owns one item's replacement amounts.
            Dictionary<CharacterStat, int>? replacements = overEquipLevel > 0 ? new() : null;
            for (int i = 0; i < spells.Count; i++)
            {
                ItemSpell spell = spells[i];
                bool shape = spell.Is(FunctionType.MonsterShape);
                bool setFlag = spell.Is(FunctionType.SetFlag);
                bool changeVariable = spell.Is(FunctionType.ChangeVariable);
                bool percentage = spell.Is(FunctionType.ModifyPercentage);
                bool canFly = spell.Is(FunctionType.CanFly);
                if (!shape && !setFlag && !changeVariable && !percentage && !canFly
                    && !spell.Is(FunctionType.Modify) && !spell.Is(FunctionType.ScalingModify)
                    && !spell.Is(FunctionType.Skill))
                    continue;
                if (!evaluated && ItemTemplate.EvaluateProgram(spell.Requirements, context) != true)
                    continue;
                if (canFly)
                {
                    // CanFly (no arguments; hoverboards, Sparrow Flight, Yalmahas, wings): IsVehicle reads 1 while the
                    // nano runs or the item is worn. CharacterMotor's flight authority reads it, so the client's switch
                    // to Fly is accepted only then and is undone when the source goes.
                    stats.Set(CharacterStat.IsVehicle, 1 - stats.GetOrZero(CharacterStat.IsVehicle, StatDetail.Base),
                        StatDetail.Bonus);
                    continue;
                }
                if (shape)
                {
                    if (spell.TryReadInt(0, out int monsterData))
                        stats.Set(CharacterStat.MonsterData,
                            monsterData - stats.GetOrZero(CharacterStat.MonsterData, StatDetail.Base),
                            StatDetail.Bonus);
                    continue;
                }

                if (setFlag)
                {
                    ApplySetFlag(spell, stats);
                    continue;
                }

                if (changeVariable)
                {
                    ApplyChangeVariable(spell, stats);
                    continue;
                }

                if (percentage)
                {
                    ApplyModifyPercentage(spell, stats);
                    continue;
                }
                if (!TryReadModify(spell, out CharacterStat stat, out int delta))
                    continue;
                // Health is current hit points. Folding a worn Modify into the bonus
                // layer makes a hit write that bonus back as base, and the client adds it again.
                if (stat == CharacterStat.Cash || stat == CharacterStat.Health)
                    continue;

                if (spell.Is(FunctionType.Modify))
                    delta = Inventory.OverEquip.ScaleModifier(stat, delta, overEquipLevel, replacements);
                else if (spell.Is(FunctionType.ScalingModify))
                {
                    int level = stats.Get(CharacterStat.Level, StatDetail.Base);
                    if (StatCollection.IsUnset(level))
                        continue;
                    delta = ScaleByLevel(delta, level);
                }

                stats.AddBonus(stat, LimitLifeChange(stats, stat, delta), dirty: true);
            }
        }

        /// <summary>
        /// ScalingModify {stat, value}: value is the amount at level 200, scaled linearly by the holder's level. The
        /// client shows Supressive Horde 248182's 200 damage as 220 at level 220, and 293685's 1000 Max Health/Nano as
        /// 1100. Truncates toward zero.
        /// </summary>
        internal static int ScaleByLevel(int value, int level)
            => (int)((long)value * level / ScalingModifyReferenceLevel);

        const int ScalingModifyReferenceLevel = 200;

        // +64a0e measures the admitted amount after the stat-1 minimum.
        // An uninitialized player gets its first computed maximum after this pass.
        internal static int LimitLifeChange(StatCollection stats, CharacterStat stat, int delta)
        {
            if (stat != CharacterStat.MaxHealth || delta >= 0)
                return delta;
            int life = stats.GetWithoutDerivedBonus(stat);
            return life > 0 && !StatCollection.IsUnset(life) ? Math.Max(1 - life, delta) : delta;
        }

        static void ApplySetFlag(ItemSpell spell, StatCollection stats)
        {
            if (!spell.TryReadInt(0, out int statId) || !spell.TryReadInt(1, out int bitIndex)
                || bitIndex < 0 || bitIndex > 31)
                return;

            var stat = (CharacterStat)statId;
            int bit = 1 << bitIndex;
            int currentFull = stats.GetOrZero(stat);
            int @base = stats.GetOrZero(stat, StatDetail.Base);
            int desired = currentFull | bit;
            stats.Set(stat, desired - @base, StatDetail.Bonus);
        }

        /// <summary>
        /// ChangeVariable {stat, value}: the stat reads <c>value</c> while the source is active
        /// (e.g. False Profession sets VisualProfession). Held in the bonus layer so it drops with the buff.
        /// </summary>
        static void ApplyChangeVariable(ItemSpell spell, StatCollection stats)
        {
            if (!TryReadModify(spell, out CharacterStat stat, out int value))
                return;
            // An absorb layer (238-246) is a pool the character spends; the buff grants and revokes it
            // (Character.GrantAbsorbs), so a rebase must not fill it back up.
            if (stat == CharacterStat.Cash || stat == CharacterStat.Health || Helpers.DamageCalculator.IsAbsorbStat(stat))
                return;

            stats.Set(stat, value - stats.GetOrZero(stat, StatDetail.Base), StatDetail.Bonus);
        }

        /// <summary>
        /// ModifyPercentage accumulates in the actor's percentage map. The single
        /// scaled base is truncated before trickle and direct additions.
        /// </summary>
        static void ApplyModifyPercentage(ItemSpell spell, StatCollection stats)
        {
            if (!TryReadModify(spell, out CharacterStat stat, out int percent) || percent == 0)
                return;
            if (stat == CharacterStat.Cash || stat == CharacterStat.Health)
                return;

            stats.AddPercentage(stat, percent);
        }

        /// <summary>Total flat Modify these functions add to <paramref name="stat"/>.</summary>
        public static int SumModify(IReadOnlyList<ItemSpell> spells, CharacterStat stat)
        {
            int total = 0;
            foreach (ItemSpell spell in spells)
            {
                if (TryReadModify(spell, out CharacterStat modified, out int delta) && modified == stat)
                    total += delta;
            }

            return total;
        }

        static bool TryReadModify(ItemSpell spell, out CharacterStat stat, out int delta)
        {
            stat = default;
            delta = 0;
            if (!spell.TryReadInt(0, out int statId) || !spell.TryReadInt(1, out delta))
                return false;

            stat = (CharacterStat)statId;
            return true;
        }
    }
}
