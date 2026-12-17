namespace ZoneEngine_New.Core.Inventory.Dat
{
    using System.Collections.Generic;

    using AORebirth.Enums;

    using MsgPack;

    using SmokeLounge.AOtomation.Messaging.GameData;

    internal static class DatItemMapper
    {
        public static ItemTemplate ToTemplate(DatItemTemplate dat, string name)
        {
            Dictionary<EventType, List<ItemSpell>> spellList = ToSpellList(dat.Events, dat.Rdb?.Events);
            List<ItemAction> actions = ToActions(dat.Actions);

            return new ItemTemplate
            {
                Id = dat.ID,
                Name = name,
                Quality = dat.Quality > 0 ? dat.Quality : 1,
                Flags = dat.Flags,
                ItemType = dat.ItemType,
                DynelType = dat.DynelType,
                IsNanoProgram = dat.Rdb?.Nano != null,
                MultipleCount = dat.MultipleCount,
                Stats = ToCharacterStatMap(dat.Stats),
                Attack = ToCharacterStatMap(dat.Attack),
                Defend = ToCharacterStatMap(dat.Defend),
                SpellList = spellList,
                Actions = actions,
                Relations = dat.Relations != null ? new List<int>(dat.Relations) : new List<int>(),
                ShopInventory = ToShopInventory(dat.Rdb?.ShopInventory)
            };
        }

        /// <summary>The record's packed four-character hash as the text form the hash catalog is keyed by ("MAAI").</summary>
        private static string HashText(uint hash)
            => new string(new[] { (char)(hash >> 24), (char)((hash >> 16) & 0xff), (char)((hash >> 8) & 0xff), (char)(hash & 0xff) });

        private static IReadOnlyList<ShopInventoryEntry> ToShopInventory(List<DatShopItem>? lines)
        {
            if (lines == null || lines.Count == 0)
                return System.Array.Empty<ShopInventoryEntry>();

            var entries = new List<ShopInventoryEntry>(lines.Count);
            foreach (DatShopItem line in lines)
            {
                if (line == null || line.Hash == 0)
                    continue;
                entries.Add(new ShopInventoryEntry
                {
                    Hash = HashText(line.Hash),
                    MinQl = line.MinQl,
                    MaxQl = line.MaxQl,
                    Amount = line.Amount,
                    Regen = line.Regen,
                    Interval = line.Interval,
                    Chance = line.Chance
                });
            }

            return entries;
        }

        private static Dictionary<EventType, List<ItemSpell>> ToSpellList(List<DatEvent>? events,
            Dictionary<int, List<DatSpell>>? original)
        {
            var spellList = new Dictionary<EventType, List<ItemSpell>>();
            if (events == null)
                return spellList;

            foreach (DatEvent ev in events)
            {
                var spells = new List<ItemSpell>();
                if (ev.Functions != null)
                {
                    // The runtime projection omits SpellStat 35. Pair by event and
                    // occurrence, including identical duplicates. No selector is inferred.
                    List<DatSpell>? raw = null;
                    original?.TryGetValue((int)ev.EventType, out raw);
                    for (int i = 0; i < ev.Functions.Count; i++)
                    {
                        ItemSpell spell = ToSpell(ev.Functions[i]);
                        if (raw != null && raw.Count == ev.Functions.Count && raw[i].TypeId == spell.FunctionType
                            && raw[i].Stats.TryGetValue(35, out int metadata))
                            spell.Metadata35 = metadata;
                        spells.Add(spell);
                    }
                }

                if (spellList.TryGetValue(ev.EventType, out List<ItemSpell>? existing))
                    existing.AddRange(spells);
                else
                    spellList[ev.EventType] = spells;
            }

            return spellList;
        }

        private static List<ItemAction> ToActions(List<DatAction>? actions)
        {
            var result = new List<ItemAction>();
            if (actions == null)
                return result;

            foreach (DatAction action in actions)
                result.Add(ToAction(action));

            return result;
        }

        private static Dictionary<CharacterStat, int> ToCharacterStatMap(Dictionary<int, int>? source)
        {
            var result = new Dictionary<CharacterStat, int>();
            if (source == null)
                return result;

            foreach (KeyValuePair<int, int> pair in source)
                result[(CharacterStat)pair.Key] = pair.Value;

            return result;
        }

        private static ItemSpell ToSpell(DatFunction function)
        {
            var spell = new ItemSpell
            {
                FunctionType = function.FunctionType,
                Target = function.Target,
                TickCount = function.TickCount,
                TickInterval = function.TickInterval,
                Arguments = new List<object>(),
                Requirements = new List<ItemRequirement>()
            };

            if (function.Arguments?.Values != null)
            {
                foreach (MessagePackObject value in function.Arguments.Values)
                    spell.Arguments.Add(ToClr(value));
            }

            if (function.Requirements != null)
            {
                foreach (DatRequirement requirement in function.Requirements)
                    spell.Requirements.Add(ToRequirement(requirement));
            }

            return spell;
        }

        private static ItemAction ToAction(DatAction action)
        {
            var result = new ItemAction
            {
                ActionType = (int)action.ActionType,
                Requirements = new List<ItemRequirement>()
            };

            if (action.Requirements != null)
            {
                foreach (DatRequirement requirement in action.Requirements)
                    result.Requirements.Add(ToRequirement(requirement));
            }

            return result;
        }

        private static ItemRequirement ToRequirement(DatRequirement requirement)
        {
            return new ItemRequirement
            {
                ChildOperator = (int)requirement.ChildOperator,
                Operator = (int)requirement.Operator,
                StatNumber = requirement.Statnumber,
                Target = (int)requirement.Target,
                Value = requirement.Value
            };
        }

        private static object ToClr(MessagePackObject value)
        {
            if (value.IsArray)
            {
                IList<MessagePackObject> items = value.AsList();
                var list = new List<object>(items.Count);
                for (int i = 0; i < items.Count; i++)
                    list.Add(ToClr(items[i]));
                return list;
            }

            if (value.IsTypeOf<int>() == true)
                return value.AsInt32();
            if (value.IsTypeOf<float>() == true)
                return value.AsSingle();
            if (value.IsTypeOf<string>() == true)
                return value.AsString();
            return value.ToObject();
        }
    }
}
