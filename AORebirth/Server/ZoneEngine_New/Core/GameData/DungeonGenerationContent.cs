namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using ZoneEngine_New.Core.Quests.Dungeons;

internal static class DungeonGenerationContent
{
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

    sealed record DoorStyleRow(int Style, int DoorTemplate, int ExitTemplate);
}

/// <summary>Schema and validated references for the active dungeon archive index.</summary>
internal sealed record DungeonContentIndex(ImmutableDictionary<int, string> Bundles)
{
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
