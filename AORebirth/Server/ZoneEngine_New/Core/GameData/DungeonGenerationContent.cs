namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ZoneEngine_New.Core.Quests.Dungeons;

// Exact, reviewed observations only. No extrapolation to another puller level,
// difficulty or room, and no implicit population when a binding is absent.
internal sealed record AssignedEnemyRule(string Quest, string Difficulty, int PullerLevel,
    int Room, int Point, string Hash, int Level);

internal sealed record AssignedGroup(string Name, ImmutableArray<string> Hashes, int MinimumLevel);
internal sealed record AssignedArea(ImmutableArray<int> Rooms, int ChancePercent, int Minimum, ImmutableArray<int> Weights);
internal sealed record AssignedLevels(string Difficulty, int LowPercent, int HighPercent, int MinimumIncrease);
internal sealed record AssignedFloorTarget(int Minimum, int Maximum);
internal sealed record AssignedLanding(int Room, float X, float Y, float Z);
internal sealed record AssignedActor(string Hash, int Level, float X, float Z, bool Objective = false);
internal sealed record AssignedDifficulty(string Difficulty, int Low, int High, int PerRoomPercent,
    ImmutableArray<int> Weights, ImmutableArray<AssignedActor> Encounter, AssignedLanding? FinalLanding = null, int? MinimumStep = null);
internal sealed record AssignedSuccessor(string Hash, float X, float Z, int Delay, int Repeat = 0);
internal sealed record AssignedMember(string Hash, float X, float Z, ImmutableArray<AssignedSuccessor> OnDefeat);
internal sealed record AssignedEncounter(string Hash, string? FallbackBand = null, bool RetireHelpers = false,
    ImmutableArray<AssignedMember> Members = default, float? OriginX = null, float? OriginZ = null,
    ImmutableArray<int> Locations = default, int ReferenceLevel = 0, int MemberLevel = 0)
{
    internal IEnumerable<string> Hashes()
    {
        yield return Hash;
        if (!Members.IsDefaultOrEmpty)
            foreach (var actor in Members)
            {
                yield return actor.Hash;
                foreach (var child in actor.OnDefeat)
                    yield return child.Hash;
            }
    }
}

