namespace AORebirth.Interfaces.Persistence.Characters
{
    using System;
    using System.Collections.Generic;

    /// <summary>Composite progression effects within an existing mission transaction's stat-ledger boundary.</summary>
    public interface ICharacterProgressionTransaction
    {
        void SaveCharacterProgression(WorldKillXpMutation progression);
    }

    /// <summary>
    /// Authoritative storage operations used by full gameplay hydration and character/item saves.
    /// Directory/admission ownership remains ICharacterDao. Callers serialize current-session
    /// snapshots and mutations under their existing persistence ownership before invoking writes.
    /// Compound methods commit once; they never acknowledge or replay an indeterminate commit.
    /// </summary>
    public interface ICharacterPersistenceDao
    {
        CharacterStateData LoadCharacter(int characterId);
        IList<CharacterStatData> LoadStats(int characterId);

        /// <summary>Queues an overlapping kill award in its own transaction. Retry only after a definite rollback.</summary>
        void EnqueueWorldKillXp(Guid operationId, IReadOnlyList<WorldKillXpAward> awards);

        /// <summary>Persist a direct leveling award for recovery only if it is the next award for this owner.</summary>
        WorldKillXpPending EnqueueArmorProgression(Guid operationId, int characterId, WorldKillXpMutation mutation,
            Func<bool> ownsCharacter);

        IReadOnlyList<WorldKillXpPending> LoadPendingWorldKillXp(int characterId);

        /// <summary>Waits for any previous owner's in-flight progression commit before loading a character.</summary>
        void SynchronizeWorldKillXp(int characterId);

        /// <summary>Writes progression and consumes the exact pending head in the same transaction.</summary>
        bool TryApplyWorldKillXp(WorldKillXpPending expected, WorldKillXpMutation mutation, Func<bool> ownsCharacter);

