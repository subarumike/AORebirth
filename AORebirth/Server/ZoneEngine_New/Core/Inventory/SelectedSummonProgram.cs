namespace ZoneEngine_New.Core.Inventory;

using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>The native single spawn and matching consume sequence bound to a selected object template.</summary>
internal readonly record struct SelectedSummonProgram(int TargetTemplateId, string Hash, int Level, int LifetimeSeconds)
{
    internal static bool TryRead(ItemTemplate template, out SelectedSummonProgram program)
    {
        program = default;
        if (!template.SpellList.TryGetValue(EventType.OnUse, out var rows) || rows.Count != 2)
            return false;

        ItemSpell spawn = rows[0], consume = rows[1];
        if (!spawn.Is(FunctionType.SpawnMonster2) || spawn.Target != (int)ItemTarget.Target
            || !consume.Is(FunctionType.DestroyItem) || consume.Target != (int)ItemTarget.Wearer
            || spawn.TickCount != 1 || consume.TickCount != 1 || spawn.TickInterval != 0 || consume.TickInterval != 0
            || spawn.ArgumentCount != 3 || consume.ArgumentCount != 0
            || !TryTarget(spawn, out int target) || !TryTarget(consume, out int consumeTarget) || consumeTarget != target
            || !spawn.TryReadString(0, out string hash) || string.IsNullOrWhiteSpace(hash)
            || !spawn.TryReadInt(1, out int level) || level <= 0
            || !spawn.TryReadInt(2, out int lifetime) || lifetime <= 0)
            return false;

        program = new SelectedSummonProgram(target, hash, level, lifetime);
        return true;
    }

    static bool TryTarget(ItemSpell spell, out int template)
    {
        template = 0;
        if (spell.Requirements is not
            [
                { Operator: (int)Operator.OnTarget, ChildOperator: 0, StatNumber: 0, Value: 0 },
                { Operator: (int)Operator.EqualTo, ChildOperator: 0, StatNumber: (int)CharacterStat.ACGItemTemplateID, Value: > 0 } match
            ])
            return false;
        template = match.Value;
        return true;
    }
}