internal sealed record AssignedVoyage(int ReferenceLevel, int Puller, int Partner, int Floors, int Grid, int Height, ImmutableArray<int> Growth,
    int Platform, int Forward, int Back, int Final, int ReturnItem, string Objective, ImmutableArray<AssignedLanding> Starts,
    ImmutableArray<AssignedLanding> Ends, AssignedLanding Chamber, ImmutableArray<string> AdditionalHashes, ImmutableArray<AssignedDifficulty> Bands,
    ImmutableArray<AssignedEncounter> Encounters, MissionTokenRewardPolicy? TeamTokens = null,
    ImmutableArray<string> NoKillExperience = default)
{
    internal AORebirth.DungeonGenerator.DungeonTransitionMap Transitions(string difficulty)
    {
        AORebirth.DungeonGenerator.DungeonTransitionRoom Role(AssignedLanding p, int button, int boss = 0)
            => new(p.Room, new(p.X, p.Y, p.Z), Platform, button, boss);
        return new(Starts.Select(p => Role(p, Back)).ToArray(), Ends.Select(p => Role(p, Forward, Final)).ToArray(),
            [Role(Bands.Single(b => b.Difficulty == difficulty).FinalLanding ?? Chamber, Back)], false);
    }

    internal void Validate(AssignedPopulation owner)
    {
        if (ReferenceLevel <= 0 || ReferenceLevel > owner.LevelCap || Puller <= 0 || Partner <= 0 || Floors is < 2 or > 8 || Grid is < 1 or > 32 || Height is < 1 or > ushort.MaxValue
            || Growth.IsDefaultOrEmpty || Growth.Any(n => n is < 1 or > 40) || Platform <= 0 || Forward <= 0 || Back <= 0 || Final <= 0
            || Starts.IsDefaultOrEmpty || Ends.IsDefaultOrEmpty || Chamber == null
            || Starts.Concat(Ends).Append(Chamber).Any(p => p == null || p.Room < 0)
            || Starts.DistinctBy(p => p.Room).Count() != Starts.Length || Ends.DistinctBy(p => p.Room).Count() != Ends.Length
            || Bands.IsDefaultOrEmpty || !Bands.Select(b => b.Difficulty).Order().SequenceEqual(owner.Levels.Select(l => l.Difficulty).Order())
            || Bands.Any(b => b.Low < 1 || b.High < b.Low || b.High > owner.LevelCap || b.PerRoomPercent <= 0
                || ReturnItem <= 0 || string.IsNullOrWhiteSpace(Objective) || b.Encounter.IsDefaultOrEmpty
                || b.FinalLanding != null && b.FinalLanding.Room != Chamber.Room
                || b.Encounter.Count(a => a.Objective) != 1 || b.Encounter.Single(a => a.Objective).Level < b.High
                || b.Encounter.Any(a => string.IsNullOrWhiteSpace(a.Hash) || a.Level < 1 || a.Level > owner.LevelCap)
                || b.Weights.IsDefaultOrEmpty || AdditionalHashes.IsDefaultOrEmpty || AdditionalHashes.Any(string.IsNullOrWhiteSpace) || b.Weights.Length != owner.Groups.Length + 1 || b.Weights.Any(w => w < 0)
                || b.MinimumStep < 0 || b.MinimumStep > owner.LevelCap
                || b.Weights.Sum(w => (long)w) > int.MaxValue
                || !b.Weights.Where((w, i) => w > 0 && (i == owner.Groups.Length || owner.Groups[i].MinimumLevel == 1)).Any()))
            throw new InvalidDataException("Invalid assigned team generation profile.");
        if (TeamTokens is { IsValid: false })
            throw new InvalidDataException("Invalid assigned team token policy.");
        if (!NoKillExperience.IsDefault && (NoKillExperience.Any(string.IsNullOrWhiteSpace)
            || NoKillExperience.Distinct().Count() != NoKillExperience.Length))
            throw new InvalidDataException("Invalid assigned kill experience exclusions.");
        if (Encounters.IsDefaultOrEmpty || Encounters.Any(e => e == null || string.IsNullOrWhiteSpace(e.Hash))
            || Encounters.DistinctBy(e => e.Hash).Count() != Encounters.Length)
            throw new InvalidDataException("Missing or ambiguous encounter selection.");
        foreach (var e in Encounters)
        {
            if (e.FallbackBand != null && !Bands.Any(b => b.Difficulty == e.FallbackBand
                    && b.Encounter.Single(a => a.Objective).Hash == e.Hash)
                || !e.Members.IsDefaultOrEmpty && (e.ReferenceLevel is < 2 or > 400 || e.MemberLevel is < 1 or > 400)
                || !e.Locations.IsDefault && (e.Members.IsDefaultOrEmpty || e.Locations.IsEmpty || e.Locations[0] != 0
                    || e.Locations.Distinct().Count() != e.Locations.Length
                    || e.Locations.Any(i => i < 0 || i >= e.Members.Length))
                || !e.Members.IsDefaultOrEmpty && e.Members.Any(m => m == null || string.IsNullOrWhiteSpace(m.Hash)
                    || m.OnDefeat.IsDefaultOrEmpty || m.OnDefeat.Any(s => s == null || string.IsNullOrWhiteSpace(s.Hash)
                        || s.Delay is < 0 or > 86400 || s.Repeat is < 0 or > 86400)))
                throw new InvalidDataException("Invalid encounter composition for " + e.Hash);
        }
    }
}

