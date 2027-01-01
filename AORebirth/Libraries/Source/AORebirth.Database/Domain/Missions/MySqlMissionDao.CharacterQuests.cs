namespace AORebirth.Database.Domain.Missions
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Globalization;
    using System.Linq;
    using AORebirth.Database.Domain.Quests;
    using AORebirth.Interfaces.Persistence.Missions;
    using AORebirth.Interfaces.Persistence.World;
    using Dapper;

    public sealed partial class MySqlMissionDao
    {
        // The lifecycle owner commits or rolls back these writes with its successful operation.
        // A verified retry only reads projections of observations that were already committed.
        internal static IReadOnlyList<WorldQuestKillProgress> ApplyWorldKillCredits(IDbConnection connection,
            IDbTransaction transaction, Guid operationId, IReadOnlyList<WorldQuestKillCredit> credits, bool readOnly = false)
        {
            if (transaction == null || !ReferenceEquals(transaction.Connection, connection))
                throw new ArgumentException("Quest kill credit requires the active lifecycle transaction.", nameof(transaction));
            if (operationId == Guid.Empty)
                throw new ArgumentException("Quest kill credit requires the exact lifecycle operation.", nameof(operationId));

            var results = new List<WorldQuestKillProgress>();
            foreach (var owner in credits.Where(credit => credit.Completion).GroupBy(credit => credit.CharacterId)
                .OrderBy(group => group.Key))
            {
                if (!connection.Query<int>("SELECT Id FROM characters WHERE Id=@Id FOR UPDATE",
                    new { Id = owner.Key }, transaction).Any())
                    continue;

                var scope = new MySqlMissionDaoTransaction(owner.Key, null, connection, transaction);
                try
                {
                    foreach (var credit in owner.OrderBy(credit => credit.QuestId, StringComparer.Ordinal))
                    {
                        var progress = scope.ApplyWorldKill(operationId, credit, readOnly);
                        if (progress != null)
                            results.Add(progress);
                    }
                    scope.EnsureCanCommit();
                }
                finally
                {
                    // No DTO mutation versions are owned by this scope.
                    scope.Complete(false);
                }
            }
            return results;
        }

        private sealed partial class MySqlMissionDaoTransaction : ICharacterQuestCompletionTransaction, ICharacterQuestObjectiveCollectionTransaction,
            AORebirth.Interfaces.Persistence.Characters.ICharacterProgressionTransaction
        {
            public void SaveCharacterProgression(AORebirth.Interfaces.Persistence.Characters.WorldKillXpMutation progression)
            {
                this.EnsureActive();
                try
                {
                    // The mission's idempotent stat ledger owns Stats. Its remaining progression
                    // effects must join that same transaction, never a later checkpoint.
                    var writes = new AORebirth.Database.Domain.Characters.MySqlCharacterPersistenceDao(this.connection, this.transaction);
                    writes.SaveProgression(this.CharacterId, new AORebirth.Interfaces.Persistence.Characters.WorldKillXpMutation
                    {
                        Research = progression.Research,
                        TrainedPerks = progression.TrainedPerks,
                        Qualities = progression.Qualities
                    });
                }
                catch
                {
                    this.failed = true;
                    throw;
                }
            }

            private const string CharacterQuestRewardType = "CharacterQuestCompletion";
            private const string WorldKillObjectiveId = "world-kill";

            internal WorldQuestKillProgress ApplyWorldKill(Guid operationId, WorldQuestKillCredit credit, bool readOnly)
            {
                if (credit.AssignedAtUtcTicks <= 0 || credit.ObservedAtUtcTicks < credit.AssignedAtUtcTicks
                    || credit.RequiredCount <= 0 || (credit.ExpiresAtUtcTicks != 0 && credit.ExpiresAtUtcTicks <= credit.ObservedAtUtcTicks))
                    throw new ArgumentException("Quest kill credit does not match a live assignment at the time of the kill.", nameof(credit));

                var quest = this.ReadCharacterQuest(credit.QuestId);
                if (quest == null || quest.Source != 0 || quest.CharacterId != credit.CharacterId
                    || !string.Equals(quest.QuestId, credit.QuestId, StringComparison.Ordinal)
                    || quest.AssignedAtUtcTicks != credit.AssignedAtUtcTicks || quest.RequiredCount != credit.RequiredCount)
                    return null;

                var observationKey = credit.AssignedAtUtcTicks.ToString(CultureInfo.InvariantCulture)
                    + ":" + operationId.ToString("N", CultureInfo.InvariantCulture);
                if (readOnly)
                {
                    var observed = this.connection.Query<int>("SELECT 1 FROM missionobjectiveobservations "
                        + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND ObjectiveId=@ObjectiveId "
                        + "AND ObservationKey=@ObservationKey",
                        new { this.CharacterId, quest.QuestId, ObjectiveId = WorldKillObjectiveId, ObservationKey = observationKey },
                        this.transaction).Any();
                    return observed && quest.State == 1 && quest.Progress == quest.RequiredCount
                        ? WorldKillProgress(quest) : null;
                }

                // The actor may have processed the expiry while the accepted kill was awaiting the DAO.
                // Only the original assignment can be reopened, and only for an observation preceding expiry.
                bool expiredAfterKill = quest.State == 4 && credit.ExpiresAtUtcTicks != 0
                    && quest.UpdatedAtUtcTicks >= credit.ExpiresAtUtcTicks;
                if (quest.State != 1 && !expiredAfterKill || quest.Progress >= quest.RequiredCount)
                    return null;
                if (!this.TryAddObservation(new MissionObjectiveObservationData
                {
                    CharacterId = this.CharacterId,
                    QuestId = quest.QuestId,
                    ObjectiveId = WorldKillObjectiveId,
                    ObservationKey = observationKey,
                    EventType = WorldKillObjectiveId,
                    ObservedAtUtcTicks = credit.ObservedAtUtcTicks
                }))
                    return null;

                if (expiredAfterKill)
                {
                    var restored = this.ExecuteWrite("UPDATE characterquests SET State=1 "
                        + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND State=4 AND AssignedAtUtcTicks=@Assigned",
                        new { this.CharacterId, quest.QuestId, Assigned = quest.AssignedAtUtcTicks }, this.transaction);
                    this.RequireSingleWrite(restored, "restore quest earned before expiry", quest.QuestId, 0);
                }

                var result = this.TryEarnCharacterQuest(new CharacterQuestEarnRequest
                {
                    QuestId = quest.QuestId,
                    AssignedAtUtcTicks = quest.AssignedAtUtcTicks,
                    NowUtcTicks = Math.Max(credit.ObservedAtUtcTicks, quest.UpdatedAtUtcTicks)
                });
                if (result.Status != CharacterQuestCompletionStatus.Earned)
                    throw new InvalidOperationException("A qualified quest kill could not advance its exact assignment.");
                return WorldKillProgress(result.Quest);
            }

            private static WorldQuestKillProgress WorldKillProgress(CharacterQuestCompletionSnapshotData quest)
                => new WorldQuestKillProgress(quest.CharacterId, quest.QuestId, quest.AssignedAtUtcTicks, quest.Progress);

            public CharacterQuestCompletionSnapshotData ReadCharacterQuest(string questId)
            {
                this.EnsureActive();
                ValidateText(questId, "questId", 32, false);
                return this.connection.Query<CharacterQuestCompletionSnapshotData>(
                    "SELECT c.CharacterId,c.QuestId,c.Source,c.State,c.Progress,c.RequiredCount,c.AssignedAtUtcTicks,c.UpdatedAtUtcTicks,"
                    + "COALESCE(g.OwnerType,0) OwnerType,COALESCE(g.OwnerId,0) OwnerId,COALESCE(g.ExpiresAtUtcTicks,0) ExpiresAtUtcTicks,"
                    + "g.DefinitionJson,g.AcgBuildingGeneratorJson FROM characterquests c "
                    + "LEFT JOIN generatedquests g ON c.Source=1 AND g.QuestId=c.QuestId "
                    + "WHERE c.CharacterId=@CharacterId AND c.QuestId=@QuestId FOR UPDATE",
                    new { this.CharacterId, QuestId = questId }, this.transaction).SingleOrDefault();
            }

            public CharacterQuestCompletionResult TryEarnCharacterQuest(CharacterQuestEarnRequest request)
            {
                this.EnsureActive();
                try
                {
                    if (request?.TeamRecipientIds == null)
                        return this.EarnCharacterQuest(request);

                    // Earn every present member's own pending reward on the existing defeat
                    // transaction. No second connection, grants or character-id rebinding.
                    if (request.ExpectedTeamOwner != this.CharacterId || request.TeamRecipientIds.Count == 0
                        || request.TeamRecipientIds.Any(id => id <= 0)
                        || request.Grants.Count != 0 || request.Removals.Count != 0)
                        throw new InvalidOperationException("Invalid shared objective binding.");
                    if (request.TeamRewardFlags != null && request.TeamRewardFlags.Count != request.TeamRecipientIds.Count)
                        throw new InvalidOperationException("Incomplete team reward decisions.");
                    CharacterQuestCompletionResult earned = null;
                    foreach (int id in request.TeamRecipientIds.Distinct().OrderBy(value => value))
                    {
                        var member = new MySqlMissionDaoTransaction(id, null, this.connection, this.transaction);
                        try
                        {
                            earned = member.EarnCharacterQuest(request);
                            if (earned.Status != CharacterQuestCompletionStatus.Earned)
                                throw new InvalidOperationException("Cannot earn the exact team objective. " + earned.Reason);
                            if (request.TeamRewardFlags != null)
                            {
                                var key = new MissionKeyData(id, request.QuestId);
                                if (!request.TeamRewardFlags.TryGetValue(id, out var flag) || flag == null
                                    || flag.CharacterId != id || flag.QuestId != request.QuestId
                                    || string.IsNullOrWhiteSpace(flag.FlagKey) || member.GetFlag(key, flag.FlagKey) != null)
                                    throw new InvalidOperationException("Invalid or repeated team reward decision.");
                                member.SaveFlag(key, flag);
                            }
                            member.EnsureCanCommit();
                        }
                        finally { member.Complete(false); }
                    }
                    // Close the shared run without consuming pending per-member claims.
                    MySqlCharacterQuestDao.CloseTeamQuestRows(this.connection, this.transaction,
                        request.QuestId, null, 2, request.NowUtcTicks, request.AssignedAtUtcTicks);
                    // The shared objective is final even if individual reward delivery has to wait.
                    earned.RetiredDungeonItems = this.RetireDungeonKeys(request.QuestId);
                    return earned;
                }
                catch { this.failed = true; throw; }
            }

            public CharacterQuestCompletionResult TryCollectCharacterQuestItem(CharacterQuestEarnRequest request)
            {
                this.EnsureActive();
                try { return this.CollectCharacterQuestItem(request); }
                catch { this.failed = true; throw; }
            }

            private CharacterQuestCompletionResult CollectCharacterQuestItem(CharacterQuestEarnRequest request)
            {
                if (request == null) throw new ArgumentNullException(nameof(request));
                if (request.Grants == null || request.Removals == null) throw new ArgumentNullException("collectionPlan");
                if (request.Grants.Count != 1 || request.Removals.Count != 0 || request.Grants[0] == null || request.Grants[0].StackCount != 1)
                    throw new ArgumentException("Return mission collection requires one exact objective item and no removals.");
                CharacterQuestCompletionSnapshotData quest = this.ReadCharacterQuest(request.QuestId);
                if (!this.CharacterQuestBindingMatches(quest, request.AssignedAtUtcTicks, request.ExpectedDefinitionJson,
                    request.ExpectedAcgBuildingGeneratorJson, request.NowUtcTicks)
                    || quest.Source != 1 || quest.State != 1 || quest.RequiredCount != 2 || quest.ExpiresAtUtcTicks <= request.NowUtcTicks)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The exact return mission is unavailable, expired or changed.");
                if (quest.Progress == 1)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.AlreadyCollected, quest, "This return mission item was already collected.");
                if (quest.Progress != 0 || this.GetReward(CharacterQuestRewardKey(quest)) != null)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The return mission has a conflicting progress or reward state.");

                this.ApplyInventoryMutationCore(request.Grants, request.Removals);
                int updated = this.ExecuteWrite(
                    "UPDATE characterquests SET Progress=1,UpdatedAtUtcTicks=@Now "
                    + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND State=1 AND Progress=0 AND RequiredCount=2 AND AssignedAtUtcTicks=@Assigned",
                    new { this.CharacterId, quest.QuestId, Now = request.NowUtcTicks, Assigned = quest.AssignedAtUtcTicks }, this.transaction);
                this.RequireSingleWrite(updated, "return mission item collection", quest.QuestId, 0);
                quest.Progress = 1;
                quest.UpdatedAtUtcTicks = request.NowUtcTicks;
                return QuestCompletionResult(CharacterQuestCompletionStatus.Collected, quest, "The exact item is durable; completion requires return to its terminal.");
            }

            private CharacterQuestCompletionResult EarnCharacterQuest(CharacterQuestEarnRequest request)
            {
                if (request == null) throw new ArgumentNullException(nameof(request));
                if (request.Grants == null) throw new ArgumentNullException(nameof(request.Grants));
                if (request.Removals == null) throw new ArgumentNullException(nameof(request.Removals));
                CharacterQuestCompletionSnapshotData quest = this.ReadCharacterQuest(request.QuestId);
                if (!this.CharacterQuestBindingMatches(quest, request.AssignedAtUtcTicks, request.ExpectedDefinitionJson,
                    request.ExpectedAcgBuildingGeneratorJson, request.NowUtcTicks, request.ExpectedTeamOwner))
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The exact assigned quest binding is unavailable or changed.");

                MissionRewardKeyData key = CharacterQuestRewardKey(quest);
                MissionRewardStageData ledger = this.GetReward(key);
                if (quest.State == 2 && ledger != null && ledger.Status == MissionRewardStatus.Applied
                    && ledger.RewardType == CharacterQuestRewardType)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.AlreadyApplied, quest, "This assigned quest run was already paid.");
                if (quest.State != 1)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The quest is no longer active.");
                bool alreadyEarned = quest.Progress >= quest.RequiredCount;
                if (!alreadyEarned && quest.Source == 1 && quest.ExpiresAtUtcTicks != 0 && quest.ExpiresAtUtcTicks <= request.NowUtcTicks)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The objective was not earned before expiry.");
                if (ledger != null && (ledger.RewardType != CharacterQuestRewardType || ledger.Status != MissionRewardStatus.Pending))
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The completion reward ledger has a conflicting state.");

                // The objective item and its durable earned marker share this transaction. A retry never grants it twice.
                if (!alreadyEarned)
                {
                    this.ApplyInventoryMutationCore(request.Grants, request.Removals);
                    int updated = this.ExecuteWrite(
                        "UPDATE characterquests SET Progress=RequiredCount,UpdatedAtUtcTicks=@Now "
                        + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND State=1 AND AssignedAtUtcTicks=@Assigned",
                        new { this.CharacterId, quest.QuestId, Now = request.NowUtcTicks, Assigned = quest.AssignedAtUtcTicks }, this.transaction);
                    this.RequireSingleWrite(updated, "quest objective collection", quest.QuestId, 0);
                    quest.Progress = quest.RequiredCount;
                    quest.UpdatedAtUtcTicks = request.NowUtcTicks;
                }
                if (ledger == null)
                {
                    int inserted = this.ExecuteWrite(
                        "INSERT INTO missionrewardledger (CharacterId,QuestId,RewardKey,RewardType,Status,Attempts,"
                        + "ClaimedAtUtcTicks,ClaimExpiresAtUtcTicks,AppliedAtUtcTicks,CreatedAtUtcTicks,UpdatedAtUtcTicks,Version) "
                        + "VALUES (@CharacterId,@QuestId,@RewardKey,@RewardType,@Status,0,0,0,0,@Now,@Now,1)",
                        new { this.CharacterId, quest.QuestId, key.RewardKey, RewardType = CharacterQuestRewardType,
                            Status = MissionRewardStatus.Pending, Now = request.NowUtcTicks }, this.transaction);
                    this.RequireSingleWrite(inserted, "pending quest completion reward", quest.QuestId, 0);
                }
                return QuestCompletionResult(alreadyEarned ? CharacterQuestCompletionStatus.AlreadyEarned : CharacterQuestCompletionStatus.Earned,
                    quest, "The objective is durable; rewards remain pending until they can be committed together.");
            }

            public CharacterQuestCompletionResult TryCompleteCharacterQuest(CharacterQuestCompletionRequest request)
            {
                this.EnsureActive();
                try { return this.CompleteCharacterQuest(request); }
                catch { this.failed = true; throw; }
            }

            private CharacterQuestCompletionResult CompleteCharacterQuest(CharacterQuestCompletionRequest request)
            {
                if (request == null) throw new ArgumentNullException(nameof(request));
                if (request.Grants == null || request.StatMutations == null || request.ExpectedStatValues == null)
                    throw new ArgumentNullException("completionPlan");
                CharacterQuestCompletionSnapshotData quest = this.ReadCharacterQuest(request.QuestId);
                if (!this.CharacterQuestBindingMatches(quest, request.AssignedAtUtcTicks, request.ExpectedDefinitionJson,
                    request.ExpectedAcgBuildingGeneratorJson, request.NowUtcTicks, request.ExpectedTeamOwner))
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The exact assigned quest binding is unavailable or changed.");
                MissionRewardKeyData key = CharacterQuestRewardKey(quest);
                MissionRewardStageData ledger = this.GetReward(key);
                if (quest.State == (int)CharacterQuestStateCode.Completed && ledger != null && ledger.Status == MissionRewardStatus.Applied
                    && ledger.RewardType == CharacterQuestRewardType)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.AlreadyApplied, quest, "This assigned quest run was already paid.");
                if (quest.State != (int)CharacterQuestStateCode.Active || quest.Progress < quest.RequiredCount || ledger == null
                    || ledger.Status != MissionRewardStatus.Pending || ledger.RewardType != CharacterQuestRewardType)
                    return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The objective has no pending earned reward.");

                CharacterQuestSuccessorRequest successor = request.Successor;
                CharacterQuestCompletionSnapshotData previousSuccessor = null;
                if (successor != null)
                {
                    ValidateText(successor.QuestId, "successorQuestId", 32, false);
                    if (string.Equals(successor.QuestId, quest.QuestId, StringComparison.OrdinalIgnoreCase)
                        || successor.RequiredCount <= 0 || successor.Progress < 0 || successor.Progress >= successor.RequiredCount
                        || request.NowUtcTicks < quest.AssignedAtUtcTicks)
                        throw new ArgumentException("The successor must be a distinct valid template assignment.");
                    previousSuccessor = this.ReadCharacterQuest(successor.QuestId);
                    if (!CharacterQuestSuccessorRequest.CanAssign(previousSuccessor, quest.AssignedAtUtcTicks))
                        return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The successor already has a protected assignment.");
                }

                // Projections contain the existing runtime's complete cash/XP/level effects. Fail closed on a stale base.
                if (request.StatMutations.Count != request.ExpectedStatValues.Count
                    || request.StatMutations.Any(mutation => mutation == null || mutation.Kind != MissionStatMutationKind.Set)
                    || request.ExpectedStatValues.Any(value => value == null)
                    || request.StatMutations.Select(value => (value.StatIdentityType, value.StatId)).Distinct().Count() != request.StatMutations.Count
                    || request.ExpectedStatValues.Select(value => (value.StatIdentityType, value.StatId)).Distinct().Count() != request.ExpectedStatValues.Count)
                    throw new ArgumentException("Completion requires distinct exact stat Set projections and their expected durable values.");
                foreach (MissionStatMutationData mutation in request.StatMutations)
                {
                    ValidateStatMutation(mutation);
                    MissionStatValueData expected = request.ExpectedStatValues.SingleOrDefault(value => value.StatIdentityType == mutation.StatIdentityType && value.StatId == mutation.StatId);
                    if (expected == null || this.ReadStatValue(mutation.StatIdentityType, mutation.StatId) != expected.Value)
                        return QuestCompletionResult(CharacterQuestCompletionStatus.Rejected, quest, "The durable character stats changed before completion.");
                }

                this.ApplyInventoryMutationCore(request.Grants, Array.Empty<MissionItemInstanceData>(), allowOverflowGrants: true);
                // Only this private path can authorize the shared ledger/stat primitive from characterquests.
                MissionAtomicStatRewardResultData reward = this.ApplyCharacterStatReward(key, CharacterQuestRewardType,
                    request.StatMutations, "characterquest:" + quest.QuestId + ":" + quest.AssignedAtUtcTicks.ToString(CultureInfo.InvariantCulture),
                    request.NowUtcTicks, validatedCharacterQuestCompletion: true);
                if (reward.Status != MissionAtomicRewardStatus.Applied)
                    throw new InvalidOperationException("The validated pending quest reward could not be applied atomically.");
                int completed = this.ExecuteWrite(
                    "UPDATE characterquests SET State=@Completed,Progress=RequiredCount,UpdatedAtUtcTicks=@Now "
                    + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND State=@Active AND Progress>=RequiredCount AND AssignedAtUtcTicks=@Assigned",
                    new { this.CharacterId, quest.QuestId, Now = request.NowUtcTicks, Assigned = quest.AssignedAtUtcTicks,
                        Completed = (int)CharacterQuestStateCode.Completed, Active = (int)CharacterQuestStateCode.Active }, this.transaction);
                this.RequireSingleWrite(completed, "quest completion", quest.QuestId, 0);
                if (successor != null)
                    this.AssignSuccessor(successor, previousSuccessor, request.NowUtcTicks);
                quest.State = (int)CharacterQuestStateCode.Completed;
                quest.UpdatedAtUtcTicks = request.NowUtcTicks;
                var result = QuestCompletionResult(CharacterQuestCompletionStatus.Applied, quest, "Quest state, inventory, stats and reward ledger committed together.");
                result.StatValues = reward.StatValues;
                if (quest.Source == 1)
                {
                    FrozenTeamMissionRoster roster = MySqlCharacterQuestDao.ReadTeamRoster(quest.AcgBuildingGeneratorJson);
                    if (roster != null)
                    {
                        if (!roster.MatchesAcceptor(this.CharacterId))
                            throw new InvalidOperationException("The frozen team mission roster conflicts with its completion authority.");
                        MySqlCharacterQuestDao.CloseTeamQuestRows(this.connection, this.transaction, quest.QuestId,
                            roster, 2, request.NowUtcTicks);
                        result.RetiredDungeonItems = this.RetireDungeonKeys(quest.QuestId);
                    }
                }
                return result;
            }

            private IList<MissionRetiredDungeonItem> RetireDungeonKeys(string questId)
                => MySqlCharacterQuestDao.RetireQuestKeys(this.connection, this.transaction, questId, null)
                    .Select(key => new MissionRetiredDungeonItem
                    {
                        KeyInstanceId = key.KeyInstanceId, ContainerType = key.ContainerType,
                        ContainerInstance = key.ContainerInstance, ParentContainerType = key.ParentContainerType,
                        ParentContainerInstance = key.ParentContainerInstance
                    }).ToArray();

            private void AssignSuccessor(CharacterQuestSuccessorRequest successor,
                CharacterQuestCompletionSnapshotData previous, long now)
            {
                int template = (int)CharacterQuestSourceCode.Template;
                int active = (int)CharacterQuestStateCode.Active;
                int updated = previous == null
                    ? this.ExecuteWrite(
                        "INSERT INTO characterquests (CharacterId,QuestId,Source,State,Progress,RequiredCount,AssignedAtUtcTicks,UpdatedAtUtcTicks) "
                        + "VALUES (@CharacterId,@QuestId,@Source,@Active,@Progress,@RequiredCount,@Now,@Now)",
                        new { this.CharacterId, successor.QuestId, successor.Progress, successor.RequiredCount, Source = template, Active = active, Now = now },
                        this.transaction)
                    : this.ExecuteWrite(
                        "UPDATE characterquests SET State=@Active,Progress=@Progress,RequiredCount=@RequiredCount,AssignedAtUtcTicks=@Now,UpdatedAtUtcTicks=@Now "
                        + "WHERE CharacterId=@CharacterId AND QuestId=@QuestId AND Source=@Source AND State=@PreviousState AND AssignedAtUtcTicks=@Assigned",
                        new { this.CharacterId, successor.QuestId, successor.Progress, successor.RequiredCount, Now = now,
                            Source = template, Active = active, PreviousState = previous.State, Assigned = previous.AssignedAtUtcTicks }, this.transaction);
                this.RequireSingleWrite(updated, "quest successor assignment", successor.QuestId, 0);
            }

            private bool CharacterQuestBindingMatches(CharacterQuestCompletionSnapshotData quest, long assigned,
                string definition, string acg, long now, int? teamOwner = null)
            {
                if (quest == null || quest.CharacterId != this.CharacterId || assigned <= 0 || now <= 0
                    || quest.AssignedAtUtcTicks != assigned || quest.RequiredCount <= 0 || (quest.Source != 0 && quest.Source != 1))
                    return false;
                if (teamOwner.HasValue)
                    return teamOwner.Value > 0 && quest.Source == 1 && quest.OwnerType == 1 && quest.OwnerId == teamOwner.Value
                        && quest.RequiredCount == 1 && quest.ExpiresAtUtcTicks >= 0 && acg == null && quest.AcgBuildingGeneratorJson == null
                        && !string.IsNullOrEmpty(definition) && string.Equals(quest.DefinitionJson, definition, StringComparison.Ordinal);
                return quest.Source == 0 || (quest.OwnerType == 0 && quest.OwnerId == this.CharacterId && quest.ExpiresAtUtcTicks > 0
                    && !string.IsNullOrEmpty(definition) && string.Equals(quest.DefinitionJson, definition, StringComparison.Ordinal)
                    && string.Equals(quest.AcgBuildingGeneratorJson, acg, StringComparison.Ordinal));
            }

            private static MissionRewardKeyData CharacterQuestRewardKey(CharacterQuestCompletionSnapshotData quest)
                => new MissionRewardKeyData(new MissionKeyData(quest.CharacterId, quest.QuestId),
                    "completion:" + quest.AssignedAtUtcTicks.ToString(CultureInfo.InvariantCulture));

            private static CharacterQuestCompletionResult QuestCompletionResult(CharacterQuestCompletionStatus status,
                CharacterQuestCompletionSnapshotData quest, string reason)
                => new CharacterQuestCompletionResult { Status = status, Quest = quest, Reason = reason };
        }
    }
}
