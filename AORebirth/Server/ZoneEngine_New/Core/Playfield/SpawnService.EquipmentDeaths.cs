namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Core.Vector;
using AORebirth.Enums;
using AORebirth.World.Contracts;
using IdentityType = SmokeLounge.AOtomation.Messaging.GameData.IdentityType;

using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;

public sealed partial class SpawnService
{
    private readonly TimeProvider _deathEventClock;
    private readonly Random _deathEventRandom;
    private EquipmentDeathActionDefinition[]? _equipmentDeathActions;
    private readonly PriorityQueue<EquipmentDeathEvent, (DateTime Due, long Order)> _equipmentDeathSpawns = new();
    private long _equipmentDeathSpawnOrder;
    private HashSet<string>? _completedInstanceExits;

    internal bool HasCompletedExit(string hash) => _completedInstanceExits?.Contains(hash) == true;

    private DateTime WorldItemUtcNow => _deathEventClock.GetUtcNow().UtcDateTime;

    private abstract record EquipmentDeathEvent;

    private sealed record EquipmentDeathNpc(MobTemplate Template, int Level, Vector3 Position,
        Quaternion Heading, int DelaySeconds) : EquipmentDeathEvent;

    private void BindEquipmentDeathAction(NpcCharacter npc)
    {
        if (npc.SpawnSource != SpawnSource.HashSpawn || npc.MobTemplate == null || _playfield.ResourceId <= 0)
            return;

        var bindings = _equipmentDeathActions ??= _gameData.GetPlayfieldNpcs(_playfield.ResourceId).EquipmentDeathActions;
        if (bindings.Any(binding => binding.SourceHash == npc.MobTemplate.Hash))
            npc.CombatDeathConfirmed += RunEquipmentDeathActions;
    }

    private void RunEquipmentDeathActions(NpcCharacter npc)
    {
        // Claim this death before publishing anything, including when the native program is invalid or its roll misses.
        npc.CombatDeathConfirmed -= RunEquipmentDeathActions;
        if (_playfield.IsDisposed || !ReferenceEquals(npc.Playfield, _playfield))
            return;

        EquipmentDeathActionDefinition binding = _equipmentDeathActions!.First(action => action.SourceHash == npc.MobTemplate!.Hash);
        if ((binding.PrivateInstanceExit || binding.PrivateSequence != null) && HasCompletedExit(binding.SourceHash))
            return;

        Item? item = npc.Equipment.Content.Values.FirstOrDefault(item =>
            item.LowId == binding.TerminationItemIds[0] && item.HighId == binding.TerminationItemIds[1]);
        if (item?.Definition == null
            || !item.Definition.SpellList.TryGetValue(EventType.OnTerminate, out List<ItemSpell>? spells)
            || spells.Count == 0)
        {
            _logger.Warn($"NPC death actions could not find the authored wearable for {binding.SourceHash}.");
            return;
        }

        try
        {
            if (!RollEquipmentDeathAction(binding.ChancePercent, _deathEventRandom))
                return;

            if (binding.PrivateInstanceExit || binding.PrivateSequence != null)
            {
                bool published = binding.PrivateSequence is { } sequence
                    ? TryPublishPrivateSequence(npc, spells, sequence)
                    : TryPublishInstanceExit(npc, spells);
                if (!published)
                {
                    _logger.Warn($"Invalid private death program or instance for {binding.SourceHash} in {_playfield.Identity}.");
                    return;
                }
                (_completedInstanceExits ??= new(StringComparer.Ordinal)).Add(binding.SourceHash);
                return;
            }

            // Resolve the entire retained program before committing its first world action.
            var successors = new List<EquipmentDeathNpc>();
            foreach (ItemSpell spell in spells)
            {
                if (spell.Target != (int)ItemTarget.Wearer || spell.TickCount != 1 || spell.TickInterval != 0
                    || spell.Requirements.Count != 0)
                {
                    _logger.Warn($"Unsupported native termination action on wearable {item.LowId}/{item.HighId}.");
                    return;
                }
                if (ItemUseFunctions.IsWorldItemSpawn(spell))
                    continue;
                if (!TryReadEquipmentDeathNpc(npc, spell, out EquipmentDeathNpc successor))
                {
                    _logger.Warn($"Unresolved native termination spawn on wearable {item.LowId}/{item.HighId}.");
                    return;
                }
                successors.Add(successor);
            }

            DateTime now = WorldItemUtcNow;
            foreach (EquipmentDeathNpc successor in successors)
                _equipmentDeathSpawns.Enqueue(successor, (now.AddSeconds(successor.DelaySeconds), _equipmentDeathSpawnOrder++));
            foreach (ItemSpell spell in spells)
            {
                if (spell.Is(FunctionType.SpawnItem) && !ItemUseFunctions.SpawnItem(npc, spell))
                    _logger.Warn($"NPC death item spawn failed on wearable {item.LowId}/{item.HighId}.");
            }
        }
        catch (Exception error)
        {
            _logger.Error(error, $"Equipment death actions failed for NPC {npc.Identity}.");
        }
    }