internal sealed record AssignedPopulation(uint Entrance, string Quest, int LevelCap, int AssistanceRadius,
    ImmutableArray<AssignedGroup> Groups, ImmutableArray<AssignedArea> Areas, ImmutableArray<AssignedLevels> Levels,
    AssignedFloorTarget? FloorTarget = null, AssignedVoyage? Voyage = null)
{
    // Spawns.json already owns the playfield's population. Keep the optional
    // assigned rules separate from its static spawns and the frozen layout identity.
    sealed record SpawnFile(int SchemaVersion, int PlayfieldId, AssignedPopulation? AssignedPopulation);

    internal static AssignedPopulation? Load(GameDataContentProvider provider, int style)
    {
        if (provider.ReadPlayfieldSpawns(style) is not { } bytes)
            return null;
        var file = JsonSerializer.Deserialize<SpawnFile>(bytes.AsSpan(), RetainedDungeonContent.JsonOptions);
        if (file == null || file.SchemaVersion != AORebirth.Core.GameData.PlayfieldSpawnsData.SupportedSchemaVersion
            || file.PlayfieldId != style)
            throw new InvalidDataException("Invalid assigned playfield spawn catalog.");
        file.AssignedPopulation?.Validate();
        return file.AssignedPopulation;
    }

    internal void Validate()
    {
        if (Entrance == 0 || string.IsNullOrWhiteSpace(Quest) || LevelCap <= 0 || AssistanceRadius < 0
            || FloorTarget is { } range && (range.Minimum <= 0 || range.Maximum < range.Minimum)
            || Groups.IsDefaultOrEmpty || Areas.IsDefaultOrEmpty || Levels.IsDefaultOrEmpty
            || Groups.Any(g => g == null || string.IsNullOrWhiteSpace(g.Name) || g.Hashes.IsDefaultOrEmpty
                || g.Hashes.Any(string.IsNullOrWhiteSpace) || g.MinimumLevel < 1 || g.MinimumLevel > LevelCap)
            || Groups.DistinctBy(g => g.Name).Count() != Groups.Length
            || Groups.SelectMany(g => g.Hashes).GroupBy(h => h).Any(g => g.Count() > 1)
            || Levels.Any(l => l == null || string.IsNullOrWhiteSpace(l.Difficulty) || l.LowPercent <= 0
                || l.HighPercent < l.LowPercent || l.MinimumIncrease < 0)
            || Levels.DistinctBy(l => l.Difficulty).Count() != Levels.Length
            || Areas.Any(a => a == null || a.Rooms.IsDefaultOrEmpty || a.Rooms.Any(i => i < 0)
                || a.ChancePercent is < 0 or > 100 || a.Minimum < 0 || a.Weights.IsDefaultOrEmpty
                || a.Weights.Length != Groups.Length || a.Weights.Any(w => w < 0)
                || a.Weights.Sum(w => (long)w) > int.MaxValue
                || !a.Weights.Where((weight, index) => weight > 0 && Groups[index].MinimumLevel == 1).Any())
            || Areas.SelectMany(a => a.Rooms).GroupBy(i => i).Any(g => g.Count() > 1))
            throw new InvalidDataException("Invalid assigned dungeon population.");
        Voyage?.Validate(this);
    }
}

