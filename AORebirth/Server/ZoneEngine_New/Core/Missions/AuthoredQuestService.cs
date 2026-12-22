namespace ZoneEngine_New.Core.Missions;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine.Core.Missions;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Network;
using DaoState = AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState;

/// <summary>Generic editable authored actions; inventory, rewards and mission transitions commit together.</summary>
public sealed partial class AuthoredQuestService
{
    readonly IMissionDao _dao;
    readonly InventoryFlushService _flush;
    readonly IItemBuilder _items;
    readonly IItemTemplateCatalog _templates;
    readonly IItemInstanceIdAllocator _ids;
    readonly AuthoredQuestCatalog _catalog;
    readonly IZoneLogger _logger;
    readonly Func<DateTime> _now;
    public InteractionContent Content => _catalog.Content;
    public AuthoredQuestService(IMissionDao dao, InventoryFlushService flush, IItemBuilder items,
        IItemTemplateCatalog templates, IItemInstanceIdAllocator ids, AuthoredQuestCatalog catalog, IZoneLogger logger)
        : this(dao, flush, items, templates, ids, catalog, logger, () => DateTime.UtcNow) { }
    public AuthoredQuestService(IMissionDao dao, InventoryFlushService flush, IItemBuilder items,
        IItemTemplateCatalog templates, IItemInstanceIdAllocator ids, AuthoredQuestCatalog catalog, IZoneLogger logger, Func<DateTime> now)
    { _dao = dao; _flush = flush; _items = items; _templates = templates; _ids = ids; _catalog = catalog; _logger = logger; _now = now; }

    public bool IsAuthoredItem(Item item) => Content.Actions.Values.Any(x => x.DirectItemUse
        && (x.ItemIds.Contains(item.LowId) || x.ItemIds.Contains(item.HighId)))
        || Content.TimedTurnIns.Any(x => x.Items.Any(y => y.ItemId == item.LowId || y.ItemId == item.HighId));

