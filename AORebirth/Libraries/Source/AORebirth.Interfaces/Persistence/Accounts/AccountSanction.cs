#nullable enable

namespace AORebirth.Interfaces.Persistence.Accounts
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Interfaces.Persistence.Characters;

    /// <summary>
    /// One account_sanctions row. <see cref="EndsAtUtc"/> null is a permanent ban, otherwise a suspension. It blocks
    /// login while <see cref="LiftedAtUtc"/> is null and it has not ended.
    /// </summary>
    public sealed class AccountSanction
    {
        public AccountSanction(long id, string account, DateTime issuedAtUtc, DateTime? endsAtUtc, string issuedBy, string reason, DateTime? liftedAtUtc, string? liftedBy, string? liftReason)
        {
            Id = id;
            Account = account;
            IssuedAtUtc = issuedAtUtc;
            EndsAtUtc = endsAtUtc;
            IssuedBy = issuedBy;
            Reason = reason;
            LiftedAtUtc = liftedAtUtc;
            LiftedBy = liftedBy;
            LiftReason = liftReason;
        }

        public long Id { get; }
        public string Account { get; }
        public DateTime IssuedAtUtc { get; }
        public DateTime? EndsAtUtc { get; }
        public string IssuedBy { get; }
        public string Reason { get; }
        public DateTime? LiftedAtUtc { get; }
        public string? LiftedBy { get; }
        public string? LiftReason { get; }
        public bool Permanent => EndsAtUtc == null;

        public bool IsActive(DateTime nowUtc) => LiftedAtUtc == null && (EndsAtUtc == null || EndsAtUtc > nowUtc);
    }

    /// <summary>
    /// An account that may not log in: <see cref="EndsAtUtc"/> is when its last active suspension ends, or null when it
    /// is banned (a permanent sanction, or a nonzero legacy login.Flags).
    /// </summary>
    public readonly struct AccountBlock
    {
        public AccountBlock(string account, DateTime? endsAtUtc)
        {
            Account = account;
            EndsAtUtc = endsAtUtc;
        }

        public string Account { get; }
        public DateTime? EndsAtUtc { get; }
    }

    /// <summary>What a lift found: whether the account exists, the sanctions lifted, and whether a legacy Flags ban was cleared.</summary>
    public readonly struct SanctionLift
    {
        public SanctionLift(bool accountFound, int lifted, bool legacyFlagsCleared)
        {
            AccountFound = accountFound;
            Lifted = lifted;
            LegacyFlagsCleared = legacyFlagsCleared;
        }

        public bool AccountFound { get; }
        public int Lifted { get; }
        public bool LegacyFlagsCleared { get; }
    }

    /// <summary>A login account, for <c>.account info</c>.</summary>
    public sealed class AccountDetails
    {
        public AccountDetails(int id, string account, DateTime created, string email, int gmLevel, int expansions, int allowedCharacters, int flags, IReadOnlyList<AccountCharacter> characters)
        {
            Id = id;
            Account = account;
            Created = created;
            Email = email;
            GmLevel = gmLevel;
            Expansions = expansions;
            AllowedCharacters = allowedCharacters;
            Flags = flags;
            Characters = characters;
        }

        public int Id { get; }
        public string Account { get; }
        public DateTime Created { get; }
        public string Email { get; }
        public int GmLevel { get; }
        public int Expansions { get; }
        public int AllowedCharacters { get; }
        public int Flags { get; }
        public IReadOnlyList<AccountCharacter> Characters { get; }
    }
}
