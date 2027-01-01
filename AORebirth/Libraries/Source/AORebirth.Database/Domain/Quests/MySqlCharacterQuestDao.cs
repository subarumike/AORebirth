#nullable disable

namespace AORebirth.Database.Domain.Quests
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Json;
    using System.Text;
    using AORebirth.Database.Domain.Missions;
    using AORebirth.Interfaces.Persistence.Missions;

    /// <summary>One row of <c>characterquests</c>: a player's state on one quest.</summary>
    public sealed class CharacterQuestRow
    {
        public int CharacterId { get; set; }

        /// <summary>Quests.json hash for template quests; the <c>generatedquests</c> id for generated quests.</summary>
        public string QuestId { get; set; }

        /// <summary>0 template (Quests.json), 1 generated.</summary>
        public int Source { get; set; }

        /// <summary>1 active, 2 completed, 3 failed, 4 expired.</summary>
        public int State { get; set; }

        public int Progress { get; set; }

        public int RequiredCount { get; set; }

        public long AssignedAtUtcTicks { get; set; }

        public long UpdatedAtUtcTicks { get; set; }
    }

    /// <summary>One row of <c>generatedquests</c>: a generated quest, shared by everyone assigned to it.</summary>
    public sealed class GeneratedQuestRow
    {
        public string QuestId { get; set; }

        /// <summary>0 character, 1 team.</summary>
        public int OwnerType { get; set; }

        public int OwnerId { get; set; }

        /// <summary>The quest in Quests.json format.</summary>
        public string DefinitionJson { get; set; }

        /// <summary>Optional ACG building generator data for the quest's generated building.</summary>
        public string AcgBuildingGeneratorJson { get; set; }

        public long CreatedAtUtcTicks { get; set; }

        /// <summary>Absolute UTC expiry.</summary>
        public long ExpiresAtUtcTicks { get; set; }

        public long UpdatedAtUtcTicks { get; set; }
    }

    /// <summary>An accepted mission item row; keys additionally receive a <c>questdungeonkeys</c> link.</summary>
    public sealed class QuestDungeonKeyItemRow
    {
        public int InstanceId { get; set; }

        public int ContainerType { get; set; }

        public int ContainerInstance { get; set; }

        public int ContainerPlacement { get; set; }

        public int ItemType { get; set; }

        public int LowId { get; set; }

        public int HighId { get; set; }

        public int Quality { get; set; }

        public int Source { get; set; }

        public long CreatedAtUtcTicks { get; set; }
    }

    /// <summary>A key retired when its quest ended, with where it was stored (and its bag's location).</summary>
    public sealed class RetiredDungeonKey
    {
        public int KeyInstanceId { get; set; }

        public int ContainerType { get; set; }

        public int ContainerInstance { get; set; }

        /// <summary>When the key was in a bag: the bag's own container, else 0.</summary>
        public int ParentContainerType { get; set; }

        public int ParentContainerInstance { get; set; }
    }

    public sealed class TeamMissionAssignment
    {
        public CharacterQuestRow CharacterQuest { get; set; }
        public QuestDungeonKeyItemRow Key { get; set; }
    }

    public enum TeamMissionAcceptanceCommitState { NotCommitted, Committed, Inconsistent }

    [DataContract]
    internal sealed class FrozenTeamMissionRoster
    {
        [DataMember(IsRequired = true)] public int Version { get; set; }
        [DataMember(IsRequired = true)] public int TeamId { get; set; }
        [DataMember(IsRequired = true)] public int AcceptingCharacterId { get; set; }
        [DataMember(IsRequired = true)] public int[] CharacterIds { get; set; }
        [DataMember(IsRequired = true)] public int[] KeyInstanceIds { get; set; }

        public bool MatchesAcceptor(int ownerId)
            => Version == 1 && TeamId > 0 && AcceptingCharacterId == ownerId
                && CharacterIds != null && KeyInstanceIds != null && CharacterIds.Length >= 2
                && CharacterIds.Length == KeyInstanceIds.Length && CharacterIds.Contains(ownerId)
                && CharacterIds.All(id => id > 0) && CharacterIds.Distinct().Count() == CharacterIds.Length
                && KeyInstanceIds.All(id => id > 0) && KeyInstanceIds.Distinct().Count() == KeyInstanceIds.Length;
    }

    [DataContract]
    internal sealed class FrozenTeamMissionParameters
    {
        [DataMember] public FrozenTeamMissionRoster TeamRoster { get; set; }
    }

    /// <summary>
    /// Storage for <c>characterquests</c>, <c>generatedquests</c> and <c>questdungeonkeys</c>. The only mission
    /// table it touches is <c>generatedmissionoffers</c>, to claim an offer when it becomes a quest. Each call
    /// opens its own connection; multi-row changes run in one transaction.
    /// </summary>
    public sealed class MySqlCharacterQuestDao
    {
        const string CharacterColumns =
            "CharacterId,QuestId,Source,State,Progress,RequiredCount,AssignedAtUtcTicks,UpdatedAtUtcTicks";

        const string GeneratedColumns =
            "QuestId,OwnerType,OwnerId,DefinitionJson,AcgBuildingGeneratorJson,CreatedAtUtcTicks,ExpiresAtUtcTicks,UpdatedAtUtcTicks";

        readonly Func<IDbConnection> connectionFactory;

        public MySqlCharacterQuestDao(Func<IDbConnection> connectionFactory)
        {
            this.connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
        }

        public IList<CharacterQuestRow> LoadForCharacter(int characterId)
        {
            if (characterId <= 0)
                throw new ArgumentOutOfRangeException(nameof(characterId));

            return Query(
                "SELECT " + CharacterColumns + " FROM characterquests WHERE CharacterId=@Id ORDER BY AssignedAtUtcTicks",
                ReadCharacter,
                "@Id",
                characterId);
        }

        /// <summary>The generated quests a character holds a row for.</summary>
        public IList<GeneratedQuestRow> LoadGeneratedForCharacter(int characterId)
        {
            if (characterId <= 0)
                throw new ArgumentOutOfRangeException(nameof(characterId));

            return Query(
                "SELECT g.QuestId,g.OwnerType,g.OwnerId,g.DefinitionJson,g.AcgBuildingGeneratorJson,"
                + "g.CreatedAtUtcTicks,g.ExpiresAtUtcTicks,g.UpdatedAtUtcTicks "
                + "FROM generatedquests g JOIN characterquests c ON c.QuestId=g.QuestId "
                + "WHERE c.CharacterId=@Id AND c.Source=1",
                ReadGenerated,
                "@Id",
                characterId);
        }

        /// <summary>One generated quest by id, or null.</summary>
        public GeneratedQuestRow LoadGenerated(string questId)
        {
            if (string.IsNullOrEmpty(questId))
                throw new ArgumentException("Quest id is required.", nameof(questId));

            IList<GeneratedQuestRow> rows = Query(
                "SELECT " + GeneratedColumns + " FROM generatedquests WHERE QuestId=@Id",
                ReadGenerated,
                "@Id",
                questId);
            return rows.Count == 0 ? null : rows[0];
        }

        /// <summary>Inserts the row or replaces the stored one for the same character and quest.</summary>
        public void SaveCharacterQuest(CharacterQuestRow row)
        {
            if (row == null)
                throw new ArgumentNullException(nameof(row));
            if (row.CharacterId <= 0 || string.IsNullOrEmpty(row.QuestId))
                throw new ArgumentException("Character and quest id are required.", nameof(row));

            Transaction((c, t) =>
            {
                using (IDbCommand owner = Prepare(c, t, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE", new object[] { "@Id", row.CharacterId }))
                    if (owner.ExecuteScalar() == null)
                        throw new InvalidOperationException("Quest owner does not exist.");
                using (IDbCommand current = Prepare(c, t, "SELECT " + CharacterColumns
                    + " FROM characterquests WHERE CharacterId=@Id AND QuestId=@Quest FOR UPDATE",
                    new object[] { "@Id", row.CharacterId, "@Quest", row.QuestId }))
                using (IDataReader reader = current.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        CharacterQuestRow before = ReadCharacter(reader);
                        if (before.State == 1 && before.RequiredCount > 0 && before.Progress >= before.RequiredCount
                            && (row.State != 1 || row.Progress < before.RequiredCount || row.RequiredCount != before.RequiredCount
                                || row.AssignedAtUtcTicks != before.AssignedAtUtcTicks || row.Source != before.Source))
                            throw new InvalidOperationException("An earned pending quest must be paid atomically before its state or assigned run can change.");
                    }
                }
                return Execute(c, t,
                "INSERT INTO characterquests (" + CharacterColumns + ") VALUES "
                + "(@CharacterId,@QuestId,@Source,@State,@Progress,@RequiredCount,@Assigned,@Updated) "
                + "ON DUPLICATE KEY UPDATE Source=VALUES(Source),State=VALUES(State),Progress=VALUES(Progress),"
                + "RequiredCount=VALUES(RequiredCount),AssignedAtUtcTicks=VALUES(AssignedAtUtcTicks),"
                + "UpdatedAtUtcTicks=VALUES(UpdatedAtUtcTicks)",
                "@CharacterId", row.CharacterId,
                "@QuestId", row.QuestId,
                "@Source", row.Source,
                "@State", row.State,
                "@Progress", row.Progress,
                "@RequiredCount", row.RequiredCount,
                "@Assigned", row.AssignedAtUtcTicks,
                "@Updated", row.UpdatedAtUtcTicks);
            });
        }

        // Upgrade an existing accepted NPC selection exactly once. Concurrent
        // restores reload the winner, never replace its allocated playfield.
        public bool TryBindAssignedDungeon(string id, string expected, string updated)
            => Transaction((c, t) => Execute(c, t,
                "UPDATE generatedquests SET DefinitionJson=@New WHERE QuestId=@Quest AND OwnerType=1 "
                + "AND AcgBuildingGeneratorJson IS NULL AND BINARY DefinitionJson=BINARY @Old "
                + "AND EXISTS (SELECT 1 FROM characterquests WHERE QuestId=@Quest AND State=1)",
                "@New", updated, "@Quest", id, "@Old", expected) == 1, reportUnknownCommit: true);

        /// <summary>Inserts the generated quest or replaces the stored one with the same id.</summary>
        public void SaveGenerated(GeneratedQuestRow row)
        {
            if (row == null)
                throw new ArgumentNullException(nameof(row));
            if (string.IsNullOrEmpty(row.QuestId) || string.IsNullOrEmpty(row.DefinitionJson))
                throw new ArgumentException("Quest id and definition are required.", nameof(row));

            Execute(
                "INSERT INTO generatedquests (" + GeneratedColumns + ") VALUES "
                + "(@QuestId,@OwnerType,@OwnerId,@Definition,@Acg,@Created,@Expires,@Updated) "
                + "ON DUPLICATE KEY UPDATE OwnerType=VALUES(OwnerType),OwnerId=VALUES(OwnerId),"
                + "DefinitionJson=VALUES(DefinitionJson),AcgBuildingGeneratorJson=VALUES(AcgBuildingGeneratorJson),"
                + "ExpiresAtUtcTicks=VALUES(ExpiresAtUtcTicks),UpdatedAtUtcTicks=VALUES(UpdatedAtUtcTicks)",
                "@QuestId", row.QuestId,
                "@OwnerType", row.OwnerType,
                "@OwnerId", row.OwnerId,
                "@Definition", row.DefinitionJson,
                "@Acg", (object)row.AcgBuildingGeneratorJson ?? DBNull.Value,
                "@Created", row.CreatedAtUtcTicks,
                "@Expires", row.ExpiresAtUtcTicks,
                "@Updated", row.UpdatedAtUtcTicks);
        }

        /// <summary>
        /// Accepts a rolled mission offer as a generated quest with a dungeon, in one transaction: claims the offer
        /// (only while it is still offered to <paramref name="ownerId"/> and unexpired), stores the quest and the
        /// owner's quest row, and gives the mission key with its dungeon link. False when the offer was already
        /// taken, replaced or expired; nothing is written then.
        /// </summary>
        public bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, long nowUtcTicks)
            => TryAcceptOfferQuest(ownerId, offerType, offerInstance, quest, characterRow, key, null, nowUtcTicks);

        /// <summary>The supplied mission tool, when present, is granted in the same transaction as acceptance and the key.</summary>
        public bool TryAcceptOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            CharacterQuestRow characterRow, QuestDungeonKeyItemRow key, QuestDungeonKeyItemRow sourceItem, long nowUtcTicks)
        {
            if (quest == null) throw new ArgumentNullException(nameof(quest));
            if (characterRow == null) throw new ArgumentNullException(nameof(characterRow));
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (sourceItem != null)
            {
                ValidateAcceptedQuestItem(key, ownerId);
                ValidateAcceptedQuestItem(sourceItem, ownerId);
                if (key.InstanceId == sourceItem.InstanceId || key.ContainerPlacement == sourceItem.ContainerPlacement)
                    throw new ArgumentException("The mission key and source item must have distinct identities and inventory slots.");
            }

            return Transaction((c, t) =>
            {
                if (!TryClaimOffer(c, t, ownerId, offerType, offerInstance, nowUtcTicks))
                    return false;

                InsertGenerated(c, t, quest);
                InsertCharacterQuest(c, t, characterRow);
                InsertKey(c, t, key, quest.QuestId);
                if (sourceItem != null)
                    InsertQuestItem(c, t, sourceItem);
                return true;
            }, reportUnknownCommit: true);
        }

        /// <summary>Claims an exact offer and grants one linked key and journal assignment per frozen roster member.</summary>
        public bool TryAcceptTeamOfferQuest(int ownerId, int offerType, int offerInstance, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow sourceItem, long nowUtcTicks,
            long? commitDeadlineTimestamp = null)
        {
            TeamMissionAssignment[] ordered = ValidateTeamAcceptance(ownerId, quest, assignments, sourceItem);
            if (nowUtcTicks < quest.CreatedAtUtcTicks || nowUtcTicks >= quest.ExpiresAtUtcTicks)
                return false;

            try
            {
                return Transaction((c, t) =>
                {
                    if (!TryLockCharacters(c, t, ordered))
                        return false;
                    // Recovery and login serialize against the same character row locks.
                    if (commitDeadlineTimestamp.HasValue)
                    {
                        nowUtcTicks = DateTime.UtcNow.Ticks;
                        if (Expired() || nowUtcTicks >= quest.ExpiresAtUtcTicks)
                            return false;
                    }
                    if (!TryClaimOffer(c, t, ownerId, offerType, offerInstance, nowUtcTicks))
                        return false;

                    // The offer update and item writes can also wait for MySQL locks. Expiry
                    // after a write must unwind the transaction so the offer stays available.
                    if (Expired())
                        throw new TeamAcceptanceExpiredException();
                    InsertGenerated(c, t, quest);
                    foreach (TeamMissionAssignment assignment in ordered)
                    {
                        InsertCharacterQuest(c, t, assignment.CharacterQuest);
                        InsertKey(c, t, assignment.Key, quest.QuestId);
                    }
                    if (sourceItem != null)
                        InsertQuestItem(c, t, sourceItem);
                    if (Expired())
                        throw new TeamAcceptanceExpiredException();
                    return true;
                }, reportUnknownCommit: true);
            }
            catch (TeamAcceptanceExpiredException)
            {
                return false;
            }

            bool Expired() => commitDeadlineTimestamp.HasValue
                && Stopwatch.GetTimestamp() >= commitDeadlineTimestamp.Value;
        }

        sealed class TeamAcceptanceExpiredException : Exception { }

        /// <summary>Resolves one ambiguous commit against its planned quest, assignments and exact item grants.</summary>
        public TeamMissionAcceptanceCommitState ReadTeamOfferAcceptance(int ownerId, int offerType, int offerInstance,
            GeneratedQuestRow expected, IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow sourceItem,
            int recipientId = 0)
        {
            TeamMissionAssignment[] ordered = ValidateTeamAcceptance(ownerId, expected, assignments, sourceItem);
            // A participant with an unpublished reservation can only reconcile its own grant.
            // Other participants may have already received their grants and moved or used them.
            if (recipientId != 0)
            {
                ordered = ordered.Where(assignment => assignment.CharacterQuest.CharacterId == recipientId).ToArray();
                if (ordered.Length != 1)
                    throw new ArgumentException("The recovery recipient must belong to the frozen roster.", nameof(recipientId));
                if (recipientId != ownerId)
                    sourceItem = null;
            }
            return Transaction((c, t) =>
            {
                if (!TryLockCharacters(c, t, ordered))
                    return TeamMissionAcceptanceCommitState.Inconsistent;

                GeneratedQuestRow stored;
                using (IDbCommand command = Prepare(c, t, "SELECT " + GeneratedColumns
                    + " FROM generatedquests WHERE QuestId=@Quest FOR UPDATE", new object[] { "@Quest", expected.QuestId }))
                using (IDataReader reader = command.ExecuteReader())
                    stored = reader.Read() ? ReadGenerated(reader) : null;

                using (IDbCommand command = Prepare(c, t, "SELECT State FROM generatedmissionoffers "
                    + "WHERE OwnerId=@Owner AND OfferType=@Type AND OfferInstance=@Instance FOR UPDATE",
                    new object[] { "@Owner", ownerId, "@Type", offerType, "@Instance", offerInstance }))
                {
                    object state = command.ExecuteScalar();
                    if (stored != null && (state == null || Convert.ToInt32(state, CultureInfo.InvariantCulture) != (int)GeneratedMissionState.Active))
                        return TeamMissionAcceptanceCommitState.Inconsistent;
                }

                var actual = new List<CharacterQuestRow>();
                using (IDbCommand command = Prepare(c, t, "SELECT " + CharacterColumns
                    + " FROM characterquests WHERE QuestId=@Quest" + (recipientId == 0 ? "" : " AND CharacterId=@Recipient")
                    + " ORDER BY CharacterId FOR UPDATE", recipientId == 0 ? new object[] { "@Quest", expected.QuestId }
                        : new object[] { "@Quest", expected.QuestId, "@Recipient", recipientId }))
                using (IDataReader reader = command.ExecuteReader())
                    while (reader.Read())
                        actual.Add(ReadCharacter(reader));

                if (stored == null)
                {
                    if (actual.Count != 0 || ordered.Any(assignment => TeamGrantExists(c, t, assignment.Key.InstanceId))
                        || (sourceItem != null && TeamGrantExists(c, t, sourceItem.InstanceId)))
                        return TeamMissionAcceptanceCommitState.Inconsistent;
                    return TeamMissionAcceptanceCommitState.NotCommitted;
                }

                if (stored.OwnerType != expected.OwnerType || stored.OwnerId != expected.OwnerId
                    || stored.CreatedAtUtcTicks != expected.CreatedAtUtcTicks || stored.ExpiresAtUtcTicks != expected.ExpiresAtUtcTicks
                    || !string.Equals(stored.DefinitionJson, expected.DefinitionJson, StringComparison.Ordinal)
                    || !string.Equals(stored.AcgBuildingGeneratorJson, expected.AcgBuildingGeneratorJson, StringComparison.Ordinal)
                    || actual.Count != ordered.Length)
                    return TeamMissionAcceptanceCommitState.Inconsistent;

                for (int i = 0; i < ordered.Length; i++)
                {
                    CharacterQuestRow row = actual[i];
                    CharacterQuestRow assignment = ordered[i].CharacterQuest;
                    if (row.CharacterId != assignment.CharacterId || row.Source != assignment.Source
                        || row.State != assignment.State || row.Progress != assignment.Progress
                        || row.RequiredCount != assignment.RequiredCount || row.AssignedAtUtcTicks != assignment.AssignedAtUtcTicks
                        || !TeamGrantMatches(c, t, ordered[i].Key, expected.QuestId))
                        return TeamMissionAcceptanceCommitState.Inconsistent;
                }
                return sourceItem == null || TeamGrantMatches(c, t, sourceItem, null)
                    ? TeamMissionAcceptanceCommitState.Committed : TeamMissionAcceptanceCommitState.Inconsistent;
            });
        }

        static TeamMissionAssignment[] ValidateTeamAcceptance(int ownerId, GeneratedQuestRow quest,
            IReadOnlyList<TeamMissionAssignment> assignments, QuestDungeonKeyItemRow sourceItem)
        {
            if (quest == null) throw new ArgumentNullException(nameof(quest));
            if (assignments == null) throw new ArgumentNullException(nameof(assignments));
            if (ownerId <= 0 || quest.OwnerType != 0 || quest.OwnerId != ownerId || string.IsNullOrEmpty(quest.QuestId)
                || quest.QuestId.Length > 32 || string.IsNullOrEmpty(quest.DefinitionJson) || quest.CreatedAtUtcTicks <= 0
                || quest.ExpiresAtUtcTicks <= quest.CreatedAtUtcTicks || quest.UpdatedAtUtcTicks != quest.CreatedAtUtcTicks)
                throw new ArgumentException("Team acceptance requires one exact accepting character's generated quest.", nameof(quest));

            FrozenTeamMissionRoster roster = ReadTeamRoster(quest.AcgBuildingGeneratorJson);
            if (roster == null || !roster.MatchesAcceptor(ownerId) || assignments.Count != roster.CharacterIds.Length
                || assignments.Any(assignment => assignment?.CharacterQuest == null || assignment.Key == null))
                throw new ArgumentException("Team assignments must match the complete versioned roster.", nameof(assignments));

            var keyByOwner = new Dictionary<int, int>();
            for (int i = 0; i < roster.CharacterIds.Length; i++)
                keyByOwner.Add(roster.CharacterIds[i], roster.KeyInstanceIds[i]);

            var characters = new HashSet<int>();
            foreach (TeamMissionAssignment assignment in assignments)
            {
                CharacterQuestRow row = assignment.CharacterQuest;
                ValidateAcceptedQuestItem(assignment.Key, row.CharacterId);
                if (!characters.Add(row.CharacterId) || !keyByOwner.TryGetValue(row.CharacterId, out int keyId)
                    || keyId != assignment.Key.InstanceId || assignment.Key.CreatedAtUtcTicks != quest.CreatedAtUtcTicks
                    || row.QuestId != quest.QuestId || row.Source != 1 || row.State != 1 || row.Progress != 0
                    || row.RequiredCount <= 0 || row.RequiredCount != assignments[0].CharacterQuest.RequiredCount
                    || row.AssignedAtUtcTicks != quest.CreatedAtUtcTicks || row.UpdatedAtUtcTicks != quest.CreatedAtUtcTicks)
                    throw new ArgumentException("A team assignment or its key conflicts with the frozen quest.", nameof(assignments));
            }
            if (sourceItem != null)
            {
                ValidateAcceptedQuestItem(sourceItem, ownerId);
                QuestDungeonKeyItemRow ownerKey = assignments.Single(assignment => assignment.CharacterQuest.CharacterId == ownerId).Key;
                if (roster.KeyInstanceIds.Contains(sourceItem.InstanceId) || ownerKey.ContainerPlacement == sourceItem.ContainerPlacement
                    || sourceItem.CreatedAtUtcTicks != quest.CreatedAtUtcTicks)
                    throw new ArgumentException("A team objective tool must occupy its own accepting-character slot.", nameof(sourceItem));
            }
            return assignments.OrderBy(assignment => assignment.CharacterQuest.CharacterId).ToArray();
        }

        internal static FrozenTeamMissionRoster ReadTeamRoster(string parameters)
        {
            if (string.IsNullOrEmpty(parameters))
                return null;
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(FrozenTeamMissionParameters));
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(parameters)))
                    return (serializer.ReadObject(stream) as FrozenTeamMissionParameters)?.TeamRoster;
            }
            catch (SerializationException)
            {
                return null;
            }
        }

        static bool TryLockCharacters(IDbConnection c, IDbTransaction t, IEnumerable<TeamMissionAssignment> ordered)
        {
            foreach (TeamMissionAssignment assignment in ordered)
            {
                using (IDbCommand owner = Prepare(c, t, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE",
                    new object[] { "@Id", assignment.CharacterQuest.CharacterId }))
                    if (owner.ExecuteScalar() == null)
                        return false;
            }
            return true;
        }

        static bool TryClaimOffer(IDbConnection c, IDbTransaction t, int ownerId, int offerType, int offerInstance, long nowUtcTicks)
            => Execute(c, t, "UPDATE generatedmissionoffers SET State=2,Version=Version+1 "
                + "WHERE OwnerId=@Owner AND OfferType=@Type AND OfferInstance=@Instance AND State=1 AND ExpiresAtUtcTicks>@Now",
                "@Owner", ownerId, "@Type", offerType, "@Instance", offerInstance, "@Now", nowUtcTicks) == 1;

        static bool TeamGrantExists(IDbConnection c, IDbTransaction t, int instanceId)
        {
            using (IDbCommand command = Prepare(c, t, "SELECT InstanceId FROM item_instances WHERE InstanceId=@Id FOR UPDATE",
                new object[] { "@Id", instanceId }))
                if (command.ExecuteScalar() != null)
                    return true;
            using (IDbCommand command = Prepare(c, t, "SELECT KeyInstanceId FROM questdungeonkeys WHERE KeyInstanceId=@Id FOR UPDATE",
                new object[] { "@Id", instanceId }))
                return command.ExecuteScalar() != null;
        }

        static bool TeamGrantMatches(IDbConnection c, IDbTransaction t, QuestDungeonKeyItemRow item, string questId)
        {
            using (IDbCommand command = Prepare(c, t, "SELECT i.ContainerType,i.ContainerInstance,i.ContainerPlacement,i.ItemType,"
                + "i.LowId,i.HighId,i.Quality,i.StackCount,i.Source,k.QuestId,k.CreatedAtUtcTicks FROM item_instances i "
                + "LEFT JOIN questdungeonkeys k ON k.KeyInstanceId=i.InstanceId WHERE i.InstanceId=@Id FOR UPDATE",
                new object[] { "@Id", item.InstanceId }))
            using (IDataReader reader = command.ExecuteReader())
            {
                int linkQuest = reader.GetOrdinal(nameof(GeneratedQuestRow.QuestId));
                return reader.Read() && reader.GetInt32(reader.GetOrdinal(nameof(item.ContainerType))) == item.ContainerType
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.ContainerInstance))) == item.ContainerInstance
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.ContainerPlacement))) == item.ContainerPlacement
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.ItemType))) == item.ItemType
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.LowId))) == item.LowId
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.HighId))) == item.HighId
                    && reader.GetInt32(reader.GetOrdinal(nameof(item.Quality))) == item.Quality
                    && reader.GetInt32(reader.GetOrdinal(nameof(MissionItemInstanceData.StackCount))) == 1
                    && reader.GetByte(reader.GetOrdinal(nameof(item.Source))) == item.Source
                    && (questId == null ? reader.IsDBNull(linkQuest) : !reader.IsDBNull(linkQuest)
                        && reader.GetString(linkQuest) == questId
                        && reader.GetInt64(reader.GetOrdinal(nameof(item.CreatedAtUtcTicks))) == item.CreatedAtUtcTicks);
            }
        }

        /// <summary>
        /// Adds a copy of <paramref name="sourceKeyInstanceId"/> for the same quest: only while that key is still
        /// linked, its quest is unexpired and the quest has fewer than <paramref name="maxKeys"/> keys. The source
        /// link and the quest's key count are locked for the check. Returns the quest id, or null when refused.
        /// </summary>
        public string TryAddDuplicateKey(int sourceKeyInstanceId, QuestDungeonKeyItemRow copy, int maxKeys, long nowUtcTicks)
        {
            if (copy == null) throw new ArgumentNullException(nameof(copy));

            return Transaction((c, t) =>
            {
                string questId;
                using (IDbCommand command = Prepare(c, t,
                    "SELECT k.QuestId FROM questdungeonkeys k JOIN generatedquests g ON g.QuestId=k.QuestId "
                    + "WHERE k.KeyInstanceId=@Key AND g.ExpiresAtUtcTicks>@Now FOR UPDATE",
                    new object[] { "@Key", sourceKeyInstanceId, "@Now", nowUtcTicks }))
                    questId = command.ExecuteScalar() as string;
                if (string.IsNullOrEmpty(questId))
                    return null;

                long count;
                using (IDbCommand command = Prepare(c, t, "SELECT COUNT(*) FROM questdungeonkeys WHERE QuestId=@Quest FOR UPDATE",
                    new object[] { "@Quest", questId }))
                    count = Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
                if (count >= maxKeys)
                    return null;

                InsertKey(c, t, copy, questId);
                return questId;
            });
        }

        /// <summary>The quest each of <paramref name="keyInstanceIds"/> opens; unlinked keys are absent.</summary>
        public IDictionary<int, string> LoadKeyQuests(IReadOnlyCollection<int> keyInstanceIds)
        {
            var result = new Dictionary<int, string>();
            if (keyInstanceIds == null || keyInstanceIds.Count == 0)
                return result;

            var parameters = new List<object>();
            string list = InList(keyInstanceIds, "@K", parameters);
            foreach (KeyValuePair<int, string> row in Query(
                "SELECT KeyInstanceId,QuestId FROM questdungeonkeys WHERE KeyInstanceId IN (" + list + ")",
                r => new KeyValuePair<int, string>(r.GetInt32(0), r.GetString(1)), parameters.ToArray()))
                result[row.Key] = row.Value;
            return result;
        }

        /// <summary>
        /// Ends a quest's dungeon keys in one transaction: deletes every key link and retires the key items
        /// (container type 0, placement = own instance, so the location index stays unique). Returns each key and
        /// where it was, so online holders can be updated in memory.
        /// </summary>
        public IList<RetiredDungeonKey> EndQuestKeys(string questId)
            => EndQuestKeys(questId, null);

        /// <summary>Ends keys and an exact unearned mission artifact together, retaining historical item rows.</summary>
        public IList<RetiredDungeonKey> EndQuestKeys(string questId, QuestDungeonKeyItemRow artifact)
        {
            if (string.IsNullOrEmpty(questId)) throw new ArgumentException("Quest id is required.", nameof(questId));
            ValidateRetiredQuestArtifact(artifact);

            return Transaction((c, t) => RetireQuestKeys(c, t, questId, artifact));
        }

        /// <summary>Reconciles an ended or expired team run and retires its remaining exact artifacts.</summary>
        public IList<RetiredDungeonKey> EndTeamQuest(string questId, int state, long nowUtcTicks, QuestDungeonKeyItemRow artifact,
            int actingCharacterId = 0, long expectedAssignedAtUtcTicks = 0, GeneratedQuestRow assigned = null)
        {
            if (string.IsNullOrEmpty(questId) || nowUtcTicks <= 0 || state < 2 || state > 5
                || actingCharacterId < 0 || expectedAssignedAtUtcTicks < 0
                || (actingCharacterId == 0) != (expectedAssignedAtUtcTicks == 0))
                throw new ArgumentException("An ended team quest, terminal state and time are required.");
            ValidateRetiredQuestArtifact(artifact);

            return Transaction((c, t) =>
            {
                int ownerId;
                int ownerType = assigned == null ? 0 : 1;
                using (IDbCommand command = Prepare(c, t, "SELECT OwnerId FROM generatedquests WHERE QuestId=@Quest AND OwnerType=@Type",
                    new object[] { "@Quest", questId, "@Type", ownerType }))
                {
                    object owner = command.ExecuteScalar();
                    if (owner == null)
                        throw new InvalidOperationException("The specified team mission is unavailable.");
                    ownerId = Convert.ToInt32(owner, CultureInfo.InvariantCulture);
                }
                using (IDbCommand owner = Prepare(c, t, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE",
                    new object[] { "@Id", ownerId }))
                    if (owner.ExecuteScalar() == null)
                        throw new InvalidOperationException("The team mission accepting character is unavailable.");

                long expiresAt;
                string parameters;
                using (IDbCommand command = Prepare(c, t, "SELECT ExpiresAtUtcTicks,AcgBuildingGeneratorJson,CreatedAtUtcTicks,DefinitionJson "
                    + "FROM generatedquests WHERE QuestId=@Quest AND OwnerType=@Type AND OwnerId=@Owner FOR UPDATE",
                    new object[] { "@Quest", questId, "@Owner", ownerId, "@Type", ownerType }))
                using (IDataReader reader = command.ExecuteReader())
                {
                    if (!reader.Read() || reader.IsDBNull(1) != (assigned != null))
                        throw new InvalidOperationException("The exact team mission ownership changed.");
                    expiresAt = reader.GetInt64(0);
                    parameters = assigned == null ? reader.GetString(1) : null;
                    if (assigned != null && (assigned.QuestId != questId || assigned.OwnerId != ownerId
                        || assigned.OwnerType != ownerType || assigned.CreatedAtUtcTicks != reader.GetInt64(2)
                        || assigned.ExpiresAtUtcTicks != expiresAt || assigned.DefinitionJson != reader.GetString(3)))
                        throw new InvalidOperationException("The assigned mission changed before retirement.");
                }
                FrozenTeamMissionRoster roster = ReadTeamRoster(parameters);
                if (assigned == null && (roster == null || !roster.MatchesAcceptor(ownerId)))
                    throw new InvalidOperationException("The exact versioned team mission roster is unavailable.");
                CharacterQuestRow ownerQuest;
                using (IDbCommand command = Prepare(c, t, "SELECT " + CharacterColumns + " FROM characterquests WHERE "
                    + "CharacterId=@Owner AND QuestId=@Quest AND Source=1 FOR UPDATE", new object[] { "@Owner", ownerId, "@Quest", questId }))
                using (IDataReader reader = command.ExecuteReader())
                {
                    if (!reader.Read())
                        throw new InvalidOperationException("The team mission accepting-character assignment is unavailable.");
                    ownerQuest = ReadCharacter(reader);
                }
                if (assigned != null && assigned.CreatedAtUtcTicks != ownerQuest.AssignedAtUtcTicks
                    || nowUtcTicks < ownerQuest.AssignedAtUtcTicks || (actingCharacterId != 0
                    && (actingCharacterId != ownerId || expectedAssignedAtUtcTicks != ownerQuest.AssignedAtUtcTicks)))
                    throw new InvalidOperationException("The acting character or assigned mission changed before termination.");
                if (ownerQuest.State >= 2 && ownerQuest.State <= 5)
                    state = ownerQuest.State;
                else if (state == 3 || state == 5)
                {
                    if (actingCharacterId == 0 || ownerQuest.State != 1 || ownerQuest.RequiredCount <= 0
                        || ownerQuest.Progress >= ownerQuest.RequiredCount)
                        throw new InvalidOperationException("Only the accepting character can end an unearned active team mission.");
                }
                else if (state != 4 || expiresAt > nowUtcTicks || assigned != null && expiresAt <= 0)
                    throw new InvalidOperationException("The accepting character has not ended this team mission.");

                if (assigned != null)
                {
                    CloseTeamQuestRows(c, t, questId, null, state, nowUtcTicks, assigned.CreatedAtUtcTicks);
                    return RetireQuestKeys(c, t, questId, null);
                }
                CloseTeamQuestRows(c, t, questId, roster, state, nowUtcTicks);
                return RetireQuestKeys(c, t, questId, state == 2 ? null : artifact);
            }, reportUnknownCommit: true);
        }

        internal static void CloseTeamQuestRows(IDbConnection c, IDbTransaction t, string questId,
            FrozenTeamMissionRoster roster, int state, long nowUtcTicks, long assignedAt = 0)
        {
            var parameters = new List<object> { "@Quest", questId, "@State", state, "@Now", nowUtcTicks };
            // NPC assignments have one generated id and acceptance timestamp shared by every recipient.
            string scope;
            if (roster != null)
                scope = "CharacterId IN (" + InList(roster.CharacterIds, "@Member", parameters) + ")";
            else
            {
                if (assignedAt <= 0)
                    throw new InvalidOperationException("Missing assigned team mission identity.");
                parameters.AddRange(new object[] { "@Assigned", assignedAt });
                scope = "AssignedAtUtcTicks=@Assigned";
            }
            Execute(c, t, "UPDATE characterquests SET State=@State,UpdatedAtUtcTicks=@Now "
                + "WHERE QuestId=@Quest AND Source=1 AND " + scope + " AND State=1 "
                + "AND (RequiredCount<=0 OR Progress<RequiredCount)", parameters.ToArray());
        }

        static void ValidateRetiredQuestArtifact(QuestDungeonKeyItemRow artifact)
        {
            if (artifact != null && (artifact.InstanceId <= 0 || artifact.ContainerInstance <= 0 || artifact.ItemType <= 0
                || artifact.LowId <= 0 || artifact.HighId <= 0 || artifact.Quality <= 0
                || artifact.Source < 0 || artifact.Source > byte.MaxValue))
                throw new ArgumentException("Mission artifact retirement requires its exact identity, owner and item definition.", nameof(artifact));
        }

        internal static IList<RetiredDungeonKey> RetireQuestKeys(IDbConnection c, IDbTransaction t, string questId, QuestDungeonKeyItemRow artifact)
        {
            var keys = new List<RetiredDungeonKey>();
            using (IDbCommand command = Prepare(c, t,
                "SELECT k.KeyInstanceId,i.ContainerType,i.ContainerInstance,p.ContainerType,p.ContainerInstance "
                + "FROM questdungeonkeys k LEFT JOIN item_instances i ON i.InstanceId=k.KeyInstanceId "
                + "LEFT JOIN item_instances p ON p.InstanceId=i.ContainerInstance "
                + "WHERE k.QuestId=@Quest FOR UPDATE",
                new object[] { "@Quest", questId }))
            using (IDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                    keys.Add(new RetiredDungeonKey
                    {
                        KeyInstanceId = reader.GetInt32(0),
                        ContainerType = reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                        ContainerInstance = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                        ParentContainerType = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                        ParentContainerInstance = reader.IsDBNull(4) ? 0 : reader.GetInt32(4)
                    });
            }

            RetiredDungeonKey retiredArtifact = artifact == null ? null : ReadQuestArtifact(c, t, questId, artifact);
            if (retiredArtifact != null)
                keys.Add(retiredArtifact);

            if (keys.Count == 0)
                return keys;

            Execute(c, t, "DELETE FROM questdungeonkeys WHERE QuestId=@Quest", "@Quest", questId);
            var parameters = new List<object>();
            string list = InList(keys.ConvertAll(key => key.KeyInstanceId), "@K", parameters);
            Execute(c, t, "UPDATE item_instances SET ContainerType=0,ContainerInstance=0,ContainerPlacement=InstanceId "
                + "WHERE InstanceId IN (" + list + ") AND ContainerType<>0", parameters.ToArray());
            return keys;
        }

        static RetiredDungeonKey ReadQuestArtifact(IDbConnection c, IDbTransaction t, string questId, QuestDungeonKeyItemRow artifact)
        {
            using (IDbCommand owner = Prepare(c, t,
                "SELECT OwnerId FROM generatedquests WHERE QuestId=@Quest AND OwnerType=0 FOR UPDATE",
                new object[] { "@Quest", questId }))
            {
                object value = owner.ExecuteScalar();
                if (value == null || value == DBNull.Value || Convert.ToInt32(value) != artifact.ContainerInstance)
                    throw new InvalidOperationException("The exact mission artifact owner is unavailable or changed.");
            }
            using (IDbCommand command = Prepare(c, t,
                "SELECT i.ContainerType,i.ContainerInstance,p.ContainerType,p.ContainerInstance,"
                + "i.ItemType,i.LowId,i.HighId,i.Quality,i.Source,i.StackCount "
                + "FROM item_instances i LEFT JOIN item_instances p ON i.ContainerType=0xC749 AND p.InstanceId=i.ContainerInstance "
                + "WHERE i.InstanceId=@Id FOR UPDATE",
                new object[] { "@Id", artifact.InstanceId }))
            using (IDataReader reader = command.ExecuteReader())
            {
                if (!reader.Read())
                    return null;
                var item = new RetiredDungeonKey
                {
                    KeyInstanceId = artifact.InstanceId,
                    ContainerType = reader.GetInt32(0), ContainerInstance = reader.GetInt32(1),
                    ParentContainerType = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                    ParentContainerInstance = reader.IsDBNull(3) ? 0 : reader.GetInt32(3)
                };
                if (reader.GetInt32(reader.GetOrdinal(nameof(QuestDungeonKeyItemRow.ItemType))) != artifact.ItemType
                    || reader.GetInt32(reader.GetOrdinal(nameof(QuestDungeonKeyItemRow.LowId))) != artifact.LowId
                    || reader.GetInt32(reader.GetOrdinal(nameof(QuestDungeonKeyItemRow.HighId))) != artifact.HighId
                    || reader.GetInt32(reader.GetOrdinal(nameof(QuestDungeonKeyItemRow.Quality))) != artifact.Quality
                    || reader.GetInt32(reader.GetOrdinal(nameof(QuestDungeonKeyItemRow.Source))) != artifact.Source
                    || reader.GetInt32(reader.GetOrdinal("StackCount")) != 1)
                    throw new InvalidOperationException("The exact mission artifact item definition changed.");
                if (item.ContainerType == 0)
                    return null;
                if (!(IsCharacterItemPage(item.ContainerType) && item.ContainerInstance == artifact.ContainerInstance)
                    && !(item.ContainerType == 0xC749 && IsCharacterItemPage(item.ParentContainerType)
                        && item.ParentContainerInstance == artifact.ContainerInstance))
                    throw new InvalidOperationException("The mission artifact is no longer held by its exact owner.");
                return item;
            }
        }

        // Existing persisted weapon, armor, implant, inventory, bank, overflow and social pages.
        static bool IsCharacterItemPage(int type) => type >= 101 && type <= 105 || type == 110 || type == 115;

        /// <summary>
        /// Retires those of <paramref name="keyInstanceIds"/> that are mission keys (<paramref name="keyLowId"/>)
        /// with no link any more. Linked keys are left alone. Returns the ids retired.
        /// </summary>
        public IList<int> RetireUnlinkedKeys(IReadOnlyCollection<int> keyInstanceIds, int keyLowId)
        {
            if (keyInstanceIds == null || keyInstanceIds.Count == 0)
                return new List<int>();

            return Transaction((c, t) =>
            {
                var parameters = new List<object> { "@Low", keyLowId };
                string list = InList(keyInstanceIds, "@K", parameters);
                var dead = new List<int>();
                using (IDbCommand command = Prepare(c, t,
                    "SELECT i.InstanceId FROM item_instances i LEFT JOIN questdungeonkeys k ON k.KeyInstanceId=i.InstanceId "
                    + "WHERE i.InstanceId IN (" + list + ") AND i.LowId=@Low AND i.ContainerType<>0 AND k.KeyInstanceId IS NULL FOR UPDATE",
                    parameters.ToArray()))
                using (IDataReader reader = command.ExecuteReader())
                {
                    while (reader.Read())
                        dead.Add(reader.GetInt32(0));
                }

                if (dead.Count == 0)
                    return dead;

                var retire = new List<object>();
                string deadList = InList(dead, "@D", retire);
                Execute(c, t, "UPDATE item_instances SET ContainerType=0,ContainerInstance=0,ContainerPlacement=InstanceId "
                    + "WHERE InstanceId IN (" + deadList + ")", retire.ToArray());
                return dead;
            });
        }

        /// <summary>
        /// Retires every mission key (<paramref name="keyLowId"/>) a character owns that no longer opens anything:
        /// on its pages and bank (<paramref name="ownedContainerTypes"/> with the character as container) and inside
        /// bags stored there (<paramref name="bagContainerType"/>). Run before the character's items are loaded, so
        /// dead keys never reach memory. Returns how many were retired.
        /// </summary>
        public int RetireDeadKeysForCharacter(int characterId, int keyLowId, IReadOnlyCollection<int> ownedContainerTypes, int bagContainerType)
        {
            if (characterId <= 0 || ownedContainerTypes == null || ownedContainerTypes.Count == 0)
                return 0;

            return Transaction((c, t) =>
            {
                var parameters = new List<object> { "@Id", characterId, "@Low", keyLowId, "@Bag", bagContainerType };
                string types = InList(ownedContainerTypes, "@T", parameters);
                var dead = new List<int>();
                using (IDbCommand command = Prepare(c, t,
                    "SELECT i.InstanceId FROM item_instances i LEFT JOIN questdungeonkeys k ON k.KeyInstanceId=i.InstanceId "
                    + "WHERE i.LowId=@Low AND k.KeyInstanceId IS NULL AND ("
                    + "(i.ContainerInstance=@Id AND i.ContainerType IN (" + types + ")) "
                    + "OR (i.ContainerType=@Bag AND i.ContainerInstance IN (SELECT b.InstanceId FROM item_instances b "
                    + "WHERE b.ContainerInstance=@Id AND b.ContainerType IN (" + types + ")))) FOR UPDATE",
                    parameters.ToArray()))
                using (IDataReader reader = command.ExecuteReader())
                {
                    while (reader.Read())
                        dead.Add(reader.GetInt32(0));
                }

                if (dead.Count == 0)
                    return 0;

                var retire = new List<object>();
                string list = InList(dead, "@D", retire);
                return Execute(c, t, "UPDATE item_instances SET ContainerType=0,ContainerInstance=0,ContainerPlacement=InstanceId "
                    + "WHERE InstanceId IN (" + list + ")", retire.ToArray());
            });
        }

        /// <summary>Quests that still have dungeon keys but have expired, oldest first, at most <paramref name="limit"/>.</summary>
        public IList<string> LoadExpiredQuestsWithKeys(long nowUtcTicks, int limit)
        {
            return Query(
                // Untimed NPC assignments can also hold keys. Zero is not an elapsed deadline.
                "SELECT g.QuestId FROM generatedquests g WHERE g.ExpiresAtUtcTicks<=@Now AND (g.OwnerType<>1 OR g.ExpiresAtUtcTicks>0) "
                + "AND (EXISTS (SELECT 1 FROM questdungeonkeys k WHERE k.QuestId=g.QuestId) "
                + "OR (g.OwnerType=1 AND g.AcgBuildingGeneratorJson IS NULL "
                + "AND EXISTS (SELECT 1 FROM characterquests a WHERE a.QuestId=g.QuestId AND a.Source=1 AND a.State=1))) "
                + "AND NOT EXISTS (SELECT 1 FROM characterquests c WHERE c.QuestId=g.QuestId AND c.State=1 AND c.RequiredCount>0 AND c.Progress>=c.RequiredCount) "
                + "ORDER BY g.ExpiresAtUtcTicks LIMIT " + Math.Max(1, limit).ToString(System.Globalization.CultureInfo.InvariantCulture),
                r => r.GetString(0),
                "@Now", nowUtcTicks);
        }

        /// <summary>
        /// Deletes generated quests that expired before <paramref name="cutoffUtcTicks"/> and have no keys left,
        /// with their character rows, at most <paramref name="limit"/> per call. Returns how many quests went.
        /// </summary>
        public int PurgeEndedGeneratedQuests(long cutoffUtcTicks, int limit)
        {
            return Transaction((c, t) =>
            {
                var ids = new List<string>();
                using (IDbCommand command = Prepare(c, t,
                    "SELECT g.QuestId FROM generatedquests g WHERE g.ExpiresAtUtcTicks<@Cutoff "
                    // Untimed assignments age from closure. Never purge an active member or pending claim.
                    + "AND ((g.ExpiresAtUtcTicks<>0 AND g.OwnerType<>1) OR NOT EXISTS (SELECT 1 FROM characterquests a "
                    + "WHERE a.QuestId=g.QuestId AND (a.State=1 OR a.UpdatedAtUtcTicks>=@Cutoff))) "
                    + "AND NOT EXISTS (SELECT 1 FROM questdungeonkeys k WHERE k.QuestId=g.QuestId) "
                    + "AND NOT EXISTS (SELECT 1 FROM characterquests c WHERE c.QuestId=g.QuestId AND c.State=1 AND c.RequiredCount>0 AND c.Progress>=c.RequiredCount) "
                    + "ORDER BY g.ExpiresAtUtcTicks LIMIT " + Math.Max(1, limit).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " FOR UPDATE",
                    new object[] { "@Cutoff", cutoffUtcTicks }))
                using (IDataReader reader = command.ExecuteReader())
                {
                    while (reader.Read())
                        ids.Add(reader.GetString(0));
                }

                if (ids.Count == 0)
                    return 0;

                var parameters = new List<object>();
                string list = InList(ids, "@Q", parameters);
                foreach (string questId in ids)
                    PurgeDungeonContents(c, t, questId);
                Execute(c, t, "DELETE FROM characterquests WHERE QuestId IN (" + list + ")", parameters.ToArray());
                Execute(c, t, "DELETE FROM generatedquests WHERE QuestId IN (" + list + ")", parameters.ToArray());
                return ids.Count;
            });
        }

        private sealed class ChestCleanupFlag
        {
            public int Id;
            public string Key;
            public string Value;
        }

        static void PurgeDungeonContents(IDbConnection c, IDbTransaction t, string questId)
        {
            // Clean only the expired assignment's population and token flags. Keep reward ledgers.
            const string recipients = " FROM generatedquests g JOIN characterquests a ON a.QuestId=g.QuestId "
                + "AND a.Source=1 AND a.AssignedAtUtcTicks=g.CreatedAtUtcTicks ";
            const string exactRun = " WHERE g.QuestId=@Quest AND g.OwnerType=1 AND g.AcgBuildingGeneratorJson IS NULL ";
            Execute(c, t, "DELETE f" + recipients + "JOIN missionflags f ON f.CharacterId=a.CharacterId AND f.QuestId=a.QuestId"
                + exactRun + "AND (f.FlagKey=CONCAT('token-reward:',g.CreatedAtUtcTicks) OR "
                + "(a.CharacterId=g.OwnerId AND f.FlagKey LIKE CONCAT('mission-token:',g.CreatedAtUtcTicks,':%')))", "@Quest", questId);
            foreach (string table in new[] { "missionobjectiveobservations", "missionobjectiveprogress" })
                Execute(c, t, "DELETE p" + recipients + "JOIN " + table + " p ON p.CharacterId=a.CharacterId AND p.QuestId=a.QuestId"
                    + exactRun + "AND a.CharacterId=g.OwnerId AND p.ObjectiveId=CONCAT('mission-token:',g.CreatedAtUtcTicks,':population')",
                    "@Quest", questId);

            int owner;
            long assigned;
            using (IDbCommand command = Prepare(c, t,
                "SELECT g.OwnerId,c.AssignedAtUtcTicks FROM generatedquests g JOIN characterquests c "
                + "ON c.QuestId=g.QuestId AND c.CharacterId=g.OwnerId AND c.Source=1 WHERE g.QuestId=@Quest AND g.OwnerType=0 FOR UPDATE",
                new object[] { "@Quest", questId }))
            using (IDataReader reader = command.ExecuteReader())
            {
                if (!reader.Read())
                    return;
                owner = reader.GetInt32(0);
                assigned = reader.GetInt64(1);
            }
            // Older quests cannot carry this capability's strictly positive accepted-run keys.
            if (assigned <= 0)
                return;
            Execute(c, t, "DELETE FROM missionflags WHERE CharacterId=@Owner AND QuestId=@Quest AND FlagKey=@Key",
                "@Owner", owner, "@Quest", questId, "@Key", MissionDungeonDoorFlag.Key(assigned));

            string prefix = MissionChestPopulationFlags.Prefix(assigned);
            var flags = new List<ChestCleanupFlag>();
            using (IDbCommand command = Prepare(c, t,
                "SELECT Id,FlagKey,`Value` FROM missionflags WHERE CharacterId=@Owner AND QuestId=@Quest AND FlagKey LIKE @Prefix FOR UPDATE",
                new object[] { "@Owner", owner, "@Quest", questId, "@Prefix", prefix + "%" }))
            using (IDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                    flags.Add(new ChestCleanupFlag { Id = reader.GetInt32(0), Key = reader.GetString(1), Value = reader.IsDBNull(2) ? null : reader.GetString(2) });
            }
            if (flags.Count == 0)
                return;
            ChestCleanupFlag seal = flags.Find(flag => flag.Key == MissionChestPopulationFlags.Seal(assigned));
            int count;
            if (seal == null || !int.TryParse(seal.Value, NumberStyles.None, CultureInfo.InvariantCulture, out count)
                || count < 0 || flags.Count - 1 != count)
                throw new InvalidOperationException("The chest population cannot be purged without its complete durable seal.");
            var containers = new HashSet<int>();
            for (int index = 0; index < count; index++)
            {
                ChestCleanupFlag snapshot = flags.Find(flag => flag.Key == MissionChestPopulationFlags.Chest(assigned, index));
                if (snapshot == null || !containers.Add(MySqlMissionDao.ReadChestSnapshotContainer(snapshot.Value)))
                    throw new InvalidOperationException("The chest population has missing or duplicate durable identities.");
            }
            foreach (int container in containers)
            {
                using (IDbCommand command = Prepare(c, t,
                    "SELECT InstanceId FROM item_instances WHERE InstanceId=@Container FOR UPDATE", new object[] { "@Container", container }))
                    if (command.ExecuteScalar() != null)
                        throw new InvalidOperationException("Chest cleanup cannot retire the contents of an item-owned container.");
                Execute(c, t, "DELETE FROM item_instances WHERE ContainerType=0xC749 AND ContainerInstance=@Container", "@Container", container);
            }
            foreach (ChestCleanupFlag flag in flags)
                Execute(c, t, "DELETE FROM missionflags WHERE Id=@Id AND CharacterId=@Owner AND QuestId=@Quest",
                    "@Id", flag.Id, "@Owner", owner, "@Quest", questId);
        }

        /// <summary>Marks every still-active character row of <paramref name="questId"/> with <paramref name="state"/>.</summary>
        public void CloseCharacterQuests(string questId, int state, long nowUtcTicks)
        {
            Execute("UPDATE characterquests SET State=@State,UpdatedAtUtcTicks=@Now WHERE QuestId=@Quest AND State=1 AND (RequiredCount<=0 OR Progress<RequiredCount)",
                "@State", state, "@Now", nowUtcTicks, "@Quest", questId);
        }

        public bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<CharacterQuestRow> rows,
            Func<bool> stillEligible)
            => TryAcceptTeamTemplate(quest, hash, rows, null, stillEligible);

        public bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<TeamMissionAssignment> assignments,
            Func<bool> stillEligible)
        {
            if (assignments == null || assignments.Any(a => a?.CharacterQuest == null || a.Key == null))
                throw new ArgumentException("Each assigned participant requires a quest and a key.", nameof(assignments));
            return TryAcceptTeamTemplate(quest, hash, assignments.Select(a => a.CharacterQuest).ToArray(),
                assignments.Select(a => a.Key).ToArray(), stillEligible);
        }

        // NPC offers have no terminal offer row. Serialize conflicting pulls on the same
        // character locks used by normal quest saves and commit all recipients together.
        bool TryAcceptTeamTemplate(GeneratedQuestRow quest, string hash, IReadOnlyList<CharacterQuestRow> rows,
            IReadOnlyList<QuestDungeonKeyItemRow> keys, Func<bool> stillEligible)
        {
            if (quest == null || quest.OwnerType != 1 || string.IsNullOrWhiteSpace(hash)
                || rows == null || rows.Count < 2 || rows.Any(r => r == null || r.CharacterId <= 0
                    || r.Source != 1 || r.State != 1 || r.QuestId != quest.QuestId || r.Progress != 0
                    || r.RequiredCount <= 0 || r.AssignedAtUtcTicks != quest.CreatedAtUtcTicks)
                || !rows.Any(r => r.CharacterId == quest.OwnerId)
                || rows.Select(r => r.CharacterId).Distinct().Count() != rows.Count)
                throw new ArgumentException("Invalid team quest assignments.");
            if (keys != null)
            {
                if (keys.Count != rows.Count || keys.Select(k => k.InstanceId).Distinct().Count() != rows.Count
                    || quest.AcgBuildingGeneratorJson != null || quest.CreatedAtUtcTicks <= 0)
                    throw new ArgumentException("Assigned keys must be unique and belong to one NPC mission.");
                for (int i = 0; i < rows.Count; ++i)
                {
                    ValidateAcceptedQuestItem(keys[i], rows[i].CharacterId);
                    if (keys[i].CreatedAtUtcTicks != quest.CreatedAtUtcTicks)
                        throw new ArgumentException("An assigned key conflicts with its mission timestamp.");
                }
            }
            try
            {
                return Transaction((c, t) =>
                {
                    foreach (var row in rows.OrderBy(r => r.CharacterId))
                    {
                        var args = new object[] { "@Id", row.CharacterId };
                        using (var owner = Prepare(c, t, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE", args))
                            if (owner.ExecuteScalar() == null)
                                return false;
                        using (var active = Prepare(c, t,
                            "SELECT 1 FROM characterquests q LEFT JOIN generatedquests g ON g.QuestId=q.QuestId "
                            + "WHERE q.CharacterId=@Id AND q.State=1 AND (q.QuestId=@Hash OR "
                            + "(q.Source=1 AND JSON_UNQUOTE(JSON_EXTRACT(g.DefinitionJson,'$.Hash'))=@Hash)) LIMIT 1 FOR UPDATE",
                            new object[] { "@Id", row.CharacterId, "@Hash", hash }))
                            if (active.ExecuteScalar() != null)
                                return false;
                    }
                    InsertGenerated(c, t, quest);
                    for (int i = 0; i < rows.Count; ++i)
                    {
                        InsertCharacterQuest(c, t, rows[i]);
                        if (keys != null)
                            InsertKey(c, t, keys[i], quest.QuestId);
                    }
                    if (!stillEligible())
                        throw new TeamSelectionChangedException();
                    return true;
                }, reportUnknownCommit: true);
            }
            catch (TeamSelectionChangedException)
            {
                return false;
            }
        }

        sealed class TeamSelectionChangedException : Exception { }

        static void InsertGenerated(IDbConnection c, IDbTransaction t, GeneratedQuestRow row)
        {
            Execute(c, t, "INSERT INTO generatedquests (" + GeneratedColumns + ") VALUES "
                + "(@QuestId,@OwnerType,@OwnerId,@Definition,@Acg,@Created,@Expires,@Updated)",
                "@QuestId", row.QuestId, "@OwnerType", row.OwnerType, "@OwnerId", row.OwnerId,
                "@Definition", row.DefinitionJson, "@Acg", (object)row.AcgBuildingGeneratorJson ?? DBNull.Value,
                "@Created", row.CreatedAtUtcTicks, "@Expires", row.ExpiresAtUtcTicks, "@Updated", row.UpdatedAtUtcTicks);
        }

        static void InsertCharacterQuest(IDbConnection c, IDbTransaction t, CharacterQuestRow row)
        {
            Execute(c, t, "INSERT INTO characterquests (" + CharacterColumns + ") VALUES "
                + "(@CharacterId,@QuestId,@Source,@State,@Progress,@RequiredCount,@Assigned,@Updated)",
                "@CharacterId", row.CharacterId, "@QuestId", row.QuestId, "@Source", row.Source, "@State", row.State,
                "@Progress", row.Progress, "@RequiredCount", row.RequiredCount,
                "@Assigned", row.AssignedAtUtcTicks, "@Updated", row.UpdatedAtUtcTicks);
        }

        static void InsertKey(IDbConnection c, IDbTransaction t, QuestDungeonKeyItemRow key, string questId)
        {
            InsertQuestItem(c, t, key);
            Execute(c, t, "INSERT INTO questdungeonkeys (KeyInstanceId,QuestId,CreatedAtUtcTicks) VALUES (@Key,@Quest,@Created)",
                "@Key", key.InstanceId, "@Quest", questId, "@Created", key.CreatedAtUtcTicks);
        }

        static void ValidateAcceptedQuestItem(QuestDungeonKeyItemRow item, int ownerId)
        {
            if (ownerId <= 0 || item.InstanceId <= 0 || item.ContainerType != 104 || item.ContainerInstance != ownerId
                || item.ContainerPlacement < 0 || item.ItemType <= 0 || item.LowId <= 0 || item.HighId <= 0
                || item.Quality <= 0 || item.Source < 0 || item.Source > byte.MaxValue)
                throw new ArgumentException("Accepted mission items require exact owned main-inventory rows.");
        }

        static void InsertQuestItem(IDbConnection c, IDbTransaction t, QuestDungeonKeyItemRow key)
        {
            Execute(c, t, "INSERT INTO item_instances (InstanceId,ContainerType,ContainerInstance,ContainerPlacement,ItemType,LowId,HighId,Quality,StackCount,Source) "
                + "VALUES (@Id,@Type,@Owner,@Slot,@ItemType,@Low,@High,@Quality,1,@Source)",
                "@Id", key.InstanceId, "@Type", key.ContainerType, "@Owner", key.ContainerInstance, "@Slot", key.ContainerPlacement,
                "@ItemType", key.ItemType, "@Low", key.LowId, "@High", key.HighId, "@Quality", key.Quality, "@Source", key.Source);
        }

        /// <summary>Appends one parameter per value and returns the placeholder list.</summary>
        static string InList<T>(IEnumerable<T> values, string prefix, List<object> parameters)
        {
            var names = new List<string>();
            int index = 0;
            foreach (T value in values)
            {
                string name = prefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                names.Add(name);
                parameters.Add(name);
                parameters.Add(value);
                index++;
            }

            return string.Join(",", names);
        }

        static CharacterQuestRow ReadCharacter(IDataReader reader) => new CharacterQuestRow
        {
            CharacterId = reader.GetInt32(0),
            QuestId = reader.GetString(1),
            Source = reader.GetInt32(2),
            State = reader.GetInt32(3),
            Progress = reader.GetInt32(4),
            RequiredCount = reader.GetInt32(5),
            AssignedAtUtcTicks = reader.GetInt64(6),
            UpdatedAtUtcTicks = reader.GetInt64(7)
        };

        static GeneratedQuestRow ReadGenerated(IDataReader reader) => new GeneratedQuestRow
        {
            QuestId = reader.GetString(0),
            OwnerType = reader.GetInt32(1),
            OwnerId = reader.GetInt32(2),
            DefinitionJson = reader.GetString(3),
            AcgBuildingGeneratorJson = reader.IsDBNull(4) ? null : reader.GetString(4),
            CreatedAtUtcTicks = reader.GetInt64(5),
            ExpiresAtUtcTicks = reader.GetInt64(6),
            UpdatedAtUtcTicks = reader.GetInt64(7)
        };

        IList<T> Query<T>(string sql, Func<IDataReader, T> read, params object[] parameters)
        {
            var rows = new List<T>();
            using (IDbConnection connection = Open())
            using (IDbCommand command = Prepare(connection, null, sql, parameters))
            using (IDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                    rows.Add(read(reader));
            }

            return rows;
        }

        void Execute(string sql, params object[] parameters)
        {
            using (IDbConnection connection = Open())
            using (IDbCommand command = Prepare(connection, null, sql, parameters))
                command.ExecuteNonQuery();
        }

        static int Execute(IDbConnection connection, IDbTransaction transaction, string sql, params object[] parameters)
        {
            using (IDbCommand command = Prepare(connection, transaction, sql, parameters))
                return command.ExecuteNonQuery();
        }

        /// <summary>Runs <paramref name="action"/> in one transaction; it commits unless the action throws.</summary>
        T Transaction<T>(Func<IDbConnection, IDbTransaction, T> action, bool reportUnknownCommit = false)
        {
            using (IDbConnection connection = Open())
            using (IDbTransaction transaction = connection.BeginTransaction(IsolationLevel.ReadCommitted))
            {
                T result = action(connection, transaction);
                try
                {
                    transaction.Commit();
                }
                catch (Exception exception) when (reportUnknownCommit)
                {
                    throw new MissionCommitOutcomeUnknownException(exception);
                }
                return result;
            }
        }

        IDbConnection Open()
        {
            IDbConnection connection = connectionFactory() ?? throw new InvalidOperationException("Connection factory returned null.");
            if (connection.State != ConnectionState.Open)
                connection.Open();
            return connection;
        }

        /// <summary><paramref name="parameters"/> alternate name, value.</summary>
        static IDbCommand Prepare(IDbConnection connection, IDbTransaction transaction, string sql, object[] parameters)
        {
            IDbCommand command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            for (int i = 0; i + 1 < parameters.Length; i += 2)
            {
                IDbDataParameter parameter = command.CreateParameter();
                parameter.ParameterName = (string)parameters[i];
                parameter.Value = parameters[i + 1];
                command.Parameters.Add(parameter);
            }

            return command;
        }
    }
}
