namespace ZoneEngine_New.Core.Quests.Dungeons
{
    using System.Text.Json;

    using SmokeLounge.AOtomation.Messaging.GameData;

    /// <summary>
    /// What a quest stores to recreate its dungeon (generatedquests.AcgBuildingGeneratorJson): the layout seed and
    /// generator version and (from version 3) frozen generation choices, plus the entrance it is reached through.
    /// </summary>
    public sealed class QuestDungeonParameters
    {
        static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

        public int Seed { get; set; }

        public int GeneratorVersion { get; set; }

        public DungeonLayoutPlan? LayoutPlan { get; set; }

        /// <summary>Absent on older V3 records. New missions use the exact retained resources for their selected style.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public DungeonContentReference? Content { get; set; }

        /// <summary>The exact Find Item instance and placement selected before acceptance commits.</summary>
        public MissionItemObjectiveBinding? ObjectiveItem { get; set; }

        public MissionItemObjectiveBinding? ObjectiveTool { get; set; }

        public MissionNpcObjectiveBinding? ObjectiveNpc { get; set; }

        /// <summary>Absent on missions accepted before token rewards were enabled.</summary>
        public MissionTokenRewardPolicy? TokenReward { get; set; }

        public int OriginTerminalType { get; set; }
        public int OriginTerminalInstance { get; set; }
        public int OriginPlayfield { get; set; }
        public float OriginX { get; set; }
        public float OriginY { get; set; }
        public float OriginZ { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public Identity OriginTerminal => new() { Type = (IdentityType)OriginTerminalType, Instance = OriginTerminalInstance };

        public bool IsTeam { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public AcceptedMissionTeamRoster? TeamRoster { get; set; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public QuestRewardItem[]? TeamRewardChoices { get; set; }

        /// <summary>Playfield2 id of this quest's dungeon (<see cref="QuestDungeonIds"/>).</summary>
        public int DungeonPlayfield { get; set; }

        /// <summary>Defaults to the implicit MissionEntrance type used by older stored dungeon parameters.</summary>
        public int EntranceType { get; set; } = (int)IdentityType.MissionEntrance;

        /// <summary>MissionEntrance (0xDAC6) instance bits, stored in the protocol's signed integer representation.</summary>
        public int EntranceInstance { get; set; }

        public int EntrancePlayfield { get; set; }

        /// <summary>The entrance's name; the key is "Mission key to" this.</summary>
        public string EntranceName { get; set; } = string.Empty;

        public float EntranceX { get; set; }

        public float EntranceY { get; set; }

        public float EntranceZ { get; set; }

        /// <summary>Identity type of the entrance playfield in the offered quest action (journal waypoint).</summary>
        public int DestinationType { get; set; }

        /// <summary>WorldPos X/Z offsets carried by the offer; historical names retained for stored JSON.</summary>
        public int BuildingLowId { get; set; }

        public int BuildingHighId { get; set; }

        /// <summary>Terminal roll type: 0 kill, 1 find person, 2 find item, 3 repair, 4 find and return.</summary>
        public int MissionType { get; set; }

        public int MissionIconId { get; set; }

        /// <summary>The accepted offer's quality level; locked doors use it as their lock difficulty. 0 on older quests.</summary>
        public int Quality { get; set; }

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        public static bool TryParse(string? json, out QuestDungeonParameters parameters)
        {
            parameters = null!;
            if (string.IsNullOrEmpty(json))
                return false;

            try
            {
                QuestDungeonParameters? parsed = JsonSerializer.Deserialize<QuestDungeonParameters>(json, JsonOptions);
                if (parsed == null || parsed.GeneratorVersion <= 0 || !QuestDungeonIds.IsDungeonPlayfield(parsed.DungeonPlayfield)
                    || parsed.EntranceType != (int)IdentityType.MissionEntrance
                    || (parsed.TeamRoster != null && (!parsed.IsTeam || !parsed.TeamRoster.IsValid
                        || parsed.TeamRewardChoices is not { Length: > 0 }
                        || System.Array.Exists(parsed.TeamRewardChoices, choice => choice == null || choice.Id <= 0
                            || choice.HighId is null or <= 0 || choice.Quality is < 1 or > 300)))
                    || (parsed.TeamRoster == null && parsed.TeamRewardChoices != null)
                    || (parsed.Content != null && (!parsed.Content.IsValid
                        || parsed.GeneratorVersion != DungeonLayoutGenerator.CurrentVersion
                        || parsed.Content.StyleId != parsed.LayoutPlan?.StyleId
                        || !parsed.HasFrozenObjectiveBindings()))
                    || (parsed.ObjectiveItem != null && !parsed.ObjectiveItem.IsValid)
                    || (parsed.ObjectiveTool != null && (!parsed.ObjectiveTool.IsValid || !parsed.ObjectiveTool.IsSourceItem))
                    || (parsed.ObjectiveNpc != null && !parsed.ObjectiveNpc.IsValid)
                    || (parsed.TokenReward != null && !parsed.TokenReward.IsValid)
                    || (parsed.ObjectiveItem != null && parsed.ObjectiveItem.MissionType != parsed.MissionType)
                    || (parsed.ObjectiveTool != null && parsed.MissionType != 3)
                    || (parsed.ObjectiveNpc != null && parsed.ObjectiveNpc.MissionType != parsed.MissionType)
                    || (parsed.GeneratorVersion == DungeonLayoutGenerator.CurrentVersion
                        && (parsed.LayoutPlan?.IsValid != true || parsed.IsTeam != parsed.LayoutPlan.BossFloor)))
                    return false;

                parameters = parsed;
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        bool HasFrozenObjectiveBindings() => MissionType switch
        {
            0 or 1 => ObjectiveNpc != null && ObjectiveItem == null && ObjectiveTool == null,
            2 or 4 => ObjectiveNpc == null && ObjectiveItem is { IsSourceItem: false } && ObjectiveTool == null,
            3 => ObjectiveNpc == null && ObjectiveItem is { IsSourceItem: false } && ObjectiveTool is { IsSourceItem: true }
                && ObjectiveItem.OwnerId == ObjectiveTool.OwnerId && ObjectiveItem.Instance != ObjectiveTool.Instance
                && string.Equals(ObjectiveItem.QuestId, ObjectiveTool.QuestId, System.StringComparison.Ordinal),
            _ => false
        };
    }
}
