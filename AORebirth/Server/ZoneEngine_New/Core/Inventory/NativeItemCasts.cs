namespace ZoneEngine_New.Core.Inventory;

using System.Collections.Generic;
using System.IO;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Nanos;

/// <summary>A placed item's OnEnter casts a stronger program on the same line for its wearer.</summary>
public sealed record ContactReplacement(int SourceId, int RunningId, int ResultId)
{
    internal void Bind(IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        if (!templates.TryGetValue(SourceId, out var item) || item.IsNanoProgram
            || item.Actions.Find(a => a.ActionType == (int)ActionType.ToUse)?.Requirements is not
                [{ StatNumber: (int)CharacterStat.NPCFamily, Operator: (int)Operator.EqualTo, Value: 0 }]
            || item.SpellList.Count != 1 || !item.SpellList.TryGetValue(EventType.OnEnter, out var entry)
            || entry is not [var cast] || !cast.Is(FunctionType.CastNano)
            || cast.Target != (int)ItemTarget.Wearer || cast.TickCount != 1 || cast.TickInterval != 0
            || !cast.TryReadInt(0, out int id) || id != ResultId
            || cast.Requirements is not [{ Operator: (int)Operator.HasRunningNano } running] || running.Value != RunningId
            || !templates.TryGetValue(RunningId, out var before) || !before.IsNanoProgram
            || !templates.TryGetValue(ResultId, out var after) || !after.IsNanoProgram
            || NanoSpell.From(before) is not { IsBuff: true, NanoStrain: > 0 } oldNano
            || NanoSpell.From(after) is not { IsBuff: true, DurationCentiseconds: > 0 } replacement
            || oldNano.NanoStrain != replacement.NanoStrain || oldNano.StackingOrder >= replacement.StackingOrder)
            throw new InvalidDataException($"Invalid OnEnter replacement on {SourceId}.");
        item.ReplacesNanoOnEntry = true;
    }
}

/// <summary>A held self program with a single native summon. An actor successor starts an area cast.</summary>
public sealed record NpcDeathSummon(int HolderId, int SuccessorCastId = 0, int DeviceId = 0)
{
    internal void Bind(IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        if (HolderId <= 0 || SuccessorCastId < 0 || DeviceId < 0 || (SuccessorCastId == 0) == (DeviceId == 0)
            || HolderId == SuccessorCastId
            || !templates.TryGetValue(HolderId, out var holder) || !holder.IsNanoProgram
            || NanoSpell.From(holder) is not { IsBuff: true, CanCancel: false, DurationCentiseconds: > 0 }
            || holder.SpellList.Count != 1 || !holder.SpellList.TryGetValue(EventType.OnTerminate, out var end)
            || end is not [{ Target: (int)ItemTarget.Wearer, TickCount: 1, TickInterval: 0, Metadata35: 9,
                Requirements.Count: 0 } spawn]
            || !spawn.TryReadString(0, out string hash) || string.IsNullOrWhiteSpace(hash)
            || !spawn.TryReadInt(1, out int level) || level <= 0)
            throw new InvalidDataException($"Invalid native death program {HolderId}.");

        if (DeviceId > 0)
        {
            if (!ItemUseFunctions.IsWorldItemSpawn(spawn)
                || !spawn.TryReadInt(2, out int minimum) || minimum != 0
                || !spawn.TryReadInt(4, out int mode) || mode != 0
                || !spawn.TryReadInt(5, out int x) || x != 0
                || !spawn.TryReadInt(6, out int y) || y != 0
                || !spawn.TryReadInt(7, out int z) || z != 0
                || !templates.TryGetValue(DeviceId, out var device) || device.IsNanoProgram
                || device.DynelType != (int)IdentityType.Terminal || device.Quality != level
                || !device.SpellList.TryGetValue(EventType.OnUse, out var use) || use is not [var move]
                || !move.Is(FunctionType.Teleport) || move.Target != (int)ItemTarget.Wearer
                || move.ArgumentCount != 4 || !move.TryReadInt(3, out int destination) || destination != 0)
                throw new InvalidDataException($"Invalid corpse device on {HolderId}.");
            move.PublishLocalDestination = true;
            spawn.DeathSummon = this;
            return;
        }

        if (!spawn.AtWearerOrigin || !templates.TryGetValue(SuccessorCastId, out var cast) || !cast.IsNanoProgram
            || NanoSpell.From(cast).IsBuff || cast.SpellList.Count != 1
            || !cast.SpellList.TryGetValue(EventType.OnUse, out var rows) || rows.Count == 0)
            throw new InvalidDataException($"Invalid native NPC death summon {HolderId}.");

        foreach (var row in rows)
        {
            if (!row.Is(FunctionType.AreaCastNano) || row.Target != (int)ItemTarget.Wearer
                || row.TickCount != 1 || row.TickInterval != 0 || row.ArgumentCount != 2
                || !row.TryReadInt(0, out int id) || !row.TryReadInt(1, out int radius) || radius <= 0
                || !templates.TryGetValue(id, out var child) || !child.IsNanoProgram
                || !child.Actions.Exists(action => action.ActionType == (int)ActionType.ToUse))
                throw new InvalidDataException($"Invalid native successor area cast {SuccessorCastId}.");
            child.CheckAreaRecipient = true;
            row.PublishAreaRecipients = true;
        }
        spawn.DeathSummon = this;
    }
}