        /// <summary>The organizations row for an org id (stats Clan), or null when none exists.</summary>
        PersistedOrganizationData LoadOrganization(int organizationId);
        /// <summary>True when another organization already uses this name (case-insensitive).</summary>
        bool IsOrganizationNameTaken(string name, int exceptOrganizationId);
        /// <summary>Updates one text column of the organizations row.</summary>
        void SaveOrganizationText(int organizationId, OrganizationTextField field, string value);
        /// <summary>
        /// Creates an organization in one transaction: checks, under lock, that the name is free, that no member has a Clan
        /// stat and that every member's stored Side equals the leader's; then inserts the organizations row and stores Clan
        /// for every member and ClanLevel (<paramref name="leaderRank"/> for the leader, <paramref name="memberRank"/> for the others).
        /// <paramref name="memberIds"/> includes the leader.
        /// </summary>
        PersistedOrganizationCreateResult CreateOrganization(string name, int leaderId, IList<int> memberIds, int leaderRank, int memberRank);
        /// <summary>
        /// Sets organizations.GovernmentForm and, in the same transaction, resets the rank stat (ClanLevel) of every
        /// member except the leader to <paramref name="lowestRank"/>.
        /// </summary>
        void SaveOrganizationGoverningForm(int organizationId, int governingForm, int leaderId, int lowestRank);
        void SaveOrganizationRank(int characterId, int rank);
        /// <summary>Stores the organization membership (Clan stat) of one character, inserting the stat row when missing.</summary>
        void SaveOrganizationMembership(int characterId, int organizationId);
        void SaveOrganizationLeader(int organizationId, int leaderId);
        /// <summary>Stores the organization tax (whole credits, zero or positive).</summary>
        void SaveOrganizationTax(int organizationId, int tax);
        /// <summary>Organization invite lockout for this character, or null when none exists.</summary>
        PersistedOrgLockoutData LoadOrgLockout(int characterId);
        /// <summary>Inserts or updates the organization lockout row of this character.</summary>
        void SaveOrgLockout(int characterId, string characterName, long secondsRemaining);
        /// <summary>Played time and creation time of this character, or null when no row exists.</summary>
        PersistedCharacterPlayedBornData LoadCharacterPlayedBorn(int characterId);
        /// <summary>Inserts or updates the played time; the creation time is kept once recorded.</summary>
        void SaveCharacterPlayedBorn(int characterId, string characterName, long playedSeconds, long? createdAtUnix);
        /// <summary>Tax schedule of this member (org_member_tax row), or null when none is stored.</summary>
        PersistedOrgMemberTaxData LoadOrgMemberTax(int characterId);
        /// <summary>Inserts or updates the tax schedule row of this member.</summary>
        void SaveOrgMemberTax(int characterId, PersistedOrgMemberTaxData data);
        /// <summary>
        /// Stores one Anarchism kick request under the organizations row lock. Quorum is memberQuorum for a member
        /// target and leaderQuorum for the leader; when reached, the stored requests of that target are deleted.
        /// </summary>
        PersistedAnarchistKickResult RecordAnarchistKick(int organizationId, int kickedId, string kickedName, int kickerId, string kickerName, int memberQuorum, int leaderQuorum);
        /// <summary>Moves credits between one character's Cash and the organization Bank under the organization lock.</summary>
        PersistedOrganizationBankResult TransferOrganizationBank(int organizationId, int characterId, bool deposit, long amount, long bankCap, long cashCap);
        /// <summary>
        /// Starts an organization vote under the organization lock. Refused while a vote is Active or while the last
        /// Finished/Stopped vote closed less than <paramref name="cooldownSeconds"/> before <paramref name="startedUnix"/>.
        /// The electorate snapshot is stored with the vote.
        /// </summary>
        PersistedOrgVoteStartResult StartOrganizationVote(int organizationId, int starterId, string description, int durationMinutes,
            IList<string> choices, IList<int> electorateIds, long startedUnix, long endsUnix, long cooldownSeconds);
        /// <summary>The Active vote of the organization, or else its latest Finished vote; null when none. Stopped votes are never returned.</summary>
        PersistedOrgVoteData? LoadShownOrganizationVote(int organizationId);
        /// <summary>Full vote with choices and electorate, or null when no row exists.</summary>
        PersistedOrgVoteData? LoadOrganizationVote(int voteId);
        /// <summary>Ids of Active votes whose deadline has passed.</summary>
        IList<int> LoadDueActiveVoteIds(long nowUnix);
        /// <summary>Records one vote of an eligible member that has not voted yet, while the vote is Active and open.</summary>
        OrgVoteCastOutcome CastOrganizationVote(int voteId, int characterId, int choiceNo, long nowUnix);
        /// <summary>Moves an Active vote to Finished or Stopped. Returns false when it was no longer Active.</summary>
        bool CloseOrganizationVote(int voteId, string status, string? stopReason, long nowUnix);
        /// <summary>Clears Clan and ClanLevel, sets SocialStatus to the orgless value and deletes the tax row of one character.</summary>
        void ClearOrganizationMembership(int characterId);
        /// <summary>Character ids whose Clan stat equals the organization id.</summary>
        IList<int> LoadOrganizationMemberIds(int organizationId);
        /// <summary>Organization id of one character (stored Clan stat), 0 when orgless.</summary>
        int LoadOrganizationId(int characterId);
        /// <summary>Clears the membership of every member, deletes their tax rows and the organizations row in one transaction.</summary>
        void DisbandOrganization(int organizationId);
        IList<PersistedItemData> LoadCarriedItems(int characterId);
        IList<PersistedItemData> LoadBankItems(int characterId);
        IList<PersistedItemData> LoadContainerItems(int containerInstanceId);
        /// <summary>The contents of several containers in one query (bags kept in the bank, read without opening them).</summary>
        IList<PersistedItemData> LoadContainerItems(IList<int> containerInstanceIds);
        IDictionary<int, string> LoadItemNames();
        IList<int> LoadUploadedNanos(int characterId);
        IList<PersistedActiveNanoData> LoadActiveNanos(int characterId);
        IList<PersistedSkillLockData> LoadSkillLocks(int characterId);
        /// <summary>Trained perk ids (charactersperks.PacketId).</summary>
        IList<int> LoadTrainedPerks(int characterId);
        /// <summary>Replaces the character's trained perk ids in one transaction.</summary>
        void SaveTrainedPerks(int characterId, IList<int> perkIds);
        /// <summary>LockPerk cooldowns (characterperklocks).</summary>
        IList<PersistedPerkLockData> LoadPerkLocks(int characterId);
        /// <summary>Replaces the character's perk locks in one transaction.</summary>
        void SavePerkLocks(int characterId, IList<PersistedPerkLockData> perkLocks);
        /// <summary>Nano line cooldowns (characternanolinelocks).</summary>
        IList<PersistedNanoLineLockData> LoadNanoLineLocks(int characterId);
        /// <summary>Replaces the character's nano line locks in one transaction.</summary>
        void SaveNanoLineLocks(int characterId, IList<PersistedNanoLineLockData> nanoLineLocks);
        /// <summary>Pet names per pet type (characterpetnames).</summary>
        IList<PersistedPetNameData> LoadPetNames(int characterId);
        /// <summary>Replaces the character's pet names in one transaction.</summary>
        void SavePetNames(int characterId, IList<PersistedPetNameData> petNames);
        /// <summary>Personal research tiers in progress (characterresearch).</summary>
        IList<PersistedResearchData> LoadResearch(int characterId);
        /// <summary>Replaces the character's research progress in one transaction.</summary>
        void SaveResearch(int characterId, IList<PersistedResearchData> research);

