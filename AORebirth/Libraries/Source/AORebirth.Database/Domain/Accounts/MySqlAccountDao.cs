namespace AORebirth.Database.Domain.Accounts
{
    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Linq;

    using AORebirth.Interfaces.Persistence.Accounts;
    using AORebirth.Interfaces.Persistence.Characters;

    using Dapper;

    /// <summary>
    /// MySQL-only game-account and sanction persistence. Single writes autocommit.
    /// Lifting sanctions and clearing a legacy ban share one transaction.
    /// </summary>
    public sealed partial class MySqlAccountDao : IAccountDao
    {
        private const string AccountColumns =
            "Id AS AccountId, CreationDate, Email, FirstName, LastName, Username, "
            + "Password AS PasswordHash, AllowedCharacters, Flags, AccountFlags, Expansions, GM AS GmLevel";

        /// <summary>The columns stored as text are capped by the table; longer input is cut, never refused.</summary>
        public const int MaxIssuerLength = 64;

        public const int MaxReasonLength = 255;

        private const string ActiveSanction =
            "s.LiftedAtUtc IS NULL AND (s.EndsAtUtc IS NULL OR s.EndsAtUtc > UTC_TIMESTAMP(6))";

        private const string SelectSanction =
            "SELECT s.SanctionId AS Id, l.Username AS Account, s.IssuedAtUtc, s.EndsAtUtc, s.IssuedBy, s.Reason, "
            + "s.LiftedAtUtc, s.LiftedBy, s.LiftReason FROM account_sanctions s INNER JOIN login l ON l.Id=s.AccountId ";

        private readonly Func<IDbConnection> connectionFactory;

        /// <summary>Explicit connection seam following the mission DAO pattern; each returned connection is owned.</summary>
        public MySqlAccountDao(Func<IDbConnection> connectionFactory)
        {
            if (connectionFactory == null)
            {
                throw new ArgumentNullException("connectionFactory");
            }

            this.connectionFactory = connectionFactory;
        }

        public GameAccountAuthenticationData LoadForAuthentication(string username)
        {
            const string Sql =
                "SELECT Id AS AccountId, Username, Password AS PasswordHash, AllowedCharacters, "
                + "Flags, AccountFlags, Expansions, GM AS GmLevel FROM login WHERE Username=@Username";
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Query<GameAccountAuthenticationData>(Sql, new { Username = username }).FirstOrDefault();
            }
        }

        public GameAccountData LoadByUsername(string username)
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                return QueryAccount(connection, username);
            }
        }

        public GameAccountLookupResult LoadByCharacterId(int characterId)
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                // Materialize a row rather than a scalar so null Username is not confused with no character.
                CharacterAccountName row = connection.Query<CharacterAccountName>(
                    "SELECT Username FROM characters WHERE Id=@CharacterId",
                    new { CharacterId = characterId }).SingleOrDefault();
                if (row == null)
                {
                    return new GameAccountLookupResult(GameAccountLookupStatus.CharacterNotFound, null, null);
                }

                if (string.IsNullOrEmpty(row.Username))
                {
                    return new GameAccountLookupResult(GameAccountLookupStatus.CharacterUsernameMissing, row.Username, null);
                }

                // Deliberately no transaction/snapshot guarantee; account lookup remains read-only.
                GameAccountData account = QueryAccount(connection, row.Username);
                return new GameAccountLookupResult(
                    account == null ? GameAccountLookupStatus.AccountNotFound : GameAccountLookupStatus.Found,
                    row.Username,
                    account);
            }
        }

        public long CountRegisteredAccounts()
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Query<long>("SELECT COUNT(*) FROM login").Single();
            }
        }

        public bool UsernameExists(string username)
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Query<int>(
                    "SELECT Id FROM login WHERE Username=@Username", new { Username = username }).Count() == 1;
            }
        }

        public int CreateGameAccount(NewGameAccountData account)
        {
            if (account == null)
            {
                throw new ArgumentNullException("account");
            }

            const string Sql =
                "INSERT INTO login (CreationDate, Email, FirstName, LastName, Username, Password, "
                + "AllowedCharacters, Flags, AccountFlags, Expansions, GM) VALUES "
                + "(@CreationDate, @Email, @FirstName, @LastName, @Username, @PasswordHash, "
                + "@AllowedCharacters, @Flags, @AccountFlags, @Expansions, @GmLevel)";
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Execute(Sql, new
                {
                    CreationDate = DateTime.Now,
                    account.Email,
                    account.FirstName,
                    account.LastName,
                    account.Username,
                    account.PasswordHash,
                    account.AllowedCharacters,
                    account.Flags,
                    account.AccountFlags,
                    account.Expansions,
                    account.GmLevel
                });
            }
        }

        public int ChangePassword(string username, string passwordHash)
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Execute(
                    "UPDATE login SET password=@PasswordHash WHERE Username=@Username LIMIT 1",
                    new { Username = username, PasswordHash = passwordHash });
            }
        }

        public int SetExpansions(string username, int expansions)
        {
            using (IDbConnection connection = this.OpenConnection())
            {
                return connection.Execute(
                    "UPDATE login SET Expansions=@Expansions WHERE Username=@Username",
                    new { Username = username, Expansions = expansions });
            }
        }

        private static GameAccountData QueryAccount(IDbConnection connection, string username)
        {
            return connection.Query<GameAccountData>(
                "SELECT " + AccountColumns + " FROM login WHERE Username=@Username",
                new { Username = username }).FirstOrDefault();
        }

        private IDbConnection OpenConnection()
        {
            IDbConnection connection = this.connectionFactory();
            if (connection == null)
            {
                throw new InvalidOperationException("Account connection factory returned null.");
            }

            try
            {
                if (connection.State == ConnectionState.Closed)
                {
                    connection.Open();
                }

                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        private sealed class CharacterAccountName
        {
            public string Username { get; set; }
        }

#nullable enable
        public AccountSanction? Issue(string account, long? seconds, string issuedBy, string reason)
        {
            using IDbConnection connection = this.OpenConnection();
            int rows = connection.Execute(
                "INSERT INTO account_sanctions (AccountId, IssuedAtUtc, EndsAtUtc, IssuedBy, Reason) "
                + "SELECT Id, UTC_TIMESTAMP(6), IF(@Seconds IS NULL, NULL, DATE_ADD(UTC_TIMESTAMP(6), INTERVAL @Seconds SECOND)), "
                + "@IssuedBy, @Reason FROM login WHERE Username=@Account LIMIT 1",
                new { Account = account, Seconds = seconds, IssuedBy = Cap(issuedBy, MaxIssuerLength), Reason = Cap(reason, MaxReasonLength) });
            if (rows == 0)
                return null;

            long id = connection.Query<long>("SELECT LAST_INSERT_ID()").Single();
            return Map(connection.Query<SanctionRow>(SelectSanction + "WHERE s.SanctionId=@Id", new { Id = id }).Single());
        }

        public SanctionLift Lift(string account, string liftedBy, string reason)
        {
            using IDbConnection connection = this.OpenConnection();
            using IDbTransaction transaction = connection.BeginTransaction();
            int? accountId = connection.Query<int?>(
                "SELECT Id FROM login WHERE Username=@Account LIMIT 1 FOR UPDATE", new { Account = account }, transaction).SingleOrDefault();
            if (accountId == null)
            {
                transaction.Commit();
                return new SanctionLift(false, 0, false);
            }

            int lifted = connection.Execute(
                "UPDATE account_sanctions s SET s.LiftedAtUtc=UTC_TIMESTAMP(6), s.LiftedBy=@LiftedBy, s.LiftReason=@Reason "
                + "WHERE s.AccountId=@AccountId AND " + ActiveSanction,
                new { AccountId = accountId.Value, LiftedBy = Cap(liftedBy, MaxIssuerLength), Reason = Cap(reason, MaxReasonLength) },
                transaction);
            // The pre-ledger account.ban wrote Flags 1; nothing else writes Flags after an account is created.
            int cleared = connection.Execute(
                "UPDATE login SET Flags=0 WHERE Id=@AccountId AND Flags=1", new { AccountId = accountId.Value }, transaction);
            transaction.Commit();
            return new SanctionLift(true, lifted, cleared > 0);
        }

        public IReadOnlyList<AccountSanction> History(string account, int limit)
        {
            using IDbConnection connection = this.OpenConnection();
            return connection.Query<SanctionRow>(
                    SelectSanction + "WHERE l.Username=@Account ORDER BY s.SanctionId DESC LIMIT @Limit",
                    new { Account = account, Limit = Math.Max(1, Math.Min(500, limit)) })
                .Select(Map)
                .ToArray();
        }

        public IReadOnlyList<AccountBlock> Blocked(IReadOnlyCollection<string> accounts)
        {
            if (accounts.Count == 0)
                return Array.Empty<AccountBlock>();

            using IDbConnection connection = this.OpenConnection();
            return connection.Query<BlockRow>(
                    "SELECT l.Username AS Account, l.Flags AS Flags, CAST(SUM(s.SanctionId IS NOT NULL AND s.EndsAtUtc IS NULL) AS SIGNED) AS Permanent, "
                    + "MAX(s.EndsAtUtc) AS EndsAtUtc FROM login l "
                    + "LEFT JOIN account_sanctions s ON s.AccountId=l.Id AND " + ActiveSanction + " "
                    + "WHERE l.Username IN @Accounts GROUP BY l.Id, l.Username, l.Flags "
                    + "HAVING l.Flags<>0 OR COUNT(s.SanctionId) > 0",
                    new { Accounts = accounts.ToArray() })
                .Select(row => new AccountBlock(row.Account,
                    row.Flags != 0 || row.Permanent > 0 || row.EndsAtUtc == null ? (DateTime?)null : Utc(row.EndsAtUtc.Value)))
                .ToArray();
        }

        public AccountDetails? Details(string account, int characterType, int levelStatId, int professionStatId)
        {
            using IDbConnection connection = this.OpenConnection();
            LoginRow? login = connection.Query<LoginRow>(
                "SELECT Id, Username, CreationDate, Email, GM, Expansions, AllowedCharacters, Flags FROM login WHERE Username=@Account LIMIT 1",
                new { Account = account }).SingleOrDefault();
            if (login == null)
                return null;

            // A character's stats are keyed by its CanbeAffected identity.
            AccountCharacter[] characters = connection.Query<AccountCharacter>(
                    "SELECT c.Id, c.Name, c.playfield AS PlayfieldId, CAST(COALESCE(c.Online, 0) AS SIGNED) AS OnlineState, "
                    + "COALESCE(lv.StatValue, 0) AS Level, COALESCE(pr.StatValue, 0) AS Profession FROM characters c "
                    + "LEFT JOIN stats lv ON lv.Type=@Type AND lv.Instance=c.Id AND lv.StatId=@LevelStat "
                    + "LEFT JOIN stats pr ON pr.Type=@Type AND pr.Instance=c.Id AND pr.StatId=@ProfessionStat "
                    + "WHERE c.Username=@Account ORDER BY c.Name",
                    new
                    {
                        Account = login.Username,
                        Type = characterType,
                        LevelStat = levelStatId,
                        ProfessionStat = professionStatId
                    })
                .ToArray();
            return new AccountDetails(login.Id, login.Username, login.CreationDate, login.Email, login.GM, login.Expansions,
                login.AllowedCharacters, login.Flags, characters);
        }

        public string? FindAccount(string account)
        {
            using IDbConnection connection = this.OpenConnection();
            return connection.Query<string?>(
                "SELECT Username FROM login WHERE Username=@Account LIMIT 1", new { Account = account }).SingleOrDefault();
        }

        public string? FindAccountOfCharacter(string characterName)
        {
            using IDbConnection connection = this.OpenConnection();
            return connection.Query<string?>(
                "SELECT Username FROM characters WHERE Name=@Name LIMIT 1", new { Name = characterName }).SingleOrDefault();
        }

        private static string Cap(string? text, int length)
        {
            string value = (text ?? string.Empty).Trim();
            return value.Length <= length ? value : value.Substring(0, length);
        }

        private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        private static DateTime? Utc(DateTime? value) => value == null ? (DateTime?)null : Utc(value.Value);

        private static AccountSanction Map(SanctionRow row) => new AccountSanction(row.Id, row.Account, Utc(row.IssuedAtUtc), Utc(row.EndsAtUtc), row.IssuedBy,
            row.Reason, Utc(row.LiftedAtUtc), row.LiftedBy, row.LiftReason);

        private sealed class SanctionRow
        {
            public long Id { get; set; }

            public string Account { get; set; } = string.Empty;

            public DateTime IssuedAtUtc { get; set; }

            public DateTime? EndsAtUtc { get; set; }

            public string IssuedBy { get; set; } = string.Empty;

            public string Reason { get; set; } = string.Empty;

            public DateTime? LiftedAtUtc { get; set; }

            public string? LiftedBy { get; set; }

            public string? LiftReason { get; set; }
        }

        private sealed class LoginRow
        {
            public int Id { get; set; }

            public string Username { get; set; } = string.Empty;

            public DateTime CreationDate { get; set; }

            public string Email { get; set; } = string.Empty;

            public int GM { get; set; }

            public int Expansions { get; set; }

            public int AllowedCharacters { get; set; }

            public int Flags { get; set; }
        }

        private sealed class BlockRow
        {
            public string Account { get; set; } = string.Empty;

            public int Flags { get; set; }

            public long Permanent { get; set; }

            public DateTime? EndsAtUtc { get; set; }
        }
    }
}