    public bool TryUseItem(Player player, Identity slot, Item item)
    {
        var timed = Content.TimedTurnIns.FirstOrDefault(x => x.Items.Any(y => y.ItemId == item.LowId || y.ItemId == item.HighId));
        if (timed != null) return TryUseTimedItem(player, slot, item, timed);
        // NPC and prop interactions require their bound owner route; carrying an item is not authority to turn it in.
        var action = Content.Actions.FirstOrDefault(x => x.Value.DirectItemUse && x.Value.ItemIds.Any(id => id == item.LowId || id == item.HighId));
        // Direct grants bypass the queued item-use path, but the actual container still owns
        // its ToUse program (including profession). Never consume an ineligible container.
        return action.Key != null
            && item.Definition.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToUse,
                ItemTemplate.WithActionTarget(requirement => ResolveUseRequirement(player, action.Value, requirement), player, player))
            && TryExecuteAction(player, action.Key, slot, item);
    }

    static bool? ResolveUseRequirement(Player player, InteractionAction action, ItemRequirement requirement)
    {
        // The packed quest hash on a native item can refer to an authored assignment.
        // Its corresponding active state is checked under the same transaction as the item use.
        return (Operator)requirement.Operator == Operator.HasActiveQuest && action.NativeQuestRequirements.ContainsKey(requirement.Value)
            ? true : player.ResolvePerkRequirement(requirement);
    }

    public bool TryExecuteAction(Player player, string key, Identity slot = default, Item? item = null, Action? acknowledge = null)
    {
        if (Content.TimedTurnIns.FirstOrDefault(x => x.Key == key) is { } timed)
            return item != null && TryTurnInTimedItem(player, slot, item, acknowledge ?? (() => { }), timed);
        return Content.Actions.TryGetValue(key, out var action)
            && ExecuteAction(player, key, action, slot, item, acknowledge);
    }

    DaoState? State(Player player, string quest)
        => _dao.GetMission(new(player.Identity.Instance, quest))?.State;

    internal bool TryReadState(Player player, string quest, out DaoState? state)
    {
        state = null;
        if (!IsCurrent(player)) return false;
        try
        {
            state = State(player, quest);
            return true;
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Authored quest state could not be read.");
            return false;
        }
    }

    internal bool CanUseConversationAction(Player player, string key)
    {
        if (!IsCurrent(player) || !Content.Actions.TryGetValue(key, out var action)
            || action.DirectItemUse || action.CreditTrade || action.Consume || action.ItemIds.Length != 0)
            return false;
        try { return Conditions(player, action, quest => State(player, quest)); }
        catch (Exception exception)
        {
            _logger.Error(exception, "Authored interaction prerequisites could not be read.");
            return false;
        }
    }

    internal bool TryTradeAction(Player player, string key, IReadOnlyList<Item> items, int credits, Action accepted)
    {
        if (!Content.Actions.TryGetValue(key, out var action) || action.DirectItemUse)
            return false;
        if (action.CreditTrade)
            return credits > 0 && items.Count == 0
                && ExecuteAction(player, key, action, Identity.None, null, accepted, debit: credits);
        if (credits != 0 || !action.Consume
            || action.ItemIds.Length == 0 || items.Count != (action.TradeRequiresAllItems ? action.ItemIds.Length : 1)
            || !items.All(item => action.ItemIds.Any(id => MatchesTemplate(item, id)))
            || action.TradeRequiresAllItems && !action.ItemIds.All(id => items.Count(item => MatchesTemplate(item, id)) == 1))
            return false;
        return ExecuteAction(player, key, action, Identity.None, items[0], accepted, parked: items);
    }

    internal void OnItemAssembled(Player player, Item result)
    {
        foreach (var (key, action) in Content.Actions)
            if (action.AssemblyResult is int id && MatchesTemplate(result, id)
                && CanUseConversationAction(player, key))
                ExecuteAction(player, key, action, Identity.None, null, null);
    }

    internal void OnItemEquipped(Player player, Item item)
    {
        foreach (var (key, action) in Content.Actions)
            if (action.EquippedItems.Any(id => MatchesTemplate(item, id))
                && CanUseConversationAction(player, key))
                ExecuteAction(player, key, action, Identity.None, null, null);
    }

    static bool MatchesTemplate(Item item, int id) => item.LowId == id || item.HighId == id;

    bool ExecuteAction(Player player, string key, InteractionAction action, Identity slot, Item? item,
        Action? acknowledge, IReadOnlyList<Item>? parked = null, int debit = 0)
    {
        return Mutate(player, null, tx =>
        {
            DaoState? StateInTransaction(string quest) => tx.GetMission(new(player.Identity.Instance, quest))?.State;
            if (!Conditions(player, action, StateInTransaction) || action.CreditTrade != (debit > 0)
                || debit > player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base))
                throw new InvalidOperationException("Interaction conditions are not satisfied.");
            if (action.ItemIds.Length != 0)
            {
                if (item == null || !action.ItemIds.Any(id => id == item.LowId || id == item.HighId)) throw new InvalidOperationException("Wrong source item.");
                if (parked != null)
                {
                    if (parked.Any(offered => !offered.Locked || !offered.IsPersisted || offered.InstanceId <= 0
                        || offered.StackCount != 1 || InventoryMoveService.IsBagItem(offered)))
                        throw new InvalidOperationException("The offered item is not eligible for retirement.");
                }
                else RequireSource(player, slot, item);
            }
            var actions = new[] { action }.Concat(action.OptionalActions.Select(x => Content.Actions[x]).Where(x => Conditions(player, x, StateInTransaction))).ToArray();
            var grantPairs = actions.SelectMany(x => x.Grants)
                .Where(x => x.SkipIfNanoKnown is not int nano || !player.UploadedNanoIds.Contains(nano))
                .Select(x => (Definition: x, Item: CreateItem(x.ItemId, x.Quality, x.HighId))).ToArray();
            // Unique is always honoured (HonorUnique no longer opts out): a held Unique, or a second copy in this grant, is left out.
            var granted = new List<(ItemGrant Definition, Item Item)>();
            foreach (var pair in grantPairs)
            {
                if (pair.Definition.SkipIfCarried && HasCarried(player, pair.Item.LowId))
                    continue;
                if (ZoneEngine_New.Core.Trade.TradeRules.IsUnique(pair.Item)
                    && (ZoneEngine_New.Core.Trade.TradeRules.WouldDuplicateUnique(player, pair.Item.LowId, pair.Item.HighId)
                        || granted.Any(x => x.Item.LowId == pair.Item.LowId || x.Item.HighId == pair.Item.HighId)))
                    continue;
                granted.Add(pair);
            }
            var plan = Plan(player, granted.Select(x => x.Item).ToArray());
            var stats = new Dictionary<CharacterStat, MissionStatValueData>();
            var earnedXp = new List<int>();
            DirectXpRewardPlan? experience = null;
            var progression = Content.RequireObjectiveToAdvance.TryGetValue(key, out var required)
                && StateInTransaction(required) != DaoState.Active ? actions.Skip(1).ToArray() : actions;
            foreach (var entry in progression)
            {
                foreach (var completion in entry.Complete) CompleteIfPresent(tx, completion.Quest,
                    completion.Objective, completion.Observation, completion.Event);
                foreach (var quest in entry.Accept) Accept(tx, quest);
                if (entry.StatReward is not { } reward)
                    continue;

                DirectXpRewardPlan? candidate = null;
                if (reward.Xp > 0)
                {
                    if (player.SaveState.ProgressionPending || player.SaveState.WorldKillXpDraining)
                        throw new InvalidOperationException("Progression is settling another award.");
                    earnedXp.Add(reward.Xp);
                    candidate = DirectXpRewardPlan.CreateAuthoredRewards(player, earnedXp);
                }
                var result = ApplyStatReward(tx, player, reward, ReferenceEquals(entry, action) ? debit : 0,
                    _now().Ticks, stats, candidate);
                if (result.Status == MissionAtomicRewardStatus.AlreadyApplied)
                {
                    if (candidate != null)
                        earnedXp.RemoveAt(earnedXp.Count - 1);
                    continue;
                }
                foreach (var value in result.StatValues)
                {
                    var stat = (CharacterStat)value.StatId;
                    if (candidate?.Stats.ContainsKey(stat) != true && !(candidate != null && stat == CharacterStat.XP))
                        stats[stat] = value;
                }
                experience = candidate ?? experience;
            }
            experience?.SaveComposite(tx);
            if (parked != null)
            {
                if (tx is not IMissionInventoryMutationTransaction inventory)
                    throw new InvalidOperationException("Mission DAO lacks atomic item effects.");
                var parking = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance };
                foreach (Item offered in parked)
                    inventory.RetireNpcTradeOffer(ToMissionItem(offered.ToRecord(parking, offered.InstanceId, offered.StackCount)));
                inventory.ApplyInventoryMutation(plan.Rows.Select(ToMissionItem).ToArray(), []);
            }
            else if (action.Consume) ApplyRows(tx, plan, player, slot, item!);
            else
            {
                if (tx is not IMissionInventoryMutationTransaction inventory) throw new InvalidOperationException("Mission DAO lacks atomic item effects.");
                inventory.ApplyInventoryMutation(plan.Rows.Select(ToMissionItem).ToArray(), []);
            }
            return () =>
            {
                plan.PublishAfterCommit(false);
                var notifications = grantPairs.Where(x => granted.Any(y => ReferenceEquals(y.Item, x.Item)) || x.Definition.NotifyIfCarried).ToArray();
                if (action.AcknowledgementBeforeConsumption) acknowledge?.Invoke();
                foreach (var grant in notifications.Where(x => x.Definition.PublishBeforeConsumption)) SendOverflowGrant(player, grant.Item);
                if (action.Consume && parked == null)
                {
                    if (action.UseProjection) PublishConsumption(player, slot, item!);
                    else { player.Inventory.Inventory.Content.Remove(slot.Instance); player.Session?.Send(new CharacterActionMessage { Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = slot }); }
                    Modules.ModuleHooks.ItemMoved(player, item!, Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Inventory),
                        Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Destroyed));
                }
                if (!action.AcknowledgementBeforeConsumption) acknowledge?.Invoke();
                PublishStats(player, stats.Values);
                experience?.PublishAfterCommit(player);
                foreach (var entry in actions)
                    if (!string.IsNullOrEmpty(entry.Feedback)) player.Session?.Send(new FormatFeedbackMessage { Identity = player.Identity, Unknown = 1, Unknown1 = 0, FormattedMessage = entry.Feedback });
                foreach (var grant in notifications.Where(x => !x.Definition.PublishBeforeConsumption)) SendOverflowGrant(player, grant.Item);
                // Grants that did not fit went to overflow; keep it to its capacity now the client has them.
                OverflowGrants.Trim(player);
                foreach (var entry in progression)
                {
                    if (entry.FeedbackMessage != 0) player.Session?.Send(new FeedbackMessage { Identity = player.Identity, Unknown = 1, Unknown1 = 0, CategoryId = entry.FeedbackCategory, MessageId = entry.FeedbackMessage });
                    foreach (var quest in entry.DeleteJournals) AuthoredQuestJournal.Delete(player, quest, Content);
                    foreach (var quest in entry.SendJournals) AuthoredQuestJournal.Send(player, quest, _now(), Content);
                }
            };
        });
    }

    bool Conditions(Player player, InteractionAction action, Func<string, DaoState?> state)
    {
        bool Matches(MissionCondition c) => c.States.Contains(state(c.Quest)?.ToString(), StringComparer.Ordinal);
        return (action.Playfields.Length == 0 || action.Playfields.Contains(player.Playfield!.Identity.Instance))
            && action.RequireMissions.All(Matches) && !action.RejectMissions.Any(Matches)
            && !action.RejectCarried.Any(x => HasCarried(player, x))
            && (action.StatReward?.MissionBit is not int bit || !Quests.MissionBits.Has(player.Stats, bit))
            && action.RequiredNanos.All(player.UploadedNanoIds.Contains)
            && (action.EquippedItems.Length == 0 || player.Inventory.Implant.Content.Values
                .Any(item => action.EquippedItems.Any(id => MatchesTemplate(item, id))))
            && (action.AnyMissions.Length + action.AnyCarried.Length == 0 || action.AnyMissions.Any(Matches) || action.AnyCarried.Any(x => HasCarried(player, x)));
    }

    public void Restore(Player player)
    {
        lock (player.PersistenceGate)
        {
            if (!IsCurrent(player)) return;
            var timedIds = Content.TimedTurnIns.SelectMany(x => new[] { x.Quest, x.CooldownQuest }).ToHashSet(StringComparer.Ordinal);
            foreach (var mission in _dao.GetMissions(player.Identity.Instance).Where(x => x.State == DaoState.Active && !timedIds.Contains(x.QuestId)))
                AuthoredQuestJournal.Send(player, mission.QuestId, _now(), Content);
            foreach (var timed in Content.TimedTurnIns) RestoreTimedTurnIn(player, timed);
        }
    }

    bool Mutate(Player player, string? account, Func<IMissionDaoTransaction, Action?> operation)
    {
        bool committed = false, applied = false;
        try
        {
            _flush.WithExclusivePlayers(player, null, () =>
            {
                if (!IsCurrent(player)) return;
                _flush.HardFlush(player);
                Action? publish = _dao.Execute(player.Identity.Instance, account!, operation);
                committed = true;
                publish?.Invoke();
                applied = true;
            });
        }
        catch (Exception exception)
        {
            if (committed || exception is MissionCommitOutcomeUnknownException or DatabaseCommitOutcomeUnknownException or MissionOfferConflictException || player.IsPersistenceQuarantined)
            { player.QuarantinePersistence(); player.Session?.Close(); }
            _logger.Error(exception, "Authored mission mutation failed; no success publication before durable commit.");
        }
        return applied;
    }

    static bool IsCurrent(Player player) => !player.IsDead && !player.IsPersistenceQuarantined && player.Inventory.IsHydrated
        && player.Session is { State: SessionState.InPlay } session && ReferenceEquals(session.Player, player) && player.Playfield != null;

    static void RequireSource(Player player, Identity slot, Item item)
    {
        if (slot.Type != IdentityType.Inventory || !player.Inventory.Inventory.Content.TryGetValue(slot.Instance, out var current)
            || !ReferenceEquals(current, item) || item.Locked || !item.IsPersisted || item.StackCount != 1 || InventoryMoveService.IsBagItem(item))
            throw new InvalidOperationException("Authored use requires the exact durable owned main-inventory instance.");
    }

    Item CreateItem(int id, int quality, int? high = null)
    {
        _templates.Require(id);
        if (high is int endpoint) _templates.Require(endpoint);
        return _items.Create(id, high ?? id, quality, ItemSource.Other, 1, _ids.Allocate());
    }

    static bool HasCarried(Player player, int templateId) => player.Inventory.EnumerateHeldItems()
        .Any(item => item.LowId == templateId || item.HighId == templateId);

    static InventoryGrantPlan Plan(Player player, IReadOnlyList<Item> grants)
        => InventoryGrantPlan.TryCreate(player, grants, out var plan, allowOverflow: true) ? plan : throw new InvalidOperationException("No durable capacity for the complete authored reward.");

    static void ApplyRows(IMissionDaoTransaction tx, InventoryGrantPlan plan, Player player, Identity slot, Item consumed)
    {
        if (tx is not IMissionInventoryMutationTransaction inventory) throw new InvalidOperationException("Mission DAO does not support atomic item effects.");
        inventory.ApplyInventoryMutation(plan.Rows.Select(ToMissionItem).ToArray(),
            [ToMissionItem(consumed.ToRecord(player.Inventory.Inventory.Identity, slot.Instance, consumed.StackCount))]);
    }

    static MissionItemInstanceData ToMissionItem(ItemInstanceRecord row) => new()
    { InstanceId = row.InstanceId, ContainerType = row.ContainerType, ContainerInstance = row.ContainerInstance, ContainerPlacement = row.ContainerPlacement,
        ItemType = row.ItemType, LowId = row.LowId, HighId = row.HighId, Quality = row.Quality, StackCount = row.StackCount, Source = (byte)row.Source };

    MissionDefinition Definition(string quest) => _catalog.Definitions.Single(d => string.Equals(d.QuestId, quest, StringComparison.OrdinalIgnoreCase));

    void Accept(IMissionDaoTransaction tx, string quest)
    {
        var definition = Definition(quest);
        AuthoredMissionProgression.Offer(tx, definition, _now().Ticks);
        AuthoredMissionProgression.Accept(tx, definition, _now().Ticks);
    }

    void CompleteIfPresent(IMissionDaoTransaction tx, string quest, string objective,
        string observationKey = "content-action-complete", string eventType = "ContentAction")
    {
        var state = tx.GetMission(new(tx.CharacterId, quest));
        if (state == null || state.State == DaoState.Completed) return;
        var definition = Definition(quest);
        if (state.State == DaoState.Offered) AuthoredMissionProgression.Accept(tx, definition, _now().Ticks);
        AuthoredMissionProgression.Complete(tx, definition, objective, observationKey, eventType, string.Empty, string.Empty, _now().Ticks);
    }

    static MissionAtomicStatRewardResultData ApplyStatReward(IMissionDaoTransaction tx, Player player, StatReward reward,
        int debit, long now, IReadOnlyDictionary<CharacterStat, MissionStatValueData> earlier, DirectXpRewardPlan? xp)
    {
        var values = new Dictionary<CharacterStat, int>();
        if (reward.Cash != 0 || debit != 0 || reward.MissionBit == null && xp == null)
            values[CharacterStat.Cash] = CashLimit.Clamp((long)Current(CharacterStat.Cash) + reward.Cash - debit);
        if (xp != null)
        {
            foreach (var row in xp.Mutation.Stats)
                values[(CharacterStat)row.StatId] = checked((int)row.StatValue);
            // XP-off still settles an idempotent ledger stage without altering the experience projection.
            if (values.Count == 0)
                values[CharacterStat.XP] = xp.ExperienceAfter;
        }
        if (reward.MissionBit is int bit)
        {
            var (stat, mask) = Quests.MissionBits.Locate(bit);
            values[stat] = Current(stat) | mask;
        }

        int Current(CharacterStat stat) => earlier.TryGetValue(stat, out var value)
            ? checked((int)value.Value) : player.Stats.GetOrZero(stat, StatDetail.Base);

        var mutations = values.Select(value => new MissionStatMutationData { StatIdentityType = (int)player.Identity.Type,
            StatId = (int)value.Key, Kind = MissionStatMutationKind.Set, Value = value.Value,
            MinimumValue = int.MinValue, MaximumValue = int.MaxValue }).ToArray();
        string evidence = string.IsNullOrWhiteSpace(reward.EffectReference)
            ? $"content-action:{reward.Quest}:{reward.Key}" : reward.EffectReference;
        var result = tx.TryApplyCharacterStatReward(new(new(player.Identity.Instance, reward.Quest), reward.Key),
            "character-stats", mutations, evidence, now);
        if (result.Status is not (AORebirth.Interfaces.Persistence.Missions.MissionAtomicRewardStatus.Applied
            or AORebirth.Interfaces.Persistence.Missions.MissionAtomicRewardStatus.AlreadyApplied)) throw new InvalidOperationException(result.Message);
        return result;
    }

    static void PublishStats(Player player, IEnumerable<MissionStatValueData> stats)
    {
        foreach (var stat in stats) player.Stats.Set((CharacterStat)stat.StatId, checked((int)stat.Value), StatDetail.Base, dirty: true);
        player.FlushDirtyStats();
    }

    static void SendOverflowGrant(Player player, Item item)
    {
        player.Session?.Send(new TemplateActionMessage { Identity = player.Identity, ItemLowId = item.LowId, ItemHighId = item.HighId,
            Quality = item.Quality, Count = item.StackCount, Action = TemplateActionType.Overflow, Placement = new Identity { Type = IdentityType.OverflowWindow, Instance = 0 } });
        player.Session?.Send(new ContainerAddItemMessage { Identity = player.Identity,
            SourceContainer = new Identity { Type = IdentityType.OverflowWindow, Instance = 0 },
            Target = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance }, TargetPlacement = 0x6f });
    }

    static void PublishConsumption(Player player, Identity slot, Item item)
    {
        player.Inventory.Inventory.Content.Remove(slot.Instance);
        player.Session?.Send(new TemplateActionMessage { Identity = player.Identity, ItemLowId = item.LowId, ItemHighId = item.HighId, Quality = item.Quality,
            Placement = slot, Count = 1, Action = TemplateActionType.Use, Unknown3 = (int)player.Identity.Type, Unknown4 = player.Identity.Instance });
        player.Session?.Send(new CharacterActionMessage { Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = slot });
    }
}
