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
                ActionSkills = ReadActionSkills(dat.Rdb, spellList),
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

        // SkillPst is independent of action criteria and the event lists. Attack
        // and defense already have dedicated weighted projections. Keep the
        // remaining vectors ordered, including repeated keys.
        private static IReadOnlyDictionary<int, ItemTemplate.ActionSkill[]>? ReadActionSkills(
            DatRdbTemplate? rdb, Dictionary<EventType, List<ItemSpell>> spells)
        {
            Dictionary<int, ItemTemplate.ActionSkill[]>? table = null;
            if (rdb?.SkillPstLists != null)
            {
                foreach (var (action, pairs) in rdb.SkillPstLists)
                {
                    if (action is < 1 or > 199 or 12 or 13 || pairs.Count == 0)
                        continue;
                    (table ??= new())[action] = pairs.ConvertAll(p => new ItemTemplate.ActionSkill(p.Key, p.Value)).ToArray();
                }
            }
            // Prepare the entire unconditional Init program once. If there is
            // any conditional pair, defer the whole vector to the holder so
            // that a later unconditional write still wins in file order.
            if (spells.TryGetValue(EventType.OnActivate, out var init) && !ItemTemplate.NeedsActionHolder(init))
            {
                foreach (var row in init)
                {
                    if (!row.Is(FunctionType.AddSkill) || !row.TryReadInt(0, out int action) || action is < 1 or > 199)
                        continue;
                    table ??= new();
                    var pairs = table.TryGetValue(action, out var existing)
                        ? new List<ItemTemplate.ActionSkill>(existing) : new List<ItemTemplate.ActionSkill>();
                    ItemTemplate.ApplyActionSkill(pairs, row);
                    table[action] = pairs.ToArray();
                }
            }
            return table;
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
                        if (raw != null && raw.Count == ev.Functions.Count && raw[i].TypeId == spell.FunctionType)
                        {
                            var fields = raw[i].Stats;
                            if (fields.TryGetValue(35, out int metadata))
                                spell.Metadata35 = metadata;
                            ReadSpawnPlacement(spell, fields);
                            // The old positional export stops after Action and Stat.
                            // Never infer Value from a lock duration or a neighbouring row.
                            if (spell.Is(FunctionType.AddSkill) && spell.ArgumentCount == 2
                                && fields.TryGetValue(55, out int action) && spell.TryReadInt(0, out int a) && a == action
                                && fields.TryGetValue(0, out int stat) && spell.TryReadInt(1, out int s) && s == stat
                                && fields.TryGetValue(39, out int value))
                                spell.Arguments.Add(value);
                        }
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

        private static void ReadSpawnPlacement(ItemSpell spell, Dictionary<int, int> fields)
        {
            if (!spell.Is(FunctionType.SpawnMonster2) || spell.TickCount < 1 || spell.ArgumentCount != 3)
                return;

            // The compiled argument list ends at TimeExist. The original spell retains
            // the offset and selectors. Require both representations to identify the same
            // native program before exposing the extra operands to the caller.
            const int placementMode = 80001;
            const int noExpiry = -1;
            if (!spell.TryReadString(0, out string hash) || !fields.TryGetValue(77, out int packed)
                || hash != HashText(unchecked((uint)packed))
                || !spell.TryReadInt(1, out int level) || !Matches(84, level)
                || !spell.TryReadInt(2, out int timeExist) || !Matches(72, timeExist)
                || !Matches(102, 0) || !Matches(103, 0)
                || !fields.TryGetValue(28, out int x) || !fields.TryGetValue(29, out int y)
                || !fields.TryGetValue(30, out int z))
                return;

            // Instant wearer-relative summons also have a zero-selector form. Keep the native
            // operands distinct from absent metadata and from absolute or delayed placements.
            if (spell.Target == (int)ItemTarget.Wearer && spell.TickCount == 1 && spell.TickInterval == 0
                && timeExist == noExpiry && x == 0 && y == 0 && z == 0 && Matches(73, 0) && Matches(81, 0)
                && Matches(3, 1) && Matches(4, 0) && Matches(32, spell.Target) && Matches(35, 9))
            {
                spell.AtWearerOrigin = true;
                return;
            }

            if (spell.Target == (int)ItemTarget.Target && spell.TickCount == 1 && spell.TickInterval == 0
                && (timeExist == noExpiry || timeExist > 0) && Matches(81, placementMode)
                && Matches(3, 1) && Matches(4, 0) && Matches(32, spell.Target) && Matches(35, 9)
                && (Matches(73, 0) || Matches(73, 1)))
            {
                spell.TargetSummonPlacement = (x, y, z, Matches(73, 1));
                return;
            }
            if (spell.Target != (int)ItemTarget.Wearer || spell.TickInterval == 0
                || !(timeExist == noExpiry && Matches(81, placementMode)
                    || timeExist > 0 && spell.TickCount == 1 && Matches(81, 0)))
                return;

            if (spell.TickCount > 1 && Matches(73, 0))
            {
                spell.RepeatedSpawnOffset = (x, y, z);
            }
            else if (spell.TickCount == 1 && Matches(73, 1) && Matches(3, 1)
                && Matches(4, unchecked((int)spell.TickInterval)) && Matches(32, spell.Target) && Matches(35, 9))
            {
                // Original absolute SpawnMonster2 coordinates, independently observed on retail death programs.
                spell.AbsoluteSpawnPosition = (x, y, z);
            }

            bool Matches(int operand, int expected) => fields.TryGetValue(operand, out int actual) && actual == expected;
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
