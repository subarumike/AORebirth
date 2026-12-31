namespace ZoneEngine_New.Core.Quests
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Interfaces.Persistence.Missions;

    public enum QuestSource
    {
        /// <summary>GameData/Quests.json template. Never expires.</summary>
        Template = (int)CharacterQuestSourceCode.Template,

        /// <summary>Generated in Quests.json format and stored once in generatedquests. Expires.</summary>
        Generated = (int)CharacterQuestSourceCode.Generated,
    }

    /// <summary>Who a generated quest belongs to.</summary>
    public enum QuestOwnerType
    {
        Character = 0,
        Team = 1,
    }

    public enum QuestState
    {
        Active = (int)CharacterQuestStateCode.Active,
        Completed = (int)CharacterQuestStateCode.Completed,
        Failed = (int)CharacterQuestStateCode.Failed,
        Expired = (int)CharacterQuestStateCode.Expired,

        /// <summary>The player deleted it from the journal.</summary>
        Abandoned = (int)CharacterQuestStateCode.Abandoned,
    }

    /// <summary>
    /// One quest a player holds: a <c>characterquests</c> row, with a generated quest's expiry and ACG data
    /// taken from its <c>generatedquests</c> row.
    /// </summary>
    public sealed class PlayerQuest
    {
        public required string QuestId { get; init; }

        public required QuestSource Source { get; init; }

        public required QuestTemplate Template { get; init; }

        public QuestState State { get; set; } = QuestState.Active;

        public int Progress { get; set; }
        internal DateTime LastSavedUtc { get; set; }

        public int RequiredCount { get; set; }

        public DateTime AssignedAtUtc { get; set; }

        /// <summary>Null never expires (template quests).</summary>
        public DateTime? ExpiresAtUtc { get; set; }

        /// <summary>Serialized ACG building generator data for quests that own a generated building.</summary>
        public string? AcgBuildingGeneratorJson { get; set; }

        internal Dungeons.AcceptedMissionTeamRoster? AcceptedTeam { get; set; }
        internal int? TeamOwner => AcceptedTeam?.AcceptingCharacterId ?? Template.TeamSelection?.PullerId;


        internal IReadOnlyList<AORebirth.Interfaces.Persistence.Missions.MissionRetiredDungeonItem> RetiredTeamItems { get; set; } = [];

        public bool IsActive => State == QuestState.Active;

        public bool IsRewardPending => IsActive && Progress >= RequiredCount;

        internal long NextRewardRetryUtcTicks { get; set; }
        internal bool RewardPendingNotified { get; set; }
        // A validated server-side death is one-shot; retry its transaction while this actor remains loaded.
        internal bool NpcObjectiveCommitPending { get; set; }

        public int Remaining => Math.Max(0, RequiredCount - Progress);
    }

    /// <summary>A player's quests by id, loaded from the database on first use.</summary>
    public sealed class QuestLog
    {
        internal bool RestoringJournal { get; set; }

        public Dictionary<string, PlayerQuest> Quests { get; } = new(StringComparer.Ordinal);

        // The native door tests a packed, big-endian quest code. Journal ids are session-independent
        // display handles and cannot authorize travel. An offer alone never grants admission.
        internal bool? HasEntrance(int code, int field, DateTime nowUtc)
        {
            bool? result = null;
            foreach (var quest in Quests.Values)
            {
                if (quest.Source == QuestSource.Template && quest.IsActive && !quest.IsRewardPending
                    && quest.Template.Action == QuestTemplate.EntranceAction
                    && quest.Template.Waypoint?.Playfield == field
                    && (quest.ExpiresAtUtc == null || quest.ExpiresAtUtc > nowUtc))
                {
                    if (QuestJournal.FourCc(quest.QuestId) == code)
                        return true;
                    // Evaluate both operands of a native OR. Unknown criteria elsewhere must still
                    // abort the program, even when negated.
                    if (quest.Template.AlternateEntranceCode is { } alternate && QuestJournal.FourCc(alternate) == code)
                        result = false;
                }
            }
            return result;
        }
    }
}
