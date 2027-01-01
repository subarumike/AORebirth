namespace ZoneEngine_New.Core.Quests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.Json;
    using System.Linq;

    using AORebirth.Database.Domain.Quests;
    using AORebirth.Enums;
    using AORebirth.Interfaces.Persistence.World;
    using AORebirth.Interfaces.Persistence.Missions;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Logging;
    using ZoneEngine_New.Core.Quests.Dungeons;

    /// <summary>
    /// Assigns quests to players and runs them. Template quests come from Quests.json and expire only when they set ExpiresAfterHours;
    /// generated quests live once in <c>generatedquests</c> (definition, expiry, ACG data) and can be shared.
    /// Each player's state is a <c>characterquests</c> row, written straight away on every change. A player's log is only touched on that player's playfield.
    /// Existing NPC objectives retain their triggers; generated Find Item advances only from its exact bound pickup.
    /// </summary>
    public sealed partial class QuestService
    {
        readonly QuestCatalog _catalog;
        readonly ICharacterQuestStore _store;
        readonly IItemBuilder _items;
        readonly InventoryFlushService _flush;
        readonly IZoneLogger _logger;
        readonly Func<DateTime> _now;
        readonly AORebirth.Interfaces.Persistence.Missions.IMissionDao? _completionDao;
        readonly ZoneEngine_New.Core.Characters.CharacterSnapshotService? _snapshot;
        readonly QuestRewardTable? _rewards;
        readonly MissionObjectiveModule _missionObjectives;

        public QuestService(
            QuestCatalog catalog,
            ICharacterQuestStore store,
            IItemBuilder items,
            InventoryFlushService flush,
            IZoneLogger logger,
            AORebirth.Interfaces.Persistence.Missions.IMissionDao? completionDao = null,
            ZoneEngine_New.Core.Characters.CharacterSnapshotService? snapshot = null,
            QuestRewardTable? rewards = null, Dungeons.IMissionContainerInteractionModule? containerInteractions = null,
            Dungeons.IMissionDungeonTrapModule? missionTraps = null)
            : this(catalog, store, items, flush, logger, () => DateTime.UtcNow, completionDao, snapshot, rewards,
                containerInteractions, missionTraps)
        {
        }

        public QuestService(
            QuestCatalog catalog,
            ICharacterQuestStore store,
            IItemBuilder items,
            InventoryFlushService flush,
            IZoneLogger logger,
            Func<DateTime> now,
            AORebirth.Interfaces.Persistence.Missions.IMissionDao? completionDao = null,
            ZoneEngine_New.Core.Characters.CharacterSnapshotService? snapshot = null,
            QuestRewardTable? rewards = null, Dungeons.IMissionContainerInteractionModule? containerInteractions = null,
            Dungeons.IMissionDungeonTrapModule? missionTraps = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _flush = flush ?? throw new ArgumentNullException(nameof(flush));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _now = now ?? throw new ArgumentNullException(nameof(now));
            _completionDao = completionDao;
            _snapshot = snapshot;
            _rewards = rewards;
            _containerInteractions = containerInteractions;
            _missionTraps = missionTraps;
            _missionObjectives = new MissionObjectiveModule(this, items, now);
        }

        public QuestCatalog Catalog => _catalog;

        public IMissionObjectiveModule MissionObjectives => _missionObjectives;

        /// <summary>QuestRewards.json, when this zone loads it.</summary>
        public QuestRewardTable? Rewards => _rewards;

        /// <summary>
        /// A player's quest left the active state (abandoned, completed, failed or expired), after it was saved and removed
        /// from the journal. Raised on that player's playfield.
        /// </summary>
        public event Action<Player, PlayerQuest>? QuestEnded;
        internal event Func<Player, PlayerQuest, QuestState, bool>? TeamTerminationRequested;
        internal event Action<string, TeamMissionSelection, long, int[], IList<MissionRetiredDungeonItem>>? AssignedObjectiveEarned;

        internal void PublishAssignedObjective(string questId, TeamMissionSelection selection, long assigned, int[] credited,
            IList<MissionRetiredDungeonItem> retired)
            => AssignedObjectiveEarned?.Invoke(questId, selection, assigned, credited, retired);


        /// <summary>The player's quests, loaded on first use. Expired quests are closed here.</summary>
        public QuestLog GetLog(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (player.QuestLog == null)
                player.QuestLog = Load(player);

            ExpireDue(player, player.QuestLog);
            return player.QuestLog;
        }

        /// <summary>
        /// Ends an active quest that is no longer an option (Steal the credits... once the card went back to Leonora
        /// Marty): saved as failed and taken out of the journal, with no reward. False when it is not active.
        /// </summary>
        public bool TryFail(Player player, PlayerQuest quest)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(quest);
            if (!quest.IsActive || quest.IsRewardPending)
                return false;
            if (quest.TeamOwner.HasValue)
                return RequestTeamTermination(player, quest, QuestState.Failed);

            quest.State = QuestState.Failed;
            Save(player, quest);
            QuestJournal.Delete(player, quest);
            _logger.Info(string.Format(CultureInfo.InvariantCulture, "Quest failed char={0} quest={1} ({2})",
                player.Identity.Instance, quest.QuestId, quest.Template.Name));
            QuestEnded?.Invoke(player, quest);
            return true;
        }

        /// <summary>
        /// The player deleted a journal entry. The client sends the delete request (QuestIIR_t, Gamecode.dll
        /// N3Msg_RemoveQuest) but leaves the entry until the server removes it. False when the id is not one of
        /// this player's active quests, so other quest systems can take it.
        /// </summary>
        public bool TryAbandon(Player player, int journalInstance)
        {
            ArgumentNullException.ThrowIfNull(player);
            foreach (PlayerQuest quest in GetLog(player).Quests.Values)
            {
                if (!quest.IsActive || QuestJournal.JournalInstance(quest.QuestId) != journalInstance)
                    continue;

                // NoDelete quests are blocked in the client already (flag 0x400); refuse a crafted request too.
                if (quest.Template.IsNoDelete || quest.IsRewardPending)
                {
                    if (quest.IsRewardPending)
                        ClientFeedback.Send(player, "Your earned mission reward is pending. Make inventory space; delivery will retry automatically.");
                    return true;
                }

                if (quest.TeamOwner.HasValue)
                {
                    if (!RequestTeamTermination(player, quest, QuestState.Abandoned))
                        ClientFeedback.Send(player, "This team mission could not be abandoned by this character.");
                    return true;
                }

                quest.State = QuestState.Abandoned;
                Save(player, quest);
                QuestJournal.Delete(player, quest);
                _logger.Info(string.Format(CultureInfo.InvariantCulture, "Quest abandoned char={0} quest={1} ({2})",
                    player.Identity.Instance, quest.QuestId, quest.Template.Name));
                QuestEnded?.Invoke(player, quest);
                return true;
            }

            return false;
        }

        /// <summary>
        /// GM <c>.quests drop</c>: closes one quest in the player's log as abandoned, whatever its state and NoDelete, so it
        /// no longer counts as held or done and a <c>{givequest}</c> starts it over. An active one leaves the journal. A
        /// quest with a reward still pending delivery is refused, so the reward is not lost.
        /// </summary>
        public bool TryDrop(Player player, string questId, out string result)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (!GetLog(player).Quests.TryGetValue(questId ?? string.Empty, out PlayerQuest? quest))
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} has no quest {1}.", player.Name, questId);
                return false;
            }

            if (quest.IsRewardPending)
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} ({1}) has a reward pending delivery; not dropped.", quest.QuestId, quest.Template.Name);
                return false;
            }

            if (quest.State == QuestState.Abandoned)
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} ({1}) is already dropped.", quest.QuestId, quest.Template.Name);
                return false;
            }

            if (quest.TeamOwner.HasValue)
            {
                bool ended = quest.IsActive && RequestTeamTermination(player, quest, QuestState.Abandoned);
                result = ended ? "Team mission abandoned." : "The team mission could not be abandoned.";
                return ended;
            }

            bool wasActive = quest.IsActive;
            QuestState before = quest.State;
            quest.State = QuestState.Abandoned;
            Save(player, quest);
            if (wasActive)
            {
                QuestJournal.Delete(player, quest);
                QuestEnded?.Invoke(player, quest);
            }

            _logger.Info(string.Format(CultureInfo.InvariantCulture, "Quest dropped by GM char={0} quest={1} ({2}) was={3}",
                player.Identity.Instance, quest.QuestId, quest.Template.Name, before));
            result = string.Format(CultureInfo.InvariantCulture, "Dropped {0} ({1}) from {2} (was {3}).", quest.QuestId, quest.Template.Name, player.Name, before);
            return true;
        }

        /// <summary>World entry: loads the player's quests and puts every active one in the client journal.</summary>
        public void Restore(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            var log = LoadForRestore(player);
            // Reward retry and interrupted handoffs can assign a successor here. Let the
            // final replay send it once, as the client appends even an identical quest id.
            log.RestoringJournal = true;
            try
            {
                RetryPendingRewards(player, force: true);
                ExpireDue(player, log);
                RestoreInstanceSteps(player, log);
                // Delivery is durable before the next assignment. Repair only the missing half of a
                // one-shot or explicitly recoverable edge on reconnect, never replace an existing run or repay its parent.
                foreach (var parent in log.Quests.Values.Where(q => q.Source == QuestSource.Template
                    && q.State == QuestState.Completed && (q.Template.Once || q.Template.RecoverNextStep)
                    && q.Template.NextStep != null).ToArray())
                    if (!log.Quests.ContainsKey(parent.Template.NextStep!))
                        TryAssignTemplate(player, parent.Template.NextStep!, out _);
            }
            finally
            {
                log.RestoringJournal = false;
            }

            foreach (PlayerQuest quest in log.Quests.Values)
            {
                if (quest.IsActive)
                    QuestJournal.Send(player, quest, announce: false);
                else if (quest.Source == QuestSource.Generated)
                    // A crash/uncertain commit may have paid the quest before its keys were retired.
                    QuestEnded?.Invoke(player, quest);
            }
        }

        /// <summary>
        /// Gives a Quests.json quest. Only repeatable closed quests may be started over. One with
        /// <see cref="QuestTemplate.ExpiresAfterHours"/> starts its timer now.
        /// </summary>
        public bool TryAssignTemplate(Player player, string hash, out string result)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (!_catalog.TryGet(hash, out QuestTemplate template))
            {
                result = "Unknown quest: " + hash;
                return false;
            }

            QuestLog log = GetLog(player);
            if (!CanAssignInstanceStep(player, template, log))
            {
                result = "This assignment is unavailable during cleanup or another pending objective.";
                return false;
            }
            if (template.PreviousStep is { } previous && (!log.Quests.TryGetValue(previous, out var parent)
                || parent.Source != QuestSource.Template || parent.State != QuestState.Completed))
            {
                result = "The previous mission has not been completed.";
                return false;
            }
            if ((log.Quests.TryGetValue(template.Hash, out PlayerQuest? held) && (held.IsActive || template.Once))
                || log.Quests.Values.Any(q => q.IsActive && q.Template.TeamSelection?.Offer.Quest == template.Hash))
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} already has quest {1} ({2}).", player.Name, template.Hash, template.Name);
                return false;
            }

            Assign(player, log, template.Hash, QuestSource.Template, template, expiresAtUtc: null, acgJson: null);
            result = string.Format(CultureInfo.InvariantCulture, "Gave quest {0} ({1}) to {2}.", template.Hash, template.Name, player.Name);
            return true;
        }

        /// <summary>
        /// Completes an active quest on request (an NPC turn-in): saves it, removes the journal entry, grants the
        /// reward and assigns NextStep, exactly as a finished kill objective does. False when it is not active.
        /// </summary>
        public bool TryComplete(Player player, string questId, out string result)
        {
            ArgumentNullException.ThrowIfNull(player);
            if (!GetLog(player).Quests.TryGetValue(questId ?? string.Empty, out PlayerQuest? quest) || !quest.IsActive)
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} has no active quest {1}.", player.Name, questId);
                return false;
            }

            if ((RequiresBoundObjective(quest) || quest.Source == QuestSource.Template
                && (quest.Template.Instance != null || IsInstanceFollowUp(quest.Template) || quest.Template.IsNoDelete && quest.Template.Action == "Wait"
                    || quest.Template.Objective.Interaction != null || quest.Template.Objective.InspectionNpc != null
                    || quest.Template.Once && (quest.Template.IsKill || quest.Template.IsReturnItem)))
                && !quest.IsRewardPending)
            {
                result = "The accepted mission's exact objective must be completed first.";
                return false;
            }
            Complete(player, quest);
            result = quest.State == QuestState.Completed ? "Quest completed." : "Mission reward remains pending delivery.";
            return quest.State == QuestState.Completed;
        }

        /// <summary>
        /// Creates a generated quest in Quests.json format without assigning it: a terminal offer, or one quest a
        /// whole team shares. It gets its own id, expires at <paramref name="expiresAtUtc"/>, and may carry ACG
        /// building generator data. Returns the id to assign with <see cref="TryAssignGenerated"/>.
        /// </summary>
        public string CreateGenerated(QuestTemplate template, DateTime expiresAtUtc, QuestOwnerType ownerType, int ownerId,
            string? acgBuildingGeneratorJson = null)
        {
            ArgumentNullException.ThrowIfNull(template);

            string id = "G" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
            DateTime now = _now();
            _store.SaveGenerated(new GeneratedQuestRow
            {
                QuestId = id,
                OwnerType = (int)ownerType,
                OwnerId = ownerId,
                DefinitionJson = JsonSerializer.Serialize(template, QuestTemplate.JsonOptions),
                AcgBuildingGeneratorJson = acgBuildingGeneratorJson,
                CreatedAtUtcTicks = now.Ticks,
                ExpiresAtUtcTicks = expiresAtUtc.Ticks,
                UpdatedAtUtcTicks = now.Ticks
            });
            return id;
        }

        /// <summary>Assigns an existing generated quest (an accepted offer, or a team member joining it).</summary>
        public bool TryAssignGenerated(Player player, string questId, out string result)
        {
            ArgumentNullException.ThrowIfNull(player);

            GeneratedQuestRow? row = _store.LoadGenerated(questId);
            QuestTemplate? template = row == null ? null : Deserialize(row.DefinitionJson);
            if (row == null || template == null || template.TeamSelection != null)
            {
                result = "Unknown generated quest: " + questId;
                return false;
            }

            DateTime expires = new DateTime(row.ExpiresAtUtcTicks, DateTimeKind.Utc);
            if (_now() >= expires)
            {
                result = "Generated quest " + questId + " has expired.";
                return false;
            }

            QuestLog log = GetLog(player);
            if (log.Quests.TryGetValue(questId, out PlayerQuest? held) && held.IsActive)
            {
                result = string.Format(CultureInfo.InvariantCulture, "{0} already has quest {1} ({2}).", player.Name, questId, template.Name);
                return false;
            }

            Assign(player, log, questId, QuestSource.Generated, template, expires, row.AcgBuildingGeneratorJson);
            result = string.Format(CultureInfo.InvariantCulture, "Gave quest {0} ({1}) to {2}.", questId, template.Name, player.Name);
            return true;
        }

        /// <summary>Creates a generated quest owned by <paramref name="player"/> and assigns it.</summary>
        public PlayerQuest AssignGenerated(Player player, QuestTemplate template, DateTime expiresAtUtc, string? acgBuildingGeneratorJson = null)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(template);

            string id = CreateGenerated(template, expiresAtUtc, QuestOwnerType.Character, player.Identity.Instance, acgBuildingGeneratorJson);
            return Assign(player, GetLog(player), id, QuestSource.Generated, template, expiresAtUtc, acgBuildingGeneratorJson);
        }

        /// <summary>Generated quest that owns an ACG building: the generator data is stored with the quest.</summary>
        public PlayerQuest AssignGenerated(Player player, QuestTemplate template, DateTime expiresAtUtc, AcgBuildingGeneratorData acgBuildingGenerator)
        {
            ArgumentNullException.ThrowIfNull(acgBuildingGenerator);
            return AssignGenerated(player, template, expiresAtUtc, JsonSerializer.Serialize(acgBuildingGenerator));
        }

        /// <summary>
        /// Puts a generated quest that another service already stored (quest, character row and any items in one
        /// transaction) into the player's log and journal, without writing it again.
        /// </summary>
        public PlayerQuest AdoptGenerated(Player player, string questId, QuestTemplate template, DateTime assignedAtUtc,
            DateTime expiresAtUtc, string? acgJson)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(template);

            AcceptedMissionTeamRoster? acceptedTeam =
                QuestDungeonParameters.TryParse(acgJson, out var dungeon) ? dungeon.TeamRoster : null;
            if (string.Equals(template.Scope, "Team", StringComparison.OrdinalIgnoreCase)
                && acceptedTeam?.Includes(player.Identity.Instance) != true)
                throw new InvalidOperationException("Generated team mission has no exact assignment for this character.");

            var quest = new PlayerQuest
            {
                QuestId = questId,
                Source = QuestSource.Generated,
                Template = template,
                State = QuestState.Active,
                Progress = 0,
                RequiredCount = template.RequiredCount,
                AssignedAtUtc = assignedAtUtc,
                ExpiresAtUtc = expiresAtUtc,
                AcgBuildingGeneratorJson = acgJson,
                AcceptedTeam = acceptedTeam
            };

            GetLog(player).Quests[questId] = quest;
            QuestJournal.Send(player, quest, announce: true);
            return quest;
        }

        /// <summary>
        /// Kill credit for <paramref name="npc"/>: each player's active kill quests on that NPC advance by one.
        /// The NPC matches on the hash it was spawned from (the dump's META hash) or its resolved template.
        /// </summary>
        public void OnNpcKilled(NpcCharacter npc, IReadOnlyList<Player> players)
            => OnNpcKilled(npc, players, null);

        internal void OnNpcKilled(NpcCharacter npc, IReadOnlyList<Player> players, IReadOnlyList<WorldQuestKillCredit>? frozen)
        {
            ArgumentNullException.ThrowIfNull(npc);
            ArgumentNullException.ThrowIfNull(players);

            // Objective kills contribute before their exact objective transaction freezes the reward chance.
            if (npc.Playfield is ZoneEngine_New.Core.Playfield.QuestDungeonPlayfield dungeon
                && dungeon.TokenProgress?.RecordKill(npc, players) == false)
                return;

            for (int p = 0; p < players.Count; p++)
            {
                Player player = players[p];
                if (npc.SpawnSource == SpawnSource.QuestEncounter)
                    npc.Playfield?.GetService<Playfield.SpawnService>()?.RecordStageKill(player, npc);
                List<PlayerQuest>? advanced = null;
                foreach (PlayerQuest quest in GetLog(player).Quests.Values)
                {
                    if (quest.IsActive && quest.Template.IsKill && RequiresBoundObjective(quest))
                    {
                        _missionObjectives.AdvanceKill(player, quest, npc);
                        continue;
                    }
                    if (!quest.IsActive || !quest.Template.IsKill || !MatchesKill(npc, quest.Template.Objective)
                        || !MatchesKillingWeapon(npc, player, quest.Template.Objective))
                        continue;
                    if (frozen != null && quest.Source == QuestSource.Template)
                    {
                        // The completion is already durable. A remaining step can use only the
                        // original unsuccessful FindChance draw for this exact observed assignment.
                        if (quest.IsRewardPending || !HasFrozenPartialKill(player, quest, frozen))
                            continue;
                    }
                    (advanced ??= new List<PlayerQuest>()).Add(quest);
                }

                for (int i = 0; advanced != null && i < advanced.Count; i++)
                    Advance(player, advanced[i], npc, allowFindChance: frozen == null || advanced[i].Source != QuestSource.Template);
            }
        }

        /// <summary>
        /// <paramref name="player"/> selected <paramref name="npc"/>: active TargetNpc quests on that NPC complete when
        /// the player has line of sight to it. Matches the same way as kill credit.
        /// </summary>
        public void OnNpcTargeted(Player player, NpcCharacter npc)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(npc);

            _missionObjectives.TryFinishEscort(player, npc);
            List<PlayerQuest>? found = FindActiveOn(player, npc, QuestTemplate.TargetNpcAction);
            // Raycast only when something would complete.
            if (found != null && player.HasLineOfSightTo(npc))
                CompleteAll(player, found);
        }

        /// <summary>
        /// A tradeskill combine made <paramref name="result"/>: active Assemble quests whose
        /// <see cref="QuestObjective.SpecItem"/> hash covers that item complete.
        /// </summary>
        public void OnItemAssembled(Player player, Item result)
            => CompleteItemAction(player, QuestTemplate.AssembleAction, result);

        /// <summary>
        /// The player equipped <paramref name="item"/>: active Equip quests whose <see cref="QuestObjective.SpecItem"/>
        /// hash covers that item complete.
        /// </summary>
        public void OnItemEquipped(Player player, Item item)
            => CompleteItemAction(player, QuestTemplate.EquipAction, item);

        void CompleteItemAction(Player player, string action, Item item)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(item);
            if (player.Playfield?.GetService<IGameData>() is not IGameData gameData)
                return;

            List<PlayerQuest>? found = null;
            foreach (PlayerQuest quest in GetLog(player).Quests.Values)
            {
                if (quest.IsActive && string.Equals(quest.Template.Action, action, StringComparison.Ordinal)
                    && !RequiresBoundObjective(quest)
                    && quest.Template.Objective.SpecItem is { Length: > 0 } specItem
                    && HashHolds(gameData, specItem, item))
                    (found ??= new List<PlayerQuest>()).Add(quest);
            }

            if (found != null)
                CompleteAll(player, found);
        }

        /// <summary>Template ids each item hash covers (all its leaf families), resolved once per hash.</summary>
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<int>> _itemHashIds = new(StringComparer.Ordinal);

        bool HashHolds(IGameData gameData, string hash, Item item)
        {
            if (string.IsNullOrEmpty(hash))
                return false;

            HashSet<int> ids = _itemHashIds.GetOrAdd(hash, key =>
            {
                var leaves = new List<HashInstance>();
                gameData.CollectHashLeafInstances(key, leaves);
                var set = new HashSet<int>();
                foreach (HashInstance leaf in leaves)
                    set.UnionWith(leaf.TemplateIds);
                return set;
            });
            return ids.Contains(item.LowId) || ids.Contains(item.HighId);
        }

        List<PlayerQuest>? FindActiveOn(Player player, NpcCharacter npc, string action)
        {
            List<PlayerQuest>? found = null;
            foreach (PlayerQuest quest in GetLog(player).Quests.Values)
            {
                if (quest.IsActive && string.Equals(quest.Template.Action, action, StringComparison.Ordinal)
                    && !RequiresBoundObjective(quest)
                    && Matches(npc, quest.Template.Objective.Npc))
                    (found ??= new List<PlayerQuest>()).Add(quest);
            }

            return found;
        }

        /// <summary>Completing can assign a follow-up quest, so the log is not walked while completing.</summary>
        void CompleteAll(Player player, List<PlayerQuest> quests)
        {
            for (int i = 0; i < quests.Count; i++)
                Complete(player, quests[i]);
        }

        static bool MatchesKill(NpcCharacter npc, QuestObjective objective)
        {
            if (objective.Playfield is int id && (npc.Playfield?.ResourceId != id || npc.SpawnSource != SpawnSource.HashSpawn))
                return false;
            return objective.SpawnPoints is { } points
                ? npc.SpawnPointKey != null && Array.IndexOf(points, npc.SpawnPointKey) >= 0
                : Matches(npc, objective.Npc);
        }

        static bool Matches(NpcCharacter npc, string? objectiveNpc)
        {
            if (string.IsNullOrEmpty(objectiveNpc))
                return false;

            return string.Equals(npc.SpawnHash, objectiveNpc, StringComparison.Ordinal)
                || string.Equals(npc.MobTemplate?.Hash, objectiveNpc, StringComparison.Ordinal);
        }

        static bool HasFrozenPartialKill(Player player, PlayerQuest quest, IReadOnlyList<WorldQuestKillCredit> frozen)
        {
            foreach (var credit in frozen)
                if (credit.CharacterId == player.Identity.Instance && credit.QuestId == quest.QuestId
                    && credit.AssignedAtUtcTicks == quest.AssignedAtUtc.Ticks && credit.RequiredCount == quest.RequiredCount)
                    return !credit.Completion;
            return false;
        }

        void Advance(Player player, PlayerQuest quest, NpcCharacter npc, bool allowFindChance)
        {
            quest.Progress = Math.Min(quest.RequiredCount, quest.Progress + 1);
            // A search ("find a Bio Analyzing Computer by killing robots") can end on any kill.
            if (allowFindChance && quest.Remaining > 0 && quest.Template.Objective.FindChance is int chance
                && Random.Shared.Next(100) < chance)
                quest.Progress = quest.RequiredCount;
            if (quest.Remaining > 0)
            {
                Save(player, quest);
                // Retail: category 110 id 204307477 with the remaining count and the NPC name as arguments.
                ClientFeedback.SendFormatted(player, ClientFeedback.KillsRemaining, quest.Remaining, quest.Template.Objective.CounterName ?? npc.Name ?? string.Empty);
                return;
            }

            Complete(player, quest);
        }

        static PlayerQuest NewAssignment(QuestLog log, string questId, QuestSource source, QuestTemplate template,
            DateTime assignedAtUtc, DateTime? expiresAtUtc = null, string? acgJson = null)
        {
            var quest = new PlayerQuest
            {
                QuestId = questId,
                Source = source,
                Template = template,
                State = QuestState.Active,
                Progress = 0,
                RequiredCount = template.RequiredCount,
                AssignedAtUtc = assignedAtUtc,
                ExpiresAtUtc = source == QuestSource.Generated ? expiresAtUtc : template.ExpiresAt(assignedAtUtc),
                AcgBuildingGeneratorJson = acgJson
            };

            if (source == QuestSource.Template)
                CarryRoomSelection(log, quest);
            return quest;
        }

        PlayerQuest Assign(Player player, QuestLog log, string questId, QuestSource source, QuestTemplate template,
            DateTime? expiresAtUtc, string? acgJson, DateTime? accepted = null, bool announce = true)
        {
            DateTime assignedAtUtc = accepted ?? _now();
            var quest = NewAssignment(log, questId, source, template, assignedAtUtc, expiresAtUtc, acgJson);
            log.Quests[questId] = quest;
            Save(player, quest);
            // The announce flag makes the client print "You got a new mission" itself.
            if (announce && !log.RestoringJournal)
                QuestJournal.Send(player, quest, announce: true);
            GrantStartItems(player, quest);
            return quest;
        }

        /// <summary>
        /// The step's <see cref="QuestTemplate.StartItems"/>, handed over as it is assigned: to the first free inventory
        /// slot, else overflow, like a Knubot <c>{spawn}</c>. A Unique item already held is left out; one whose item hash did
        /// not resolve at load is left out with a warning (the quest still runs).
        /// </summary>
        void GrantStartItems(Player player, PlayerQuest quest)
        {
            foreach (Item item in MintStartItems(player, quest))
            {
                if (UniqueItems.WouldDuplicate(player, item, out string uniqueName))
                {
                    ClientFeedback.SendFormatted(player, ClientFeedback.AlreadyHaveUniqueItem, uniqueName);
                    continue;
                }

                Knubot.KnubotItems.Give(player, item, _flush);
            }
        }

        IEnumerable<Item> MintStartItems(Player player, PlayerQuest quest)
        {
            if (quest.Template.StartItems is not { Count: > 0 } startItems)
                yield break;

            foreach (QuestRewardItem definition in startItems)
            {
                if (definition.Id <= 0 || definition.HighId is <= 0 || definition.Quality <= 0)
                {
                    _logger.Warn(string.Format(CultureInfo.InvariantCulture, "Quest {0} start item {1} does not resolve; not given char={2}",
                        quest.QuestId, string.IsNullOrEmpty(definition.Hash) ? definition.Id.ToString(CultureInfo.InvariantCulture) : definition.Hash,
                        player.Identity.Instance));
                    continue;
                }

                yield return _items.CreateWithNewInstance(definition.Id, definition.HighId ?? definition.Id,
                    definition.Quality, ItemSource.Quest);
            }
        }

        void ExpireDue(Player player, QuestLog log)
        {
            DateTime now = _now();
            foreach (PlayerQuest quest in log.Quests.Values)
            {
                if (quest.ExpiresAtUtc is not DateTime expires || now < expires)
                    continue;

                if (!quest.IsActive || quest.IsRewardPending)
                    continue;
                if (quest.Template.RetireItemOnExpiry != null && !_missionObjectives.TryRetireExpiredItem(player, quest))
                    continue;

                if (quest.TeamOwner.HasValue)
                {
                    if (quest.TeamOwner == player.Identity.Instance)
                        RequestTeamTermination(player, quest, QuestState.Expired);
                    continue;
                }

                quest.State = QuestState.Expired;
                Save(player, quest);
                QuestJournal.SendEnded(player, quest, CharacterActionType.QuestExpired);
                QuestJournal.Delete(player, quest);
                QuestEnded?.Invoke(player, quest);
            }
        }

        /// <summary>
        /// The player's rows, with template quests read from Quests.json and generated quests (definition,
        /// expiry, ACG data) from generatedquests.
        /// </summary>
        // Snapshot publication must not expire quests or retry rewards before InPlay.
        internal QuestLog LoadForRestore(Player player) => player.QuestLog ??= Load(player);

        QuestLog Load(Player player)
        {
            int characterId = player.Identity.Instance;
            var generated = new Dictionary<string, GeneratedQuestRow>(StringComparer.Ordinal);
            foreach (GeneratedQuestRow row in _store.LoadGeneratedFor(characterId))
                generated[row.QuestId] = row;

            var log = new QuestLog();
            foreach (CharacterQuestRow row in _store.Load(characterId))
            {
                var source = (QuestSource)row.Source;
                QuestTemplate? template = null;
                GeneratedQuestRow? definition = null;
                if (source == QuestSource.Template)
                    template = _catalog.TryGet(row.QuestId, out QuestTemplate found) ? found : null;
                else if (generated.TryGetValue(row.QuestId, out definition))
                    template = Deserialize(definition.DefinitionJson);

                if (template == null)
                {
                    _logger.Warn(string.Format(CultureInfo.InvariantCulture, "Quest {0} for char={1} has no definition; skipped",
                        row.QuestId, characterId));
                    continue;
                }

                AcceptedMissionTeamRoster? acceptedTeam =
                    QuestDungeonParameters.TryParse(definition?.AcgBuildingGeneratorJson, out var tuple) ? tuple.TeamRoster : null;
                if (template.TeamSelection is { } selection
                    ? definition == null || !selection.Matches(template, definition, row, characterId)
                    : source == QuestSource.Generated && string.Equals(template.Scope, "Team", StringComparison.OrdinalIgnoreCase)
                        && (acceptedTeam?.Includes(characterId) != true || acceptedTeam.AcceptingCharacterId != definition?.OwnerId))
                {
                    _logger.Warn($"Generated team quest {row.QuestId} has no verified assignment for char={characterId}.");
                    continue;
                }

                if (template.TeamSelection != null && row.State == (int)QuestState.Active && definition != null)
                    template = RestoreDungeon(template, definition);

                var assignedAtUtc = new DateTime(row.AssignedAtUtcTicks, DateTimeKind.Utc);
                log.Quests[row.QuestId] = new PlayerQuest
                {
                    QuestId = row.QuestId,
                    Source = source,
                    Template = template,
                    State = (QuestState)row.State,
                    Progress = row.Progress,
                    RequiredCount = row.RequiredCount,
                    LastSavedUtc = new DateTime(row.UpdatedAtUtcTicks, DateTimeKind.Utc),
                    AssignedAtUtc = assignedAtUtc,
                    // A template quest's expiry follows from when it was assigned, so it needs no stored column.
                    ExpiresAtUtc = definition == null ? template.ExpiresAt(assignedAtUtc)
                        : definition.ExpiresAtUtcTicks == 0 && template.TeamSelection != null ? null
                        : new DateTime(definition.ExpiresAtUtcTicks, DateTimeKind.Utc),
                    AcgBuildingGeneratorJson = definition?.AcgBuildingGeneratorJson,
                    AcceptedTeam = acceptedTeam
                };
                PlayerQuest loaded = log.Quests[row.QuestId];
                // Recover the crash gap between a durable target death and earning its exact objective.
                if (_completionDao != null && loaded.IsActive && !loaded.IsRewardPending && loaded.Template.IsKill
                    && Dungeons.QuestDungeonParameters.TryParse(loaded.AcgBuildingGeneratorJson, out var parameters)
                    && parameters.MissionType == 0 && parameters.TokenReward != null
                    && parameters.ObjectiveNpc is { IsValid: true } objective
                    && objective.OwnerId == characterId && objective.QuestId == loaded.QuestId)
                {
                    loaded.NpcObjectiveCommitPending = _completionDao.Execute(characterId, null!, tx =>
                        parameters.TeamRoster != null
                            ? MissionTokenProgress.HasAcceptingObjectiveKill(tx, loaded.QuestId, loaded.AssignedAtUtc.Ticks)
                            : MissionTokenProgress.IsObjectiveKilled(tx, loaded.QuestId, loaded.AssignedAtUtc.Ticks));
                }
            }

            return log;
        }

        bool RequestTeamTermination(Player player, PlayerQuest quest, QuestState state)
        {
            lock (player.PersistenceGate)
            {
                return !player.IsPersistenceQuarantined && quest.IsActive && !quest.IsRewardPending
                    && quest.TeamOwner == player.Identity.Instance
                    && TeamTerminationRequested?.Invoke(player, quest, state) == true;
            }
        }

        internal void ApplyTeamTermination(Player player, string questId, QuestState state, long assigned = 0)
        {
            lock (player.PersistenceGate)
            {
                if (player.QuestLog?.Quests.TryGetValue(questId, out PlayerQuest? quest) != true
                    || !quest.IsActive || quest.IsRewardPending
                    || (assigned > 0
                        ? quest.AssignedAtUtc.Ticks != assigned
                            || quest.Template.TeamSelection?.CharacterIds.Contains(player.Identity.Instance) != true
                        : quest.AcceptedTeam?.Includes(player.Identity.Instance) != true))
                    return;

                quest.State = state;
                if (state == QuestState.Expired)
                    QuestJournal.SendEnded(player, quest, CharacterActionType.QuestExpired);
                if (state == QuestState.Completed && quest.AcceptedTeam is { } team && team.AcceptingCharacterId != player.Identity.Instance)
                    ClientFeedback.Send(player, "Team mission complete. Teammate reward delivery is disabled in this test phase.");
                QuestJournal.Delete(player, quest);
            }
        }

        internal static QuestTemplate? Deserialize(string? json)
        {
            if (string.IsNullOrEmpty(json))
                return null;

            try
            {
                return JsonSerializer.Deserialize<QuestTemplate>(json, QuestTemplate.JsonOptions);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>The player's state only; a generated quest's definition lives in generatedquests.</summary>
        void Save(Player player, PlayerQuest quest)
        {
            _store.Save(new CharacterQuestRow
            {
                CharacterId = player.Identity.Instance,
                QuestId = quest.QuestId,
                Source = (int)quest.Source,
                State = (int)quest.State,
                Progress = quest.Progress,
                RequiredCount = quest.RequiredCount,
                AssignedAtUtcTicks = quest.AssignedAtUtc.Ticks,
                UpdatedAtUtcTicks = _now().Ticks
            });
        }
    }
}
