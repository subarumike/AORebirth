namespace ZoneEngine_New.Core.Quests;

using System;
using System.Linq;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Pets;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Modules;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZonePlayfield = ZoneEngine_New.Core.Playfield.Playfield;

public interface IMissionObjectiveModule
{
    void InspectNpc(Player player, NpcCharacter npc);
    void OnInsuranceSaved(Player player, string mission);
    bool TryPickup(Player player, MissionObjectiveItem objective);
    bool TryUseItem(Player player, Identity sourceSlot, Identity target, out bool handled);
}

/// <summary>Dispatches events for the exact objectives frozen at generated mission acceptance.</summary>
internal sealed class MissionObjectiveModule(QuestService quests, IItemBuilder items, Func<DateTime> now) : IMissionObjectiveModule
{
    static MissionRollType ObjectiveType(QuestTemplate template) => template.Action switch
    {
        QuestTemplate.KillOneAction or QuestTemplate.KillMultipleAction => MissionRollType.KillPerson,
        QuestTemplate.TargetNpcAction => MissionRollType.FindPerson,
        QuestTemplate.FindItemAction => MissionRollType.FindItem,
        QuestTemplate.ReturnItemAction => MissionRollType.FindItemReturn,
        QuestTemplate.RepairAction => MissionRollType.RepairMachine,
        _ => MissionRollType.Unknown
    };