/// <summary>Validated dungeon policy and retained private input identities, published by the shared GameData provider.</summary>
internal sealed record DungeonGenerationContent(DungeonGenerationPolicy? Policy,
    ImmutableDictionary<int, DungeonDoorStyle> Doors)
{
    internal const string ModuleId = "MissionDungeons";
    internal ImmutableDictionary<uint, int> AssignmentStyles { get; init; } = ImmutableDictionary<uint, int>.Empty;

    internal ImmutableDictionary<uint, ImmutableArray<AssignedEnemyRule>> AssignedEnemies { get; init; }
        = ImmutableDictionary<uint, ImmutableArray<AssignedEnemyRule>>.Empty;

    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<DungeonGenerationContent>>> Slots = new();

    internal static ContentSlot<DungeonGenerationContent> Register(GameDataContentProvider provider)
        => Slots.GetValue(provider, static owner => new(() =>
            owner.Register(new ContentModule<DungeonGenerationContent>(ModuleId, 1,
                [new(DungeonLayoutGenerator.GenerationFileName, Required: false),
                 new(DungeonLayoutGenerator.DoorStylesFileName, Required: false),
                 new(AORebirth.DungeonGenerator.DungeonEntranceMap.FileName, Required: false)], [], Load)))).Value;

    static DungeonGenerationContent Load(ContentInputs inputs)
    {
        var generation = inputs.Optional(DungeonLayoutGenerator.GenerationFileName);
        var doors = inputs.Optional(DungeonLayoutGenerator.DoorStylesFileName);
        var policy = generation is { } generationBytes ? DungeonGenerationPolicy.Parse(generationBytes.Span) : null;
        var doorStyles = doors is { } doorBytes ? ParseDoors(doorBytes.Span) : ImmutableDictionary<int, DungeonDoorStyle>.Empty;
        var populations = ImmutableDictionary.CreateBuilder<uint, ImmutableArray<AssignedEnemyRule>>();
        var styles = ImmutableDictionary.CreateBuilder<uint, int>();
        if (inputs.Optional(AORebirth.DungeonGenerator.DungeonEntranceMap.FileName) is { } bytes)
        {
            var map = JsonSerializer.Deserialize<DoorStylesFile>(bytes.Span, RetainedDungeonContent.JsonOptions)
                ?? throw new InvalidDataException("Invalid dungeon entrance catalog.");
            foreach (var row in map.Styles.Where(s => s.MissionEntrance != 0))
            {
                if (row.Style <= 0 || row.DoorTemplate <= 0 || row.ExitTemplate <= 0 || doorStyles.ContainsKey(row.Style))
                    throw new InvalidDataException("Invalid assigned dungeon door binding.");
                styles.Add(row.MissionEntrance, row.Style);
                if (row.OrdinaryEnemies is { Length: > 0 } rules)
                {
                    if (rules.Any(r => r == null || string.IsNullOrWhiteSpace(r.Quest) || string.IsNullOrWhiteSpace(r.Difficulty)
                            || r.PullerLevel <= 0 || r.Room < 0 || r.Point < 0 || string.IsNullOrWhiteSpace(r.Hash) || r.Level <= 0)
                        || rules.DistinctBy(r => (r.Quest, r.Difficulty, r.PullerLevel, r.Room, r.Point)).Count() != rules.Length)
                        throw new InvalidDataException("Invalid or duplicate ordinary assignment.");
                    populations.Add(row.MissionEntrance, [..rules]);
                }
            }
        }
        return new(policy, doorStyles) { AssignmentStyles = styles.ToImmutable(), AssignedEnemies = populations.ToImmutable() };
    }

    internal static ImmutableDictionary<int, DungeonDoorStyle> ParseDoors(ReadOnlySpan<byte> bytes)
    {
        var file = JsonSerializer.Deserialize<DoorStylesFile>(bytes, RetainedDungeonContent.JsonOptions)
            ?? throw new InvalidDataException("Invalid dungeon door styles.");
        int open = Math.Clamp(file.OpenChancePercent, 0, 100);
        int locked = Math.Clamp(file.LockedChancePercent, 0, 100);
        var result = ImmutableDictionary.CreateBuilder<int, DungeonDoorStyle>();
        foreach (DoorStyleRow row in file.Styles ?? [])
        {
            if (row.Style > 0 && row.DoorTemplate > 0 && row.ExitTemplate > 0)
                result[row.Style] = new DungeonDoorStyle(row.DoorTemplate, row.ExitTemplate, open, locked);
        }

        return result.ToImmutable();
    }

    sealed class DoorStylesFile
    {
        public int OpenChancePercent { get; init; }
        public int LockedChancePercent { get; init; }
        public List<DoorStyleRow> Styles { get; init; } = [];
    }

    sealed record DoorStyleRow(int Style, int DoorTemplate, int ExitTemplate, uint MissionEntrance = 0,
        AssignedEnemyRule[]? OrdinaryEnemies = null);
}

/// <summary>The active dependency selector used only for acceptance; historical restoration does not depend on it.</summary>
internal sealed record DungeonContentIndex(ImmutableDictionary<int, string> Bundles)
{
    const string ModuleId = "MissionDungeonActiveContent";
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<DungeonContentIndex>>> Slots = new();

    internal static ContentSlot<DungeonContentIndex> Register(GameDataContentProvider provider)
    {
        DungeonGenerationContent.Register(provider);
        return Slots.GetValue(provider, static owner => new(() =>
            owner.Register(new ContentModule<DungeonContentIndex>(ModuleId, 1,
                [new(RetainedDungeonContent.CurrentFile, Required: false)], [DungeonGenerationContent.ModuleId], Load)))).Value;
    }

