namespace ZoneEngine_New.Core.Playfield;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.World.Contracts;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield.Locality;

using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SpawnService
{
    private sealed record EncounterActor(NpcCharacter Npc, QuestEncounterActor Definition, MobTemplate? Reinforcements,
        NanoSpell[] CombatNanos)
    {
        internal int NextWave;
        internal DateTime NextCast;
        internal int NextNano;
    }

    private Dictionary<string, List<EncounterActor>>? _questEncounters;

    internal bool CanStartQuestEncounter(Player player, NpcCharacter contact, QuestEncounterDefinition definition)
        => IsMemberOfPrivateTeamInstance(player) && !contact.IsDead && ReferenceEquals(contact.Playfield, _playfield)
            && string.Equals(contact.SpawnHash, definition.Contact, StringComparison.Ordinal)
            && (definition.RetireSpawnHashes.Length == 0 || _playfield.GetService<HashSpawnSystem>() != null)
            && HoldsActiveQuest(player, definition.ActiveQuests);

    private bool IsMemberOfPrivateTeamInstance(Player player)
        => !_playfield.IsDisposed && !player.IsDead && ReferenceEquals(player.Playfield, _playfield)
            && RaidPlayfieldIds.TryGetResource(_playfield.Identity.Instance, out _)
            && _gameData.GetPlayfieldMetaData(_playfield.ResourceId)?.RaidInstance?.TeamOnly == true
            && _playfieldManager.CanReconnectToRaid(_playfield, player);

    internal SelectedSummonSite? FindSelectedSummonSite(StaticDynel target, SelectedSummonProgram program)
        => _gameData.GetPlayfieldNpcs(_playfield.ResourceId).SelectedSummons
            .FirstOrDefault(site => site.TargetTemplateId == target.Template.Id && site.TargetTemplateId == program.TargetTemplateId);

    internal bool CanUseSelectedSummon(Player player, StaticDynel target, SelectedSummonSite site)
        => IsMemberOfPrivateTeamInstance(player) && ReferenceEquals(target.Playfield, _playfield)
            && player.Target == target.Identity && _registry.TryGet(target.Identity, out var current) && ReferenceEquals(current, target)
            && _playfield.GetService<HashSpawnSystem>() is { } population && population.TryGetSpawnPoint(target, out var placement)
            && placement.HashText == site.PlacementHash
            && _playfield.GetRequiredService<PlayfieldLocality>().IsVisibleTo(target, player)
            && target.GetEdgeDistanceTo(player) <= site.UseRange && player.HasLineOfSightTo(target);

    internal bool TrySummonFromSelectedObject(Player player, Identity slot, Item item, StaticDynel target,
        SelectedSummonSite site, SelectedSummonProgram program)
    {
        _playfield.RequireTick();
        if (!CanUseSelectedSummon(player, target, site)
            || !_gameData.TryResolveMobTemplate(program.Hash, program.Level, out MobTemplate template)
            || !NpcTemplateValidation.CanSpawn(template) || template.Has(NpcFeature.NoCombat))
            return false;

        var position = new Vector3(site.Position[0], site.Position[1], site.Position[2]);
        if (!_playfield.TrySnapFeetToFloor(position, out var grounded))
            return false;

        NpcCharacter npc;
        NpcContentBinding? shopBinding;
        try
        {
            npc = PrepareMob(template, grounded, out shopBinding, SpawnHeading.FromFacingDegrees(site.FacingDegrees),
                program.Level, SpawnSource.QuestEncounter, program.Hash);
            npc.ExpiresAtUtc = WorldItemUtcNow.AddSeconds(program.LifetimeSeconds);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Selected summon could not be prepared: " + program.Hash);
            return false;
        }

        return _playfield.GetRequiredService<InventoryActionService>().TryConsumeUsedItem(player, slot, item,
            () => CanUseSelectedSummon(player, target, site),
            () =>
            {
                PublishMob(npc, grounded, shopBinding);
                item.AnnounceUsed(player, slot, target);
            });
    }

    private static bool HoldsActiveQuest(Player player, string[] quests)
        => player.QuestLog is { } journal
            && quests.Any(hash => journal.Quests.TryGetValue(hash, out var quest) && quest.IsActive);

    internal bool StartQuestEncounter(Player player, NpcCharacter contact, QuestEncounterDefinition definition)
    {
        _playfield.RequireTick();
        if (!CanStartQuestEncounter(player, contact, definition))
            return false;

        var encounters = _questEncounters ??= new Dictionary<string, List<EncounterActor>>(StringComparer.Ordinal);
        encounters.TryGetValue(definition.Key, out List<EncounterActor>? existing);
        if (existing != null && !HoldsActiveQuest(player, definition.RepeatableQuests))
            return definition.AllowContactAfterDefeat
                || existing.Any(actor => ReferenceEquals(actor.Npc.Playfield, _playfield) && !actor.Npc.IsDead);

        var spawned = new List<EncounterActor>(definition.Actors.Length);
        try
        {
            foreach (QuestEncounterActor actor in definition.Actors)
            {
                if (!_gameData.TryResolveMobTemplate(actor.Hash, actor.Level, out MobTemplate template)
                    || !NpcTemplateValidation.CanSpawn(template) || template.Has(NpcFeature.NoCombat))
                    throw new InvalidOperationException("Encounter actor is unavailable: " + actor.Hash);

                MobTemplate? reinforcement = null;
                if (actor.Reinforcements is { } adds
                    && (!_gameData.TryResolveMobTemplate(adds.Hash, adds.Level, out reinforcement)
                        || !NpcTemplateValidation.CanSpawn(reinforcement) || reinforcement.Has(NpcFeature.NoCombat)))
                    throw new InvalidOperationException("Encounter reinforcement is unavailable: " + adds.Hash);

                var nanos = new NanoSpell[actor.CombatNanos.Length];
                for (int i = 0; i < nanos.Length; i++)
                {
                    int id = actor.CombatNanos[i];
                    ItemTemplate row = _items.CreateTemplate(id, id, 1);
                    if (row.Id != id || !row.IsNanoProgram)
                        throw new InvalidOperationException("Encounter combat nano is unavailable: " + id);
                    nanos[i] = NanoSpell.From(row);
                }

                var position = new Vector3(actor.Position[0], actor.Position[1], actor.Position[2]);
                NpcCharacter npc = SpawnMob(template, position, SpawnHeading.FromFacingDegrees(actor.FacingDegrees),
                    actor.Level, SpawnSource.QuestEncounter, actor.Hash);
                spawned.Add(new EncounterActor(npc, actor, reinforcement, nanos));
            }
        }
        catch (Exception exception)
        {
            foreach (EncounterActor actor in spawned)
                DespawnNpc(actor.Npc);
            _logger.Error(exception, "Quest encounter could not start: " + definition.Key);
            return false;
        }

        if (existing == null)
        {
            if (definition.RetireSpawnHashes.Length > 0)
                _playfield.GetRequiredService<HashSpawnSystem>().RetireQuestPopulation(definition.RetireSpawnHashes);
            encounters.Add(definition.Key, spawned);
        }
        else
        {
            existing.AddRange(spawned);
        }
        return true;
    }

    internal void TickQuestEncounters()
    {
        if (_questEncounters == null || _playfield.IsDisposed)
            return;

        DateTime now = _deathEventClock.GetUtcNow().UtcDateTime;
        foreach (List<EncounterActor> encounter in _questEncounters.Values)
        {
            encounter.RemoveAll(actor => actor.Npc.IsDead || !ReferenceEquals(actor.Npc.Playfield, _playfield));
            TickQuestEncounterActors(encounter, now);
        }
    }

    private void TickQuestEncounterActors(List<EncounterActor> encounter, DateTime now)
    {
        foreach (EncounterActor actor in encounter)
        {
            NpcCharacter npc = actor.Npc;
            if (actor.Definition.Reinforcements is { } adds && actor.Reinforcements is { } reinforcement)
            {
                int maximum = npc.Stats.GetOrOne(CharacterStat.MaxHealth);
                int health = npc.Stats.GetOrZero(CharacterStat.Health);
                while (actor.NextWave < adds.HealthThresholds.Length
                    && 100L * health <= (long)maximum * adds.HealthThresholds[actor.NextWave])
                {
                    // Reserve the wave before publishing it so a later tick cannot repeat a partial wave.
                    actor.NextWave++;
                    foreach (float[] offset in adds.Offsets)
                    {
                        Vector3 position = npc.Position;
                        SpawnMob(reinforcement, new Vector3(position.x + offset[0], position.y + offset[1],
                            position.z + offset[2]), npc.Rotation, adds.Level, SpawnSource.QuestEncounter, adds.Hash);
                    }
                }
            }

            if (actor.CombatNanos.Length == 0 || npc.IsStunned || npc.IsEvading)
                continue;
            if (npc.TryResolveFightingTarget() is not { IsDead: false } target)
            {
                actor.NextCast = default;
                continue;
            }

            if (actor.NextCast == default)
                actor.NextCast = now.AddSeconds(actor.Definition.CastIntervalSeconds);
            if (now < actor.NextCast || !npc.HasLineOfSightTo(target))
                continue;

            actor.NextCast = now.AddSeconds(actor.Definition.CastIntervalSeconds);
            NanoSpell nano = actor.CombatNanos[actor.NextNano];
            actor.NextNano = (actor.NextNano + 1) % actor.CombatNanos.Length;
            NanoRuntime.TryApplyImmediate(npc, target, nano.Id, _items,
                _playfield.GetRequiredService<IInventoryRepository>(), now);
        }
    }

    internal void ClearQuestEncounters()
    {
        _questEncounters?.Clear();
        _questActors.Clear();
        _challenges.Clear();
    }
}
