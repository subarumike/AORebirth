namespace AORebirth.Tools.MissionDaoValidation
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using AORebirth.Database.Domain.Missions;
    using AORebirth.Database.Domain.Quests;
    using AORebirth.Interfaces.Persistence.Missions;
    using MySqlConnector;
    using SmokeLounge.AOtomation.Messaging.GameData;

    internal static partial class Program
    {
        private const long TeamAcceptedAt = 1500;
        private const long TeamExpiresAt = 4000;

        private static void ValidateTeamMissionAcceptance(MySqlMissionDao dao, string connectionString)
        {
            var quests = new MySqlCharacterQuestDao(() => Open(connectionString));
            int[] two = { CompletionOwner, 102 };
            int[] four = { 10001, CompletionOwner, 102, 101 };

            PublishTeamOffer(dao, connectionString, 695001);
            var first = TeamPlan("phase6a.two", two, 973000, 84);
            var tool = TeamGrant(CompletionOwner, 973010, 85);
            Require(AcceptTeam(quests, 695001, first, tool), "team-two-member-acceptance");
            Require(TeamReadback(quests, 695001, first, tool) == TeamMissionAcceptanceCommitState.Committed,
                "team-two-member-reconnect-readback");
            Require(quests.LoadGeneratedForCharacter(102).Single(row => row.QuestId == first.Quest.QuestId)
                .AcgBuildingGeneratorJson == first.Quest.AcgBuildingGeneratorJson,
                "team-two-members-reload-the-same-frozen-dungeon");
            using (var connection = Open(connectionString))
            using (var command = new MySqlCommand("UPDATE item_instances SET ContainerPlacement=87 WHERE InstanceId=973000", connection))
                command.ExecuteNonQuery();
            Require(quests.ReadTeamOfferAcceptance(CompletionOwner, OfferType, 695001, first.Quest,
                first.Assignments, tool, 102) == TeamMissionAcceptanceCommitState.Committed,
                "team-recipient-recovery-tolerates-another-recipients-already-published-key-move");
            Require(!AcceptTeam(quests, 695001, first, tool), "team-repeat-acceptance-does-not-grant-again");
            Require(Scalar(connectionString, "SELECT COUNT(*) FROM item_instances WHERE (InstanceId=973000 AND ContainerInstance=103) "
                + "OR (InstanceId=973001 AND ContainerInstance=102) OR (InstanceId=973010 AND ContainerInstance=103)") == 3
                && quests.LoadKeyQuests(new[] { 973000, 973001, 973010 }).Count == 2,
                "team-distinct-key-owners-and-acceptor-only-tool");
            Expect<InvalidOperationException>(() => quests.EndTeamQuest(first.Quest.QuestId, 5, 1700, null, 102, TeamAcceptedAt),
                "team-non-acceptor-cannot-abandon-shared-run");
            Expect<InvalidOperationException>(() => quests.EndTeamQuest(first.Quest.QuestId, 5, 1700, null, CompletionOwner, TeamAcceptedAt + 1),
                "team-stale-assignment-cannot-abandon-shared-run");
            Expect<InvalidOperationException>(() => quests.EndTeamQuest(first.Quest.QuestId, 4, TeamExpiresAt - 1, null),
                "team-premature-expiry-cannot-retire-keys");
            Require(quests.EndTeamQuest(first.Quest.QuestId, 5, 1700, tool, CompletionOwner, TeamAcceptedAt).Count == 3
                && quests.EndTeamQuest(first.Quest.QuestId, 5, 1700, tool, CompletionOwner, TeamAcceptedAt).Count == 0
                && quests.LoadForCharacter(102).Single(row => row.QuestId == first.Quest.QuestId).State == 5
                && quests.LoadForCharacter(CompletionOwner).Single(row => row.QuestId == first.Quest.QuestId).State == 5,
                "team-atomic-abandonment-closes-both-journals-and-retires-all-artifacts-idempotently");

            PublishTeamOffer(dao, connectionString, 695002);
            var raceA = TeamPlan("phase6a.race-a", four, 973020, 86);
            var raceB = TeamPlan("phase6a.race-b", four, 973030, 86);
            Task<bool> a = Task.Run(() => AcceptTeam(quests, 695002, raceA));
            Task<bool> b = Task.Run(() => AcceptTeam(quests, 695002, raceB));
            Task.WaitAll(a, b);
            Require(a.Result != b.Result, "team-concurrent-four-member-acceptance-has-one-winner");
            var winner = a.Result ? raceA : raceB;
            var loser = a.Result ? raceB : raceA;
            Require(TeamReadback(quests, 695002, winner) == TeamMissionAcceptanceCommitState.Committed
                && TeamReadback(quests, 695002, loser) == TeamMissionAcceptanceCommitState.NotCommitted,
                "team-losing-race-has-no-partial-assignment-or-key");
            Require(quests.LoadKeyQuests(winner.Assignments.Select(x => x.Key.InstanceId).ToArray()).Count == four.Length
                && quests.EndTeamQuest(winner.Quest.QuestId, 4, TeamExpiresAt, null).Count == four.Length
                && four.All(id => quests.LoadForCharacter(id).Single(row => row.QuestId == winner.Quest.QuestId).State == 4),
                "team-expiry-retires-all-four-keys-and-journals");

            PublishTeamOffer(dao, connectionString, 695003);
            var collision = TeamPlan("phase6a.collision", four, 973040, 88);
            using (var connection = Open(connectionString))
            using (var command = new MySqlCommand("INSERT INTO item_instances "
                + "(InstanceId,ContainerType,ContainerInstance,ContainerPlacement,ItemType,LowId,HighId,Quality,StackCount,Source) "
                + "VALUES (973090,104,10001,88,51053,28577,28577,1,1,0)", connection))
                command.ExecuteNonQuery();
            Expect<MySqlException>(() => AcceptTeam(quests, 695003, collision), "team-last-member-slot-conflict-fails-acceptance");
            Require(TeamReadback(quests, 695003, collision) == TeamMissionAcceptanceCommitState.NotCommitted
                && dao.ReadCurrentOffer(CompletionOwner, OfferType, 695003, TeamAcceptedAt) != null,
                "team-last-member-slot-conflict-rolls-back-entire-acceptance");

            var missing = TeamPlan("phase6a.missing", new[] { CompletionOwner, 99999 }, 973045, 89);
            Require(!AcceptTeam(quests, 695003, missing), "team-missing-character-rejects-before-claim");
            var stale = TeamPlan("phase6a.stale", four, 973050, 89);
            stale.Assignments[0].Key.ContainerInstance = 102;
            Expect<ArgumentException>(() => AcceptTeam(quests, 695003, stale), "team-cross-character-key-plan-cannot-bypass-roster");
            stale.Assignments[0].Key.ContainerInstance = stale.Assignments[0].CharacterQuest.CharacterId;
            Require(!quests.TryAcceptTeamOfferQuest(CompletionOwner, OfferType, 695003, stale.Quest, stale.Assignments, null, 2000)
                && TeamReadback(quests, 695003, stale) == TeamMissionAcceptanceCommitState.NotCommitted,
                "team-expired-offer-rejects-without-publishing-assignments");

            foreach (bool committed in new[] { false, true })
            {
                int offer = committed ? 695005 : 695004;
                PublishTeamOffer(dao, connectionString, offer);
                var unknown = TeamPlan(committed ? "phase6a.ack-after" : "phase6a.ack-before", four, committed ? 973070 : 973060, 90);
                var faulty = new MySqlCharacterQuestDao(() => new FaultConnection(connectionString)
                    { FailurePoint = committed ? "commit-after" : "commit-before" });
                Expect<MissionCommitOutcomeUnknownException>(() => AcceptTeam(faulty, offer, unknown),
                    "team-ambiguous-acceptance-ack-reported");
                Require(TeamReadback(quests, offer, unknown) == (committed
                    ? TeamMissionAcceptanceCommitState.Committed : TeamMissionAcceptanceCommitState.NotCommitted),
                    "team-ambiguous-acceptance-reconciles-exact-outcome");
                Require(AcceptTeam(quests, offer, unknown) != committed
                    && quests.EndTeamQuest(unknown.Quest.QuestId, 4, TeamExpiresAt, null).Count == four.Length,
                    "team-acceptance-retry-never-duplicates-roster-grants");
            }

            PublishTeamOffer(dao, connectionString, 695006);
            var completion = TeamPlan("phase6a.completion", four, 973080, 91);
            Require(AcceptTeam(quests, 695006, completion), "team-completion-fixture-acceptance");
            ResetCompletionStats(connectionString);
            var earn = EarnRequest(completion.Quest.QuestId);
            earn.AssignedAtUtcTicks = TeamAcceptedAt;
            earn.ExpectedAcgBuildingGeneratorJson = completion.Quest.AcgBuildingGeneratorJson;
            Require(dao.Execute(102, tx => ((ICharacterQuestCompletionTransaction)tx).TryEarnCharacterQuest(earn)).Status
                == CharacterQuestCompletionStatus.Rejected, "team-participant-cannot-claim-unverified-reward-entitlement");
            Require(dao.Execute(CompletionOwner, tx => ((ICharacterQuestCompletionTransaction)tx).TryEarnCharacterQuest(earn)).Status
                == CharacterQuestCompletionStatus.Earned, "team-exact-acceptor-objective-earns-once");
            Expect<InvalidOperationException>(() => quests.EndTeamQuest(completion.Quest.QuestId, 5, 2200, null,
                CompletionOwner, TeamAcceptedAt), "team-earned-pending-reward-cannot-be-abandoned");

            var reward = CompleteRequest(completion.Quest.QuestId, CompletionItem(973095, 92));
            reward.AssignedAtUtcTicks = TeamAcceptedAt;
            reward.ExpectedAcgBuildingGeneratorJson = completion.Quest.AcgBuildingGeneratorJson;
            var interrupted = new MySqlMissionDao(() => new FaultConnection(connectionString) { FailurePoint = "team-retirement" });
            Expect<InjectedPersistenceException>(() => interrupted.Execute(CompletionOwner, tx =>
                ((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(reward)),
                "team-retirement-fault-aborts-owner-reward-and-sibling-journal-close");
            Require(quests.LoadKeyQuests(completion.Assignments.Select(x => x.Key.InstanceId).ToArray()).Count == four.Length
                && four.All(id => quests.LoadForCharacter(id).Single(row => row.QuestId == completion.Quest.QuestId).State == 1)
                && Scalar(connectionString, "SELECT COUNT(*) FROM item_instances WHERE InstanceId=973095") == 0,
                "team-retirement-fault-leaves-earned-run-retryable-without-reward");
            var result = dao.Execute(CompletionOwner, tx => ((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(reward));
            Require(result.Status == CharacterQuestCompletionStatus.Applied
                && result.RetiredDungeonItems.Count == four.Length
                && result.RetiredDungeonItems.All(item => item.ContainerType == (int)IdentityType.Inventory)
                && result.RetiredDungeonItems.Select(item => item.ContainerInstance).OrderBy(id => id).SequenceEqual(four.OrderBy(id => id))
                && four.All(id => quests.LoadForCharacter(id).Single(row => row.QuestId == completion.Quest.QuestId).State == 2),
                "team-acceptor-reward-and-four-member-termination-atomic");
            Require(dao.Execute(CompletionOwner, tx => ((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(reward)).Status
                == CharacterQuestCompletionStatus.AlreadyApplied
                && Scalar(connectionString, "SELECT COUNT(*) FROM missionrewardledger WHERE QuestId='phase6a.completion' AND Status=3") == 1
                && Scalar(connectionString, "SELECT COUNT(*) FROM item_instances WHERE InstanceId BETWEEN 973080 AND 973083 AND ContainerType=0") == 4
                && quests.LoadKeyQuests(completion.Assignments.Select(x => x.Key.InstanceId).ToArray()).Count == 0,
                "team-termination-retry-cannot-pay-again-or-revive-keys");
            MeasureTeamAcceptance(dao, quests, connectionString, two, 695010);
            MeasureTeamAcceptance(dao, quests, connectionString, four, 695020);
            VerifyTeamReservationDeadline(dao, quests, connectionString, two, lockOffer: false);
            VerifyTeamReservationDeadline(dao, quests, connectionString, two, lockOffer: true);
        }

        private static void VerifyTeamReservationDeadline(MySqlMissionDao dao, MySqlCharacterQuestDao quests,
            string connectionString, int[] members, bool lockOffer)
        {
            int offer = lockOffer ? 695008 : 695007;
            string scope = lockOffer ? "offer" : "character";
            PublishTeamOffer(dao, connectionString, offer);
            var plan = TeamPlan("phase6a.deadline-" + scope, members, lockOffer ? 973102 : 973100, 89);
            plan.Quest.ExpiresAtUtcTicks = DateTime.UtcNow.AddMinutes(1).Ticks;
            using var observed = new ManualResetEventSlim();
            using var connection = Open(connectionString);
            using var transaction = connection.BeginTransaction();
            using var hold = new MySqlCommand(lockOffer
                ? "SELECT OfferInstance FROM generatedmissionoffers WHERE OwnerId=@Owner AND OfferType=@Type AND OfferInstance=@Id FOR UPDATE"
                : "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE", connection, transaction);
            if (lockOffer)
            {
                hold.Parameters.AddWithValue("@Owner", CompletionOwner);
                hold.Parameters.AddWithValue("@Type", OfferType);
            }
            hold.Parameters.AddWithValue("@Id", lockOffer ? offer : members.Min());
            hold.ExecuteScalar();
            using var measurement = new FaultConnection(connectionString)
            {
                BeforeExecute = sql =>
                {
                    string statement = lockOffer ? "UPDATE generatedmissionoffers" : "SELECT Id FROM characters";
                    if (sql.StartsWith(statement, StringComparison.Ordinal))
                        observed.Set();
                }
            };
            var delayed = new MySqlCharacterQuestDao(() => measurement);
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
            Task<bool> acceptance = Task.Run(() => delayed.TryAcceptTeamOfferQuest(CompletionOwner, OfferType,
                offer, plan.Quest, plan.Assignments, null, TeamAcceptedAt, deadline));
            bool reachedLock = observed.Wait(TimeSpan.FromSeconds(5));
            TimeSpan timeLeft = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            if (timeLeft > TimeSpan.Zero)
                Task.Delay(timeLeft + TimeSpan.FromMilliseconds(25)).GetAwaiter().GetResult();
            transaction.Commit();
            Require(reachedLock && !acceptance.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult()
                && measurement.CommandCount == members.Length + (lockOffer ? 1 : 0)
                && TeamReadback(quests, offer, plan) == TeamMissionAcceptanceCommitState.NotCommitted
                && dao.ReadCurrentOffer(CompletionOwner, OfferType, offer, TeamAcceptedAt) != null,
                "team-reservation-expiry-after-" + scope + "-lock-leaves-the-offer-and-all-grants-untouched");
        }

        private static void MeasureTeamAcceptance(MySqlMissionDao dao, MySqlCharacterQuestDao quests,
            string connectionString, int[] members, int firstOffer)
        {
            const int warmup = 2;
            const int sampleCount = 5;
            var samples = new List<double>();
            int maxCommands = 0;
            for (int i = 0; i < warmup + sampleCount; i++)
            {
                int offer = firstOffer + i;
                PublishTeamOffer(dao, connectionString, offer);
                var plan = TeamPlan("phase6a.perf-" + offer.ToString(CultureInfo.InvariantCulture),
                    members, 974000 + 4 * (offer - 695010), 85);
                var measurement = new FaultConnection(connectionString);
                var measuredDao = new MySqlCharacterQuestDao(() => measurement);
                var timer = Stopwatch.StartNew();
                bool accepted = AcceptTeam(measuredDao, offer, plan);
                timer.Stop();
                Require(accepted && measurement.CommandCount == 4 * members.Length + 2,
                    "team-acceptance-db-commands-scale-with-frozen-roster");
                if (i >= warmup)
                {
                    samples.Add(timer.Elapsed.TotalMilliseconds);
                    maxCommands = Math.Max(maxCommands, measurement.CommandCount);
                }
                quests.EndTeamQuest(plan.Quest.QuestId, 4, TeamExpiresAt, null);
            }
            Console.WriteLine(FormattableString.Invariant($"TEAM_MISSION_ACCEPTANCE_PERF members={members.Length} samples={samples.Count} median_ms={Median(samples):F3} max_ms={samples.Max():F3} sql_commands={maxCommands}"));
        }

        private static void PublishTeamOffer(MySqlMissionDao dao, string connectionString, int offer, long? expires = null)
        {
            ResetCompletionStats(connectionString);
            string run = "team-mission-offer-" + offer.ToString(CultureInfo.InvariantCulture);
            var batch = EntranceIdentityBatch(offer, run, unchecked((int)0xC00001F9u));
            batch.OwnerId = CompletionOwner;
            batch.CurrentCash = 100;
            batch.Offers[0].OwnerId = CompletionOwner;
            if (expires.HasValue)
                batch.ExpiresAtUtcTicks = batch.Offers[0].ExpiresAtUtcTicks = expires.Value;
            Require(dao.PublishOffers(batch).Status == GeneratedMissionResultStatus.Applied, "team-disposable-offer-published");
        }

        private static bool AcceptTeam(MySqlCharacterQuestDao dao, int offer, TeamAcceptancePlan plan, QuestDungeonKeyItemRow tool = null)
            => dao.TryAcceptTeamOfferQuest(CompletionOwner, OfferType, offer, plan.Quest, plan.Assignments, tool, TeamAcceptedAt);

        private static TeamMissionAcceptanceCommitState TeamReadback(MySqlCharacterQuestDao dao, int offer,
            TeamAcceptancePlan plan, QuestDungeonKeyItemRow tool = null)
            => dao.ReadTeamOfferAcceptance(CompletionOwner, OfferType, offer, plan.Quest, plan.Assignments, tool);

        private static TeamAcceptancePlan TeamPlan(string quest, int[] characters, int firstKey, int slot)
        {
            string members = string.Join(",", characters.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            string keys = string.Join(",", characters.Select((id, index) => (firstKey + index).ToString(CultureInfo.InvariantCulture)));
            string roster = FormattableString.Invariant($"{{\"IsTeam\":true,\"TeamRoster\":{{\"Version\":1,\"TeamId\":77,\"AcceptingCharacterId\":{CompletionOwner},\"CharacterIds\":[{members}],\"KeyInstanceIds\":[{keys}]}}}}");
            var shared = new GeneratedQuestRow
            {
                QuestId = quest, OwnerId = CompletionOwner, DefinitionJson = CompletionDefinition, AcgBuildingGeneratorJson = roster,
                CreatedAtUtcTicks = TeamAcceptedAt, UpdatedAtUtcTicks = TeamAcceptedAt, ExpiresAtUtcTicks = TeamExpiresAt
            };
            TeamMissionAssignment[] grants = characters.Select((id, index) => new TeamMissionAssignment
            {
                CharacterQuest = new CharacterQuestRow
                {
                    CharacterId = id, QuestId = quest, State = 1, Source = 1, RequiredCount = 1,
                    AssignedAtUtcTicks = TeamAcceptedAt, UpdatedAtUtcTicks = TeamAcceptedAt
                },
                Key = TeamGrant(id, firstKey + index, slot)
            }).ToArray();
            return new TeamAcceptancePlan { Quest = shared, Assignments = grants };
        }

        private static QuestDungeonKeyItemRow TeamGrant(int owner, int instance, int slot)
            => new QuestDungeonKeyItemRow
            {
                ContainerType = (int)IdentityType.Inventory, ContainerInstance = owner, ContainerPlacement = slot,
                ItemType = 51053, LowId = 28577, HighId = 28577, Quality = 1, Source = 0,
                InstanceId = instance, CreatedAtUtcTicks = TeamAcceptedAt
            };

        private sealed class TeamAcceptancePlan
        {
            public GeneratedQuestRow Quest { get; set; }
            public TeamMissionAssignment[] Assignments { get; set; }
        }
    }
}
