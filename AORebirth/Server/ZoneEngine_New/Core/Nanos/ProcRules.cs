namespace ZoneEngine_New.Core.Nanos
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Playfield;

    /// <summary>
    /// Weapon-hit procs. AddOffProc [chance %, nano] fires on a connecting weapon hit the holder makes; AddDefProc fires
    /// when a weapon hit connects with the holder. A proc lives on an active buff's OnUse (Ritualistic Touch 210353
    /// [25, 210341]), a worn item's OnWear (Ofab helmets' AddDefProc) or the swinging weapon's OnHit. A worn weapon's
    /// offensive procs only fire on that weapon's own hits. Each source rolls its own chance. A hostile proc nano lands
    /// on the opponent (210341 drains the struck target); any other lands on the proc's owner.
    /// </summary>
    internal static class ProcRules
    {
        readonly record struct WeaponProc(int Chance, int NanoId, ItemSpell? Registration = null);

        /// <summary>A connecting weapon hit: the attacker's offensive procs, then the defender's defensive ones.</summary>
        public static void OnWeaponHit(Character attacker, Character defender, Item? weapon, Func<int>? roll = null)
        {
            ArgumentNullException.ThrowIfNull(attacker);
            ArgumentNullException.ThrowIfNull(defender);
            if (attacker.IsDead || defender.IsDead || attacker.IsEvading || defender.IsEvading
                || ReferenceEquals(attacker, defender) || !ReferenceEquals(attacker.Playfield, defender.Playfield)
                || weapon is { PlayshiftSuppressed: true })
                return;

            Fire(attacker, defender, Collect(attacker, FunctionType.AddOffProc, weapon), roll);
            if (!attacker.IsDead && !defender.IsDead)
                Fire(defender, attacker, Collect(defender, FunctionType.AddDefProc, weapon: null), roll);
        }

        static List<WeaponProc>? Collect(Character holder, FunctionType kind, Item? weapon)
        {
            List<WeaponProc>? procs = null;
            IReadOnlyList<Buff> buffs = holder.Buffs;
            for (int i = 0; i < buffs.Count; i++)
                Add(buffs[i].SpellList, EventType.OnUse, kind, ref procs);

            if (holder is Player player && player.Inventory.IsHydrated)
            {
                // Items a playshift requirement holds off proc nothing.
                foreach (Item item in player.Inventory.Armor.Content.Values)
                    if (!item.PlayshiftSuppressed)
                        Add(item.SpellList, EventType.OnWear, kind, ref procs);
                foreach (Item item in player.Inventory.Implant.Content.Values)
                    if (!item.PlayshiftSuppressed)
                        Add(item.SpellList, EventType.OnWear, kind, ref procs);
                // Wielded weapons: defensive procs from any of them, offensive ones from the weapon that hit.
                foreach (Item item in player.Inventory.Equipment.Content.Values)
                {
                    if (item.PlayshiftSuppressed)
                        continue;
                    if (kind == FunctionType.AddDefProc || ReferenceEquals(item, weapon)
                        || (!item.IsWieldableCombatWeapon() && item.GetWeaponFlags() == WeaponFlags.None))
                        Add(item.SpellList, EventType.OnWear, kind, ref procs);
                }
            }
            else if (holder is NpcCharacter npc)
            {
                foreach (Item item in npc.Equipment.Content.Values)
                {
                    if (kind == FunctionType.AddDefProc || ReferenceEquals(item, weapon)
                        || (!item.IsWieldableCombatWeapon() && item.GetWeaponFlags() == WeaponFlags.None))
                        Add(item.SpellList, EventType.OnWear, kind, ref procs);
                }
            }

            if (kind == FunctionType.AddOffProc && weapon != null)
            {
                Add(weapon.SpellList, EventType.OnHit, kind, ref procs);
                AddSlot(holder, weapon, CharacterStat.ProcInitiative1, CharacterStat.ProcChance1, CharacterStat.ProcNano1, ref procs);
                AddSlot(holder, weapon, CharacterStat.ProcInitiative2, CharacterStat.ProcChance2, CharacterStat.ProcNano2, ref procs);
            }
            return procs;
        }

        // Effective stat slots already reflect ranks, stacking and suppression. Handedness
        // flags do not qualify an attack for a proc. Never add a second roll for an alias.
        static void AddSlot(Character holder, Item weapon, CharacterStat style, CharacterStat percent,
            CharacterStat child, ref List<WeaponProc>? procs)
        {
            int nanoId = holder.Stats.GetOrZero(child);
            if (nanoId <= 0 || procs?.Exists(proc => proc.NanoId == nanoId) == true)
                return;

            var allowed = (WeaponFlags)holder.Stats.GetOrZero(style);
            const WeaponFlags styles = WeaponFlags.Unarmed | WeaponFlags.Melee | WeaponFlags.Ranged;
            int chance = holder.Stats.GetOrZero(percent);
            if (chance is > 0 and <= 100 && (weapon.GetWeaponFlags() & allowed & styles) != 0)
                (procs ??= new()).Add(new WeaponProc(chance, nanoId));
        }

        static void Add(Dictionary<EventType, List<ItemSpell>> spellList, EventType eventType, FunctionType kind,
            ref List<WeaponProc>? procs)
        {
            if (!spellList.TryGetValue(eventType, out List<ItemSpell>? spells))
                return;

            for (int i = 0; i < spells.Count; i++)
            {
                ItemSpell spell = spells[i];
                if (!spell.Is(kind) || !spell.TryReadInt(0, out int first) || !spell.TryReadInt(1, out int second))
                    continue;

                // Native key 39 is the percent and key 10 is the program. Never infer a swap.
                if (first is > 0 and <= 100 && second > 0)
                    (procs ??= new()).Add(new WeaponProc(first, second, spell));
            }
        }

        static void Fire(Character holder, Character opponent, List<WeaponProc>? procs, Func<int>? roll)
        {
            if (procs == null)
                return;

            Playfield? playfield = holder.Playfield;
            IItemBuilder? items = playfield?.GetService<IItemBuilder>();
            IInventoryRepository? inventory = playfield?.GetService<IInventoryRepository>();
            if (items == null || inventory == null)
                return;

            DateTime now = DateTime.UtcNow;
            foreach (WeaponProc proc in procs)
            {
                if (holder.IsDead || opponent.IsDead)
                    break;
                if (proc.Registration is { Requirements.Count: > 0 } row
                    && ItemTemplate.EvaluateProgram(row.Requirements,
                        ItemTemplate.EffectContext(holder, holder, opponent, null, row.Requirements)) != true)
                    continue;
                if (!NanoCastFunctions.TryResolveChild(items, proc.NanoId, out var nano) || nano == null
                    || !RollPercent(proc.Chance, roll))
                    continue;

                // A stat slot may name an exclusively wearer-directed heal even though
                // the child carries a hostile flag. This does not redirect weapon registrations.
                if (proc.Registration?.ProcOnHolder == true || (proc.Registration == null && IsWearerHeal(nano)))
                    NanoRuntime.TryApplyHolderProc(holder, nano, inventory, items, now);
                else
                    NanoRuntime.ApplyChild(holder, nano.IsHostile ? opponent : holder, nano, items, inventory, now);
            }
        }

        internal static bool RollPercent(int percent, Func<int>? roll = null)
            // One 0..99 sample per eligible registration, including guaranteed registrations.
            => percent > 0 && (roll?.Invoke() ?? Random.Shared.Next(100)) < percent;

        static bool IsWearerHeal(NanoSpell nano)
            => nano.SpellList.Count == 1 && nano.SpellList.TryGetValue(EventType.OnUse, out var rows)
                && rows.Count > 0 && rows.TrueForAll(static row => row.Is(FunctionType.Hit)
                    && row.Target == (int)ItemTarget.Wearer && row.TryReadInt(0, out int stat)
                    && stat == (int)CharacterStat.Health && row.TryReadInt(1, out int min) && min > 0
                    && row.TryReadInt(2, out int max) && max >= min);
    }
}
