namespace ZoneEngine_New.Core.Quests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Teams;

public sealed partial class QuestService
{
    static bool RequiresBoundObjective(PlayerQuest quest) => MissionObjectiveModule.RequiresBoundObjective(quest);

    internal bool CanProgressObjective(Player player) => _completionDao != null && CanDeliver(player);

    // A placement can restrict a single native inventory grant. Never reinterpret a client
    // literal as permission on other items, or run an unguarded grant on a missing quest.
    internal bool TryCollectInspectionItem(Player player, WorldItem source, string key)
    {
        lock (player.PersistenceGate)
        {
            if (key.Length != 4 || source.UseQuestHash != key || source.SpawnSource != SpawnSource.HashSpawn
                || player.Playfield is not { } world || !ReferenceEquals(source.Playfield, world)
                || !world.GetRequiredService<DynelRegistry>().TryGet(source.Identity, out var live) || live != source
                || !source.CanBeginUse(player) || !CanProgressObjective(player)
                || !GetLog(player).Quests.TryGetValue(key, out var quest) || quest.Source != QuestSource.Template
                || !quest.IsActive || quest.Progress != 0 || quest.IsRewardPending
                || quest.Template.Objective.InspectionItems is not { } allowed
                || !TryReadInspectionGrant(source.Template, key, out var spell, out string hash)
                || !allowed.Contains(hash, StringComparer.Ordinal)
                || !world.GetRequiredService<IGameData>().TryGetHashInstance(hash, out var reward)
                || reward.TemplateIds is not [var id] || !player.Inventory.IsHydrated
                || player.Inventory.Inventory.FindFreeSlot() < 0 || UniqueItems.Holds(player, id, id))
                return false;

            return ItemUseFunctions.SpawnItem(player, spell);
        }
    }

    internal static bool TryReadInspectionGrant(ItemTemplate template, string key, out ItemSpell spell, out string hash)
    {
        spell = null!;
        hash = string.Empty;
        if (key.Length != 4 || !template.SpellList.TryGetValue(EventType.OnUse, out var rows)
            || rows is not [var grant] || !grant.Is(FunctionType.SpawnItem)
            || grant.TickCount != 1 || grant.TickInterval != 0 || grant.Target != (int)ItemTarget.Wearer
            || !grant.TryReadString(0, out hash) || string.IsNullOrWhiteSpace(hash)
            || !grant.TryReadInt(1, out var quality) || quality < 1
            || grant.ArgumentCount != 8 || !grant.TryReadInt(2, out var minimum) || minimum != 0
            || !grant.TryReadInt(4, out var flags) || flags != 1 || !grant.TryReadInt(3, out var lifetime) || lifetime != -1
            || !grant.TryReadInt(5, out var x) || x != 0 || !grant.TryReadInt(6, out var y) || y != 0
            || !grant.TryReadInt(7, out var z) || z != 0)
            return false;

        int packed = key[0] << 24 | key[1] << 16 | key[2] << 8 | key[3];
        if (grant.Requirements.Count != 0 && (grant.Requirements is not [var condition]
            || (Operator)condition.Operator != RequirementPredicates.ActiveQuest
            || condition.Target != (int)ItemTarget.Self || condition.StatNumber != 0 || condition.Value != packed))
            return false;
        spell = grant;
        return true;
    }

