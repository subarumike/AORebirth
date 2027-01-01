namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using Utility.GameData.Missions;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.World;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class QuestDungeonService
{
    internal sealed record AssignedKeyGrant(Item Key, string Name, InventoryGrantPlan Plan, QuestDungeonKeyItemRow Row)
    {
        internal void Send(Player member) => SendOwnedTeamItem(member, Key, Name);
    }

    AssignedKeyGrant? PlanAssignedKey(Player member, string entranceName, DateTime now)
    {
        if (!member.Inventory.IsHydrated || !member.Inventory.HasFreeInventorySlots(1)
            || string.IsNullOrWhiteSpace(entranceName))
            return null;
        _flush.HardFlush(member);
        Item key = CreateKey();
        return InventoryGrantPlan.TryCreate(member, [key], out var plan)
            ? new AssignedKeyGrant(key, _keys.NamePrefix + entranceName, plan, KeyRow(plan.Rows[0], now))
            : null;
    }

    TeamMissionSelection? AllocateAssignedDungeon(TeamMissionSelection selection, bool newAssignment)
    {
        var offer = selection.Offer;
        int pullerLevel = selection.PullerLevel;
        if (newAssignment)
        {
            if (_layouts.PlanAssignment(offer, pullerLevel, RandomNumberGenerator.GetInt32(int.MaxValue)) is not { } planned)
                return null;
            offer = planned;
        }
        if (!_layouts.IsAssignedEntrance(offer.EntranceInstance)
            || !TryReserveDungeon(out _, out int field))
            return null;
        var layout = _layouts.GenerateAssigned(offer, field, RandomNumberGenerator.GetInt32(int.MaxValue), pullerLevel);
        return layout?.Assignment is { } binding ? selection with
        {
            Offer = offer, Dungeon = binding,
            TokenReward = newAssignment ? layout.AssignedTokenReward : selection.TokenReward
        } : null;
    }

    void OnAssignedObjectiveEarned(string id, TeamMissionSelection selection, long assigned, int[] credited,
        IList<MissionRetiredDungeonItem> retired)
        => PublishAssignmentEnd(id, selection, assigned, QuestState.Completed, credited, [], retired);

    void PublishAssignmentEnd(string id, TeamMissionSelection selection, long assigned, QuestState state, int[] credited,
        IList<RetiredDungeonKey> retired, IEnumerable<MissionRetiredDungeonItem>? earned = null)
    {
        bool evict = state != QuestState.Completed;
        retired = MergeTeamRetirement(selection.CharacterIds, selection.KeyInstanceIds ?? [], retired, earned);
        RemoveRetiredItems(retired);
        foreach (int member in selection.CharacterIds.Except(credited))
            PublishAssignmentMember(member, id, assigned, state);
        if (selection.Dungeon is { } binding)
            RetireDungeon(id, binding.Playfield, evict);
        BroadcastDungeonEnd(id, evict, 0, retired);
    }

    void PublishAssignmentMember(int id, string quest, long assigned, QuestState state)
    {
        if (_playfields.Value.FindPlayer(id, out Player member) && member.Playfield is { } at)
            at.DispatchPlayerProjection(member, () => _quests.ApplyTeamTermination(member, quest, state, assigned));
    }

    // The receiving instance reads the durable result. Do not close an earned but unpaid journal.
    void RestoreAssignmentEnd(GeneratedQuestRow row, IList<RetiredDungeonKey> retired)
    {
        if (QuestService.Deserialize(row.DefinitionJson)?.TeamSelection is not { Dungeon: { } binding } selection)
            return;
        var owner = _store.Load(row.OwnerId).SingleOrDefault(q => q.QuestId == row.QuestId);
        if (owner == null || owner.AssignedAtUtcTicks != row.CreatedAtUtcTicks
            || owner.State == (int)QuestState.Active && owner.Progress < owner.RequiredCount)
            return;
        RemoveRetiredItems(retired);
        foreach (int id in selection.CharacterIds)
        {
            var entry = _store.Load(id).SingleOrDefault(q => q.QuestId == row.QuestId);
            if (entry != null && entry.AssignedAtUtcTicks == row.CreatedAtUtcTicks && entry.State != (int)QuestState.Active)
                PublishAssignmentMember(id, row.QuestId, row.CreatedAtUtcTicks, (QuestState)entry.State);
        }
        RetireDungeon(row.QuestId, binding.Playfield,
            owner.State is (int)QuestState.Abandoned or (int)QuestState.Failed or (int)QuestState.Expired);
    }

    static bool HasAssignment(Player player, IZoneSession session, MissionEntrancePlacement entrance,
        PlayerQuest quest, TeamMissionSelection selection)
        => ReferenceEquals(player.Session, session) && ReferenceEquals(session.Player, player)
        && session.State == SessionState.InPlay && !session.IsClosed && !session.IsTransferring
        && !player.IsDead && !player.IsPersistenceQuarantined
        && player.Playfield?.Identity.Instance == entrance.PlayfieldId && WithinEntrance(player, entrance)
        && player.QuestLog?.Quests.TryGetValue(quest.QuestId, out var active) == true && ReferenceEquals(active, quest)
        && quest.Source == QuestSource.Generated && quest.IsActive && !quest.IsRewardPending
        && (quest.ExpiresAtUtc == null || quest.ExpiresAtUtc > DateTime.UtcNow)
        && ReferenceEquals(selection, quest.Template.TeamSelection)
        && selection.Offer.Supports(quest.Template, assigned: true)
        && selection.Offer.Playfield == entrance.PlayfieldId && selection.Offer.EntranceInstance == entrance.IdentityInstance
        && selection.CharacterIds.Contains(player.Identity.Instance);

    // Movement uses only the already restored, committed character journal. No
    // player lookup, database read, new allocation or key grant on the walk-in path.
    bool TryEnterAssigned(Player player, IZoneSession session, MissionEntrancePlacement entrance)
    {
        if (player.QuestLog == null || player.Playfield is not { } here)
            return false;
        foreach (var quest in player.QuestLog.Quests.Values)
        {
            if (quest.Template.TeamSelection is not { Dungeon: { } binding } selected
                || !HasAssignment(player, session, entrance, quest, selected))
                continue;
            int field = binding.Playfield;
            var manager = _playfields.Value;
            if (_pendingRelease.ContainsKey(field))
                return false;
            var layout = manager.TryGetQuestDungeon(field, out var loaded)
                ? loaded.Layout : _layouts.GenerateAssigned(selected.Offer, field, binding.Seed, selected.PullerLevel);
            if (layout == null || layout.Assignment != binding || layout.Generator.Style != selected.Offer.Style)
                return false;

            async Task BuildForEntryAsync()
            {
                try
                {
                    var ready = await Task.Run(() => AssignedWorld(quest.QuestId, layout, entrance, selected,
                        quest.AssignedAtUtc.Ticks)).ConfigureAwait(false);
                    here.DispatchPlayerProjection(player, () =>
                    {
                        lock (player.PersistenceGate)
                        {
                            if (ReferenceEquals(here, player.Playfield) && HasAssignment(player, session, entrance, quest, selected)
                                && manager.TryGetQuestDungeon(field, out var live) && ReferenceEquals(live, ready)
                                && live.TokenProgress?.RequiresReconstruction == false)
                                session.TransferToPlayfield(live, layout.Spawn);
                        }
                    });
                }
                catch (PlayfieldHostedElsewhereException) { here.DispatchPlayerProjection(player, () => Transfer(false)); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    _logger.Error(error, $"Cannot prepare assigned dungeon {quest.QuestId}.");
                }
            }

            bool Transfer(bool local)
            {
                lock (player.PersistenceGate)
                {
                    if (!ReferenceEquals(here, player.Playfield) || !HasAssignment(player, session, entrance, quest, selected))
                        return false;
                    if (local)
                    {
                        try
                        {
                            if (layout.AssignedEnemies.Count != 0)
                            {
                                if (manager.TryGetQuestDungeon(field, out var existing)
                                    && existing.QuestId == quest.QuestId && existing.Layout.Assignment == binding
                                    && existing.TokenProgress?.RequiresReconstruction == false
                                    && layout.AssignedEnemies.SequenceEqual(existing.Layout.AssignedEnemies))
                                    return session.TransferToPlayfield(existing, layout.Spawn);
                                // The durable census is opened and sealed outside movement.
                                _ = BuildForEntryAsync();
                                return true;
                            }
                            var world = AssignedWorld(quest.QuestId, layout, entrance, selected, quest.AssignedAtUtc.Ticks);
                            return session.TransferToPlayfield(world, layout.Spawn);
                        }
                        catch (PlayfieldHostedElsewhereException) { }
                        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException)
                        {
                            _logger.Error(ex, $"Cannot enter assigned dungeon {quest.QuestId}.");
                            return false;
                        }
                    }
                    return manager.CrossInstance?.Start(player, field, layout.Spawn, player.Rotation,
                        AORebirth.World.Contracts.V1.ArrivalKind.ArrivalDungeon) == true;
                }
            }

            if (manager.World is not { } link || link.HostsPlayfield(field) || manager.TryGetQuestDungeon(field, out _))
                return Transfer(true);
            _ = link.ResolveAsync(field).ContinueWith(result =>
            {
                if (result.IsCompletedSuccessfully && result.Result.Accepted)
                    here.DispatchPlayerProjection(player, () =>
                        Transfer(string.Equals(result.Result.Instance, link.Instance.Name, StringComparison.OrdinalIgnoreCase)));
            }, TaskScheduler.Default);
            return true;
        }
        return false;
    }

    QuestDungeonPlayfield AssignedWorld(string id, DungeonLayout layout, MissionEntrancePlacement entrance,
        TeamMissionSelection selection, long assignedAtTicks)
    {
        var manager = _playfields.Value;
        int field = layout.Assignment!.Playfield;
        if (_pendingRelease.ContainsKey(field))
            throw new InvalidDataException("The assigned dungeon has ended.");
        if (manager.TryGetQuestDungeon(field, out var previous) && previous.TokenProgress?.RequiresReconstruction == true
            && !manager.TryReleaseQuestDungeon(field, id))
            throw new InvalidDataException("Assigned mission population requires reconstruction.");
        var census = layout.AssignedEnemies.Count > 0 ? _quests.AssignedPopulation(id, assignedAtTicks, selection) : null;
        if (census != null)
        {
            if (census.IsKilled("objective", 0))
                throw new InvalidDataException("The assigned objective has already been defeated.");
            layout = census.RestoreAssignedRoster(layout);
        }
        var world = manager.GetOrCreateQuestDungeon(field, id, layout, entrance, tokenProgress: census,
            spawnNpcObjective: false);
        if (world.Layout.Assignment != layout.Assignment || world.TokenProgress?.RequiresReconstruction == true
            || !layout.AssignedEnemies.SequenceEqual(world.Layout.AssignedEnemies)
            || (world.TokenProgress != null) != (layout.AssignedEnemies.Count > 0))
            throw new InvalidDataException("Existing playfield does not match the accepted layout.");
        return world;
    }

    (Playfield Playfield, Vector3? Position, PlayfieldAdmission? Admission)? ResolveAssignedLogin(
        int characterId, int field, Vector3? position)
    {
        var manager = _playfields.Value;
        bool live = manager.TryGetQuestDungeon(field, out var existing);
        if (live && existing.Layout.Assignment == null)
            return null;
        if (characterId > 0)
        {
            foreach (var definition in _store.LoadGeneratedFor(characterId))
            {
                var template = QuestService.Deserialize(definition.DefinitionJson);
                if (template?.TeamSelection is not { Dungeon: { } binding, Offer: not null } selection || binding.Playfield != field
                    || !_entrances.TryGetByIdentity((uint)IdentityType.MissionEntrance,
                        selection.Offer.EntranceInstance, out var entrance) || entrance.PlayfieldId != selection.Offer.Playfield)
                    continue;
                var row = _store.Load(characterId).SingleOrDefault(r => r.QuestId == definition.QuestId);
                if (row != null && row.State == (int)QuestState.Active && row.Progress < row.RequiredCount
                    && selection.Matches(template, definition, row, characterId)
                    && (definition.ExpiresAtUtcTicks == 0 || definition.ExpiresAtUtcTicks > DateTime.UtcNow.Ticks))
                {
                    Vector3? spawn = null;
                    try
                    {
                        var layout = _layouts.GenerateAssigned(selection.Offer, field, binding.Seed, selection.PullerLevel);
                        if (layout?.Assignment != binding)
                            return Outside(entrance);
                        spawn = layout.Spawn;
                        var world = AssignedWorld(row.QuestId, layout, entrance, selection, row.AssignedAtUtcTicks);
                        return (world, position is not null && world.TrySnapFeetToFloor(position, out _) ? null : layout.Spawn, null);
                    }
                    catch (PlayfieldHostedElsewhereException) when (spawn != null) { throw new LoginRelocationException(field, spawn); }
                    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or ArgumentException)
                    {
                        _logger.Error(ex, $"Cannot restore assigned dungeon {row.QuestId}.");
                    }
                }
                return Outside(entrance);
            }
        }
        return live ? Outside(existing.Entrance) : null;

        (Playfield, Vector3?, PlayfieldAdmission?) Outside(MissionEntrancePlacement entrance)
        {
            var landing = QuestDungeonPlayfield.AssignedReturn(_gameData, entrance);
            var admission = AcquireForLogin(manager, entrance.PlayfieldId, landing);
            return (admission.Playfield, landing, admission);
        }
    }
}
