namespace ZoneEngine_New.Core.Playfield;

using System;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield.Locality;

public sealed partial class SpawnService
{
    internal bool IsIncarnator(Player player, WorldItem target, IncarnatorProgram program)
    {
        return !_playfield.IsDisposed && !player.IsDead && ReferenceEquals(player.Playfield, _playfield)
            && ReferenceEquals(target.Playfield, _playfield) && player.Target == target.Identity
            && _registry.TryGet(target.Identity, out var current) && ReferenceEquals(current, target)
            && target.SpawnSource == SpawnSource.HashSpawn && target.Template.Id == program.Template
            // The program identifies the low template. The canonical pair must resolve
            // to exactly one leaf, and that same leaf must own this static placement.
            && target.LowId == program.Template && target.HighId != target.LowId
            && target.Stats.GetOrZero(CharacterStat.ACGItemTemplateID) == program.Template
            && _gameData.TryGetAssignedItemHash(target.LowId, target.HighId, out string hash)
            && _playfield.GetService<HashSpawnSystem>() is { } population
            && population.TryGetSpawnPoint(target, out var point) && point.IsStatic && !point.Retired
            && point.HashText == hash && point.Source.HashText == hash && point.RolledLevel == target.Quality
            && point.MinLevel == target.Quality && point.MaxLevel == target.Quality
            && _gameData.GetPlayfieldSpawns(_playfield.ResourceId).Spawns is { } placements
            && Array.Exists(placements, row => ReferenceEquals(row, point.Source))
            && target.Stats.GetOrZero(CharacterStat.Level) == target.Quality
            && target.CanBeginUse(player) && _playfield.GetRequiredService<PlayfieldLocality>().IsVisibleTo(target, player)
            && player.HasLineOfSightTo(target);
    }

    internal static bool ResolveIncarnation(IGameData data, IncarnatorProgram program, out MobTemplate template)
        => data.TryResolveIncarnatorTemplate(program.Hash, program.Level, out template)
            && template.Hash == program.Hash && !template.UnresolvedPlaceholder && NpcTemplateValidation.CanSpawn(template)
            && program.Level >= template.MinLevel && program.Level <= template.MaxLevel;

    internal bool TryIncarnate(Player player, Identity slot, Item item, WorldItem target,
        IncarnatorProgram program, int mask, Func<bool> current)
    {
        _playfield.RequireTick();
        if (!program.Admits(mask))
            return false;
        if (!ResolveIncarnation(_gameData, program, out var template))
        {
            _logger.Warn($"Incarnator rejected unresolved NPC or unsupported level: {program.Hash}/{program.Level} on {item.LowId}.");
            return false;
        }
        if (!NanoCastFunctions.TryResolveChild(_items, program.Nano, out var child) || child == null)
        {
            _logger.Warn($"Incarnator rejected unresolved nano {program.Nano} on {item.LowId}.");
            return false;
        }

        // SpawnMonster2 uses its native recipient's transform. Do not use a quest altar's
        // fixed landing, team, ownership or successor rules for a world placement.
        Dynel anchor = program.Rows[program.SpawnIndex].Target == (int)ItemTarget.Target ? target : player;
        var locality = _playfield.GetRequiredService<PlayfieldLocality>();
        var inventory = _playfield.GetRequiredService<IInventoryRepository>();
        NpcCharacter? npc = null;
        bool registered = false, committed = false;
        try
        {
            npc = PrepareMob(template, anchor.Position, out var binding, anchor.Rotation,
                program.Level, SpawnSource.Summoned, program.Hash);
            if (binding != null || !Finite(npc.Position) || npc.Stats.GetOrZero(CharacterStat.Level) != program.Level)
                return false;
            npc.ExpiresAtUtc = WorldItemUtcNow.AddSeconds(program.LifetimeSeconds);

            // The tick cannot advance during this synchronous transaction. Reserve the exact
            // identity and cell before retirement, but send no spawn or effects until commit.
            bool Stage()
            {
                if (!current() || !_registry.TryRegister(npc))
                    return false;
                registered = true;
                locality.TrackBeforeAnnouncement(npc);
                // Exercise construction of the initial update while retirement can still be refused.
                _ = npc.BuildSpawnMessage();
                return current();
            }

            void Announce()
            {
                committed = true;
                for (int i = 0; i < program.Rows.Count - 1; i++)
                {
                    if ((mask & (1 << i)) == 0)
                        continue;
                    try
                    {
                        if (i == program.SpawnIndex)
                            locality.AnnounceTrackedSpawn(npc);
                        else if (!ItemUseFunctions.TryExecute(item.LowId, player, player, program.Rows[i], inventory,
                            _items, sourceTemplate: item.Definition, effectUtc: WorldItemUtcNow))
                            _logger.Warn($"Incarnator effect declined: template {item.LowId}, row {i}.");
                    }
                    catch (Exception error)
                    {
                        // A broken observer cannot undo the committed actor or stop subsequent effects.
                        if (i == program.SpawnIndex)
                            locality.RetryTrackedSpawn(npc);
                        _logger.Error(error, $"Incarnator notification failed: template {item.LowId}, row {i}.");
                    }
                }
                item.AnnounceUsed(player, slot, target);
            }

            return _playfield.GetRequiredService<InventoryActionService>().TryConsumeUsedItem(player, slot, item, Stage, Announce);
        }
        catch (Exception error)
        {
            _logger.Error(error, $"Incarnator preparation failed for {program.Hash}.");
            return false;
        }
        finally
        {
            if (registered && !committed && npc != null)
            {
                try { locality.UnregisterDynel(npc); }
                finally
                {
                    _registry.UnregisterExact(npc);
                    npc.Playfield = null;
                }
            }
        }
    }
}