    internal static bool RollEquipmentDeathAction(int chancePercent, Random random)
        => chancePercent == 100 || (chancePercent > 0 && random.Next(100) < chancePercent);

    private bool TryReadEquipmentDeathNpc(NpcCharacter source, ItemSpell spell, out EquipmentDeathNpc spawn)
    {
        spawn = null!;
        if (!spell.Is(FunctionType.DelayedSpawnNpc) || spell.ArgumentCount != 9
            || !spell.TryReadString(0, out string hash) || string.IsNullOrWhiteSpace(hash) || hash == source.MobTemplate!.Hash
            || !spell.TryReadInt(1, out int level) || level <= 0
            || !ItemUseFunctions.TryReadSpawnOffset(spell, 2, out int x)
            || !ItemUseFunctions.TryReadSpawnOffset(spell, 3, out int y)
            || !ItemUseFunctions.TryReadSpawnOffset(spell, 4, out int z)
            || !spell.TryReadInt(5, out int facing) || facing is < 0 or > 360
            || !spell.TryReadInt(6, out int timeExist) || timeExist < 0
            || !spell.TryReadInt(7, out int delay) || delay < 0
            || !spell.TryReadInt(8, out int flags) || flags != 0
            || !_gameData.TryResolveMobTemplate(hash, level, out MobTemplate template)
            || template.Hash != hash || level < template.MinLevel || level > template.MaxLevel
            || !NpcTemplateValidation.CanSpawn(template) || template.Has(NpcFeature.NoCombat))
            return false;

        // TimeExist is retained on the source row. Its server unit and expiry behavior remain unverified.
        Vector3 position = source.Position;
        spawn = new EquipmentDeathNpc(template, level, new Vector3(position.x + x, position.y + y, position.z + z),
            SpawnHeading.FromFacingDegrees(facing), delay);
        return true;
    }

    internal void TickEquipmentDeathSpawns()
    {
        if (_equipmentDeathSpawns.Count == 0 || _playfield.IsDisposed)
            return;

        DateTime now = WorldItemUtcNow;
        while (_equipmentDeathSpawns.TryPeek(out _, out var priority) && priority.Due <= now)
        {
            var action = _equipmentDeathSpawns.Dequeue();
            if (_completedInstanceExits != null && !_playfieldManager.HasLiveInstance(_playfield.Identity.Instance))
                continue;
            if (action is DeathFieldEffect effect)
            {
                ApplyDeathFieldEffect(effect, now);
                continue;
            }
            var spawn = (EquipmentDeathNpc)action;
            try
            {
                var child = SpawnMob(spawn.Template, spawn.Position, spawn.Heading, level: spawn.Level,
                    spawnSource: SpawnSource.DeathEvent);
                // Only our own successors in the live private chain can continue it.
                if (_completedInstanceExits != null && _equipmentDeathActions!.Any(binding =>
                    binding.SourceHash == spawn.Template.Hash && binding.PrivateSequence != null))
                    child.CombatDeathConfirmed += RunEquipmentDeathActions;
            }
            catch (Exception error)
            {
                _logger.Error(error, $"Equipment death NPC spawn failed for {spawn.Template.Hash} in {_playfield.Identity}.");
            }
        }
    }

    internal void ClearEquipmentDeathSpawns()
    {
        _equipmentDeathSpawns.Clear();
        _completedInstanceExits?.Clear();
    }
}
