namespace ZoneEngine_New.Core.Quests
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using ZoneEngine_New.Core.GameData;

    /// <summary>LinkHash is the quest chain identifier, distinct from both quest and reward hashes.</summary>
    public sealed record UntimedQuestJournal(string LinkHash, bool UsesRecipient = false, bool MarkerInField17 = false);

    /// <summary>
    /// One quest in GameData/Quests.json format. Template quests come from that file; generated quests
    /// use the same shape and are stored with the player.
    /// </summary>
    public sealed class QuestTemplate
    {
        /// <summary>Kill the objective NPC once.</summary>
        public const string KillOneAction = "KillOne";

        /// <summary>Kill <see cref="QuestObjective.Count"/> of the objective NPC.</summary>
        public const string KillMultipleAction = "KillMultiple";

        /// <summary>Select (target) the objective NPC.</summary>
        public const string TargetNpcAction = "TargetNpc";

        public const string FindItemAction = "FindItem";
        public const string ReturnItemAction = "FindItem2";
        public const string EntranceAction = "EnterPlayfield";
        public const string RepairAction = "UseItemOnItem";

        /// <summary>Finished by a tradeskill combine that makes the <see cref="QuestObjective.SpecItem"/> item.</summary>
        public const string AssembleAction = "Assemble";

        /// <summary>
        /// Finished by equipping the <see cref="QuestObjective.SpecItem"/> item (Install the implant: the Leg Implant
        /// worn after the Surgery Clinic opened implant swapping).
        /// </summary>
        public const string EquipAction = "Equip";

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public TeamMissionSelection? TeamSelection { get; set; }

        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        public string Hash { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>Journal title (retail ShortInfo); <see cref="Name"/> when absent.</summary>
        public string? Title { get; set; }

        /// <summary>
        /// The journal text as live sends it (QuestFullUpdate LongInfo): the title, two breaks, the story and the red
        /// "Mission Objective" block, with its HTML. When empty the journal builds it from Name and Summary.
        /// </summary>
        public string? Description { get; set; }

        /// <summary>Journal icon; the action's retail icon when absent.</summary>
        public int? IconId { get; set; }

        public int QasInstance { get; set; }

        /// <summary>Opt into the untimed QAS journal layout independently from assignment and rewards.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public UntimedQuestJournal? UntimedJournal { get; set; }

        /// <summary>"Solo" or "Team".</summary>
        public string Scope { get; set; } = "Solo";

        public string Action { get; set; } = string.Empty;

        public string Summary { get; set; } = string.Empty;

        public QuestObjective Objective { get; set; } = new();

        /// <summary>Comma list of NoXp, NoCash, Failed, NoDelete, or "None".</summary>
        public string Flags { get; set; } = "None";

        public int? MissionBit { get; set; }

        /// <summary>Single follow-up quest hash, assigned when this one completes.</summary>
        public string? NextStep { get; set; }

        /// <summary>Optional one-shot sequence. A successor requires a completed predecessor.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? PreviousStep { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Once { get; set; }

        /// <summary>Recover a missing successor on reconnect without making the quest non-repeatable.</summary>
        public bool RecoverNextStep { get; set; }

        /// <summary>
        /// Hours a template quest stays active after it is assigned, then it expires like a generated one, with the journal
        /// timer: the Perk-Reset Service Provider's 48 hour Full Perk Points Reset Service, or live's 18 hour DOJA cooldown
        /// mission ("You can only turn in one DOJA chip today.", 64800 s) that the chips' HasActiveQuest refuses on while
        /// it runs. Null or 0: never expires. Not read for generated quests, which carry their own expiry.
        /// </summary>
        public int? ExpiresAfterHours { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? ExpiresAfterSeconds { get; set; }

        /// <summary>Single item family retired by the timed mission, including a loan left equipped.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? RetireItemOnExpiry { get; set; }

        /// <summary>When a template quest assigned at <paramref name="assignedAtUtc"/> expires; null when it never does.</summary>
        public DateTime? ExpiresAt(DateTime assignedAtUtc)
            => ExpiresAfterSeconds is int seconds and > 0 ? assignedAtUtc.AddSeconds(seconds)
                : ExpiresAfterHours is int hours and > 0 ? assignedAtUtc.AddHours(hours) : null;

        public QuestReward? Reward { get; set; }

        /// <summary>
        /// Items the player is handed when this step is assigned, however it starts (a previous step, Knubot
        /// <c>{givequest}</c>, <c>.quests</c>): live, Surveillance Uplink, the Rebuilt HC-12 SecTec Monitor arrives with the
        /// step. Not part of any reward box.
        /// </summary>
        public List<QuestRewardItem>? StartItems { get; set; }

        /// <summary>
        /// The journal compass waypoint live sends on the quest action: playfield and a target or position (y is 0). The
        /// action's protocol values come from <see cref="Action"/> (QuestJournal), never from the content.
        /// </summary>
        public QuestWaypoint? Waypoint { get; set; }

        /// <summary>Other prerequisite in the same native OR expression. Does not assign that quest.</summary>
        public string? AlternateEntranceCode { get; set; }
        public QuestInstance? Instance { get; set; }

        /// <summary>
        /// The compass point as dumped from live's journal ([{Playfield, X, Y, Z}]). <see cref="QuestCatalog"/> folds the
        /// first into <see cref="Waypoint"/> when none is written, so an action with a journal layout gets its point.
        /// </summary>
        public List<QuestDumpWaypoint>? Waypoints { get; set; }

        /// <summary>What did not resolve when Quests.json loaded (an item hash); null when nothing. The quest still runs.</summary>
        [JsonIgnore]
        public string? LoadProblem { get; set; }

        [JsonIgnore]
        public bool IsKill => string.Equals(Action, KillOneAction, StringComparison.Ordinal)
            || string.Equals(Action, KillMultipleAction, StringComparison.Ordinal);

        [JsonIgnore]
        public bool IsFindItem => string.Equals(Action, FindItemAction, StringComparison.Ordinal);

        [JsonIgnore]
        public bool IsReturnItem => string.Equals(Action, ReturnItemAction, StringComparison.Ordinal);

        [JsonIgnore]
        public bool IsRepair => string.Equals(Action, RepairAction, StringComparison.Ordinal);

        /// <summary>Flags "NoDelete": the player cannot remove it from the journal.</summary>
        internal static bool IsCode(string? code) => code is { Length: 4 }
            && char.IsAsciiLetterOrDigit(code[0]) && char.IsAsciiLetterOrDigit(code[1])
            && char.IsAsciiLetterOrDigit(code[2]) && char.IsAsciiLetterOrDigit(code[3]);

        [JsonIgnore]
        public bool IsNoDelete => Flags.Contains("NoDelete", StringComparison.Ordinal);

        /// <summary>Generated return missions split pickup and delivery. A one-shot hand-in is a single objective.</summary>
        [JsonIgnore]
        public int RequiredCount => Instance?.Required ?? (string.Equals(Action, KillMultipleAction, StringComparison.Ordinal)
            ? Math.Max(1, Objective.Count ?? 1)
            : IsReturnItem && !Once ? 2 : 1);
    }

    public sealed class QuestObjective
    {
        /// <summary>Only KillMultiple: how many to kill.</summary>
        public int? Count { get; set; }

        /// <summary>NPC META (spawn) hash from the quest dump.</summary>
        public string? Npc { get; set; }

        /// <summary>When set, both this first contact and Npc inspect the complete set without taking it.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? InspectionNpc { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? InspectionItems { get; set; }

        /// <summary>
        /// Percent chance that each counted kill finishes the step early (Find a Bio Analyzing Computer: live it was
        /// found on the 2nd of up to 7 robots); <see cref="Count"/> kills always finish it.
        /// </summary>
        public int? FindChance { get; set; }

        /// <summary>
        /// The quest's specific item, as an item hash (ItemTemplates.json). For Assemble it is the item a tradeskill
        /// combine must make to finish the step; for Equip the item to wear.
        /// </summary>
        public string? SpecItem { get; set; }

        public string? WorldItem { get; set; }

        /// <summary>Restrict credit to the authored playfield and, for grouped kills, exact spawn points.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? Playfield { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string[]? SpawnPoints { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? CounterName { get; set; }

        /// <summary>Credit only a lethal hit by the mission holder using this weapon or its bound proc.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? KillWeapon { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? KillWeaponProc { get; set; }

        /// <summary>Server-side trigger, independent of the journal action layout.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Interaction { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Consume { get; set; }

        public string? EscortDestination { get; set; }
        public int? EscortNano { get; set; }
        public double? EscortRange { get; set; }
        public bool ProvokeTarget { get; set; }
        public bool SpawnNativeEncounter { get; set; }
        public string? Reinforcement { get; set; }
        public int? ReinforcementLevel { get; set; }
        public int? MinimumAgeSeconds { get; set; }
    }

    /// <summary>
    /// Live's quest action waypoint (QuestActionInfo PlayfieldId and Position): the compass points at the
    /// <see cref="Target"/>'s position, or at <see cref="Position"/>, while the player is in <see cref="Playfield"/>.
    /// </summary>
    public sealed class QuestWaypoint
    {
        public int Playfield { get; set; }

        /// <summary>
        /// What the compass points at, looked up when the journal is sent: an NPC hash (the NPC standing on the playfield,
        /// else its Spawns.json record) or an ItemTemplates.json hash of a statel placed by Dynels.dat. When it does
        /// not resolve, <see cref="Position"/> is used.
        /// </summary>
        public string? Target { get; set; }

        /// <summary>[x, y, z]; live sends y as 0. The point itself, or the fallback for <see cref="Target"/>.</summary>
        public float[] Position { get; set; } = [];

    }

    /// <summary>One dumped compass point (<see cref="QuestTemplate.Waypoints"/>).</summary>
    public sealed class QuestDumpWaypoint
    {
        public int Playfield { get; set; }

        public float X { get; set; }

        public float Y { get; set; }

        public float Z { get; set; }
    }

    public sealed class QuestReward
    {
        public string Hash { get; set; } = string.Empty;

        public int Credits { get; set; }

        public int Xp { get; set; }

        /// <summary>The authored denomination; SK rewards are never divided by the XP/SK ratio again.</summary>
        public ProgressionRewardUnit ProgressionUnit { get; set; } = ProgressionRewardUnit.Experience;

        /// <summary>Explicit source eligibility, including eligible rewards originating on Rubi-Ka.</summary>
        public bool? ShadowKnowledgeEligible { get; set; }

        /// <summary>Whether this amount still needs faction scaling. Already-final SK defaults to false.</summary>
        public bool? FactionScaling { get; set; }

        /// <summary>Alternative item sets; one record is given, all its items together.</summary>
        public List<List<QuestRewardItem>>? Records { get; set; }
    }

    /// <summary>
    /// An item a quest hands over. Quests.json names it by <see cref="Hash"/> (ItemTemplates.json) and
    /// <see cref="Quality"/>; <see cref="QuestCatalog"/> resolves that to <see cref="Id"/> and <see cref="HighId"/> at load.
    /// Generated quests store the ids themselves.
    /// </summary>
    public sealed class QuestRewardItem
    {
        public string? Hash { get; set; }

        public int Id { get; set; }

        public int? HighId { get; set; }

        public string Name { get; set; } = string.Empty;

        public int Quality { get; set; } = 1;

        /// <summary>The stack size to deliver (QuestRewards.json <c>Count</c>), or null for the item's own mint count.</summary>
        public int? Count { get; set; }
    }
}
