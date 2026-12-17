namespace ZoneEngine_New.Core.Entities
{
    using System;
    using System.Collections.Generic;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    public enum StatDetail
    {
        Base,
        Bonus,
        Full
    }

    internal sealed class StatValue
    {
        private int _base;
        private int _bonus;

        public StatValue()
        {
        }

        internal StatValue(int @base, int bonus)
        {
            Base = @base;
            Bonus = bonus;
        }

        internal int Base
        {
            get => _base;
            set
            {
                _base = value;
                Full = _base + _bonus;
            }
        }

        internal int Bonus
        {
            get => _bonus;
            set
            {
                _bonus = value;
                Full = _base + _bonus;
            }
        }

        internal int Full { get; private set; }

        // Part of Bonus produced by percentage scaling and trickle. Native mode 3
        // includes direct adjustments only. This is rebuilt, never persisted.
        internal int DerivedBonus { get; set; }
        internal int Percentage { get; set; }

        // G+6427f and +65a27. One binary32 multiplier on the stored value.
        internal int PercentageDelta(int percent)
        {
            float factor = (float)(unchecked(100 + percent) / 100d);
            return factor == 0 || factor == 1 ? 0 : unchecked((int)((double)Base * factor) - Base);
        }
    }

    /// <summary>
    /// Base/bonus/full stat store for dynels. Applies values from Stat, FullCharacter, and SCFU messages.
    /// </summary>
    public class StatCollection
    {
        readonly Dictionary<CharacterStat, StatValue> _values = new();
        readonly HashSet<CharacterStat> _dirty = new();

        public event Action<CharacterStat, int, int, bool>? StatChanged;

        /// <summary>Raised when a stored (base) value changes; bonus-only changes never raise it.</summary>
        public event Action<CharacterStat>? BaseChanged;

        public static bool IsUnset(int value) => value == (int)CharacterStat.Unset;

        /// <summary>
        /// Runtime stats rebuilt every session and never stored: fight bookkeeping, taken pet slots, the
        /// equipped weapon type criteria the client derives from the weapon page, the playfield-entry flags
        /// (Character.OnEnteredPlayfield), and the vitals. Max health and max nano are recomputed on rebase, and
        /// current health and nano are set from the stored PercentRemainingHealth / PercentRemainingNano, so a stale
        /// or buff-inflated value is never loaded back. Critical Increase is the fixed Character.BaseCriticalIncrease
        /// plus what gear, buffs and perks give it on rebase, so a stored value can never stack up crit.
        /// </summary>
        public static bool IsRuntimeOnly(CharacterStat stat)
            => stat is CharacterStat.NumberOfFightingOpponents or CharacterStat.Pets
                or CharacterStat.EquippedWeapons or CharacterStat.EquippedRHWeapon or CharacterStat.WaitState
                or CharacterStat.CharState or CharacterStat.XPKillRange or CharacterStat.LastPerkResetTime
                or CharacterStat.PlayfieldType or CharacterStat.ExpansionPlayfield or CharacterStat.PlayfieldProxy
                or CharacterStat.Health or CharacterStat.CurrentNano
                or CharacterStat.MaxHealth or CharacterStat.MaxNanoEnergy
                or CharacterStat.CriticalIncrease;

        /// <summary>Server bookkeeping stats the client never receives.</summary>
        public static bool IsServerOnly(CharacterStat stat)
            => stat is CharacterStat.UsedIP or CharacterStat.MissionBits19 or CharacterStat.MissionBits20
                or CharacterStat.DebugFlags or CharacterStat.DeathXpPool or CharacterStat.DeathSkPool or CharacterStat.SavedSk
                // The save point (Player.StoreSavePoint): live never sends these (ResurrectDest stays unset).
                or CharacterStat.ResurrectDest or CharacterStat.SavePointY or CharacterStat.SavePointX
                or CharacterStat.SavePointZ;

        /// <summary>
        /// The value the client is sent for a stat, when it is not simply the stored base (a player's IP is sent as
        /// what is left to spend). Null for every other stat.
        /// </summary>
        public Func<CharacterStat, int?>? WireValueOverride { get; set; }

        /// <summary>The value the client is sent for <paramref name="stat"/>: the override, else the base.</summary>
        public int WireValue(CharacterStat stat) => WireValueOverride?.Invoke(stat) ?? Get(stat, StatDetail.Base);

        /// <summary>Queues <paramref name="stat"/> for the next StatMessage although its base did not change.</summary>
        public void MarkDirty(CharacterStat stat)
        {
            if (!IsServerOnly(stat))
                _dirty.Add(stat);
        }

        /// <summary>
        /// Maps the Unset sentinel to 0; leaves all other values unchanged.
        /// Use when a raw int may already hold Unset (e.g. item template stats).
        /// </summary>
        public static int Normalize(int value) => IsUnset(value) ? 0 : value;

        public bool TryGetValue(CharacterStat stat, out int value, StatDetail detail = StatDetail.Full)
        {
            if (!_values.TryGetValue(stat, out StatValue? statValue))
            {
                value = (int)CharacterStat.Unset;
                return false;
            }

            value = GetDetail(statValue, detail);
            return true;
        }

        public int Get(CharacterStat stat, StatDetail detail = StatDetail.Full)
            => _values.TryGetValue(stat, out StatValue? statValue) ? GetDetail(statValue, detail) : (int)CharacterStat.Unset;

        /// <summary>
        /// Returns the stat value, or 0 when absent / Unset.
        /// Prefer this for quantities where Unset is not a meaningful value.
        /// Keep <see cref="Get"/> + <see cref="IsUnset"/> when absence must be distinguished from zero
        /// (identities, optional wire fields, special defaults).
        /// </summary>
        public int GetOrZero(CharacterStat stat, StatDetail detail = StatDetail.Full)
            => Normalize(Get(stat, detail));

        /// <summary>
        /// Returns the stat value floored to at least 1 (absent / Unset / 0 / negative → 1).
        /// Use for level/quality-style quantities that must never be below 1.
        /// </summary>
        public int GetOrOne(CharacterStat stat, StatDetail detail = StatDetail.Full)
        {
            int value = GetOrZero(stat, detail);
            return value < 1 ? 1 : value;
        }

        public IEnumerable<(CharacterStat Stat, int Base, int Bonus, int Full)> GetEntries()
        {
            foreach (KeyValuePair<CharacterStat, StatValue> pair in _values)
                yield return (pair.Key, pair.Value.Base, pair.Value.Bonus, pair.Value.Full);
        }

        internal int GetWithoutDerivedBonus(CharacterStat stat)
            => _values.TryGetValue(stat, out var cell) ? cell.Full - cell.DerivedBonus : (int)CharacterStat.Unset;

        public void Set(CharacterStat stat, int value, StatDetail detail = StatDetail.Base, bool dirty = false)
            => Set(stat, value, detail, dirty, derivedBonus: 0);

        void Set(CharacterStat stat, int value, StatDetail detail, bool dirty, int derivedBonus, int percentage = 0)
        {
            bool isInitialSet = !_values.TryGetValue(stat, out StatValue? existing);
            existing ??= new StatValue();

            int previousFull = existing.Full;
            int previousBase = existing.Base;

            if (detail == StatDetail.Bonus)
            {
                existing.Bonus = value;
                existing.DerivedBonus = derivedBonus;
                existing.Percentage = percentage;
            }
            else if (existing.Percentage != 0)
            {
                int old = existing.PercentageDelta(existing.Percentage);
                existing.Base = value;
                int difference = existing.PercentageDelta(existing.Percentage) - old;
                existing.DerivedBonus += difference;
                existing.Bonus += difference;
            }
            else
                existing.Base = value;

            if (!isInitialSet && previousFull == existing.Full && previousBase == existing.Base)
                return;

            _values[stat] = existing;
            // Client recomputes full from base + gear/buffs; only base changes go on the wire.
            if (dirty && previousBase != existing.Base)
                _dirty.Add(stat);

            StatChanged?.Invoke(stat, previousFull, existing.Full, isInitialSet);
            if (previousBase != existing.Base || (isInitialSet && detail != StatDetail.Bonus))
                BaseChanged?.Invoke(stat);
        }

        public void AddBonus(CharacterStat stat, int delta, bool dirty = false)
            => AddBonus(stat, delta, dirty, derived: false);

        internal void AddDerivedBonus(CharacterStat stat, int delta, bool dirty = false)
            => AddBonus(stat, delta, dirty, derived: true);

        void AddBonus(CharacterStat stat, int delta, bool dirty, bool derived)
        {
            if (delta == 0)
                return;

            _values.TryGetValue(stat, out var cell);
            int bonus = Normalize(cell?.Bonus ?? 0) + delta;
            int computed = (cell?.DerivedBonus ?? 0) + (derived ? delta : 0);
            Set(stat, bonus, StatDetail.Bonus, dirty, computed, cell?.Percentage ?? 0);
        }

        internal void AddPercentage(CharacterStat stat, int percent)
        {
            if (percent == 0)
                return;

            if (!_values.TryGetValue(stat, out var cell))
                cell = new StatValue();
            int total = unchecked(cell.Percentage + percent);
            int change = cell.PercentageDelta(total) - cell.PercentageDelta(cell.Percentage);
            Set(stat, cell.Bonus + change, StatDetail.Bonus, false, cell.DerivedBonus + change, total);
        }

        public void ClearBonuses(bool dirty = false)
        {
            if (_values.Count == 0)
                return;

            var stats = new List<CharacterStat>(_values.Keys);
            for (int i = 0; i < stats.Count; i++)
            {
                CharacterStat stat = stats[i];
                if (_values.TryGetValue(stat, out var cell) && cell.Bonus == 0 && cell.DerivedBonus == 0 && cell.Percentage == 0)
                    continue;

                Set(stat, 0, StatDetail.Bonus, dirty);
            }
        }

        /// <summary>
        /// Takes ownership of all dirty stats (latest base values) and clears the dirty set.
        /// The client applies gear/buff modifiers and derives full values itself.
        /// </summary>
        public GameTuple<CharacterStat, uint>[] DrainDirty()
        {
            if (_dirty.Count == 0)
                return [];

            var drained = new List<GameTuple<CharacterStat, uint>>(_dirty.Count);
            foreach (CharacterStat stat in _dirty)
            {
                if (IsServerOnly(stat))
                    continue;

                drained.Add(new GameTuple<CharacterStat, uint>
                {
                    Value1 = stat,
                    Value2 = (uint)WireValue(stat)
                });
            }

            _dirty.Clear();
            return drained.ToArray();
        }

        /// <summary>Drops a single dirty flag without emitting a StatMessage for it.</summary>
        public void ClearDirty(CharacterStat stat) => _dirty.Remove(stat);

        /// <summary>
        /// Removes a stat entirely, so it is neither saved nor sent. Used where a stored zero would still be a value
        /// (an orgless character has no Clan or ClanLevel).
        /// </summary>
        public void Remove(CharacterStat stat)
        {
            if (!_values.Remove(stat))
                return;

            _dirty.Remove(stat);
            BaseChanged?.Invoke(stat);
        }

        static int GetDetail(StatValue statValue, StatDetail detail) => detail switch
        {
            StatDetail.Base => statValue.Base,
            StatDetail.Bonus => statValue.Bonus,
            _ => statValue.Full,
        };
    }
}
