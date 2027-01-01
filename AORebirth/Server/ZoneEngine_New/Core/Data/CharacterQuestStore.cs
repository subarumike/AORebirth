namespace ZoneEngine_New.Core.Data
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Database.Domain.Quests;

    using ZoneEngine_New.Core.Logging;

    using static SharedCharacterPersistence;

    public interface ICharacterQuestStore
    {
        IList<CharacterQuestRow> Load(int characterId);

        IList<GeneratedQuestRow> LoadGeneratedFor(int characterId);

        GeneratedQuestRow? LoadGenerated(string questId);

        void Save(CharacterQuestRow row);

        void SaveGenerated(GeneratedQuestRow row);

        bool TryBindAssignedDungeon(string id, string expected, string updated) => false;

        bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<CharacterQuestRow> rows, Func<bool> stillEligible)
            => throw new NotSupportedException("The quest store cannot atomically assign team templates.");

        bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<TeamMissionAssignment> assignments, Func<bool> stillEligible)
            => throw new NotSupportedException("The quest store cannot atomically assign team templates with keys.");

        bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, long nowUtcTicks);

        bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks)
            => sourceItem == null
                ? TryAcceptOfferQuest(ownerId, offerType, offerInstance, quest, characterRow, key, nowUtcTicks)
                : throw new NotSupportedException("The quest store does not support atomic mission source-item acceptance.");

        bool TryAcceptTeamOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks)
            => throw new NotSupportedException("The quest store does not implement atomic team acceptance.");

        bool TryAcceptTeamOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks,
            long commitDeadlineTimestamp)
            => throw new NotSupportedException("The quest store does not implement expiring team acceptance.");

        TeamMissionAcceptanceCommitState ReadTeamOfferAcceptance(int ownerId, int offerType, int offerInstance,
            GeneratedQuestRow quest, IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem)
            => TeamMissionAcceptanceCommitState.Inconsistent;

        TeamMissionAcceptanceCommitState ReadTeamOfferAcceptance(int ownerId, int offerType, int offerInstance,
            GeneratedQuestRow quest, IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem,
            int recipientId) => TeamMissionAcceptanceCommitState.Inconsistent;

        IList<RetiredDungeonKey> EndTeamQuest(string questId, int state, long nowUtcTicks, QuestDungeonKeyItemRow? artifact,
            int actingCharacterId = 0, long expectedAssignedAtUtcTicks = 0, GeneratedQuestRow? assigned = null)
            => throw new NotSupportedException("The quest store does not implement atomic team retirement.");

        string? TryAddDuplicateKey(int sourceKeyInstanceId, QuestDungeonKeyItemRow copy, int maxKeys, long nowUtcTicks);

        IDictionary<int, string> LoadKeyQuests(IReadOnlyCollection<int> keyInstanceIds);

        IList<RetiredDungeonKey> EndQuestKeys(string questId);

        IList<RetiredDungeonKey> EndQuestKeys(string questId, QuestDungeonKeyItemRow? artifact)
            => artifact == null ? EndQuestKeys(questId)
                : throw new NotSupportedException("The quest store does not support atomic mission artifact retirement.");

        IList<int> RetireUnlinkedKeys(IReadOnlyCollection<int> keyInstanceIds, int keyLowId);

        int RetireDeadKeysForCharacter(int characterId, int keyLowId, IReadOnlyCollection<int> ownedContainerTypes, int bagContainerType);

        IList<string> LoadExpiredQuestsWithKeys(long nowUtcTicks, int limit);

        int PurgeEndedGeneratedQuests(long cutoffUtcTicks, int limit);

        void CloseCharacterQuests(string questId, int state, long nowUtcTicks);
    }

    /// <summary>characterquests and generatedquests through the shared database library.</summary>
    public sealed class MySqlCharacterQuestStore : ICharacterQuestStore
    {
        readonly MySqlCharacterQuestDao _dao;
        readonly IZoneLogger _logger;

        internal MySqlCharacterQuestStore(IZoneLogger logger, MySqlCharacterQuestDao dao)
        {
            _logger = logger;
            _dao = dao;
        }

        public MySqlCharacterQuestStore(IZoneLogger logger)
        {
            _logger = logger;
            string connectionString = MySqlConnectionSettings.GetRequiredConnectionString();
            _dao = new MySqlCharacterQuestDao(() => new MySqlConnector.MySqlConnection(connectionString));
        }

        public IList<CharacterQuestRow> Load(int characterId) => Run(() => _dao.LoadForCharacter(characterId), _logger);

        public IList<GeneratedQuestRow> LoadGeneratedFor(int characterId) => Run(() => _dao.LoadGeneratedForCharacter(characterId), _logger);

        public GeneratedQuestRow? LoadGenerated(string questId) => Run(() => _dao.LoadGenerated(questId), _logger);

        public void Save(CharacterQuestRow row) => Run(() => _dao.SaveCharacterQuest(row), _logger);

        public void SaveGenerated(GeneratedQuestRow row) => Run(() => _dao.SaveGenerated(row), _logger);

        public bool TryBindAssignedDungeon(string id, string expected, string updated)
            => Run(() => _dao.TryBindAssignedDungeon(id, expected, updated), _logger);

        public bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<CharacterQuestRow> rows, Func<bool> stillEligible)
            => Run(() => _dao.TryAcceptTeamTemplate(quest, hash, rows, stillEligible), _logger);

        public bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<TeamMissionAssignment> assignments, Func<bool> stillEligible)
            => Run(() => _dao.TryAcceptTeamTemplate(quest, hash, assignments, stillEligible), _logger);

        public bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, long nowUtcTicks)
            => Run(() => _dao.TryAcceptOfferQuest(ownerId, offerType, offerInstance, quest, characterRow, key, nowUtcTicks), _logger);

        public bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks)
            => Run(() => _dao.TryAcceptOfferQuest(ownerId, offerType, offerInstance, quest, characterRow, key, sourceItem, nowUtcTicks), _logger);

        public bool TryAcceptTeamOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks)
            => Run(() => _dao.TryAcceptTeamOfferQuest(ownerId, offerType, offerInstance, quest, assignments, sourceItem, nowUtcTicks), _logger);

        public bool TryAcceptTeamOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem, long nowUtcTicks,
            long commitDeadlineTimestamp)
            => Run(() => _dao.TryAcceptTeamOfferQuest(ownerId, offerType, offerInstance, quest, assignments, sourceItem,
                nowUtcTicks, commitDeadlineTimestamp), _logger);

        public TeamMissionAcceptanceCommitState ReadTeamOfferAcceptance(int ownerId, int offerType, int offerInstance,
            GeneratedQuestRow quest, IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem)
            => Run(() => _dao.ReadTeamOfferAcceptance(ownerId, offerType, offerInstance, quest, assignments, sourceItem), _logger);

        public TeamMissionAcceptanceCommitState ReadTeamOfferAcceptance(int ownerId, int offerType, int offerInstance,
            GeneratedQuestRow quest, IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow? sourceItem,
            int recipientId)
            => Run(() => _dao.ReadTeamOfferAcceptance(ownerId, offerType, offerInstance, quest, assignments, sourceItem, recipientId), _logger);

        public IList<RetiredDungeonKey> EndTeamQuest(string questId, int state, long nowUtcTicks, QuestDungeonKeyItemRow? artifact,
            int actingCharacterId = 0, long expectedAssignedAtUtcTicks = 0, GeneratedQuestRow? assigned = null)
            => Run(() => _dao.EndTeamQuest(questId, state, nowUtcTicks, artifact, actingCharacterId, expectedAssignedAtUtcTicks, assigned), _logger);

        public string? TryAddDuplicateKey(int sourceKeyInstanceId, QuestDungeonKeyItemRow copy, int maxKeys, long nowUtcTicks)
            => Run(() => _dao.TryAddDuplicateKey(sourceKeyInstanceId, copy, maxKeys, nowUtcTicks), _logger);

        public IDictionary<int, string> LoadKeyQuests(IReadOnlyCollection<int> keyInstanceIds)
            => Run(() => _dao.LoadKeyQuests(keyInstanceIds), _logger);

        public IList<RetiredDungeonKey> EndQuestKeys(string questId) => Run(() => _dao.EndQuestKeys(questId), _logger);

        public IList<RetiredDungeonKey> EndQuestKeys(string questId, QuestDungeonKeyItemRow? artifact)
            => Run(() => _dao.EndQuestKeys(questId, artifact), _logger);

        public IList<int> RetireUnlinkedKeys(IReadOnlyCollection<int> keyInstanceIds, int keyLowId)
            => Run(() => _dao.RetireUnlinkedKeys(keyInstanceIds, keyLowId), _logger);

        public int RetireDeadKeysForCharacter(int characterId, int keyLowId, IReadOnlyCollection<int> ownedContainerTypes, int bagContainerType)
            => Run(() => _dao.RetireDeadKeysForCharacter(characterId, keyLowId, ownedContainerTypes, bagContainerType), _logger);

        public IList<string> LoadExpiredQuestsWithKeys(long nowUtcTicks, int limit)
            => Run(() => _dao.LoadExpiredQuestsWithKeys(nowUtcTicks, limit), _logger);

        public int PurgeEndedGeneratedQuests(long cutoffUtcTicks, int limit)
            => Run(() => _dao.PurgeEndedGeneratedQuests(cutoffUtcTicks, limit), _logger);

        public void CloseCharacterQuests(string questId, int state, long nowUtcTicks)
            => Run(() => _dao.CloseCharacterQuests(questId, state, nowUtcTicks), _logger);
    }
}