    internal static bool RequiresBoundObjective(PlayerQuest quest) => quest.Source == QuestSource.Generated
        && (quest.Template.TeamSelection != null
            || ObjectiveType(quest.Template) is MissionRollType.FindItem or MissionRollType.FindItemReturn or MissionRollType.RepairMachine
            || QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var parameters)
                && parameters.ObjectiveNpc != null);

    public void InspectNpc(Player player, NpcCharacter npc)
    {
        if (player.Playfield?.GetRequiredService<PlayfieldLocality>().IsVisibleTo(npc, player) != true)
            return;
        foreach (var quest in quests.GetLog(player).Quests.Values)
        {
            if (quest.IsActive && ObjectiveType(quest.Template) == MissionRollType.FindPerson && RequiresBoundObjective(quest))
                TryAdvanceNpc(player, quest, npc, MissionRollType.FindPerson);
        }
    }

    public void OnInsuranceSaved(Player player, string mission)
    {
        lock (player.PersistenceGate)
        {
            if (!quests.CanProgressObjective(player) || !quests.GetLog(player).Quests.TryGetValue(mission, out var quest)
                || quest.Source != QuestSource.Template || !quest.IsActive || quest.IsRewardPending
                || quest.Template.Objective is not { Interaction: "InsuranceSave" } objective
                || player.Playfield?.ResourceId != objective.Playfield)
                return;
            if (quests.TryEarnBoundObjective(player, quest, null, null))
                quests.DeliverEarnedObjective(player, quest);
        }
    }

    internal void AdvanceKill(Player player, PlayerQuest quest, NpcCharacter npc)
        => TryAdvanceNpc(player, quest, npc, MissionRollType.KillPerson);

    void TryAdvanceNpc(Player player, PlayerQuest quest, NpcCharacter npc, MissionRollType type)
    {
        lock (player.PersistenceGate)
        {
            if (quest.Template.TeamSelection is { } selection)
            {
                if (type != MissionRollType.KillPerson || !npc.IsDead || !quest.IsActive || quest.IsRewardPending
                    || npc.Playfield is not QuestDungeonPlayfield assigned || !ReferenceEquals(assigned, player.Playfield)
                    || assigned.QuestId != quest.QuestId || assigned.Layout.Assignment != selection.Dungeon
                    || assigned.Layout.PopulationProfile?.Voyage?.Objective != quest.Template.Objective.Npc
                    || !selection.CharacterIds.Contains(player.Identity.Instance)
                    || assigned.TokenProgress?.DefeatedAssignedTarget(npc, player.Identity.Instance) != true)
                    return;
                quest.Progress = quest.RequiredCount; // Already durable in the shared defeat transaction.
                return;
            }

            if (!quests.CanProgressObjective(player) || !quest.IsActive || quest.IsRewardPending
                || !QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var parameters)
                || parameters.ObjectiveNpc is not { IsValid: true } binding
                || binding.MissionType != (int)type || !HoldsObjectiveAuthority(player, parameters, binding.OwnerId)
                || binding.QuestId != quest.QuestId || npc.Identity != binding.Identity
                || npc.Playfield is not QuestDungeonPlayfield world
                || !ReferenceEquals(player.Playfield, world) || world.Identity.Instance != parameters.DungeonPlayfield
                || world.QuestId != quest.QuestId
                || !world.GetRequiredService<DynelRegistry>().TryGet(npc.Identity, out var registered)
                || !ReferenceEquals(registered, npc))
                return;

            if (type == MissionRollType.FindPerson
                && (player.GetEdgeDistanceTo(npc) > LootableDynel.OpenRange || !player.HasLineOfSightTo(npc)))
                return;
            if (!quests.TryEarnBoundObjective(player, quest, parameters, null)
                && type == MissionRollType.KillPerson && !player.IsPersistenceQuarantined)
            {
                quest.NpcObjectiveCommitPending = true;
                quest.NextRewardRetryUtcTicks = now().AddSeconds(5).Ticks;
            }
        }
    }

    internal void RetryPendingKill(Player player, PlayerQuest quest)
    {
        lock (player.PersistenceGate)
        {
            quest.NextRewardRetryUtcTicks = now().AddSeconds(5).Ticks;
            if (QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var parameters)
                && parameters.ObjectiveNpc is { IsValid: true } binding && binding.MissionType == (int)MissionRollType.KillPerson
                && HoldsObjectiveAuthority(player, parameters, binding.OwnerId))
                quests.TryEarnBoundObjective(player, quest, parameters, null);
        }
    }

    public bool TryUseItem(Player player, Identity sourceSlot, Identity target, out bool handled)
    {
        handled = false;
        lock (player.PersistenceGate)
        {
            // Mission targets must never fall through to ordinary item spells, even for another key holder.
            if (player.Playfield is { } currentWorld
                && currentWorld.GetRequiredService<DynelRegistry>().TryGet(target, out var registeredTarget)
                && registeredTarget is MissionObjectiveItem)
                handled = true;
            if (!quests.CanProgressObjective(player))
                return false;
            player.Inventory.TryGetUseItem(sourceSlot, out Item source);
            foreach (var quest in quests.GetLog(player).Quests.Values)
            {
                if (quest.Source != QuestSource.Generated
                    || !QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var parameters))
                    continue;
                MissionRollType type = ObjectiveType(quest.Template);
                MissionItemObjectiveBinding? binding = type switch
                {
                    MissionRollType.RepairMachine => parameters.ObjectiveTool,
                    MissionRollType.FindItemReturn => parameters.ObjectiveItem,
                    _ => null
                };
                bool ownsTarget = type == MissionRollType.RepairMachine && parameters.ObjectiveItem?.Identity == target;
                if (binding?.IsValid != true || (source?.Identity != binding.Identity && !ownsTarget))
                    continue;
                handled = true;
                if (!quest.IsActive || quest.IsRewardPending || source == null || source.Locked || !source.IsPersisted
                    || !HoldsObjectiveAuthority(player, parameters, binding.OwnerId) || binding.QuestId != quest.QuestId
                    || source.Identity != binding.Identity || source.InstanceId != binding.Instance
                    || source.LowId != binding.LowId || source.HighId != binding.HighId || source.Quality != binding.Quality
                    || source.StackCount != 1)
                    return false;

                var world = player.Playfield!;
                if (!world.GetRequiredService<DynelRegistry>().TryGet(target, out var destination))
                    return false;
                bool validDestination = type == MissionRollType.RepairMachine
                    ? IsAcceptedMachine(player, quest, parameters, world, destination)
                    : IsIssuingTerminal(player, quest, parameters, world, destination, target);
                if (!validDestination)
                    return false;
                if (sourceSlot.Type != IdentityType.Inventory)
                {
                    ClientFeedback.Send(player, "Move the mission item into your main inventory before using it.");
                    return false;
                }
                return UseAcceptedItem(player, quest, parameters, sourceSlot, source);
            }
            return false;
        }
    }

    // Null leaves unrelated uses to their usual owner. Only an exact, active objective
    // may claim a placement. A malformed or distant use of its tool fails closed.
    internal bool? TryUseTemplateObjective(Player player, Identity slot, Identity target, bool selected)
    {
        if (player.Playfield is not { } world || player.QuestLog is not { } log)
            return null;
        lock (player.PersistenceGate)
        {
            foreach (var quest in log.Quests.Values)
            {
                var objective = quest.Template.Objective;
                if (quest.Source != QuestSource.Template || !quest.IsActive || objective.Interaction == null
                    || objective.Playfield != world.ResourceId)
                    continue;

                var registry = world.GetRequiredService<DynelRegistry>();
                var data = world.GetRequiredService<IGameData>();
                registry.TryGet(target, out var placed);
                bool worldTarget = placed is WorldItem prop && objective.WorldItem != null
                    && data.TryGetHashInstance(objective.WorldItem, out var targetItem)
                    && targetItem.TemplateIds is [var id] && prop.Template.Id == id;
                Item? tool = null;
                bool correctTool = objective.SpecItem != null && slot.Type == IdentityType.Inventory
                    && player.Inventory.Inventory.Content.TryGetValue(slot.Instance, out tool)
                    && data.TryGetHashInstance(objective.SpecItem, out var family)
                    && family.TemplateIds is [var itemId] && tool.LowId == itemId && tool.HighId == itemId;
                if (!worldTarget && !correctTool)
                    continue;

                if (!quests.CanProgressObjective(player) || quest.IsRewardPending
                    || !registry.TryGet(player.Identity, out var owner) || !ReferenceEquals(owner, player)
                    || placed == null || placed.SpawnSource != SpawnSource.HashSpawn || !ReferenceEquals(placed.Playfield, world)
                    || !(player.GetEdgeDistanceTo(placed) <= LootableDynel.OpenRange)
                    || (objective.SpecItem != null && (!correctTool || tool is not { Locked: false, StackCount: 1 }
                        || tool.InstanceId <= 0 || InventoryMoveService.IsBagItem(tool))))
                    return false;
                bool matches = objective.Interaction switch
                {
                    "UseWorld" => worldTarget && slot == Identity.None,
                    "ItemOnWorld" => worldTarget && !selected,
                    "UseOnSelectedNpc" or "EscortNpc" => selected && placed is NpcCharacter { IsDead: false } npc
                        && npc.SpawnHash == objective.Npc && player.Target == target && player.HasLineOfSightTo(npc),
                    _ => false
                };
                if (!matches)
                    return false;

                if (objective.Interaction == "EscortNpc")
                    return TryStartEscort(player, (NpcCharacter)placed, tool!, slot, objective);

                bool Earn() => objective.Consume
                    ? UseAcceptedItem(player, quest, null, slot, tool!)
                    : quests.TryEarnBoundObjective(player, quest, null, null, tool);
                bool earned = objective.SpawnNativeEncounter
                    ? world.GetRequiredService<SpawnService>().TrySpawnQuestActor(player, (WorldItem)placed, tool!, Earn)
                    : Earn();
                if (earned)
                {
                    if (objective.ProvokeTarget && placed is NpcCharacter { Brain: { } brain } opponent)
                    {
                        brain.AddThreatFrom(player, NpcAiRules.ProximityHate);
                        opponent.StartFighting(player.Identity, 0);
                    }
                    quests.DeliverEarnedObjective(player, quest);
                }
                return earned;
            }
            // A chartered escort tool must not fall through to its raw charm when its quest is inactive.
            if (slot.Type == IdentityType.Inventory && player.Inventory.Inventory.Content.TryGetValue(slot.Instance, out Item used)
                && used.Definition.SpellList.ContainsKey(EventType.OnUse)
                && quests.Catalog.Templates.Any(template => template.Objective is { Interaction: "EscortNpc" } escort
                    && ItemMatches(world, used, escort.SpecItem!)))
                return false;
            return null;
        }
    }

    static bool ItemMatches(ZonePlayfield world, Item item, string hash)
        => world.GetRequiredService<IGameData>().TryGetHashInstance(hash, out var family)
            && family.TemplateIds is [var id] && item.LowId == id && item.HighId == id;

    bool TryStartEscort(Player player, NpcCharacter npc, Item notice, Identity slot, QuestObjective objective)
    {
        int nano = objective.EscortNano!.Value;
        if (npc.Pet != null || !notice.Definition.SpellList.TryGetValue(EventType.OnUse, out var spells)
            || !spells.Any(row => row.Is(FunctionType.CastNano) && row.TryReadInt(0, out int id) && id == nano)
            || !notice.Definition.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToUse,
                player.ResolveRequirement, stat => npc.Stats.Get(stat), npc.ResolveRequirement, slot))
            return false;

        var world = player.Playfield!;
        return NanoRuntime.TryApplyImmediate(player, npc, nano, items, world.GetRequiredService<IInventoryRepository>(), now())
            && npc.Pet is { Charm: { } charm } pet && ReferenceEquals(pet.Owner, player) && charm.NanoId == nano;
    }

    internal void TryFinishEscort(Player player, NpcCharacter destination)
    {
        if (player.Playfield is not { } world || !ReferenceEquals(destination.Playfield, world) || destination.IsDead
            || player.OwnedPets.Count == 0 || player.QuestLog is not { } log)
            return;
        lock (player.PersistenceGate)
        {
            if (!quests.CanProgressObjective(player) || !(player.GetEdgeDistanceTo(destination) <= LootableDynel.OpenRange)
                || !player.HasLineOfSightTo(destination))
                return;

            foreach (PlayerQuest quest in log.Quests.Values)
            {
                var objective = quest.Template.Objective;
                if (quest.Source != QuestSource.Template || !quest.IsActive || quest.IsRewardPending
                    || objective.Interaction != "EscortNpc" || objective.Playfield != world.ResourceId
                    || destination.SpawnSource != SpawnSource.HashSpawn || destination.SpawnHash != objective.EscortDestination)
                    continue;
                var escort = player.OwnedPets.All.FirstOrDefault(npc => npc.SpawnHash == objective.Npc && !npc.IsDead
                    && ReferenceEquals(npc.Playfield, world) && npc.Pet is { Charm: { } charm } pet
                    && ReferenceEquals(pet.Owner, player) && !pet.HasExpired(now()) && charm.NanoId == objective.EscortNano
                    && npc.GetEdgeDistanceTo(destination) <= objective.EscortRange);
                if (escort == null)
                    continue;

                foreach (var (placement, notice) in player.Inventory.Inventory.EnumerateSlots())
                {
                    if (notice is not { Locked: false, IsPersisted: true, StackCount: 1 }
                        || !ItemMatches(world, notice, objective.SpecItem!))
                        continue;
                    if (UseAcceptedItem(player, quest, null, new Identity { Type = IdentityType.Inventory, Instance = placement }, notice))
                    {
                        world.GetRequiredService<PetService>().Dismiss(escort, "escort completed", charmTurnsOnOwner: false);
                        quests.DeliverEarnedObjective(player, quest);
                    }
                    return;
                }
            }
        }
    }

    internal bool TryConversationObjective(Player player, NpcCharacter npc, string mission)
    {
        if (player.Playfield is not { } world || !ReferenceEquals(npc.Playfield, world) || npc.IsDead
            || !(player.GetEdgeDistanceTo(npc) <= LootableDynel.OpenRange))
            return false;
        lock (player.PersistenceGate)
        {
            if (!quests.CanProgressObjective(player) || !quests.GetLog(player).Quests.TryGetValue(mission, out var quest)
                || quest.Source != QuestSource.Template || !quest.IsActive || quest.IsRewardPending
                || npc.SpawnSource != SpawnSource.HashSpawn || quest.Template.Objective is not { } objective
                || objective.Playfield != world.ResourceId || objective.Npc != npc.SpawnHash)
                return false;

            if (objective.Interaction == "ConversationEncounter")
                return world.GetRequiredService<SpawnService>().TryStartChallenge(player, npc,
                    objective.Reinforcement!, objective.ReinforcementLevel!.Value, () => FinishChallenge(player, quest));
            if (objective.Interaction != "DefeatedByNpc"
                || objective.MinimumAgeSeconds is int delay && now() < quest.AssignedAtUtc.AddSeconds(delay))
                return false;

            // Complete the objective only after the real death path has run. Reward delivery waits
            // for revival, and the earned objective then follows the regular mission restore path.
            return player.ApplyConversationDefeat(npc) && quests.TryEarnBoundObjective(player, quest, null, null);
        }
    }

    bool FinishChallenge(Player player, PlayerQuest quest)
    {
        lock (player.PersistenceGate)
        {
            if (!quests.CanProgressObjective(player) || !quest.IsActive || quest.IsRewardPending)
                return false;
            if (!quests.TryEarnBoundObjective(player, quest, null, null))
                return false;
            quests.DeliverEarnedObjective(player, quest);
            return true;
        }
    }

    internal bool TryRetireExpiredItem(Player player, PlayerQuest quest)
    {
        if (!quests.CanProgressObjective(player) || player.Playfield is not { } field
            || field.GetService<IGameData>()?.TryGetHashInstance(quest.Template.RetireItemOnExpiry!, out var family) != true
            || family.TemplateIds is not [var template]
            || field.GetService<IInventoryItemRetirement>() is not { } inventory)
            return false;

        return inventory.TryRetireOwnedTemplate(player, template);
    }

    static bool IsAcceptedMachine(Player player, PlayerQuest quest, QuestDungeonParameters parameters, ZonePlayfield world,
        Dynel? destination)
        => world is QuestDungeonPlayfield dungeon && dungeon.QuestId == quest.QuestId
            && dungeon.Identity.Instance == parameters.DungeonPlayfield
            && destination is MissionObjectiveItem machine && parameters.ObjectiveItem?.SameAs(machine.Binding) == true
            && !(player.GetEdgeDistanceTo(machine) > LootableDynel.OpenRange);

    static bool IsIssuingTerminal(Player player, PlayerQuest quest, QuestDungeonParameters parameters, ZonePlayfield world,
        Dynel? destination, Identity target)
        => quest.Progress == 1 && parameters.OriginPlayfield == world.Identity.Instance
            && parameters.OriginTerminal == target && destination is MissionTerminal terminal
            && !(player.GetEdgeDistanceTo(terminal) > LootableDynel.OpenRange);

    // Exact item custody and the observed payout belong to the accepting character. Team admission does not confer either.
    static bool HoldsObjectiveAuthority(Player player, QuestDungeonParameters parameters, int ownerId)
        => ownerId == player.Identity.Instance
            && (parameters.TeamRoster == null || parameters.TeamRoster.AcceptingCharacterId == ownerId);

    bool UseAcceptedItem(Player player, PlayerQuest quest, QuestDungeonParameters? parameters, Identity sourceSlot, Item source)
    {
        Container page = player.Inventory.Inventory;
        int placement = sourceSlot.Instance;
        if (!quests.TryEarnBoundObjective(player, quest, parameters,
            QuestService.ToMissionItem(source.ToRecord(page.Identity, placement, source.StackCount)), source))
            return false;
        try
        {
            if (!ReferenceEquals(page.Remove(placement), source))
                throw new InvalidOperationException("Committed mission source changed before publication.");
            ModuleHooks.ItemMoved(player, source, ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Inventory),
                ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Destroyed));
            player.Session?.Send(new TemplateActionMessage
            {
                Identity = player.Identity, ItemLowId = source.LowId, ItemHighId = source.HighId,
                Quality = source.Quality, Placement = sourceSlot, Count = 1,
                Action = TemplateActionType.Use, Unknown3 = (int)player.Identity.Type, Unknown4 = player.Identity.Instance
            });
            player.Session?.Send(new CharacterActionMessage
            {
                Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = sourceSlot
            });
            return true;
        }
        catch (Exception exception)
        {
            quests.CompletionFailure(player, exception, committed: true);
            return false;
        }
    }

    public bool TryPickup(Player player, MissionObjectiveItem objective)
    {
        var playfield = player.Playfield;
        var logger = playfield?.GetService<IZoneLogger>();
        double distance = objective.GetEdgeDistanceTo(player);
        bool collected = playfield is QuestDungeonPlayfield && objective.TryPickup(player);
        logger?.Info($"Mission pickup actor={player.Identity} target={objective.Identity} quest={objective.Binding.QuestId} edgeDistance={distance} collected={collected}");
        return collected;
    }

    // The dynel delegates its collection under the pickup gate and then publishes the original pickup packets.
    internal bool TryCollectItem(Player player, MissionObjectiveItem objective)
    {
        lock (player.PersistenceGate)
        {
            if (!quests.CanProgressObjective(player) || objective.Playfield is not QuestDungeonPlayfield world
                || !ReferenceEquals(player.Playfield, world) || player.Identity.Instance != objective.Binding.OwnerId
                || !quests.GetLog(player).Quests.TryGetValue(objective.Binding.QuestId, out PlayerQuest? quest)
                || !quest.IsActive || quest.IsRewardPending
                || ObjectiveType(quest.Template) is not (MissionRollType.FindItem or MissionRollType.FindItemReturn)
                || quest.Progress != 0
                || !QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var parameters)
                || !HoldsObjectiveAuthority(player, parameters, objective.Binding.OwnerId)
                || parameters.DungeonPlayfield != world.Identity.Instance
                || parameters.ObjectiveItem?.SameAs(objective.Binding) != true
                || player.GetEdgeDistanceTo(objective) > LootableDynel.OpenRange
                || !world.GetRequiredService<DynelRegistry>().TryGet(objective.Identity, out var current)
                || !ReferenceEquals(current, objective))
                return false;

            bool committed = false;
            try
            {
                Item item = items.Create(objective.LowId, objective.HighId, objective.Quality,
                    ItemSource.Quest, 1, objective.Identity.Instance, objective.Identity);
                if (!InventoryGrantPlan.TryCreate(player, [item], out var grant))
                {
                    ClientFeedback.Send(player, "Make inventory space before picking up the mission item.");
                    return false;
                }
                bool isReturn = ObjectiveType(quest.Template) == MissionRollType.FindItemReturn;
                if (!quests.TryCommitObjectivePickup(player, quest, world, objective.Binding, grant))
                    return false;
                committed = true;
                grant.PublishAfterCommit(notify: false,
                    from: ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.World, objective.Identity));
                quest.Progress = isReturn ? 1 : quest.RequiredCount;
                quest.NextRewardRetryUtcTicks = 0;
                return true;
            }
            catch (Exception exception)
            {
                quests.CompletionFailure(player, exception, committed);
                return false;
            }
        }
    }
}
