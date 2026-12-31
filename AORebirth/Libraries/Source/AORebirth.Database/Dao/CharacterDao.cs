#region License

// Copyright (c) 2005-2014, CellAO Team
// 
// 
// All rights reserved.
// 
// 
// Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:
// 
// 
//     * Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
//     * Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.
//     * Neither the name of the CellAO Team nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.
// 
// 
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
// A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR
// CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL,
// EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO,
// PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR
// PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF
// LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING
// NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
// SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
// 

#endregion

namespace AORebirth.Database.Dao
{
    #region Usings ...

    using System.Collections.Generic;
    using System.Data;
    using System.Linq;

    using AORebirth.Database.Entities;
    using AORebirth.Enums;

    using Dapper;

    #endregion

    /// <summary>
    /// Character Data Access Object
    /// </summary>
    public partial class CharacterDao : Dao<DBCharacter, CharacterDao>
    {
        /// <summary>
        /// </summary>
        /// <param name="characterId">
        /// </param>
        /// <param name="buddyId">
        /// </param>
        public bool AddBuddy(int characterId, int buddyId)
        {
            DBCharacter character = this.Get(characterId);
            if (character == null)
            {
                return false;
            }

            character.AddBuddy(buddyId);
            this.Save(character, new { character.BuddyList, character.Id });

            DBCharacter savedCharacter = this.Get(characterId);
            return savedCharacter != null && savedCharacter.GetBuddiesIds().Contains(buddyId);
        }

