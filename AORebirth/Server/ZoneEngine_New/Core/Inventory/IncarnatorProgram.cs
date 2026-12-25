namespace ZoneEngine_New.Core.Inventory;

using System.Collections.Generic;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>Native single-use crystal program. Row conditions belong to the catalog, including
/// extra comparisons on individual effects and the two exact-level variants.</summary>
internal sealed record IncarnatorProgram(IReadOnlyList<ItemSpell> Rows, int Template, int Nano, string Hash,
    int Level, int LifetimeSeconds, int SpawnIndex, int CastIndex)
{
    internal static bool TryRead(ItemTemplate item, out IncarnatorProgram program)
    {
        program = null!;
        if (!item.SpellList.TryGetValue(EventType.OnUse, out var rows) || rows.Count != 7)
            return false;

        int spawn = rows.FindIndex(row => row.Is(FunctionType.SpawnMonster2));
        if (spawn is not (1 or 5))
            return false;
        int cast = spawn - 1;
        if (!rows[cast].Is(FunctionType.CastNano) || rows[cast].ArgumentCount != 1
            || !rows[cast].TryReadInt(0, out int nano) || nano <= 0
            || rows[spawn].ArgumentCount != 3 || !rows[spawn].TryReadString(0, out string hash)
            || string.IsNullOrWhiteSpace(hash) || !rows[spawn].TryReadInt(1, out int level) || level <= 0
            || !rows[spawn].TryReadInt(2, out int lifetime) || lifetime <= 0
            || !rows[^1].Is(FunctionType.DestroyItem) || rows[^1].ArgumentCount != 0)
            return false;

        int template = 0, wrongTargetBranches = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            ItemSpell row = rows[i];
            bool text = i != spawn && i != cast && i != rows.Count - 1;
            if (row.TickCount != 1 || row.TickInterval != 0
                || row.Target != (int)(i == spawn && spawn == 5 ? ItemTarget.Target : ItemTarget.Wearer)
                || text && (!row.Is(FunctionType.SystemText) || row.ArgumentCount != 6
                    || !row.TryReadString(0, out string message) || string.IsNullOrEmpty(message)))
                return false;

            bool selected = false, matched = false;
            foreach (var requirement in row.Requirements)
            {
                if (requirement.Operator == (int)Operator.OnTarget)
                    selected = true;
                if (requirement.StatNumber != (int)CharacterStat.ACGItemTemplateID)
                    continue;
                if (!selected || matched || requirement.Value <= 0 || template != 0 && template != requirement.Value)
                    return false;
                if (text && requirement.Operator == (int)Operator.Unequal)
                    wrongTargetBranches++;
                else if (requirement.Operator != (int)Operator.EqualTo)
                    return false;
                template = requirement.Value;
                matched = true;
            }
            if (!matched)
                return false;
        }
        if (wrongTargetBranches != 1)
            return false;
        program = new(rows, template, nano, hash, level, lifetime, spawn, cast);
        return true;
    }

    internal int Evaluate(RequirementSubject actor, RequirementSubject target)
    {
        int mask = 0;
        var context = new ItemTemplate.RequirementContext(actor, actor, target, actor, LiteralVisualProfession: true);
        for (int i = 0; i < Rows.Count; i++)
        {
            bool? applies = ItemTemplate.EvaluateProgram(Rows[i].Requirements, context);
            if (applies == null)
                return 0;
            if (applies.Value)
                mask |= 1 << i;
        }
        return mask;
    }

    internal bool Admits(int mask) => (mask & (1 << SpawnIndex)) != 0
        && (mask & (1 << CastIndex)) != 0 && (mask & (1 << (Rows.Count - 1))) != 0;
}
