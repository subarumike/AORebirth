namespace AORebirth.Tools.MissionDaoValidation
{
    using System;
    using System.IO;
    using System.Linq;
    using AORebirth.Database.Domain.Characters;
    using AORebirth.Database.Domain.Missions;
    using AORebirth.Database.Domain.Quests;
    using AORebirth.Interfaces.Persistence.Characters;
    using AORebirth.Interfaces.Persistence.Missions;
    using MySqlConnector;
    using SmokeLounge.AOtomation.Messaging.GameData;

    internal static partial class Program
    {
        private static void ValidateCompositeProgression(MySqlMissionDao dao, MySqlCharacterQuestDao quests, string connectionString)
        {
            const string quest = "completion.composite-sk";
            SeedCompletionQuest(quests, quest);
            var persistence = new MySqlCharacterPersistenceDao(() => new MySqlConnection(connectionString));
            persistence.SaveStats(CompletionOwner, new[] {
                new CharacterStatData { StatId = (int)CharacterStat.Level, StatValue = 200 },
                new CharacterStatData { StatId = (int)CharacterStat.SK, StatValue = 79999 }
            });
            persistence.SaveResearch(CompletionOwner, new[] { new PersistedResearchData { ResearchId = 91001, RemainingXp = 200000 } });
            persistence.SaveTrainedPerks(CompletionOwner, new[] { 91000 });
            Require(dao.Execute(CompletionOwner, tx => ((ICharacterQuestCompletionTransaction)tx).TryEarnCharacterQuest(EarnRequest(quest))).Status
                == CharacterQuestCompletionStatus.Earned, "composite-quest-earned");
            var request = CompleteRequest(quest);
            request.StatMutations = new[] { CompletionStat(CharacterStat.Level, 201), CompletionStat(CharacterStat.SK, 80000) };
            request.ExpectedStatValues = new[] {
                new MissionStatValueData { StatIdentityType = 50000, StatId = (int)CharacterStat.Level, Value = 200 },
                new MissionStatValueData { StatIdentityType = 50000, StatId = (int)CharacterStat.SK, Value = 79999 }
            };
            var progression = new WorldKillXpMutation {
                Research = new[] { new PersistedResearchData { ResearchId = 91002, RemainingXp = 10000 } },
                TrainedPerks = new[] { 91000, 91001 }
            };
            Expect<InvalidOperationException>(() => dao.Execute<int>(CompletionOwner, tx => {
                Require(((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(request).Status
                    == CharacterQuestCompletionStatus.Applied, "composite-rollback-planned");
                ((ICharacterProgressionTransaction)tx).SaveCharacterProgression(progression);
                throw new InvalidOperationException("injected composite reward rollback");
            }), "composite-injected-rollback");
            Require(ReadCompletionStat(connectionString, CharacterStat.SK) == 79999
                && ReadCompletionStat(connectionString, CharacterStat.Level) == 200
                && persistence.LoadResearch(CompletionOwner).Single().RemainingXp == 200000
                && persistence.LoadTrainedPerks(CompletionOwner).SequenceEqual(new[] { 91000 }), "composite-all-effects-rolled-back");
            var committed = dao.Execute(CompletionOwner, tx => {
                var result = ((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(request);
                if (result.Status == CharacterQuestCompletionStatus.Applied)
                    ((ICharacterProgressionTransaction)tx).SaveCharacterProgression(progression);
                return result;
            });
            Require(committed.Status == CharacterQuestCompletionStatus.Applied
                && ReadCompletionStat(connectionString, CharacterStat.SK) == 80000
                && ReadCompletionStat(connectionString, CharacterStat.Level) == 201
                && persistence.LoadResearch(CompletionOwner).Single().RemainingXp == 10000
                && persistence.LoadTrainedPerks(CompletionOwner).SequenceEqual(new[] { 91000, 91001 }), "composite-all-effects-committed");
            Require(dao.Execute(CompletionOwner, tx => ((ICharacterQuestCompletionTransaction)tx).TryCompleteCharacterQuest(request)).Status
                == CharacterQuestCompletionStatus.AlreadyApplied, "composite-replay-idempotent");
            Require(ReadCompletionStat(connectionString, CharacterStat.SK) == 80000, "composite-no-duplicate-sk");
            Console.WriteLine("COMPOSITE_PROGRESSION_MYSQL=PASS SK_RESEARCH_PERKS_ATOMIC=YES ROLLBACK=YES REPLAY=IDEMPOTENT");
            ValidateDirectArmorProgression(persistence, connectionString);
        }

        private static void ValidateDirectArmorProgression(MySqlCharacterPersistenceDao persistence, string connectionString)
        {
            const int owner = 105;
            const int first = 941001, second = 941002;
            // Like FactionPersistenceSmoke, take only the queue DDL, without the unrelated corpse index.
            string migration = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
                "AORebirth/Libraries/Source/AORebirth.Database/Migrations/20261208_world_spawn_kill_xp.sql"));
            using (var connection = Open(connectionString))
            {
                using (var command = new MySqlCommand(migration.Split("DROP PROCEDURE", 2, StringSplitOptions.None)[0], connection))
                {
                    command.ExecuteNonQuery();
                }
                using (var command = new MySqlCommand("INSERT INTO characters "
                    + "(Id,Username,Name,FirstName,LastName,Playfield,X,Y,Z,HeadingX,HeadingY,HeadingZ,HeadingW) "
                    + "VALUES (@Id,'armor_test','ArmorTest','','',1,0,0,0,0,0,0,1)", connection))
                {
                    command.Parameters.AddWithValue("@Id", owner);
                    command.ExecuteNonQuery();
                }
            }

            foreach (int id in new[] { first, second })
            {
                persistence.InsertItem(new PersistedItemData {
                    InstanceId = id, ContainerInstance = owner, ContainerType = (int)IdentityType.ArmorPage,
                    ContainerPlacement = id == first ? 17 : 18, LowId = 811, HighId = 812, StackCount = 1,
                    Quality = id == first ? 10 : 9
                });
            }
            persistence.SaveStats(owner, Stats(10, 9950, 91001));
            persistence.SaveResearch(owner, new[] { new PersistedResearchData { ResearchId = 91001, RemainingXp = 80 } });
            persistence.SaveTrainedPerks(owner, new[] { 91000 });
            var projected = new WorldKillXpMutation {
                Stats = Stats(11, 10050, 91002), LastLevelGain = 100,
                TrainedPerks = new[] { 91000, 91001 }, Research = Array.Empty<PersistedResearchData>(),
                Qualities = new[] {
                    new ItemQualityData { InstanceId = first, ExpectedQuality = 10, FinalQuality = 11 },
                    new ItemQualityData { InstanceId = second, ExpectedQuality = 10, FinalQuality = 11 }
                }
            };
            var operation = Guid.Parse("52be01fb-6182-404c-89a5-2677401d0a91");
            Expect<InvalidOperationException>(() => persistence.EnqueueArmorProgression(operation, owner, projected, () => false),
                "armor-lease-lost-during-enqueue");
            Require(persistence.LoadPendingWorldKillXp(owner).Count == 0, "armor-unowned-enqueue-rolled-back");
            var submitted = persistence.EnqueueArmorProgression(operation, owner, projected, () => true);
            Expect<InvalidOperationException>(() => persistence.EnqueueArmorProgression(
                Guid.Parse("781911fd-1ebf-4342-a0c9-b34b72960092"), owner, projected, () => true),
                "armor-second-projection-cannot-overtake-head");
            var pending = persistence.LoadPendingWorldKillXp(owner).Single();
            Require(pending.QueueId == submitted.QueueId && pending.OperationId == operation
                && pending.Grants.Length == 0 && pending.Progression.LastLevelGain == 100
                && pending.Progression.Qualities.Select(change => change.InstanceId).SequenceEqual(new[] { first, second }),
                "armor-empty-grants-projection-roundtrip");

            // Always consume the deserialized projection, as a new owner would after restart.
            bool conflict = false;
            try
            {
                persistence.TryApplyWorldKillXp(pending, pending.Progression, () => true);
            }
            catch (InvalidOperationException error) when (error.Message.Contains("LEVELING_ARMOR_WRITE_CONFLICT")
                && error.Message.Contains("item=" + second) && error.Message.Contains("actualQl=9"))
            {
                conflict = true;
            }
            Require(conflict, "armor-second-quality-conflict");
            Verify(false, 9, "armor-conflict-rolled-back");

            // Align just the deliberately stale fixture item, keeping the original award untouched.
            persistence.SaveProgression(owner, new WorldKillXpMutation {
                Qualities = new[] { new ItemQualityData { InstanceId = second, ExpectedQuality = 9, FinalQuality = 10 } }
            });
            int leaseChecks = 0;
            Expect<InvalidOperationException>(() => persistence.TryApplyWorldKillXp(pending, pending.Progression,
                () => ++leaseChecks == 1), "armor-lease-lost-before-commit");
            Require(leaseChecks == 2, "armor-lease-rechecked-after-writes");
            Verify(false, 10, "armor-lease-loss-rolled-back");

            Require(persistence.TryApplyWorldKillXp(pending, pending.Progression, () => true), "armor-retry-applied");
            Verify(true, 11, "armor-retry-committed");
            Require(!persistence.TryApplyWorldKillXp(pending, pending.Progression, () => true), "armor-duplicate-refused");
            Verify(true, 11, "armor-duplicate-unchanged");
            Console.WriteLine("DIRECT_ARMOR_PROGRESSION_MYSQL=PASS EMPTY_GRANTS=YES STALE_QL=ROLLED_BACK LEASE_LOSS=ROLLED_BACK REPLAY=IDEMPOTENT");

            CharacterStatData[] Stats(int level, int xp, int goal) => new[] {
                new CharacterStatData { StatId = (int)CharacterStat.Level, StatValue = level },
                new CharacterStatData { StatId = (int)CharacterStat.XP, StatValue = xp },
                new CharacterStatData { StatId = (int)CharacterStat.PersonalResearchGoal, StatValue = goal }
            };

            void Verify(bool applied, int secondQuality, string label)
            {
                var items = persistence.LoadCarriedItems(owner).ToDictionary(item => item.InstanceId);
                var stats = persistence.LoadStats(owner).ToDictionary(row => row.StatId, row => row.StatValue);
                var research = persistence.LoadResearch(owner);
                var queue = persistence.LoadPendingWorldKillXp(owner);
                var expected = applied ? projected.Stats : Stats(10, 9950, 91001);
                Require(items[first].Quality == (applied ? 11 : 10) && items[second].Quality == secondQuality
                    && expected.All(row => stats[row.StatId] == row.StatValue)
                    && (applied ? research.Count == 0 : research.Single().ResearchId == 91001 && research.Single().RemainingXp == 80)
                    && persistence.LoadTrainedPerks(owner).SequenceEqual(applied ? new[] { 91000, 91001 } : new[] { 91000 })
                    && (applied ? queue.Count == 0 : queue.Single().QueueId == pending.QueueId && queue.Single().OperationId == operation),
                    label);
            }
        }
    }
}
