namespace AORebirth.Tools.MissionDaoValidation
{
    using System;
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
        }
    }
}