        /// <summary>
        /// </summary>
        /// <param name="id">
        /// </param>
        /// <param name="connection">
        /// </param>
        /// <param name="transaction">
        /// </param>
        public new void Delete(int id, IDbConnection connection = null, IDbTransaction transaction = null)
        {
            // NEW AND FUUUUUCK YOU VS
            IDbConnection conn = connection;
            try
            {
                conn = conn ?? Connector.GetConnection();
                IDbTransaction trans = transaction;
                bool ownsTransaction = transaction == null;
                try
                {
                    trans = trans ?? conn.BeginTransaction();
                    this.DeleteOwnedData(id, conn, trans);

                    // deletes this character
                    base.Delete(id, conn, trans);
                    if (ownsTransaction)
                    {
                        trans.Commit();
                    }
                }
                catch
                {
                    if (ownsTransaction)
                    {
                        if (trans != null)
                        {
                            trans.Rollback();
                        }
                    }

                    throw;
                }
                finally
                {
                    if (ownsTransaction)
                    {
                        if (trans != null)
                        {
                            trans.Dispose();
                        }
                    }
                }
            }
            finally
            {
                if (connection == null)
                {
                    if (conn != null)
                    {
                        conn.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// Deletes a character only when it belongs to the authenticated account.
        /// </summary>
        /// <param name="accountName">
        /// </param>
        /// <param name="id">
        /// </param>
        /// <returns>
        /// </returns>
        internal bool DeleteForUser(string accountName, int id)
        {
            if (string.IsNullOrWhiteSpace(accountName) || id < 1)
            {
                return false;
            }

            using (IDbConnection connection = Connector.GetConnection())
            using (IDbTransaction transaction = connection.BeginTransaction())
            {
                try
                {
                    DBCharacter character = this.GetWhere(
                        new { Id = id, Username = accountName },
                        connection,
                        transaction).FirstOrDefault();
                    if (character == null)
                    {
                        transaction.Rollback();
                        return false;
                    }

                    this.DeleteOwnedData(id, connection, transaction);
                    int deleted = connection.Execute(
                        "DELETE FROM characters WHERE Id=@Id AND Username=@Username",
                        new { Id = id, Username = accountName },
                        transaction);
                    if (deleted != 1)
                    {
                        transaction.Rollback();
                        return false;
                    }

                    transaction.Commit();
                    return true;
                }
                catch
                {
                    transaction.Rollback();
                    throw;
                }
            }
        }

        /// <summary>
        /// </summary>
        /// <param name="id">
        /// </param>
        /// <param name="connection">
        /// </param>
        /// <param name="transaction">
        /// </param>
        private void DeleteOwnedData(int id, IDbConnection connection, IDbTransaction transaction)
        {
            // TODO : move these two to their own DAOs

            // remove this character from organisations
            DBOrganization org = OrganizationDao.Instance.GetWhere(
                new { LeaderId = id },
                connection,
                transaction).FirstOrDefault();
            // PORK change tracking: the organization pages and its members' bios change with this deletion.
            // This must run before the organization and Clan stat rows are deleted below.
            connection.Execute(
                "INSERT INTO org_stats_meta (id_org,last_updated) "
                + "SELECT StatValue, UTC_TIMESTAMP(6) FROM stats WHERE Type=50000 AND Instance=@CharacterId AND StatId=5 AND StatValue<>0 "
                + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "INSERT INTO org_online_meta (id_org,last_updated) "
                + "SELECT StatValue, UTC_TIMESTAMP(6) FROM stats WHERE Type=50000 AND Instance=@CharacterId AND StatId=5 AND StatValue<>0 "
                + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)",
                new { CharacterId = id },
                transaction);
            if (org != null)
            {
                connection.Execute(
                    "INSERT INTO character_bio_meta (id_char,last_updated) "
                    + "SELECT Instance, UTC_TIMESTAMP(6) FROM stats WHERE Type=50000 AND StatId=5 AND StatValue=@OrgId "
                    + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)",
                    new { OrgId = org.Id },
                    transaction);
                connection.Execute(
                    "INSERT INTO org_stats_meta (id_org,last_updated) VALUES (@OrgId,UTC_TIMESTAMP(6)) "
                    + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)",
                    new { OrgId = org.Id },
                    transaction);
                connection.Execute(
                    "INSERT INTO org_online_meta (id_org,last_updated) VALUES (@OrgId,UTC_TIMESTAMP(6)) "
                    + "ON DUPLICATE KEY UPDATE last_updated=VALUES(last_updated)",
                    new { OrgId = org.Id },
                    transaction);

                // What to do if the leader deletes himself?
                // Lets remove the org for now, later on should it switch to secondhighest char in org?
                OrganizationDao.Instance.Delete(org.Id, connection, transaction);

                // Remove the org's Stat from the other characters in the org too
                StatDao.Instance.Delete(
                    new { StatValue = org.Id, StatId = (int)StatIds.clan },
                    connection,
                    transaction);
            }

            // empty this characters inventory (items and instanced items)
            ItemDao.Instance.Delete(new { ContainerType = id }, connection, transaction);
            InstancedItemDao.Instance.Delete(new { ContainerType = id }, connection, transaction);

            // delete received-message history owned by this character
            ReceivedMessagesDao.Instance.Delete(new { PlayerId = id }, connection, transaction);

            // delete characters stats
            StatDao.Instance.Delete(new { Type = 50000, Instance = id }, connection, transaction);

            // delete character-owned mission state
            connection.Execute(
                "DELETE FROM missionflags WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM missionstates WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM missionobjectiveprogress WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM missionobjectiveobservations WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM missionrewardledger WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);

            // delete other character-owned runtime state
            connection.Execute(
                "DELETE FROM characterstimers WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM charactersactivenanos WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM charactersmeshs WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM charactersuploadednanos WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM charactersperks WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM characterperklocks WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM characternanolinelocks WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM characterpetnames WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
            connection.Execute(
                "DELETE FROM characterresearch WHERE CharacterId=@CharacterId",
                new { CharacterId = id },
                transaction);
        }

        /// <summary>
        /// Does the Character exist
        /// </summary>
        /// <param name="name">
        /// Name of the Character
        /// </param>
        /// <returns>
        /// returns 1 if it exists
        /// </returns>
        public bool ExistsByName(string name)
        {
            return DatabaseDaoFactory.CreateCharacterDao().LoadByName(name) != null;
        }

        /// <summary>
        /// Load all characters for a specific user
        /// </summary>
        /// <param name="username">
        /// Name of the user
        /// </param>
        /// <returns>
        /// Collection of DBCharacter
        /// </returns>
        public IEnumerable<DBCharacter> GetAllForUser(string username)
        {
            return Instance.GetAll(new { Username = username });
        }

        /// <summary>
        /// Load a specific Character by name
        /// </summary>
        /// <param name="name">
        /// Name of the Character
        /// </param>
        /// <returns>
        /// DBCharacter object or null
        /// </returns>
        public DBCharacter GetByCharName(string name)
        {
            return Instance.GetAll(new { Name = name }).FirstOrDefault();
        }

        /// <summary>
        /// Get the name of a character by id
        /// </summary>
        /// <param name="characterId">
        /// Id of the Character
        /// </param>
        /// <returns>
        /// Name of the Character or string.Empty
        /// </returns>
        public string GetCharacterNameById(int characterId)
        {
            return DatabaseDaoFactory.CreateCharacterDao().LoadById(characterId)?.Name ?? string.Empty;
        }

        /// <summary>
        /// </summary>
        /// <param name="userName">
        /// </param>
        /// <param name="characterId">
        /// </param>
        /// <returns>
        /// </returns>
        public bool IsCharacterOnAccount(string userName, uint characterId)
        {
            return DatabaseDaoFactory.CreateCharacterDao().IsOwnedByAccount(userName, characterId);
        }

        /// <summary>
        /// </summary>
        /// <param name="characterId">
        /// </param>
        /// <param name="buddyId">
        /// </param>
        public void RemoveBuddy(int characterId, int buddyId)
        {
            DBCharacter character = this.Get(characterId);
            if (character != null)
            {
                // remove the buddy from the character 
                character.RemoveBuddy(buddyId);

                // saves to the database
                // parameters.Add("BuddyList", character.BuddyList); Obsolete, RemoveBuddy removes from character object already

                // CAUTION
                // This could lead to a nasty multithreading issue
                // RemoveBuddy reads, char logs (and saves) out and RemoveBuddy saves over it again
                // this.Save(character, character);

                // New:
                this.Save(character, new { character.BuddyList, character.Id });
            }
        }

        /// <summary>
        /// Returns a List of logged in characters.
        /// </summary>
        /// <param name="">
        /// </param>
        /// <returns>
        /// long count
        /// </returns>
        public List<DBCharacter> GetLoggedInCharacters()
        {
            IEnumerable <DBCharacter> a = this.GetWhere(new { Online = 1 });
            List<DBCharacter> list = new List<DBCharacter>();

            list = a.ToList();
            return list;
        }

        /// <summary>
        /// </summary>
        /// <param name="charId">
        /// </param>
        /// <param name="pfType">
        /// </param>
        /// <param name="pfNum">
        /// </param>
        /// <param name="connection">
        /// </param>
        /// <param name="transaction">
        /// </param>
        public void SetPlayfield(
            int charId,
            int pfType,
            int pfNum,
            IDbConnection connection = null,
            IDbTransaction transaction = null)
        {
            // TODO: extend character table for GameServerId, SgId and playfield type
            int rowsAffected = Instance.Save(
                new DBCharacter(),
                // completely empty one is enough here, parameters have higher priority
                new { Playfield = pfNum, Id = charId },
                connection,
                transaction);

            // should ensure that rowsAffected == 1 otherwise ???
        }

        /// <summary>
        /// Check if character (id) is online
        /// </summary>
        /// <param name="id">
        /// Id of the character
        /// </param>
        /// <returns>
        /// </returns>
        public int IsOnline(int id)
        {
            return DatabaseDaoFactory.CreateCharacterDao().LoadById(id)?.Online ?? 0;
        }

        /// <summary>
        /// </summary>
        /// <param name="id">
        /// </param>
        public void SetOffline(int id)
        {
            DatabaseDaoFactory.CreateCharacterDao().MarkOffline(id);
        }

        /// <summary>
        /// Set online flag in table
        /// </summary>
        /// <param name="id">
        /// Id of the character
        /// </param>
        public void SetOnline(int id)
        {
            DatabaseDaoFactory.CreateCharacterDao().MarkOnline(id);
        }
    }
}