        /// <summary>Compose progression writes using this DAO's existing transaction, including research and leveling armor.</summary>
#if NETCOREAPP3_0_OR_GREATER
        void SaveProgression(int characterId, WorldKillXpMutation mutation)
            => throw new NotSupportedException("This persistence owner does not support a composite progression write.");
#else
        // The .NET Framework capture tools reference this contract. That runtime requires an abstract member.
        void SaveProgression(int characterId, WorldKillXpMutation mutation);
#endif
        int LeaseItemInstanceIds(int count);
        void SaveLocation(CharacterStateData character, int online);
        void SaveSnapshot(CharacterStateData character, int online, IList<CharacterStatData> stats);
        void SaveStats(int characterId, IList<CharacterStatData> stats);
        /// <summary>
        /// Online write-behind checkpoint. Locks the character row and writes only while it is still
        /// marked online, so a checkpoint can never land after the logout snapshot; returns false when
        /// skipped. A null <paramref name="location"/> leaves the stored location untouched. Never writes Online.
        /// </summary>
        bool SaveOnlineCheckpoint(int characterId, CharacterStateData location, IList<CharacterStatData> stats);
        void InsertItem(PersistedItemData item);
        void UpdateItemLocation(ItemLocationData location);
        void SaveItemLocations(IList<PersistedItemData> inserts, IList<ItemLocationData> locations);
        /// <summary>
        /// <paramref name="activeNanos"/> null means NCU did not change and must not be touched;
        /// a non-null list (including an empty one) replaces the character's stored NCU.
        /// <paramref name="skillLocks"/> follows the same rule for the character's skill locks.
        /// </summary>
        void SaveInventoryAndUploadedNanos(int characterId, IList<PersistedItemData> inserts,
            IList<ItemLocationData> locations, IList<int> uploadedNanoIds,
            IList<PersistedActiveNanoData>? activeNanos = null,
            IList<PersistedSkillLockData>? skillLocks = null);
        void CommitInventoryMutation(CharacterInventoryMutationData mutation);
        // Retains the existing item/credit boundary; this does not implement a new trade feature.
        void CommitItemCredits(ItemCreditMutationData mutation);
        // Retains active-nano/base-stat coupling without moving gameplay nano policy into storage.
        void CommitActiveNanos(IList<CharacterActiveNanoData> characters);
    }

    /// <summary>COMMIT was attempted but its durable outcome was not acknowledged. Never blindly retry.</summary>
    public sealed class CharacterPersistenceCommitOutcomeUnknownException : Exception
    {
        public CharacterPersistenceCommitOutcomeUnknownException(Exception inner)
            : base("Character persistence commit outcome is unknown; authoritative reload is required.", inner) { }
    }
}
