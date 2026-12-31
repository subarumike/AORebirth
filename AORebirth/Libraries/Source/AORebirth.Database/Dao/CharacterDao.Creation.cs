namespace AORebirth.Database.Dao
{
    using System;
    using System.Collections.Generic;
    using System.Data;

    using AORebirth.Database.Domain.Missions;
    using AORebirth.Database.Entities;
    using AORebirth.Interfaces.Persistence.CharacterCreation;
    using AORebirth.Interfaces.Persistence.Characters;
    using SmokeLounge.AOtomation.Messaging.GameData;

    public partial class CharacterDao
    {
        private readonly Func<IDbConnection> creationConnectionFactory;

        public CharacterDao() : this(Connector.GetConnection) { }

        /// <summary>Injects the connection owned by a single creation attempt.</summary>
        public CharacterDao(Func<IDbConnection> creationConnectionFactory)
        {
            this.creationConnectionFactory = creationConnectionFactory
                ?? throw new ArgumentNullException(nameof(creationConnectionFactory));
        }

        /// <summary>Commits the starter aggregate and optional Rubi-Ka marker together before returning the identity.</summary>
        public int CreateWithStarter(DBCharacter newCharacter, List<DBStats> stats, DBStats[] vitals,
            CharacterStartProfessionPackage startPackage, int startPlayfield, float x, float y, float z, bool markPending)
        {
            IDbConnection connection = null;
            IDbTransaction transaction = null;
            Exception failure = null;
            bool commitAttempted = false;
            try
            {
                connection = creationConnectionFactory();
                if (connection == null) throw new InvalidOperationException("Character creation connection is unavailable.");
                if (connection.State != ConnectionState.Open) connection.Open();
                transaction = connection.BeginTransaction();
                string stage = "character insertion";
                try
                {
                    this.Add(newCharacter, connection, transaction);
                    int characterId = newCharacter.Id;
                    if (characterId <= 0) throw new InvalidOperationException("Character insertion returned no identity.");
                    foreach (DBStats stat in stats) stat.Instance = characterId;

                    stage = "initial stats";
                    StatDao.Instance.BulkReplace(stats, connection, transaction);
                    stage = "bio change tracking";
                    using (IDbCommand touch = connection.CreateCommand())
                    {
                        touch.Transaction = transaction;
                        touch.CommandText = "INSERT INTO character_bio_meta (id_char,last_updated) VALUES (@Id,UTC_TIMESTAMP(6)) "
                            + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)";
                        IDbDataParameter idParameter = touch.CreateParameter();
                        idParameter.ParameterName = "@Id";
                        idParameter.Value = characterId;
                        touch.Parameters.Add(idParameter);
                        touch.ExecuteNonQuery();
                    }
                    stage = "starting inventory and uploaded nanos";
                    SaveStartPackage(characterId, startPackage, connection, transaction);
                    stage = "starting health and nano";
                    foreach (DBStats vital in vitals) UpsertVital(characterId, vital, connection, transaction);
                    stage = "character creation time";
                    CharacterPlayedBornDao.RecordCreation(characterId, newCharacter.Name ?? string.Empty,
                        DateTimeOffset.UtcNow.ToUnixTimeSeconds(), connection, transaction);
                    stage = "starting location";
                    this.Save(newCharacter,
                        new { Id = characterId, Playfield = startPlayfield, X = x, Y = y, Z = z },
                        connection, transaction);
                    this.SetPlayfield(characterId, (int)IdentityType.Playfield, startPlayfield, connection, transaction);
                    if (markPending)
                    {
                        stage = "Rubi-Ka start-area selection";
                        if (!MySqlMissionDao.MarkStartAreaSelectionPending(characterId, connection, transaction))
                            throw new InvalidOperationException("The starting-area selection marker was not persisted.");
                    }

                    stage = "commit";
                    commitAttempted = true;
                    try { transaction.Commit(); }
                    catch (Exception exception) { throw new CharacterPersistenceCommitOutcomeUnknownException(exception); }
                    return characterId;
                }
                catch (Exception exception)
                {
                    if (!commitAttempted)
                    {
                        try { transaction.Rollback(); }
                        catch (Exception rollbackFailure) { exception.Data["CharacterCreation.RollbackFailure"] = rollbackFailure; }
                    }
                    if (exception is CharacterPersistenceCommitOutcomeUnknownException) throw;
                    throw new InvalidOperationException("Character creation failed during " + stage + ".", exception);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
                throw;
            }
            finally
            {
                bool hadFailure = failure != null;
                DisposeCreationResource(transaction, ref failure, commitAttempted);
                DisposeCreationResource(connection, ref failure, commitAttempted);
                if (!hadFailure && failure != null) throw failure;
            }
        }

        private static void DisposeCreationResource(IDisposable resource, ref Exception failure, bool commitAttempted)
        {
            if (resource == null) return;
            try { resource.Dispose(); }
            catch (Exception cleanupFailure)
            {
                if (failure == null)
                {
                    failure = commitAttempted
                        ? new CharacterPersistenceCommitOutcomeUnknownException(cleanupFailure)
                        : cleanupFailure;
                }
                else
                {
                    failure.Data["CharacterCreation.DisposeFailure." + resource.GetType().Name] = cleanupFailure;
                }
            }
        }

        private static void SaveStartPackage(int characterId, CharacterStartProfessionPackage package,
            IDbConnection connection, IDbTransaction transaction)
        {
            const int StarterItemSource = 1;
            IReadOnlyList<CharacterStartPackageItem> items = package.Items;
            IReadOnlyList<int> nanos = package.UploadedNanos;
            if (items.Count == 0 && nanos.Count == 0)
                return;

            var persistence = DatabaseDaoFactory.CreateCharacterPersistenceDao(connection, transaction);
            var inserts = new List<PersistedItemData>(items.Count);
            if (items.Count > 0)
            {
                int firstId = persistence.LeaseItemInstanceIds(items.Count);
                for (int i = 0; i < items.Count; i++)
                {
                    CharacterStartPackageItem entry = items[i];
                    inserts.Add(
                        new PersistedItemData
                        {
                            InstanceId = firstId + i,
                            // ZE_New hydration: ContainerType = page, ContainerInstance = characterId.
                            ContainerType = (int)IdentityType.Inventory,
                            ContainerInstance = characterId,
                            ContainerPlacement = entry.Placement,
                            ItemType = 0,
                            LowId = entry.LowId,
                            HighId = entry.HighId,
                            Quality = entry.Quality,
                            StackCount = entry.Count,
                            Source = StarterItemSource
                        });
                }
            }

            persistence.SaveInventoryAndUploadedNanos(
                characterId,
                inserts,
                new List<ItemLocationData>(),
                new List<int>(nanos));
        }

        private static void UpsertVital(int characterId, DBStats stat, IDbConnection connection, IDbTransaction transaction)
        {
            stat.Instance = characterId;
            DBStats existing = StatDao.Instance.GetById(stat.Type, stat.Instance, stat.StatId, connection, transaction);
            if (existing.Id != 0)
            {
                if (existing.StatValue == stat.StatValue)
                {
                    return;
                }

                existing.StatValue = stat.StatValue;
                StatDao.Instance.Save(existing, null, connection, transaction);
                return;
            }

            StatDao.Instance.Add(stat, connection, transaction);
        }
    }
}