    static DungeonContentIndex Load(ContentInputs inputs)
    {
        if (inputs.Optional(RetainedDungeonContent.CurrentFile) is not { } bytes)
            return new(ImmutableDictionary<int, string>.Empty);

        var policy = inputs.RequireDependency<DungeonGenerationContent>(DungeonGenerationContent.ModuleId).Value.Policy;
        return Parse(bytes.Span, policy);
    }

    internal static DungeonContentIndex Parse(ReadOnlySpan<byte> bytes, DungeonGenerationPolicy? policy)
    {
        var value = JsonSerializer.Deserialize<BundleIndex>(bytes, RetainedDungeonContent.JsonOptions);
        if (value?.SchemaVersion != DungeonContentReference.SupportedSchemaVersion || value.Styles is not { Count: > 0 }
            || value.Styles.Any(style => !new DungeonContentReference(value.SchemaVersion, style.Key, style.Value).IsValid))
            throw new InvalidDataException("Invalid active retained dungeon content index.");
        if (policy is null || !policy.Profiles.SelectMany(profile => profile.Styles).ToHashSet().SetEquals(value.Styles.Keys))
            throw new InvalidDataException("Active retained dungeon styles do not match the validated generation profiles.");

        return new(value.Styles.ToImmutableDictionary());
    }

    sealed class BundleIndex
    {
        public int SchemaVersion { get; init; }
        public Dictionary<int, string> Styles { get; init; } = [];
    }
}

internal sealed class DungeonGenerationPolicy
{
    public int FloorHeight { get; init; }
    public int LockedDoorChancePercent { get; init; }
    public DungeonPopulationPolicy? Population { get; init; }
    public DungeonFindItemPolicy? FindItem { get; init; }
    public DungeonFindItemPolicy? ReturnItem { get; init; }
    public DungeonRepairMachinePolicy? RepairMachine { get; init; }
    public DungeonNpcObjectivePolicy? NpcObjectives { get; init; }
    public MissionChestPolicy? Chests { get; init; }
    public MissionTokenRewardPolicy? TokenReward { get; init; }
    public ImmutableArray<DungeonGenerationProfile> Profiles { get; init; } = [];

    internal static DungeonGenerationPolicy Parse(ReadOnlySpan<byte> bytes)
    {
        var value = JsonSerializer.Deserialize<DungeonGenerationPolicy>(bytes, RetainedDungeonContent.JsonOptions);
        if (value == null || value.Population is not { SpawnPointChancePercent: >= 0 and <= 100, RegularNpcHashes.Length: > 0 }
            || value.Population.RegularNpcHashes.Any(string.IsNullOrWhiteSpace)
            || value.Population.RegularNpcHashes.Distinct(StringComparer.Ordinal).Count() != value.Population.RegularNpcHashes.Length
            || value.FloorHeight is <= 0 or > 255
            || (value.TokenReward != null && !value.TokenReward.IsValid)
            || (value.Chests != null && !value.Chests.IsValid)
            || value.LockedDoorChancePercent is < 0 or > 100 || value.Profiles.IsDefaultOrEmpty
            || value.Profiles.Any(p => p.MinQuality < 1 || p.MinQuality > p.MaxQuality
                || p.Styles.IsDefaultOrEmpty || p.Styles.Any(s => s <= 0) || p.Floors < (p.Team ? 2 : 1) || p.Floors > 8
                || (!p.Team && p.Floors != 1) || p.MinFloorSize < 3 || p.MaxFloorSize > 40 || p.MinFloorSize > p.MaxFloorSize))
            throw new InvalidDataException("Invalid dungeon generation policy.");

        for (int i = 0; i < value.Profiles.Length; i++)
        for (int j = i + 1; j < value.Profiles.Length; j++)
        {
            if (value.Profiles[i].Team == value.Profiles[j].Team && value.Profiles[i].MinQuality <= value.Profiles[j].MaxQuality
                && value.Profiles[j].MinQuality <= value.Profiles[i].MaxQuality)
                throw new InvalidDataException("Overlapping dungeon generation profiles.");
        }

        return value;
    }
}

internal sealed record DungeonGenerationProfile(bool Team, int MinQuality, int MaxQuality, ImmutableArray<int> Styles,
    int Floors, int MinFloorSize, int MaxFloorSize);