/// <summary>One equipped NPC item starts a timed self buff whose native area pulses own the hit and its criteria.</summary>
public sealed record NpcSpawnAura(int SourceId, int ControllerId, int PulseId)
{
    internal void Bind(IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        if (!templates.TryGetValue(SourceId, out var item) || item.IsNanoProgram
            || item.Actions.Find(a => a.ActionType == (int)ActionType.ToWield)?.Requirements is not
                [{ StatNumber: (int)CharacterStat.NPCFamily, Operator: (int)Operator.GreaterThan, Value: 0 }]
            || item.SpellList.Count != 1 || !item.SpellList.TryGetValue(EventType.OnUse, out var use)
            || use is not [var cast] || !cast.Is(FunctionType.CastNano) || cast.Target != (int)ItemTarget.Wearer
            || cast.TickCount != 1 || cast.TickInterval == 0 || cast.Requirements.Count != 0
            || !cast.TryReadInt(0, out int id) || id != ControllerId
            || !templates.TryGetValue(ControllerId, out var controller) || !controller.IsNanoProgram
            || NanoSpell.From(controller) is not { IsBuff: true, DurationCentiseconds: > 0 }
            || controller.Actions.Find(a => a.ActionType == (int)ActionType.ToUse)?.Requirements is not
                [{ StatNumber: (int)CharacterStat.NPCFamily, Operator: (int)Operator.GreaterThan, Value: 0 }]
            || !controller.SpellList.TryGetValue(EventType.OnUse, out var area) || area is not [var pulse]
            || !pulse.Is(FunctionType.AreaCastNano) || pulse.Target != (int)ItemTarget.User
            || pulse.TickCount <= 1 || pulse.TickInterval == 0 || pulse.Requirements.Count != 0
            || !pulse.TryReadInt(0, out int child) || child != PulseId || !pulse.TryReadInt(1, out int radius) || radius <= 0
            || !templates.TryGetValue(PulseId, out var effect) || !effect.IsNanoProgram
            || !NanoSpell.From(effect).IsHostile
            || effect.Actions.Find(a => a.ActionType == (int)ActionType.ToUse)?.Requirements is not
                [{ StatNumber: (int)CharacterStat.NPCFamily, Operator: (int)Operator.EqualTo, Value: 0 }])
            throw new InvalidDataException($"Invalid NPC aura on {SourceId}.");
        item.SpawnAura = this;
        effect.CheckAreaRecipient = true;
    }
}