    internal bool TryEarnBoundObjective(Player player, PlayerQuest quest, QuestDungeonParameters? parameters,
        MissionItemInstanceData? removal, Item? tool = null)
    {
        if (!Monitor.IsEntered(player.PersistenceGate))
            throw new InvalidOperationException("Mission objective earning requires the player's persistence gate.");
        if (!CanEarnTeamReward(player, quest))
            return false;
        bool committed = false;
        try
        {
            _flush.HardFlush(player);
            // A just-issued tool may still have been queued for its first inventory save.
            if (parameters == null && quest.Template.Objective.SpecItem != null && tool is not { IsPersisted: true })
                return false;
            var result = _completionDao!.Execute(player.Identity.Instance, null!, tx =>
            {
                var completion = RequireCompletion(tx);
                var stored = completion.ReadCharacterQuest(quest.QuestId);
                RequireCurrent(stored, quest, player);
                if (stored.State != (int)QuestState.Active || stored.Progress >= stored.RequiredCount
                    || (parameters == null
                        ? quest.Source != QuestSource.Template || quest.Template.Objective.Interaction == null
                        : quest.Source != QuestSource.Generated
                            || !QuestDungeonParameters.TryParse(stored.AcgBuildingGeneratorJson, out var durable)
                            || durable.ToJson() != parameters.ToJson()
                            || quest.Template.IsReturnItem && stored.Progress != 1))
                    throw new InvalidOperationException("Mission objective is no longer collectible.");
                return EarnWithToken(tx, completion, player, quest, new()
                {
                    QuestId = quest.QuestId, AssignedAtUtcTicks = stored.AssignedAtUtcTicks,
                    ExpectedDefinitionJson = stored.DefinitionJson,
                    ExpectedAcgBuildingGeneratorJson = stored.AcgBuildingGeneratorJson,
                    NowUtcTicks = _now().Ticks, Removals = removal == null ? [] : [removal]
                });
            });
            if (result.Status != CharacterQuestCompletionStatus.Earned)
                return false;
            committed = true;
            quest.Progress = quest.RequiredCount;
            quest.NpcObjectiveCommitPending = false;
            quest.NextRewardRetryUtcTicks = 0;
            return true;
        }
        catch (Exception exception)
        {
            CompletionFailure(player, exception, committed);
            return false;
        }
    }

    internal bool TryCommitObjectivePickup(Player player, PlayerQuest quest, QuestDungeonPlayfield world,
        MissionItemObjectiveBinding binding, InventoryGrantPlan grant)
    {
        if (!Monitor.IsEntered(player.PersistenceGate))
            throw new InvalidOperationException("Mission objective collection requires the player's persistence gate.");
        bool isReturn = quest.Template.IsReturnItem;
        if (!isReturn && !CanEarnTeamReward(player, quest))
            return false;
        _flush.HardFlush(player);
        var result = _completionDao!.Execute(player.Identity.Instance, null!, tx =>
        {
            var completion = RequireCompletion(tx);
            var stored = completion.ReadCharacterQuest(quest.QuestId);
            RequireCurrent(stored, quest, player);
            if (stored.Source != (int)QuestSource.Generated || stored.OwnerId != player.Identity.Instance
                || !QuestDungeonParameters.TryParse(stored.AcgBuildingGeneratorJson, out var durable)
                || durable.ObjectiveItem?.SameAs(binding) != true
                || durable.DungeonPlayfield != world.Identity.Instance)
                throw new InvalidOperationException("Objective does not match the accepted mission.");
            var request = new CharacterQuestEarnRequest
            {
                QuestId = quest.QuestId, AssignedAtUtcTicks = stored.AssignedAtUtcTicks,
                ExpectedDefinitionJson = stored.DefinitionJson,
                ExpectedAcgBuildingGeneratorJson = stored.AcgBuildingGeneratorJson,
                NowUtcTicks = _now().Ticks, Grants = grant.Rows.Select(ToMissionItem).ToArray()
            };
            return isReturn
                ? (tx as ICharacterQuestObjectiveCollectionTransaction
                    ?? throw new InvalidOperationException("Mission DAO cannot persist partial objective collection."))
                    .TryCollectCharacterQuestItem(request)
                : EarnWithToken(tx, completion, player, quest, request);
        });
        return result.Status == (isReturn ? CharacterQuestCompletionStatus.Collected : CharacterQuestCompletionStatus.Earned);
    }

    // The trade has returned the exact offer. Persist that return before publishing either contact's progress.
    internal bool TryInspectTemplateItems(Player player, NpcCharacter npc, string hash, IReadOnlyList<Item> items)
    {
        if (!Monitor.IsEntered(player.PersistenceGate))
            throw new InvalidOperationException("Quest inspection requires the player's persistence gate.");
        if (!CanProgressObjective(player) || player.Playfield is not { } playfield || !ReferenceEquals(npc.Playfield, playfield)
            || !GetLog(player).Quests.TryGetValue(hash, out var quest) || quest.Source != QuestSource.Template
            || !quest.IsActive || quest.Progress is not (0 or 1) || quest.RequiredCount != 2
            || quest.Template.Objective.InspectionNpc is not { } first || !quest.Template.IsReturnItem
            || !Matches(npc, quest.Progress == 0 ? first : quest.Template.Objective.Npc)
            || quest.Template.Objective.Playfield is int id && playfield.ResourceId != id
            || quest.Template.Objective.InspectionItems is not { } required || required.Length != items.Count
            || items.Any(item => !item.IsPersisted || item.InstanceId <= 0 || item.StackCount != 1)
            || !required.All(key => items.Any(item => HashHolds(playfield.GetRequiredService<IGameData>(), key, item))))
            return false;

        if (quest.Progress == 1)
        {
            Complete(player, quest);
            return quest.State == QuestState.Completed || quest.IsRewardPending;
        }

        try
        {
            _flush.HardFlush(player);
            quest.Progress = 1;
            Save(player, quest);
            return true;
        }
        catch (Exception exception)
        {
            quest.Progress = 0;
            CompletionFailure(player, exception, false);
            return false;
        }
    }

