namespace AORebirth.Interfaces.Persistence.Characters
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.Serialization;

    /// <summary>Existing characters-row gameplay projection. Other character columns are never overwritten.</summary>
    public sealed class CharacterStateData
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string FirstName { get; set; }
        public string LastName { get; set; }
        public int Playfield { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float HeadingW { get; set; }
        public float HeadingX { get; set; }
        public float HeadingY { get; set; }
        public float HeadingZ { get; set; }

        /// <summary>The owning account's login.AccountFlags (read at load; never saved from here).</summary>
        public int AccountFlags { get; set; }

        /// <summary>The owning account's login.GM (read at load; never saved from here).</summary>
        public int GmLevel { get; set; }
    }

    /// <summary>Persisted base value, not an effective value with equipment/nano modifiers applied.</summary>
    public sealed class CharacterStatData
    {
        public int StatId { get; set; }
        public int StatValue { get; set; }
    }

    /// <summary>A kill award after modifiers captured at the kill, in the caller's award order.</summary>
    [DataContract]
    public sealed class WorldKillXpGrant
    {
        public WorldKillXpGrant(bool alien, int earned, int amount, double capPercent, bool countInvader,
            bool? shadowlands = null, bool grey = false)
        {
            Alien = alien;
            Earned = earned;
            Amount = amount;
            CapPercent = capPercent;
            CountInvader = countInvader;
            Shadowlands = shadowlands;
            Grey = grey;
        }

        [DataMember(Name = nameof(Alien), IsRequired = true, Order = 0)]
        public bool Alien { get; private set; }

        [DataMember(Name = nameof(Earned), IsRequired = true, Order = 1)]
        public int Earned { get; private set; }

        [DataMember(Name = nameof(Amount), IsRequired = true, Order = 2)]
        public int Amount { get; private set; }

        [DataMember(Name = nameof(CapPercent), IsRequired = true, Order = 3)]
        public double CapPercent { get; private set; }

        [DataMember(Name = nameof(CountInvader), IsRequired = true, Order = 4)]
        public bool CountInvader { get; private set; }

        /// <summary>Kill-time source classification. Null identifies an older payload whose source was not recorded.</summary>
        [DataMember(Name = nameof(Shadowlands), IsRequired = false, Order = 5)]
        public bool? Shadowlands { get; private set; }

        [DataMember(Name = nameof(Grey), IsRequired = false, Order = 6)]
        public bool Grey { get; private set; }
    }

    public sealed class WorldKillXpAward
    {
        public WorldKillXpAward(int characterId, WorldKillXpGrant[] grants, WorldKillXpMutation? progression = null)
        {
            CharacterId = characterId;
            Grants = grants;
            Progression = progression;
        }

        public int CharacterId { get; }
        public WorldKillXpGrant[] Grants { get; }
        public WorldKillXpMutation? Progression { get; }
    }

    public sealed class WorldKillXpPending
    {
        public WorldKillXpPending(long queueId, Guid operationId, int characterId, WorldKillXpGrant[] grants,
            WorldKillXpMutation? progression = null)
        {
            QueueId = queueId;
            OperationId = operationId;
            CharacterId = characterId;
            Grants = grants;
            Progression = progression;
        }

        public long QueueId { get; }
        public Guid OperationId { get; }
        public int CharacterId { get; }
        public WorldKillXpGrant[] Grants { get; }
        public WorldKillXpMutation? Progression { get; }
    }

    [DataContract]
    public sealed class WorldKillXpPayload
    {
        public WorldKillXpPayload(WorldKillXpGrant[] grants, WorldKillXpMutation progression)
        {
            Grants = grants;
            Progression = progression;
        }

        [DataMember(IsRequired = true)]
        public WorldKillXpGrant[] Grants { get; private set; }
        [DataMember(IsRequired = true)]
        public WorldKillXpMutation Progression { get; private set; }
    }

    /// <summary>The existing character owner's progression writes to commit with one pending award.</summary>
    public sealed class WorldKillXpMutation
    {
        public int? LastLevelGain { get; set; }
        public IList<CharacterStatData> Stats { get; set; } = new List<CharacterStatData>();
        /// <summary>Null keeps current research. A supplied list replaces the complete stored set.</summary>
        public IList<PersistedResearchData>? Research { get; set; }
        /// <summary>Null keeps current trained perks. A supplied list replaces the complete stored set.</summary>
        public IList<int>? TrainedPerks { get; set; }
        public IList<ItemQualityData> Qualities { get; set; } = new List<ItemQualityData>();
    }

    public sealed class PersistedItemData
    {
        public int InstanceId { get; set; }
        public int ContainerType { get; set; }
        public int ContainerInstance { get; set; }
        public int ContainerPlacement { get; set; }
        public int ItemType { get; set; }
        public int LowId { get; set; }
        public int HighId { get; set; }
        public int Quality { get; set; }
        public int StackCount { get; set; }
        public int Source { get; set; }
        public long? ExpiresAtUtcTicks { get; set; }
    }

    public sealed class ItemLocationData
    {
        public int InstanceId { get; set; }
        public int ContainerType { get; set; }
        public int ContainerInstance { get; set; }
        public int ContainerPlacement { get; set; }
        /// <summary>Null preserves the stored count for a location-only operation.</summary>
        public int? StackCount { get; set; }
    }

    public sealed class ItemStackData
    {
        public int InstanceId { get; set; }
        public int ExpectedCount { get; set; }
        public int FinalCount { get; set; }
    }

    /// <summary>A stored item instance whose QL changes in place (a leveling item following its wearer's level).</summary>
    public sealed class ItemQualityData
    {
        public int InstanceId { get; set; }
        public int ExpectedQuality { get; set; }
        public int FinalQuality { get; set; }
    }

    public sealed class WorldCorpseOpenClaim
    {
        public int Playfield { get; set; }
        public int Instance { get; set; }
        public int Id { get; set; }
        public int Credits { get; set; }
        public DateTime NowUtc { get; set; }
    }

    /// <summary>A previous open already committed the cash claim, possibly before an interrupted response.</summary>
    public sealed class WorldCorpseAlreadyOpenedException : InvalidOperationException
    {
        public WorldCorpseAlreadyOpenedException() : base("The durable corpse's cash has already been claimed.") { }
    }

    public sealed class CharacterInventoryMutationData
    {
        public int CharacterId { get; set; }
        /// <summary>Exact durable source rows to lock and compare before moving a shared persisted container item.</summary>
        public IList<PersistedItemData> ExpectedSources { get; set; } = new List<PersistedItemData>();
        public IList<PersistedItemData> Inserts { get; set; } = new List<PersistedItemData>();
        public IList<ItemLocationData> Locations { get; set; } = new List<ItemLocationData>();
        public IList<ItemStackData> Stacks { get; set; } = new List<ItemStackData>();
        public IList<ItemQualityData> Qualities { get; set; } = new List<ItemQualityData>();
        public IList<int> UploadedNanoIds { get; set; } = new List<int>();
        public IList<CharacterStatData> FinalStats { get; set; } = new List<CharacterStatData>();
        public WorldCorpseOpenClaim? WorldCorpseOpen { get; set; }
        public IList<int> EmptyContainersBeforeRetire { get; set; } = new List<int>();
    }

    public sealed class CharacterCreditData
    {
        public int CharacterId { get; set; }
        public int Cash { get; set; }
        public IList<int> UploadedNanoIds { get; set; } = new List<int>();

        /// <summary>Other currency stats (a VP shop's Victory Points) written in the same transaction as the cash.</summary>
        public IList<CharacterStatData> Currencies { get; set; } = new List<CharacterStatData>();
    }

    public sealed class ItemCreditMutationData
    {
        public IList<PersistedItemData> Inserts { get; set; } = new List<PersistedItemData>();
        public IList<ItemLocationData> Locations { get; set; } = new List<ItemLocationData>();
        public IList<CharacterCreditData> Characters { get; set; } = new List<CharacterCreditData>();
    }

    public sealed class PersistedActiveNanoData
    {
        public int NanoId { get; set; }
        public int Strain { get; set; }
        public int NanoInstance { get; set; }
        public int DurationCentiseconds { get; set; }
        public long ExpiresAtUtcTicks { get; set; }
    }

    public sealed class PersistedSkillLockData
    {
        public int StatId { get; set; }
        public long ExpiresAtUtcTicks { get; set; }
    }

    /// <summary>One LockPerk cooldown: perk id (charactersperks.PacketId) and absolute UTC expiry.</summary>
    public sealed class PersistedPerkLockData
    {
        public int PerkId { get; set; }
        public long ExpiresAtUtcTicks { get; set; }
    }

    /// <summary>One organizations row with its leader's character name (stats Clan = Id).</summary>
    public sealed class PersistedOrganizationData
    {
        public int Id { get; set; }
        public DateTime Creation { get; set; }
        public string Name { get; set; } = string.Empty;
        public int LeaderId { get; set; }
        public string LeaderName { get; set; } = string.Empty;
        public int GovernmentForm { get; set; }
        public string Description { get; set; } = string.Empty;
        public string Objective { get; set; } = string.Empty;
        public string History { get; set; } = string.Empty;
        public long Tax { get; set; }
        public long Bank { get; set; }
        public int CityId { get; set; }
    }

    /// <summary>The editable text columns of the organizations table.</summary>
    public enum OrganizationTextField
    {
        Name,
        Description,
        Objective,
        History
    }

    /// <summary>One /pet rename
    public sealed class PersistedPetNameData
    {
        public int PetType { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>One nano line cooldown: the locked nano strain (stat 75) and absolute UTC expiry.</summary>
    public sealed class PersistedNanoLineLockData
    {
        public int NanoStrain { get; set; }
        public long ExpiresAtUtcTicks { get; set; }
    }

    /// <summary>One personal research tier in progress: its research (perk) id and the research XP it still needs.</summary>
    public sealed class PersistedResearchData
    {
        public int ResearchId { get; set; }
        public int RemainingXp { get; set; }
    }

    /// <summary>Played seconds and creation time (Unix seconds UTC, null when never recorded) of one character.</summary>
    public sealed class PersistedCharacterPlayedBornData
    {
        public long PlayedSeconds { get; set; }
        public long? CreatedAtUnix { get; set; }
    }

    /// <summary>Organization invite lockout: remaining seconds, decremented only while the character is online.</summary>
    public sealed class PersistedOrgLockoutData
    {
        public long SecondsRemaining { get; set; }
    }

    /// <summary>Organization tax stage of one member: None when paid, Warned after a failed tax, Suspended during the suspension.</summary>
    public enum OrgTaxStage
    {
        None = 0,
        Warned = 1,
        Suspended = 2
    }

    /// <summary>Tax schedule of one organization member: next personal /played tick, unpaid debt and warning or suspension stage.</summary>
    public sealed class PersistedOrgMemberTaxData
    {
        public int OrganizationId { get; set; }
        public string CharacterName { get; set; }
        public long NextTaxPlayed { get; set; }
        public long Debt { get; set; }
        public OrgTaxStage Stage { get; set; }
        public long StageEndsUtc { get; set; }
    }

    /// <summary>Result of one Anarchism kick request stored in org_anar_pend_kick.</summary>
    public enum AnarchistKickOutcome
    {
        /// <summary>The organization, or the membership of the kicker or the target, no longer exists; nothing was stored.</summary>
        Missing,
        /// <summary>The request is stored and the quorum is not reached yet.</summary>
        Recorded,
        /// <summary>The quorum is reached; the stored requests of this target were consumed.</summary>
        Reached
    }

    public sealed class PersistedAnarchistKickerData
    {
        public int KickerId { get; set; }
        public string KickerName { get; set; }
    }

    public sealed class PersistedAnarchistKickResult
    {
        public AnarchistKickOutcome Outcome { get; set; }
        public bool TargetIsLeader { get; set; }
        /// <summary>Requests consumed by a reached quorum, oldest first.</summary>
        public IList<PersistedAnarchistKickerData> Requesters { get; set; } = new List<PersistedAnarchistKickerData>();
    }

    public enum OrganizationCreateOutcome
    {
        /// <summary>The organizations row and the membership of every member are stored.</summary>
        Created,
        /// <summary>Another organization already uses the name; nothing was stored.</summary>
        NameTaken,
        /// <summary>At least one member already belongs to an organization; nothing was stored.</summary>
        MemberInOrganization,
        /// <summary>A member's stored side differs from the leader's; nothing was stored.</summary>
        SideMismatch
    }

    public sealed class PersistedOrganizationCreateResult
    {
        public OrganizationCreateOutcome Outcome { get; set; }
        /// <summary>The new organizations.Id when <see cref="Outcome"/> is Created, otherwise 0.</summary>
        public int OrganizationId { get; set; }
    }

    public enum OrganizationBankOutcome
    {
        /// <summary>The organization no longer exists; nothing was stored.</summary>
        Missing,
        /// <summary>The transfer is stored; <see cref="PersistedOrganizationBankResult.Bank"/> and Cash hold the new values.</summary>
        Done,
        /// <summary>A deposit exceeds the depositor's credits.</summary>
        InsufficientCash,
        /// <summary>A deposit into a bank already at its cap.</summary>
        BankFull,
        /// <summary>A withdrawal exceeds the bank balance.</summary>
        InsufficientBank,
        /// <summary>A withdrawal would take the character past the cash cap.</summary>
        CashFull
    }

    public sealed class PersistedOrganizationBankResult
    {
        public OrganizationBankOutcome Outcome { get; set; }
        public long Bank { get; set; }
        public long Cash { get; set; }
    }

    public sealed class CharacterActiveNanoData
    {
        public int CharacterId { get; set; }
        public IList<PersistedActiveNanoData> ActiveNanos { get; set; } = new List<PersistedActiveNanoData>();
        public IList<CharacterStatData> BaseStats { get; set; } = new List<CharacterStatData>();
    }
}
