#nullable enable

namespace AORebirth.Database.Domain.Accounts
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using AORebirth.Interfaces.Persistence.Accounts;
    using AORebirth.Interfaces.Persistence.Characters;

    using Dapper;
    using MySqlConnector;

    public sealed class MySqlAccountSanctionRepository : IAccountSanctionRepository
    {
        /// <summary>The columns stored as text are capped by the table; longer input is cut, never refused.</summary>
        public const int MaxIssuerLength = 64;

        public const int MaxReasonLength = 255;

        const string ActiveSanction =
            "s.LiftedAtUtc IS NULL AND (s.EndsAtUtc IS NULL OR s.EndsAtUtc > UTC_TIMESTAMP(6))";

        const string SelectSanction =
            "SELECT s.SanctionId AS Id, l.Username AS Account, s.IssuedAtUtc, s.EndsAtUtc, s.IssuedBy, s.Reason, "
            + "s.LiftedAtUtc, s.LiftedBy, s.LiftReason FROM account_sanctions s INNER JOIN login l ON l.Id=s.AccountId ";

        private readonly Func<MySqlConnection> connectionFactory;
        private readonly int characterType;
        private readonly int levelStatId;
        private readonly int professionStatId;

        public MySqlAccountSanctionRepository(
            Func<MySqlConnection> connectionFactory, int characterType, int levelStatId, int professionStatId)
        {
            this.connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
            this.characterType = characterType;
            this.levelStatId = levelStatId;
            this.professionStatId = professionStatId;
        }

        private MySqlConnection Open()
        {
            var connection = connectionFactory();
            try
            {
                connection.Open();
                return connection;
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }

        public AccountSanction? Issue(string account, long? seconds, string issuedBy, string reason)
        {
            using MySqlConnection connection = Open();
            int rows = connection.Execute(
                "INSERT INTO account_sanctions (AccountId, IssuedAtUtc, EndsAtUtc, IssuedBy, Reason) "
                + "SELECT Id, UTC_TIMESTAMP(6), IF(@Seconds IS NULL, NULL, DATE_ADD(UTC_TIMESTAMP(6), INTERVAL @Seconds SECOND)), "
                + "@IssuedBy, @Reason FROM login WHERE Username=@Account LIMIT 1",
                new { Account = account, Seconds = seconds, IssuedBy = Cap(issuedBy, MaxIssuerLength), Reason = Cap(reason, MaxReasonLength) });
            if (rows == 0)
                return null;

            long id = connection.Query<long>("SELECT LAST_INSERT_ID()").Single();
            return Map(connection.Query<Row>(SelectSanction + "WHERE s.SanctionId=@Id", new { Id = id }).Single());
        }

        public SanctionLift Lift(string account, string liftedBy, string reason)
        {
            using MySqlConnection connection = Open();
            using MySqlTransaction transaction = connection.BeginTransaction();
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
            using MySqlConnection connection = Open();
            return connection.Query<Row>(
                    SelectSanction + "WHERE l.Username=@Account ORDER BY s.SanctionId DESC LIMIT @Limit",
                    new { Account = account, Limit = Math.Max(1, Math.Min(500, limit)) })
                .Select(Map)
                .ToArray();
        }

        public IReadOnlyList<AccountBlock> Blocked(IReadOnlyCollection<string> accounts)
        {
            if (accounts.Count == 0)
                return Array.Empty<AccountBlock>();

            using MySqlConnection connection = Open();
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

        public AccountDetails? Details(string account)
        {
            using MySqlConnection connection = Open();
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
            using MySqlConnection connection = Open();
            return connection.Query<string?>(
                "SELECT Username FROM login WHERE Username=@Account LIMIT 1", new { Account = account }).SingleOrDefault();
        }

        public string? FindAccountOfCharacter(string characterName)
        {
            using MySqlConnection connection = Open();
            return connection.Query<string?>(
                "SELECT Username FROM characters WHERE Name=@Name LIMIT 1", new { Name = characterName }).SingleOrDefault();
        }

        static string Cap(string? text, int length)
        {
            string value = (text ?? string.Empty).Trim();
            return value.Length <= length ? value : value.Substring(0, length);
        }

        static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

        static DateTime? Utc(DateTime? value) => value == null ? (DateTime?)null : Utc(value.Value);

        static AccountSanction Map(Row row) => new AccountSanction(row.Id, row.Account, Utc(row.IssuedAtUtc), Utc(row.EndsAtUtc), row.IssuedBy,
            row.Reason, Utc(row.LiftedAtUtc), row.LiftedBy, row.LiftReason);

        sealed class Row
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

        sealed class LoginRow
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

        sealed class BlockRow
        {
            public string Account { get; set; } = string.Empty;

            public int Flags { get; set; }

            public long Permanent { get; set; }

            public DateTime? EndsAtUtc { get; set; }
        }
    }
}