    internal bool TryTurnInTemplateItems(Player player, NpcCharacter npc, string hash,
        IReadOnlyList<Item> items, Action publishAcceptedTrade, int? exchangeItemId)
    {
        if (!Monitor.IsEntered(player.PersistenceGate))
            throw new InvalidOperationException("Quest turn-in requires the player's persistence gate.");
        if (!CanProgressObjective(player) || player.Playfield is not { } playfield || !ReferenceEquals(npc.Playfield, playfield)
            || !GetLog(player).Quests.TryGetValue(hash, out var quest) || quest.Source != QuestSource.Template
            || !quest.IsActive || quest.IsRewardPending || !quest.Template.IsReturnItem
            || quest.Template.Objective.InspectionNpc != null
            || quest.Template.Objective.Playfield is int id && playfield.ResourceId != id
            || !Matches(npc, quest.Template.Objective.Npc)
            || quest.Template.Objective.SpecItem is not { } target
            || !items.Any(item => HashHolds(playfield.GetRequiredService<IGameData>(), target, item))
            || items.Any(item => !item.Locked || !item.IsPersisted || item.InstanceId <= 0
                || item.StackCount != 1 || InventoryMoveService.IsBagItem(item)))
            return false;

        InventoryGrantPlan? exchange = null;
        bool committed = false;
        try
        {
            _flush.HardFlush(player);
            // This item depends on the surrendered weapon. Save it with the offer retirement,
            // so a deferred XP/credits delivery never needs to reconstruct or replay the trade.
            if (exchangeItemId is int exchangeId)
            {
                if (items.Any(item => item.LowId != item.HighId || item.Quality != 1))
                    return false;
                var resultItem = _items.CreateWithNewInstance(exchangeId, exchangeId, 1, ItemSource.Quest);
                if (!InventoryGrantPlan.TryCreate(player, [resultItem], out exchange))
                    return false;
            }
            var result = _completionDao!.Execute(player.Identity.Instance, null!, tx =>
            {
                var completion = RequireCompletion(tx);
                var stored = completion.ReadCharacterQuest(hash);
                RequireCurrent(stored, quest, player);
                var earned = EarnWithToken(tx, completion, player, quest, new CharacterQuestEarnRequest
                {
                    QuestId = hash, AssignedAtUtcTicks = quest.AssignedAtUtc.Ticks,
                    ExpectedDefinitionJson = stored.DefinitionJson,
                    ExpectedAcgBuildingGeneratorJson = stored.AcgBuildingGeneratorJson, NowUtcTicks = _now().Ticks,
                    Grants = exchange?.Rows.Select(ToMissionItem).ToArray() ?? []
                });
                if (earned.Status != CharacterQuestCompletionStatus.Earned)
                    return earned.Status;
                if (tx is not IMissionInventoryMutationTransaction inventory)
                    throw new InvalidOperationException("Mission DAO cannot retire an NPC trade offer.");
                var parking = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance };
                foreach (Item item in items)
                    inventory.RetireNpcTradeOffer(ToMissionItem(item.ToRecord(parking, item.InstanceId, item.StackCount)));
                return earned.Status;
            });
            if (result != CharacterQuestCompletionStatus.Earned)
                return false;
            committed = true;
            quest.Progress = quest.RequiredCount;
            quest.NextRewardRetryUtcTicks = 0;
            publishAcceptedTrade();
            exchange?.PublishAfterCommit();
            Complete(player, quest);
            return true;
        }
        catch (Exception exception)
        {
            CompletionFailure(player, exception, committed);
            return committed;
        }
    }

    internal bool TryCollectFindItem(Player player, MissionObjectiveItem objective)
        => _missionObjectives.TryCollectItem(player, objective);

    internal bool TryConversationObjective(Player player, NpcCharacter npc, string mission)
        => _missionObjectives.TryConversationObjective(player, npc, mission);

    internal bool? TryUseTemplateObjective(Player player, Identity slot, Identity target, bool selected = false)
        => _missionObjectives.TryUseTemplateObjective(player, slot, target, selected);

    internal void DeliverEarnedObjective(Player player, PlayerQuest quest)
    {
        if (quest.IsRewardPending)
            Complete(player, quest);
    }

    public void RetryPendingRewards(Player player, bool force = false)
    {
        if (!CanDeliver(player) || _completionDao == null)
            return;
        var log = player.QuestLog ??= Load(player);
        ExpireDue(player, log);
        long now = _now().Ticks;
        foreach (var quest in log.Quests.Values.Where(q => q.IsActive && q.NpcObjectiveCommitPending
            && (force || q.NextRewardRetryUtcTicks <= now)).ToArray())
            _missionObjectives.RetryPendingKill(player, quest);
        foreach (var quest in log.Quests.Values.Where(q => q.IsRewardPending
            && (force || q.NextRewardRetryUtcTicks <= now)).ToArray())
            Complete(player, quest);
    }

    static bool CanEarnTeamReward(Player player, PlayerQuest quest)
        => quest.AcceptedTeam is not { } roster || IsSupportedTeamRewardRecipient(roster, player.Identity.Instance,
            player.Playfield?.GetService<TeamService>()?.GetTeam(player));

    internal static bool IsSupportedTeamRewardRecipient(AcceptedMissionTeamRoster roster, int characterId, TeamSnapshot? current)
        => roster.AcceptingCharacterId == characterId && current is { IsRaid: false }
            && current.TeamId == roster.TeamId && current.MemberIds.Contains(characterId);

    static bool CanDeliver(Player player) => !player.IsDead && !player.IsPersistenceQuarantined && !player.SaveState.WorldKillXpDraining
        && player.Inventory.IsHydrated && player.Playfield != null
        && player.Session is { State: SessionState.InPlay } session && ReferenceEquals(session.Player, player);

    void Complete(Player player, PlayerQuest quest)
    {
        lock (player.PersistenceGate)
        {
            if (!CanDeliver(player) || _completionDao == null || !quest.IsActive
                || quest.AcceptedTeam != null && (!quest.IsRewardPending || quest.AcceptedTeam.AcceptingCharacterId != player.Identity.Instance))
                return;
            quest.NextRewardRetryUtcTicks = _now().AddSeconds(5).Ticks;
            bool committed = false;
            try
            {
                _flush.HardFlush(player);
                // Earning is durable even when capacity, content availability or delivery fails later.
                FrozenMissionTokenReward? tokenReward = null;
                var earned = _completionDao.Execute(player.Identity.Instance, null!, tx =>
                {
                    var completion = RequireCompletion(tx);
                    var stored = completion.ReadCharacterQuest(quest.QuestId);
                    RequireCurrent(stored, quest, player);
                    if (RequiresBoundObjective(quest) && stored.Progress < stored.RequiredCount)
                        throw new InvalidOperationException("Mission completion requires its committed exact objective event.");
                if (quest.Template.Objective.InspectionNpc != null && (stored.RequiredCount != 2 || stored.Progress < 1))
                    throw new InvalidOperationException("The first item inspection has not been saved.");
                    var result = EarnWithToken(tx, completion, player, quest, new()
                    {
                        QuestId = quest.QuestId, AssignedAtUtcTicks = stored.AssignedAtUtcTicks,
                        ExpectedDefinitionJson = stored.DefinitionJson,
                        ExpectedAcgBuildingGeneratorJson = stored.AcgBuildingGeneratorJson, NowUtcTicks = _now().Ticks
                    });
                    if (result.Status is CharacterQuestCompletionStatus.Earned or CharacterQuestCompletionStatus.AlreadyEarned)
                    {
                        tokenReward = ReadTokenReward(tx, player, quest, result.Quest);
                    }
                    return result;
                });
                if (earned.Status == CharacterQuestCompletionStatus.AlreadyApplied)
                {
                    // A different/uncertain publication already paid; never overwrite its durable stats with this actor.
                    player.QuarantinePersistence();
                    player.Session?.Close();
                    return;
                }
                if (earned.Status is not (CharacterQuestCompletionStatus.Earned or CharacterQuestCompletionStatus.AlreadyEarned))
                    return;
                quest.Progress = quest.RequiredCount;
                if (_snapshot == null)
                    throw new InvalidOperationException("Character snapshot service is unavailable; reward remains pending.");
                _snapshot.CommitOnline(player);
                QuestTemplate rewardTemplate = quest.Source == QuestSource.Generated
                    ? JsonSerializer.Deserialize<QuestTemplate>(earned.Quest.DefinitionJson, QuestTemplate.JsonOptions)
                        ?? throw new InvalidOperationException("Stored reward definition is unavailable.")
                    : quest.Template;
                var reward = rewardTemplate.Reward;
                var definitions = RewardItemsFor(player, quest, reward).ToList();
                if (tokenReward?.Won == true)
                {
                    definitions.Add(new QuestRewardItem { Id = tokenReward.ItemId, HighId = tokenReward.ItemId, Quality = tokenReward.Quality });
                }
                var items = new List<Item>();
                var skippedUnique = new List<string>();
                var used = new List<Item>();
                foreach (var definition in definitions)
                {
                    if (definition.Id <= 0 || definition.HighId is <= 0 || definition.Quality <= 0)
                        throw new InvalidOperationException("Reward item definition is invalid; delivery remains pending.");
                    int highId = definition.HighId ?? definition.Id;
                    // A Unique reward the character already holds is left out: the quest still completes on its dialog
                    // and pays the rest, rather than staying open until the held copy is gone. Checked on the template,
                    // so no item is minted for it.
                    if (IsUniqueTemplate(definition.Id) && (ZoneEngine_New.Core.Trade.TradeRules.WouldDuplicateUnique(player, definition.Id, highId)
                        || items.Any(existing => existing.LowId == definition.Id || existing.HighId == highId)))
                    {
                        skippedUnique.Add(string.IsNullOrEmpty(definition.Name) ? definition.Id.ToString(CultureInfo.InvariantCulture) : definition.Name);
                        continue;
                    }
                    // Live's virtual reward items (Daily Mission XP Reward, Token Add, Set Flag items) carry the Null
                    // flag: they are used on the player, never placed in the inventory, so no instance is minted.
                    if (IsUsedOnReward(definition.Id, highId, definition.Quality))
                    {
                        used.Add(_items.Create(definition.Id, highId, definition.Quality, ItemSource.Quest));
                        continue;
                    }
                    Item minted = _items.CreateWithNewInstance(definition.Id, highId, definition.Quality, ItemSource.Quest);
                    // A configured Count replaces the template's mint count, as a daily login reward's does.
                    if (definition.Count is int count)
                        minted.StackCount = count;
                    items.Add(minted);
                }
                if (skippedUnique.Count > 0)
                    _logger.Info("Quest reward unique items already held, left out char=" + player.Identity.Instance
                        + " quest=" + quest.QuestId + " items=" + string.Join(", ", skippedUnique));
                QuestTemplate? successorTemplate = ResolveSuccessor(quest, rewardTemplate.NextStep);
                QuestLog? successorLog = successorTemplate == null ? null : GetLog(player);
                var xp = DirectXpRewardPlan.CreateQuestRewardWithVirtualItems(player, Math.Max(0, reward?.Xp ?? 0),
                    reward?.ProgressionUnit ?? GameData.ProgressionRewardUnit.Experience,
                    reward?.ShadowKnowledgeEligible ?? (quest.Source == QuestSource.Generated ? false : null),
                    reward?.FactionScaling, used, out var committedProgression);
                // Runtime vitals are published by the full XP plan; only durable stats belong in the reward transaction.
                var values = xp.Stats.Where(pair => !StatCollection.IsRuntimeOnly(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => pair.Value);
                if (reward?.Credits > 0)
                    values[CharacterStat.Cash] = Characters.CashLimit.Clamp(
                        (long)player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base) + reward.Credits);
                if (rewardTemplate.MissionBit is int bit && MissionBits.IsValid(bit))
                {
                    var (stat, mask) = MissionBits.Locate(bit);
                    values[stat] = player.Stats.GetOrZero(stat, StatDetail.Base) | mask;
                }
                var expected = values.Keys.Select(stat => new MissionStatValueData
                {
                    StatIdentityType = (int)player.Identity.Type, StatId = (int)stat,
                    Value = player.Stats.GetOrZero(stat, StatDetail.Base)
                }).ToArray();
                PlayerQuest? successor = null;
                InventoryGrantPlan? grant = null;
                var skippedStartUnique = new List<string>();
                var result = _completionDao.Execute<CharacterQuestCompletionResult?>(player.Identity.Instance, null!, tx =>
                {
                    var completion = RequireCompletion(tx);
                    DateTime now = _now();
                    if (successorTemplate != null && CanAssignSuccessor(successorTemplate,
                            completion.ReadCharacterQuest(successorTemplate.Hash), earned.Quest.AssignedAtUtcTicks))
                    {
                        successor = NewAssignment(successorLog!, successorTemplate.Hash, QuestSource.Template, successorTemplate, now);
                        ValidateSuccessorStartItems(player, successorTemplate);
                        foreach (Item item in MintStartItems(player, successor))
                        {
                            if (UniqueItems.WouldDuplicate(player, item, out string name))
                            {
                                skippedStartUnique.Add(name);
                                continue;
                            }

                            items.Add(item);
                            if (UniqueItems.HasRepeatedUnique(items, out name))
                            {
                                items.RemoveAt(items.Count - 1);
                                skippedStartUnique.Add(name);
                            }
                        }
                    }

                    if (!InventoryGrantPlan.TryCreate(player, items, out InventoryGrantPlan planned, allowOverflow: true))
                        return null;
                    grant = planned;
                    var applied = completion.TryCompleteCharacterQuest(new()
                    {
                        QuestId = quest.QuestId, AssignedAtUtcTicks = earned.Quest.AssignedAtUtcTicks,
                        ExpectedTeamOwner = quest.Template.TeamSelection?.PullerId,
                        ExpectedDefinitionJson = earned.Quest.DefinitionJson,
                        ExpectedAcgBuildingGeneratorJson = earned.Quest.AcgBuildingGeneratorJson, NowUtcTicks = now.Ticks,
                        Successor = successor == null ? null : new()
                            { QuestId = successor.QuestId, Progress = successor.Progress, RequiredCount = successor.RequiredCount },
                        Grants = planned.Rows.Select(ToMissionItem).ToArray(), ExpectedStatValues = expected,
                        StatMutations = values.Select(pair => new MissionStatMutationData
                        {
                            StatIdentityType = (int)player.Identity.Type, StatId = (int)pair.Key,
                            Kind = MissionStatMutationKind.Set, Value = pair.Value,
                            MinimumValue = int.MinValue, MaximumValue = int.MaxValue
                        }).ToArray()
                    });
                    if (applied.Status == CharacterQuestCompletionStatus.Applied)
                        xp.SaveComposite(tx);
                    return applied;
                });
                if (result == null)
                {
                    NotifyPending(player, quest);
                    return;
                }
                if (result.Status != CharacterQuestCompletionStatus.Applied)
                {
                    _logger.Warn("Quest reward delivery not applied char=" + player.Identity.Instance
                        + " quest=" + quest.QuestId + " status=" + result.Status + " reason=" + result.Reason);
                    if (result.Status == CharacterQuestCompletionStatus.AlreadyApplied)
                    {
                        player.QuarantinePersistence();
                        player.Session?.Close();
                    }
                    return;
                }
                committed = true;
                // Retire any queued pre-reward checkpoint before publishing, so it cannot overwrite paid stats.
                player.SaveState.MarkCommitted(player.SaveState.NextSequence(), values.Select(pair => new StatRecord
                {
                    StatId = (int)pair.Key, StatValue = pair.Value
                }).ToArray(), location: null);
                quest.State = QuestState.Completed;
                quest.LastSavedUtc = _now();
                quest.RetiredTeamItems = result.RetiredDungeonItems.ToArray();
                // Local playtest: AddTemplate fills the first free client slot, so publish before key deletion opens a hole.
                try
                {
                    grant!.PublishAfterCommit();
                    if (quest.AcceptedTeam != null)
                    {
                        QuestJournal.SendEnded(player, quest, CharacterActionType.MissionAccomplished);
                        QuestJournal.Delete(player, quest);
                    }
                }
                finally
                {
                    // Durable lifecycle cleanup must still run if reward publication fails.
                    QuestEnded?.Invoke(player, quest);
                }
                xp.PublishAfterCommit(player);
                foreach (var pair in values.Where(pair => !xp.Stats.ContainsKey(pair.Key)))
                    player.Stats.Set(pair.Key, pair.Value, StatDetail.Base, dirty: true);
                player.FlushDirtyStats();
                if (used.Count > 0 && player.Playfield?.GetService<IInventoryRepository>() is IInventoryRepository inventory)
                    foreach (Item item in used)
                        item.Definition.ExecuteOnUseSpells(player, inventory, _items, source: player,
                            committedProgression: committedProgression);
                if (quest.AcceptedTeam == null)
                {
                    QuestJournal.SendEnded(player, quest, CharacterActionType.MissionAccomplished);
                    QuestJournal.Delete(player, quest);
                }
                _logger.Info("Quest completed and rewards committed char=" + player.Identity.Instance + " quest=" + quest.QuestId
                    + (tokenReward == null ? string.Empty : " tokenWon=" + tokenReward.Won + " tokenItem=" + tokenReward.ItemId
                        + " tokenKills=" + tokenReward.Killed + "/" + tokenReward.Total));
                if (successor != null)
                {
                    var log = successorLog!;
                    log.Quests[successor.QuestId] = successor;
                    if (!log.RestoringJournal)
                        QuestJournal.Send(player, successor, announce: true);
                    foreach (string name in skippedStartUnique)
                        ClientFeedback.SendFormatted(player, ClientFeedback.AlreadyHaveUniqueItem, name);
                }
            }
            catch (Exception exception)
            {
                CompletionFailure(player, exception, committed);
                if (quest.IsRewardPending && !player.IsPersistenceQuarantined)
                    NotifyPending(player, quest);
            }
        }
    }

    QuestTemplate? ResolveSuccessor(PlayerQuest predecessor, string? nextStep)
    {
        if (string.IsNullOrEmpty(nextStep))
            return null;
        if (string.Equals(nextStep, predecessor.QuestId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Quest {predecessor.QuestId} has an invalid successor '{nextStep}'. Completion remains pending.");
        if (!_catalog.TryGet(nextStep, out QuestTemplate successor))
        {
            // The catalog permits ordinary repeatable quests to name an unavailable follow-up.
            // One-shot, recoverable and instance chains require their target at catalog load.
            if (predecessor.Template.Once || predecessor.Template.RecoverNextStep || predecessor.Template.Instance != null)
                throw new InvalidDataException($"Quest {predecessor.QuestId} requires missing successor '{nextStep}'. Completion remains pending.");
            _logger.Warn($"Quest {predecessor.QuestId} has no definition for optional successor '{nextStep}'. Proceeding with the earned reward only.");
            return null;
        }
        if (successor.RequiredCount <= 0)
            throw new InvalidDataException($"Quest {predecessor.QuestId} has an invalid successor '{nextStep}'. Completion remains pending.");
        if (successor.PreviousStep is { } previous && (predecessor.Source != QuestSource.Template || previous != predecessor.QuestId)
            || IsInstanceFollowUp(successor) && successor.AlternateEntranceCode != predecessor.QuestId)
            throw new InvalidDataException($"Quest {predecessor.QuestId} does not authorize successor '{nextStep}'. Completion remains pending.");
        return successor;
    }

    static bool CanAssignSuccessor(QuestTemplate template, CharacterQuestCompletionSnapshotData? previous, long assigned)
        => (!template.Once || previous == null) && CharacterQuestSuccessorRequest.CanAssign(previous, assigned);

    static void ValidateSuccessorStartItems(Player player, QuestTemplate successor)
    {
        if (successor.StartItems is not { Count: > 0 } startItems)
            return;

        IItemTemplateCatalog templates = player.Playfield!.GetRequiredService<IItemTemplateCatalog>();
        foreach (QuestRewardItem definition in startItems)
        {
            int highId = definition.HighId ?? definition.Id;
            if (definition.Id <= 0 || highId <= 0 || definition.Quality <= 0
                || !templates.TryGet(definition.Id, out _) || !templates.TryGet(highId, out _))
                throw new InvalidDataException($"Quest {successor.Hash} has an unresolved start item '{definition.Hash ?? definition.Id.ToString(CultureInfo.InvariantCulture)}'. Completion remains pending.");
        }
    }

    /// <summary>The reward template carries the Unique flag (read from the template, nothing minted).</summary>
    bool IsUniqueTemplate(int templateId)
    {
        try
        {
            return (_items.CreateTemplate(templateId, templateId, 1).Flags & (int)ItemFlags.Unique) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The items a quest pays this player now. A Quests.json quest's come only from QuestRewards.json, by its reward
    /// hash: none when the hash has no entry or no entry matches. A generated quest's are the record stored with it.
    /// </summary>
    public IReadOnlyList<QuestRewardItem> RewardItemsFor(Player player, PlayerQuest quest, QuestReward? reward = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(quest);
        reward ??= quest.Template.Reward;
        if (quest.Source == QuestSource.Generated)
            return SelectRewardRecord(quest, reward);

        IReadOnlyList<QuestRewardItem> grants = _rewards != null
            && _rewards.TryResolve(reward?.Hash, player, quest, out var mapped) ? mapped : [];
        // The earned row persists the selected floor even after Progress becomes terminal.
        if (quest.Template.Instance is { Sequence: null } policy && quest.Progress > 0)
        {
            int index = quest.RequiredCount - policy.Required;
            if (index >= 0 && index < policy.Rooms.Length && policy.Rooms[index].Bonus is { } bonus)
                return [.. grants, bonus];
        }
        return grants;
    }

    /// <summary>A generated quest's stored record; records are alternatives, one chosen per accepted run.</summary>
    static IReadOnlyList<QuestRewardItem> SelectRewardRecord(PlayerQuest quest, QuestReward? reward)
    {
        if (reward?.Records is not { Count: > 0 }) return [];
        return reward.Records[QuestRewardTable.StableIndex(quest, reward.Records.Count)];
    }

    /// <summary>A reward item live uses on the player instead of handing over: its template has the Null flag.</summary>
    bool IsUsedOnReward(int lowId, int highId, int quality)
    {
        try
        {
            return (_items.CreateTemplate(lowId, highId, quality).Flags & (int)ItemFlags.Null) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    static ICharacterQuestCompletionTransaction RequireCompletion(IMissionDaoTransaction transaction)
        => transaction as ICharacterQuestCompletionTransaction
            ?? throw new InvalidOperationException("Mission DAO does not support atomic character quest rewards.");

    static void NotifyPending(Player player, PlayerQuest quest, bool uniqueConflict = false)
    {
        if (quest.RewardPendingNotified) return;
        quest.RewardPendingNotified = true;
        ClientFeedback.SendFormatted(player, ClientFeedback.PlainText, uniqueConflict
            ? "Mission objective complete. Your reward is saved. Use or remove the matching Unique item you already hold and keep inventory space free; delivery retries automatically and after reconnect."
            : "Mission objective complete. Your reward is saved and pending delivery. Make inventory space; delivery retries automatically and after reconnect.");
    }

    static void RequireCurrent(CharacterQuestCompletionSnapshotData stored, PlayerQuest quest, Player player)
    {
        if (stored == null || stored.CharacterId != player.Identity.Instance || stored.Source != (int)quest.Source
            || stored.AssignedAtUtcTicks != quest.AssignedAtUtc.Ticks
            || (quest.Source == QuestSource.Generated && (quest.Template.TeamSelection is { } team
                ? stored.OwnerType != (int)QuestOwnerType.Team || stored.OwnerId != team.PullerId
                    || stored.AcgBuildingGeneratorJson != null || stored.RequiredCount != 1
                    || Deserialize(stored.DefinitionJson)?.TeamSelection is not { } saved
                    || saved.Dungeon == null || saved.Dungeon != team.Dungeon || saved.Offer != team.Offer
                    || saved.PullerId != team.PullerId || saved.PullerLevel != team.PullerLevel
                    || saved.LeaderId != team.LeaderId || saved.TeamId != team.TeamId
                    || !saved.CharacterIds.SequenceEqual(team.CharacterIds) || !saved.CharacterIds.Contains(player.Identity.Instance)
                : stored.OwnerType != (int)QuestOwnerType.Character || stored.OwnerId != player.Identity.Instance
                    || stored.AcgBuildingGeneratorJson != quest.AcgBuildingGeneratorJson)))
            throw new InvalidOperationException("Accepted quest authority changed.");
    }

    internal static MissionItemInstanceData ToMissionItem(ItemInstanceRecord row) => new()
    {
        InstanceId = row.InstanceId, ContainerType = row.ContainerType, ContainerInstance = row.ContainerInstance,
        ContainerPlacement = row.ContainerPlacement, ItemType = row.ItemType, LowId = row.LowId, HighId = row.HighId,
        Quality = row.Quality, StackCount = row.StackCount, Source = (byte)row.Source
    };

    internal void CompletionFailure(Player player, Exception exception, bool committed)
    {
        if (committed || exception is MissionOfferConflictException or MissionCommitOutcomeUnknownException or DatabaseCommitOutcomeUnknownException
            || player.IsPersistenceQuarantined)
        {
            player.QuarantinePersistence();
            player.Session?.Close();
        }
        _logger.Error(exception, "Quest collection/reward delivery failed; no uncommitted success published and earned rewards remain recoverable.");
    }
}
