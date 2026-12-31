namespace ZoneEngine_New.Core.Quests.Dungeons
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    using AORebirth.Core.GameData;
    using AORebirth.World.Collision;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Logging;

    using ProceduralGenerator = AORebirth.DungeonGenerator.DungeonGenerator;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    public sealed record AssignedDungeon(int Playfield, int Seed, string ResourceHash, string GeneratorHash);

    // Stored with the accepted offer. Team membership and current character stats are never generation inputs on re-entry.
    public sealed record AssignedScale(int Floors, int ReferenceLevel, int Low, int High, int ObjectiveLevel)
    {
        public string? Encounter { get; init; }
        public int Location { get; init; }

        internal static int AtLevel(int value, int level, int reference)
            => Math.Max(1, checked((int)(((long)value * level + reference / 2) / reference)));
    }
    public sealed record PlacedMissionPoint(int RoomIndex, int Template, int District, int PointIndex, System.Numerics.Vector3 Position)
    {
        public int Floor { get; init; }
        internal bool Objective { get; init; }
        public float Radius { get; init; }
        public int Rotation { get; init; }
        public bool Reserved { get; init; }
    }

    // A selector must resolve an exact ordinary actor and level. Empty districts
    // and unbound coordinates are never an instruction to roll the RK roster.
    internal sealed record AssignedEnemy(int RoomIndex, int PointIndex, string Hash, int Level, int AssistanceRadius = 0,
        int? Parent = null, int Delay = 0, int Repeat = 0, bool RetireWithObjective = false, bool Remains = false);

    /// <summary>
    /// A generated dungeon layout: the generator the client builds the building from, the arrival point, the seed it
    /// came from (door states roll from it), and the style's doors (null when the style has none configured).
    /// </summary>
    public sealed record DungeonLayout(AcgBuildingGeneratorData Generator, byte[] GeneratorPayload, Vector3 Spawn, int Seed, DungeonDoorStyle? Doors)
    {
        public IReadOnlyList<AORebirth.DungeonGenerator.DungeonFloorTransition> FloorTransitions { get; init; } = [];
        public int? BossRoomIndex { get; init; }
        public DungeonContentReference? Content { get; init; }
        public string? ResourceRoot { get; init; }
        public DungeonWorldLayout? Geometry { get; init; }
        public AssignedDungeon? Assignment { get; init; }
        public IReadOnlyList<PlacedMissionPoint> SpawnPoints { get; init; } = [];
        internal AssignedPopulation? PopulationProfile { get; init; }
        internal MissionTokenRewardPolicy? AssignedTokenReward { get; init; }
        internal IReadOnlyList<AssignedEnemy> AssignedEnemies { get; init; } = [];
        public AORebirth.DungeonGenerator.StyleRoomSet? RoomSet { get; init; }
        public PlayfieldDistrictsData? Districts { get; init; }
        internal IReadOnlyDictionary<int, PlayfieldDistrictEntry>? DistrictByIndex { get; init; }
        public CollisionSphereData? PlayerCollisionSphere { get; init; }
        internal NpcTemplateCatalog? NpcTemplates { get; init; }
        public DungeonFindItemPolicy? FindItemPolicy { get; init; }
        public DungeonFindItemPolicy? ReturnItemPolicy { get; init; }
        public DungeonRepairMachinePolicy? RepairMachinePolicy { get; init; }
        public DungeonNpcObjectivePolicy? NpcObjectivePolicy { get; init; }
        public MissionChestPolicy? ChestPolicy { get; init; }
        public DungeonPopulationPolicy Population { get; init; } = new();
    }

    /// <summary>GameData/DungeonDoorStyles.json for one ACG style: door item templates and spawn-state chances.</summary>
    public sealed record DungeonDoorStyle(int DoorTemplate, int ExitTemplate, int OpenChancePercent, int LockedChancePercent);

    /// <summary>Editable mission token content, frozen with each newly accepted dungeon.</summary>
    public sealed class MissionTokenRewardPolicy
    {
        public Dictionary<int, int> SidedItems { get; set; } = [];
        public int ItemQuality { get; set; }
        public int FeedbackStartingKill { get; set; }
        public int FeedbackMessageId { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsValid => SidedItems != null && SidedItems.Count == 2
            && SidedItems.TryGetValue((int)Side.Clan, out int clan) && clan > 0
            && SidedItems.TryGetValue((int)Side.Omni, out int omni) && omni > 0 && clan != omni
            && ItemQuality > 0 && FeedbackStartingKill > 0 && FeedbackMessageId > 0;

        public MissionTokenRewardPolicy Clone() => new()
        {
            SidedItems = new Dictionary<int, int>(SidedItems), ItemQuality = ItemQuality,
            FeedbackStartingKill = FeedbackStartingKill, FeedbackMessageId = FeedbackMessageId
        };
    }

    /// <summary>
    /// Builds a quest dungeon's ACG building generator from its stored seed and frozen layout plan. The same plan, seed, generator version and
    /// building identity always give the same layout, so a dungeon released while empty comes back identical.
    /// Layouts are built procedurally with AORebirth.DungeonGenerator. Historical captured missions require
    /// their original persisted bundle binding and cannot be reconstructed from a seed-only record.
    /// </summary>
    public sealed class DungeonLayoutGenerator : IMissionDungeonGenerator
    {
        internal static IReadOnlyList<AssignedEnemy> ResolveEnemies(IReadOnlyList<PlacedMissionPoint> points,
            IEnumerable<AssignedEnemyRule> rules, TeamMissionOffer offer, int pullerLevel)
        {
            var applicable = rules.Where(r => r.Quest == offer.Quest && r.Difficulty == offer.Difficulty
                && r.PullerLevel == pullerLevel).ToDictionary(r => (r.Room, r.Point));
            var result = new List<AssignedEnemy>();
            foreach (var point in points)
            {
                if (!applicable.TryGetValue((point.Template, point.PointIndex), out var rule))
                    continue;
                if (point.Reserved)
                    throw new InvalidDataException("Reserved mission point in the ordinary population.");
                result.Add(new AssignedEnemy(point.RoomIndex, point.PointIndex, rule.Hash, rule.Level));
            }
            return result.AsReadOnly();
        }

        // Reserve room minima first, then sample remaining native locations without
        // replacement. Keep this stream independent of family, level and geometry rolls.
        static HashSet<(int Room, int Point)> SelectFloorPoints(IReadOnlyList<PlacedMissionPoint> points,
            AssignedPopulation profile, AssignedFloorTarget range, int seed, AssignedDifficulty? band)
        {
            var selected = new HashSet<(int, int)>();
            foreach (var floor in points.Where(p => !p.Reserved).GroupBy(p => p.Floor))
            {
                var roll = new Random(unchecked(seed * 7919 + floor.Key * 104729));
                // Density scales with usable halls and rooms. Closures and boss markers are reserved.
                if (band != null)
                {
                    int expected = floor.DistinctBy(p => p.RoomIndex).Count() * band.PerRoomPercent / 100;
                    range = new(Math.Max(profile.FloorTarget!.Minimum, expected - 2),
                        Math.Max(profile.FloorTarget.Minimum, expected + 2));
                }
                var chosen = new List<PlacedMissionPoint>();
                var spare = new List<PlacedMissionPoint>();
                bool Fits(PlacedMissionPoint point) => chosen.All(other =>
                    System.Numerics.Vector3.Distance(point.Position, other.Position) > point.Radius + other.Radius);
                foreach (var room in floor.GroupBy(p => p.RoomIndex))
                {
                    var area = profile.Areas.SingleOrDefault(a => a.Rooms.Contains(room.First().Template));
                    if (area == null)
                        throw new InvalidDataException($"No population area for ordinary room {room.Key}.");
                    var candidates = room.ToArray();
                    roll.Shuffle(candidates);
                    int needed = area.Minimum;
                    foreach (var point in candidates)
                    {
                        if (needed == 0)
                            spare.Add(point);
                        else if (Fits(point))
                        {
                            chosen.Add(point);
                            needed--;
                        }
                    }
                    if (needed != 0)
                        throw new InvalidDataException($"Insufficient separate points in floor {floor.Key}, room {room.Key}.");
                }
                if (chosen.Count > range.Maximum)
                    throw new InvalidDataException($"Room minima exceed floor {floor.Key} maximum {range.Maximum}.");
                var extra = spare.ToArray();
                roll.Shuffle(extra);
                int minimum = Math.Max(chosen.Count, range.Minimum);
                foreach (var point in extra)
                {
                    if (chosen.Count == range.Maximum)
                        break;
                    if (Fits(point))
                        chosen.Add(point);
                }
                if (chosen.Count < minimum)
                    throw new InvalidDataException($"Floor {floor.Key} has {chosen.Count} separate ordinary points, needs {minimum}.");
                int count = roll.Next(minimum, chosen.Count + 1);
                foreach (var point in chosen.Take(count))
                    selected.Add((point.RoomIndex, point.PointIndex));
            }
            if (selected.Count == 0)
                throw new InvalidDataException("No eligible ordinary floor points for the assigned population.");
            return selected;
        }

        // Use stable per-room rolls. Level selection never changes the layout RNG.
        internal static IReadOnlyList<AssignedEnemy> RollPopulation(IReadOnlyList<PlacedMissionPoint> points,
            AssignedPopulation profile, TeamMissionOffer offer, int puller, int seed)
        {
            var scale = profile.Levels.SingleOrDefault(l => l.Difficulty == offer.Difficulty);
            if (profile.Quest != offer.Quest || scale == null || puller <= 0)
                throw new InvalidDataException("No assigned population for this mission and difficulty.");
            long minimum = scale.MinimumIncrease == 0 ? 1 : (long)puller + scale.MinimumIncrease;
            int Limit(long level) => (int)Math.Min(profile.LevelCap, Math.Max(minimum, level));
            int low = Limit((long)puller * scale.LowPercent / 100);
            // Round outwards so a fractional upper step survives even at the first level.
            int high = Limit(((long)puller * scale.HighPercent + 99) / 100);
            var band = ResolveBand(profile, offer, puller);
            if (band != null)
            {
                low = band.Low;
                high = band.High;
                profile = profile with { Groups = profile.Groups.Add(new AssignedGroup("Additional", profile.Voyage!.AdditionalHashes, band.Low)) };
            }
            var selected = profile.FloorTarget is { } target ? SelectFloorPoints(points, profile, target, seed, band) : null;
            var result = new List<AssignedEnemy>();
            foreach (var room in points.GroupBy(p => p.RoomIndex))
            {
                var area = profile.Areas.SingleOrDefault(a => a.Rooms.Contains(room.First().Template));
                if (area == null)
                    continue;
                var candidates = room.Where(p => !p.Reserved).ToArray();
                if (candidates.Length < area.Minimum)
                    throw new InvalidDataException("Assigned room has insufficient ordinary spawn points.");
                var roll = new Random(unchecked((seed * 7919) ^ ((room.Key + 1) * 104729)));
                roll.Shuffle(candidates);
                var active = selected == null
                    ? candidates.Take(Math.Max(area.Minimum, candidates.Count(_ => roll.Next(100) < area.ChancePercent)))
                    : candidates.Where(p => selected.Contains((p.RoomIndex, p.PointIndex)));
                foreach (var point in active)
                {
                    int level = (int)roll.NextInt64(low, (long)high + 1);
                    int total = 0;
                    for (int i = 0; i < profile.Groups.Length; i++)
                        if (profile.Groups[i].MinimumLevel <= level)
                            total += (band?.Weights ?? area.Weights)[i];
                    int choice = roll.Next(total);
                    for (int i = 0; i < profile.Groups.Length; i++)
                    {
                        var group = profile.Groups[i];
                        if (group.MinimumLevel > level || (choice -= (band?.Weights ?? area.Weights)[i]) >= 0)
                            continue;
                        result.Add(new(point.RoomIndex, point.PointIndex, group.Hashes[roll.Next(group.Hashes.Length)],
                            level, profile.AssistanceRadius));
                        break;
                    }
                }
            }
            return result.AsReadOnly();
        }

        readonly ConcurrentDictionary<int, Lazy<RetainedDungeonContent.AssignedStyle>> _assignedStyles = new();
        readonly Dictionary<uint, AssignedPopulation> _populations = new();

        public bool IsAssignedEntrance(uint instance) => _current?.Value.AssignmentStyles.ContainsKey(instance) == true;

        public TeamMissionOffer? PlanAssignment(TeamMissionOffer offer, int pullerLevel, int roll)
        {
            if (!_populations.TryGetValue(offer.EntranceInstance, out var profile) || profile.Voyage is not { } voyage)
                return offer;
            if (_current?.Value.Policy is not { } policy || FindProfile(policy, pullerLevel, true) is not { } plan
                || profile.Quest != offer.Quest || plan.Floors is < 2 or > 8
                || voyage.Bands.SingleOrDefault(b => b.Difficulty == offer.Difficulty) is not { } band)
                return null;

            int minimum = band.MinimumStep is int step ? pullerLevel + step : 1;
            int Level(int value) => Math.Clamp(AssignedScale.AtLevel(value, pullerLevel, voyage.ReferenceLevel),
                Math.Min(minimum, profile.LevelCap), profile.LevelCap);
            var scale = new AssignedScale(plan.Floors, voyage.ReferenceLevel, Level(band.Low), Level(band.High),
                Level(band.Encounter.Single(a => a.Objective).Level));
            if (roll < 0)
                return null;
            var encounter = voyage.Encounters[roll % voyage.Encounters.Length];
            int location = encounter.Locations.IsDefaultOrEmpty ? 0
                : encounter.Locations[roll / voyage.Encounters.Length % encounter.Locations.Length];
            return offer with { PartnerLevel = null, Scale = scale with { Encounter = encounter.Hash, Location = location } };
        }

        static AssignedDifficulty? ResolveBand(AssignedPopulation? profile, TeamMissionOffer offer, int puller)
        {
            if (profile?.Voyage is not { } voyage)
            {
                if (offer.Scale != null)
                    throw new InvalidDataException("Missing accepted encounter policy.");
                return null;
            }
            // Older single-floor and paired assignments retain their original geometry and roll streams.
            if (offer.Scale is not { } scale)
                return voyage.Puller == puller && voyage.Partner == offer.PartnerLevel
                    ? voyage.Bands.Single(b => b.Difficulty == offer.Difficulty) : null;
            if (offer.PartnerLevel != null || scale.Floors is < 2 or > 8 || scale.ReferenceLevel <= 0
                || scale.Low < 1 || scale.High < scale.Low || scale.High > profile.LevelCap
                || scale.ObjectiveLevel < scale.High || scale.ObjectiveLevel > profile.LevelCap)
                throw new InvalidDataException("Invalid accepted encounter scale.");
            var band = voyage.Bands.Single(b => b.Difficulty == offer.Difficulty);
            var result = band with { Low = scale.Low, High = scale.High };
            if (scale.Encounter == null)
                return result;
            var option = voyage.Encounters.Single(e => e.Hash == scale.Encounter);
            if (option.Locations.IsDefaultOrEmpty ? scale.Location != 0 : !option.Locations.Contains(scale.Location))
                throw new InvalidDataException("Invalid accepted encounter location.");
            var objective = band.Encounter.Single(a => a.Objective);
            if (objective.Hash == option.Hash)
                return result;
            return result with { Encounter = option.FallbackBand == null
                ? [objective with { Hash = option.Hash }]
                : voyage.Bands.Single(b => b.Difficulty == option.FallbackBand).Encounter };
        }

        public DungeonLayout? GenerateAssigned(TeamMissionOffer offer, int playfield, int seed, int pullerLevel = 0)
        {
            if (_current == null || !_current.Value.AssignmentStyles.TryGetValue(offer.EntranceInstance, out int style)
                || style != offer.Style || !QuestDungeonIds.IsDungeonPlayfield(playfield))
                return null;
            try
            {
                var source = _assignedStyles.GetOrAdd(style, id => new Lazy<RetainedDungeonContent.AssignedStyle>(() =>
                    _retained.ReadAssignedStyle(id, _current.Files.Single(f => f.RelativePath == AORebirth.DungeonGenerator.DungeonEntranceMap.FileName).Sha256
                        ?? throw new InvalidDataException("Missing assigned entrance catalog digest.")))).Value;
                _populations.TryGetValue(offer.EntranceInstance, out var profile);
                var encounter = ResolveBand(profile, offer, pullerLevel);
                var variant = encounter == null ? null : profile!.Voyage;
                var request = new AORebirth.DungeonGenerator.DungeonGenerationRequest
                {
                    StyleId = style, Seed = seed, BuildingInstance = playfield,
                    FloorCount = offer.Scale?.Floors ?? variant?.Floors ?? 1, GridBlocks = variant?.Grid ?? 0,
                    FloorHeight = variant?.Height ?? 0, GrowthRooms = variant?.Growth ?? [],
                    UseFloorTransitions = variant != null, BossFloor = variant != null
                };
                var rooms = variant == null ? source.Rooms : source.Rooms.WithTransitions(variant.Transitions(offer.Difficulty));
                var result = ProceduralGenerator.Generate(request, rooms);
                result.Generator.Identity = QuestDungeonIds.TeamGeneratorIdentity(playfield);
                var payload = result.Generator.ToByteArray();
                var geometry = DungeonCollisionBuilder.BuildLayout(source.Catalog, result.Generator, sampleDoorHeights: true);
                var districts = source.Districts.Districts!.ToDictionary(d => d.DistrictIndex);
                var points = new List<PlacedMissionPoint>();
                foreach (var room in geometry.Placements)
                {
                    int template = room.Template.InstanceId;
                    int district = source.Districts.ZoneToDistrictMap is { } map && template < map.Length ? map[template] : template;
                    if (!districts.TryGetValue(district, out var row))
                        throw new InvalidDataException("Missing dungeon district.");
                    var entries = row.SpawnPoints ?? [];
                    for (int index = 0; index < entries.Length; index++)
                    {
                        if (entries[index]?.Position is not { Length: 3 } raw)
                            throw new InvalidDataException("Invalid district point.");
                        var point = room.TransformTemplatePoint(new System.Numerics.Vector3(raw[0], raw[1], raw[2]));
                        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
                            throw new InvalidDataException("Non-finite district point.");
                        float radius = entries[index].Radius;
                        if (!float.IsFinite(radius) || radius < 0)
                            throw new InvalidDataException("Invalid district point radius.");
                        points.Add(new(room.Index, template, district, index, point)
                        {
                            Floor = result.Generator.Rooms[room.Index].Floor,
                            Radius = radius,
                            Rotation = (room.Facing - room.Template.TemplateFacing) & 3,
                            Reserved = room.Index == 0 || room.Index == result.BossRoomIndex
                                || source.Rooms.IsEndBlocker(template) || room.Template.DoorPosRots.Count == 0
                        });
                    }
                }
                IReadOnlyList<AssignedEnemy> enemies = Array.Empty<AssignedEnemy>();
                if (_current.Value.AssignedEnemies.TryGetValue(offer.EntranceInstance, out var rules))
                {
                    // Reject invalid references even if this seed did not place the offending room.
                    foreach (var rule in rules)
                    {
                        int index = source.Districts.ZoneToDistrictMap is { } mapping && rule.Room < mapping.Length
                            ? mapping[rule.Room] : rule.Room;
                        if (!source.Rooms.All.Any(r => r.RoomId == rule.Room && r.Doors.Count > 0)
                            || source.Rooms.Entrances.Any(r => r.RoomId == rule.Room) || source.Rooms.IsEndBlocker(rule.Room)
                            || !districts.TryGetValue(index, out var owner) || rule.Point >= (owner.SpawnPoints?.Length ?? 0))
                            throw new InvalidDataException("Invalid assigned enemy room or point reference.");
                    }
                    enemies = ResolveEnemies(points, rules, offer, pullerLevel);
                }
                if (profile != null)
                {
                    foreach (int id in profile.Areas.SelectMany(a => a.Rooms))
                        if (!source.Rooms.All.Any(r => r.RoomId == id && r.Doors.Count > 0)
                            || source.Rooms.Entrances.Any(r => r.RoomId == id) || source.Rooms.IsEndBlocker(id))
                            throw new InvalidDataException("Invalid ordinary room reference.");
                    enemies = RollPopulation(points, profile, offer, pullerLevel, seed);
                    if (variant != null && result.BossRoomIndex is int index)
                    {
                        var band = encounter!;
                        var chamber = geometry.Placements[index];
                        var all = enemies.ToList();
                        int district = points.First(p => p.RoomIndex == index).District;
                        int Place(float x, float z, bool objective)
                        {
                            var at = chamber.Placed + DungeonRoomPlacer.RotateY(new(x, 0.01f, z),
                                (chamber.Facing - chamber.Template.TemplateFacing) & 3);
                            int slot = points.Count(p => p.RoomIndex == index);
                            points.Add(new(index, variant.Chamber.Room, district, slot, at)
                            {
                                Floor = result.Generator.Rooms[index].Floor, Objective = objective
                            });
                            return slot;
                        }

                        foreach (var actor in band.Encounter)
                        {
                            int slot = Place(actor.X, actor.Z, actor.Objective);
                            int level = offer.Scale is not { } scale ? actor.Level : actor.Objective ? scale.ObjectiveLevel
                                : Math.Min(profile.LevelCap, AssignedScale.AtLevel(actor.Level, pullerLevel, scale.ReferenceLevel));
                            all.Add(new(index, slot, actor.Hash, level));
                        }
                        if (offer.Scale is { Encounter: { } hash } selected)
                        {
                            var option = variant.Encounters.Single(e => e.Hash == hash);
                            var boss = band.Encounter.Single(a => a.Objective);
                            // Interpolate the setup item's (1,1) and high QL spawn-level endpoints.
                            int level = option.Members.IsDefaultOrEmpty ? selected.ObjectiveLevel
                                : 1 + ((Math.Min(selected.ObjectiveLevel, option.ReferenceLevel) - 1) * (option.MemberLevel - 1)
                                    + (option.ReferenceLevel - 1) / 2) / (option.ReferenceLevel - 1);
                            // Swap positions, including the special occupant's release program, never the objective.
                            if (!option.Members.IsDefaultOrEmpty)
                            for (int i = 0; i < option.Members.Length; i++)
                            {
                                var member = option.Members[i];
                                var at = option.Members[i == 0 ? selected.Location : i == selected.Location ? 0 : i];
                                float x = (option.OriginX ?? boss.X) + at.X, z = (option.OriginZ ?? boss.Z) + at.Z;
                                int parent = Place(x, z, false);
                                all.Add(new(index, parent, member.Hash, level, RetireWithObjective: option.RetireHelpers,
                                    Remains: !option.RetireHelpers));
                                foreach (var child in member.OnDefeat)
                                    all.Add(new(index, Place(x + child.X, z + child.Z, false), child.Hash, level,
                                        Parent: parent, Delay: child.Delay, Repeat: child.Repeat,
                                        RetireWithObjective: option.RetireHelpers, Remains: !option.RetireHelpers));
                            }
                        }
                        enemies = all.AsReadOnly();
                    }
                }
                var layout = new DungeonLayout(result.Generator, payload,
                    new Vector3(result.Spawn.X, result.Spawn.Y, result.Spawn.Z), seed, source.Doors)
                {
                    Geometry = geometry, RoomSet = rooms, Districts = source.Districts, DistrictByIndex = districts,
                    FloorTransitions = result.Transitions, BossRoomIndex = result.BossRoomIndex,
                    PopulationProfile = profile,
                    AssignedTokenReward = profile?.Voyage?.TeamTokens?.Clone(),
                    AssignedEnemies = enemies,
                    SpawnPoints = points.AsReadOnly(),
                    Assignment = new(playfield, seed, source.Digest, RetainedDungeonContent.Hash(payload))
                };
                if (!geometry.Collision.HasCollision || geometry.Doors.Count(d => d.IsExit) != 1
                    || DungeonObjectivePlacement.RoomDistances(geometry, layout).Any(distance => distance < 0))
                    throw new InvalidDataException("Disconnected assignment or missing collision.");
                return layout;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
            {
                _logger.Error(error, $"Assigned dungeon style {style} failed to generate.");
                return null;
            }
        }

        public const string DoorStylesFileName = "DungeonDoorStyles.json";

        public const int CurrentVersion = 3;
        public const string GenerationFileName = "DungeonGeneration.json";

        // Immutable version-2 compatibility contract for already accepted seed-only records.
        // New missions select their style and dimensions from editable GameData.
        const int TemporaryStyle = 324;
        const int TemporaryFloors = 2;
        const int TemporaryFloorSize = 16;
        const int TemporaryLockedDoorChancePercent = 5;

        /// <summary>Generated layouts kept for reuse (accept, entry and login all resolve the same seed).</summary>
        const int MaxCachedLayouts = 512;

        /// <summary>Building identity type of a quest dungeon (ACG building, as in the captured PlayfieldAnarchyF).</summary>
        public const int BuildingIdentityType = 0xC7A1;

        sealed record Built(AcgBuildingGeneratorData Generator, Vector3 Spawn);

        readonly ConcurrentDictionary<(int Seed, int Building), Built> _built = new();
        readonly ProceduralGenerator? _generator;
        readonly RetainedDungeonContent _retained;
        readonly IGameData _gameData;
        readonly IZoneLogger _logger;
        readonly bool _requireRetainedContent;
        readonly string _legacyRoot;
        readonly DungeonContentIndex? _activeContent;
        readonly ContentSnapshot<DungeonGenerationContent>? _current;

        DungeonGenerationPolicy? Policy => _current?.Value.Policy;

        public DungeonFindItemPolicy? FindItemPolicy => Policy?.FindItem;
        public DungeonFindItemPolicy? ReturnItemPolicy => Policy?.ReturnItem;
        public DungeonRepairMachinePolicy? RepairMachinePolicy => Policy?.RepairMachine;
        public DungeonNpcObjectivePolicy? NpcObjectivePolicy => Policy?.NpcObjectives;
        public MissionChestPolicy? ChestPolicy => Policy?.Chests?.Clone();

        public DungeonLayoutGenerator(IGameData gameData, IZoneLogger logger)
            : this(gameData, logger, requireRetainedContent: true)
        {
        }

        internal DungeonLayoutGenerator(IGameData gameData, IZoneLogger logger, bool requireRetainedContent)
        {
            _gameData = gameData ?? throw new ArgumentNullException(nameof(gameData));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _requireRetainedContent = requireRetainedContent;
            _legacyRoot = gameData.RootPath;
            try
            {
                _generator = new ProceduralGenerator(gameData.RootPath);
            }
            catch (ArgumentException exception)
            {
                _logger.Error(exception, "Procedural dungeon resources failed to initialize");
            }

            _retained = new RetainedDungeonContent(gameData.RootPath);

            try
            {
                GameDataContentProvider provider = GameDataContentProvider.ForBaseRoot(gameData.RootPath);
                var current = DungeonGenerationContent.Register(provider).Current;
                foreach (var (entrance, style) in current.Value.AssignmentStyles)
                {
                    if (AssignedPopulation.Load(provider, style) is not { } profile)
                        continue;
                    if (entrance != profile.Entrance || current.Value.AssignedEnemies.ContainsKey(entrance))
                        throw new InvalidDataException("Conflicting assignment population for entrance.");
                    foreach (var group in profile.Groups)
                    foreach (string hash in group.Hashes)
                    {
                        if (!gameData.TryResolveMobTemplate(hash, group.MinimumLevel, out var template)
                            || template.Hash != hash || template.UnresolvedPlaceholder
                            || template.MinLevel > group.MinimumLevel || template.MaxLevel < profile.LevelCap)
                            throw new InvalidDataException("Unresolved assigned population leaf " + hash);
                    }
                    if (profile.Voyage?.NoKillExperience is { IsDefaultOrEmpty: false } excluded)
                        foreach (var hash in excluded)
                            if (!gameData.CanResolveMobHash(hash))
                                throw new InvalidDataException("Unknown kill experience exclusion " + hash);
                    if (profile.Voyage is { } selection)
                        foreach (var hash in selection.Encounters.SelectMany(e => e.Hashes()).Distinct())
                            if (!gameData.TryResolveMobTemplate(hash, 1, out var member) || member.Hash != hash
                                || member.UnresolvedPlaceholder || member.MinLevel > 1
                                || member.MaxLevel < selection.Bands.Max(b => b.Encounter.Single(a => a.Objective).Level))
                                throw new InvalidDataException("Unresolved encounter member " + hash);
                    _populations.Add(entrance, profile);
                    if (profile.Voyage is { } config)
                        foreach (var actor in config.Bands.SelectMany(b => b.Encounter))
                            if (!gameData.TryResolveMobTemplate(actor.Hash, actor.Level, out var template)
                                || template.Hash != actor.Hash || template.UnresolvedPlaceholder
                                || template.MinLevel > 1 || template.MaxLevel < actor.Level)
                                throw new InvalidDataException("Unresolved assigned encounter actor " + actor.Hash);
                    if (profile.Voyage is { } voyage)
                        foreach (var hash in voyage.AdditionalHashes)
                            if (!gameData.TryResolveMobTemplate(hash, voyage.ReferenceLevel, out var leaf) || leaf.Hash != hash
                                || leaf.UnresolvedPlaceholder || leaf.MinLevel > 1 || leaf.MaxLevel < profile.LevelCap)
                                throw new InvalidDataException("Unresolved team actor " + hash);
                }
                _current = current;
                if (_current.Value.Policy?.Population?.IsValid(gameData) != true)
                    _logger.Warn("Dungeon generation is missing a validated ordinary NPC policy.");
                if (requireRetainedContent)
                {
                    _activeContent = DungeonContentIndex.Register(provider).Current.Value;
                    if (_activeContent.Bundles.IsEmpty)
                        _logger.Warn("New mission acceptance requires " + RetainedDungeonContent.CurrentFile
                            + " and its retained original dungeon resources.");
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                _logger.Error(exception, "Dungeon content could not be validated. New mission acceptance is unavailable.");
            }
        }

        /// <summary>True when a current policy and, for production, retained asset identities are available.</summary>
        public bool IsAvailable => _generator != null && Policy?.Population?.IsValid(_gameData) == true
            && (!_requireRetainedContent || _activeContent is { Bundles.IsEmpty: false });

        /// <summary>Freeze the selected profile and exact retained resources before the existing acceptance transaction.</summary>
        public bool ConfigureNewDungeon(QuestDungeonParameters parameters, bool team)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            if (!IsAvailable || (parameters.GeneratorVersion != 0 && parameters.GeneratorVersion != CurrentVersion))
                return false;

            DungeonGenerationPolicy policy = Policy!;
            DungeonGenerationProfile? profile = FindProfile(policy, parameters.Quality, team);
            if (profile == null)
                return false;

            try
            {
                var choices = SelectProfileChoices(parameters.Seed, profile);
                FrozenDungeonStyle? retained = null;
                if (_requireRetainedContent)
                {
                    if (!_activeContent!.Bundles.TryGetValue(choices.Style, out string? identity))
                        throw new InvalidDataException($"Missing retained dungeon revision for style {choices.Style}.");
                    retained = _retained.Resolve(new DungeonContentReference(
                        DungeonContentReference.SupportedSchemaVersion, choices.Style, identity));
                    ValidateCurrentDependency(retained.GenerationSha, GenerationFileName);
                    ValidateCurrentDependency(retained.DoorSha, DoorStylesFileName);
                }

                var rooms = retained?.RoomSet ?? _generator!.LoadStyle(choices.Style);
                parameters.GeneratorVersion = CurrentVersion;
                parameters.IsTeam = team;
                parameters.TokenReward = policy.TokenReward?.Clone();
                parameters.LayoutPlan = BuildPlan(choices, rooms, policy, profile);
                parameters.Content = retained?.Reference;
                return parameters.LayoutPlan.IsValid;
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                _logger.Error(exception, "Dungeon generation profile could not be resolved");
                return false;
            }
        }

        void ValidateCurrentDependency(string expected, string path)
        {
            if (!_current!.Files.Any(file => file.RelativePath == path && file.Sha256 == expected))
                throw new InvalidDataException($"Retained dungeon bundle does not match the active '{path}' snapshot.");
        }

        static DungeonGenerationProfile? FindProfile(DungeonGenerationPolicy policy, int quality, bool team)
            => policy.Profiles.SingleOrDefault(profile => profile.Team == team
                && quality >= profile.MinQuality && quality <= profile.MaxQuality);

        static (int Style, int FloorSize) SelectProfileChoices(int seed, DungeonGenerationProfile profile)
        {
            var random = new Random(seed);
            return (profile.Styles[random.Next(profile.Styles.Length)],
                random.Next(profile.MinFloorSize, profile.MaxFloorSize + 1));
        }

        static DungeonLayoutPlan BuildPlan((int Style, int FloorSize) choices, AORebirth.DungeonGenerator.StyleRoomSet rooms,
            DungeonGenerationPolicy policy, DungeonGenerationProfile profile) => new()
        {
            StyleId = choices.Style,
            FloorCount = profile.Floors,
            FloorSize = choices.FloorSize,
            FloorHeight = policy.FloorHeight,
            BossFloor = profile.Team,
            DescendingFloors = rooms.Transitions?.DescendingFloors ?? false,
            LockedDoorChancePercent = policy.LockedDoorChancePercent
        };

        static bool MatchesProfile(DungeonLayoutPlan actual, DungeonLayoutPlan expected)
            => actual.StyleId == expected.StyleId && actual.FloorCount == expected.FloorCount
                && actual.FloorSize == expected.FloorSize && actual.FloorHeight == expected.FloorHeight
                && actual.BossFloor == expected.BossFloor && actual.DescendingFloors == expected.DescendingFloors
                && actual.LockedDoorChancePercent == expected.LockedDoorChancePercent;

        DungeonDoorStyle? LegacyDoor(int style) => _current?.Value.Doors.TryGetValue(style, out var door) == true
            ? door : null;

        static DungeonPopulationPolicy Population(DungeonGenerationPolicy? policy) => policy?.Population is { } population
            ? new DungeonPopulationPolicy
            {
                SpawnPointChancePercent = population.SpawnPointChancePercent,
                RegularNpcHashes = (string[])population.RegularNpcHashes.Clone()
            }
            : new DungeonPopulationPolicy();

        public bool TryGenerate(QuestDungeonParameters parameters, out DungeonLayout layout)
        {
            ArgumentNullException.ThrowIfNull(parameters);
            if (parameters.GeneratorVersion == 2)
                return TryGenerate(parameters.Seed, parameters.GeneratorVersion, parameters.EntranceInstance, out layout);
            layout = null!;
            if (parameters.GeneratorVersion == 1)
            {
                _logger.Warn(FormattableString.Invariant(
                    $"Cannot reconstruct version 1 mission playfield {parameters.DungeonPlayfield}: the stored seed has no verified captured-layout bundle binding."));
                return false;
            }
            DungeonLayoutPlan? plan = parameters.LayoutPlan;
            if (parameters.GeneratorVersion != CurrentVersion || plan?.IsValid != true
                || parameters.IsTeam != plan.BossFloor || (_generator == null && parameters.Content == null))
                return false;

            try
            {
                NpcTemplateCatalog? npcTemplates = null;
                FrozenDungeonStyle? retained = parameters.Content is { } content ? _retained.Resolve(content, out npcTemplates) : null;
                DungeonGenerationPolicy? policy = retained?.Policy ?? Policy;
                if (retained != null)
                {
                    DungeonGenerationProfile profile = FindProfile(retained.Policy, parameters.Quality, parameters.IsTeam)
                        ?? throw new InvalidDataException("The accepted dungeon has no matching retained profile.");
                    if (retained.Reference.StyleId != plan.StyleId || retained.Policy.Population?.IsValid(npcTemplates!.HasTemplate) != true
                        || !MatchesProfile(plan, BuildPlan(SelectProfileChoices(parameters.Seed, profile),
                            retained.RoomSet, retained.Policy, profile)))
                        throw new InvalidDataException("The accepted dungeon plan or NPC references do not match retained content "
                            + retained.Reference.Sha256 + ".");
                }

                Identity? teamModel = parameters.TeamRoster is { IsValid: true }
                    ? QuestDungeonIds.TeamGeneratorIdentity(parameters.DungeonPlayfield) : null;
                var request = new AORebirth.DungeonGenerator.DungeonGenerationRequest
                {
                    StyleId = plan.StyleId, Seed = parameters.Seed, FloorCount = plan.FloorCount,
                    FloorSize = plan.FloorSize, FloorHeight = plan.FloorHeight, BossFloor = plan.BossFloor,
                    DescendingFloors = plan.DescendingFloors, UseFloorTransitions = true,
                    LockedDoorChancePercent = plan.LockedDoorChancePercent, BuildingInstance = teamModel?.Instance ?? parameters.EntranceInstance
                };
                var result = retained is null
                    ? _generator!.Generate(request) : ProceduralGenerator.Generate(request, retained.RoomSet);
                if (teamModel is Identity generatorIdentity)
                {
                    // Retail team missions reference the same ACG generator in QuestFullUpdate and PlayfieldAnarchyF.
                    result.Generator.Identity = generatorIdentity;
                }
                var doors = retained?.Doors ?? LegacyDoor(plan.StyleId);
                DungeonWorldLayout? geometry = retained == null ? null : DungeonCollisionBuilder.BuildLayout(retained.Catalog, result.Generator);
                if (geometry is not null && !geometry.Collision.HasCollision)
                    throw new InvalidDataException("Accepted dungeon does not have supported original collision geometry.");

                layout = new DungeonLayout(result.Generator, result.Generator.ToByteArray(),
                    new Vector3(result.Spawn.X, result.Spawn.Y, result.Spawn.Z), parameters.Seed,
                    doors is null ? null : doors with { LockedChancePercent = plan.LockedDoorChancePercent })
                {
                    FloorTransitions = result.Transitions, BossRoomIndex = result.BossRoomIndex,
                    Population = Population(policy),
                    Content = retained?.Reference, ResourceRoot = retained?.Root ?? _legacyRoot, Geometry = geometry, Districts = retained?.Districts,
                    RoomSet = retained?.RoomSet, DistrictByIndex = retained?.DistrictByIndex,
                    PlayerCollisionSphere = retained?.PlayerSphere, NpcTemplates = npcTemplates,
                    FindItemPolicy = policy?.FindItem, ReturnItemPolicy = policy?.ReturnItem, RepairMachinePolicy = policy?.RepairMachine,
                    NpcObjectivePolicy = policy?.NpcObjectives, ChestPolicy = policy?.Chests?.Clone()
                };
                return true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
            {
                _logger.Error(exception, $"Dungeon reconstruction failed for playfield {parameters.DungeonPlayfield}, "
                    + $"seed {parameters.Seed}, retained revision {parameters.Content?.Sha256 ?? "historical"}.");
                return false;
            }
        }

        /// <summary>
        /// The layout for <paramref name="seed"/> at <paramref name="version"/>, stamped with the dungeon's building
        /// identity. False for an unknown version or when the generator did not load.
        /// </summary>
        public bool TryGenerate(int seed, int version, int buildingInstance, out DungeonLayout layout)
        {
            layout = null!;
            if (version != 2 || _generator == null)
                return false;

            if (!_built.TryGetValue((seed, buildingInstance), out Built? built))
            {
                try
                {
                    AORebirth.DungeonGenerator.DungeonGenerationResult result = _generator.Generate(new AORebirth.DungeonGenerator.DungeonGenerationRequest
                    {
                        StyleId = TemporaryStyle,
                        Seed = seed,
                        FloorCount = TemporaryFloors,
                        FloorSize = TemporaryFloorSize,
                        LockedDoorChancePercent = TemporaryLockedDoorChancePercent,
                        BuildingInstance = buildingInstance
                    });
                    built = new Built(result.Generator, new Vector3(result.Spawn.X, result.Spawn.Y, result.Spawn.Z));
                }
                catch (Exception exception)
                {
                    _logger.Error(exception, "Procedural dungeon generation failed for seed " + seed.ToString(CultureInfo.InvariantCulture));
                    return false;
                }

                if (_built.Count >= MaxCachedLayouts)
                    _built.Clear();
                _built[(seed, buildingInstance)] = built;
            }

            AcgBuildingGeneratorData generator = built.Generator;
            DungeonDoorStyle? doors = LegacyDoor(generator.Style) is { } style
                ? style with { LockedChancePercent = TemporaryLockedDoorChancePercent }
                : null;
            layout = new DungeonLayout(generator, generator.ToByteArray(), built.Spawn, seed, doors)
            {
                Population = Population(Policy), ResourceRoot = _legacyRoot
            };
            return true;
        }
    }
}
