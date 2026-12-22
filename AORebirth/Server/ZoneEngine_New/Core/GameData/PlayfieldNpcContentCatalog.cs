namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using AORebirth.Core.GameData;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.NpcScripts;

public sealed class PlayfieldNpcContentCatalog
{
    public static PlayfieldNpcContentCatalog Empty { get; } = new();

    public int SchemaVersion { get; set; } = 1;

    public int PlayfieldId { get; set; }

    public WorldNpcDefinition[] Npcs { get; set; } = [];

    public WorldStandaloneShopDefinition[] StandaloneShops { get; set; } = [];
    /// <summary>Authored quest prop instance to exact native terminal instance in this playfield.</summary>
    public Dictionary<int, int> NativeQuestProps { get; set; } = new();
    public HashSpawnDeathSpawnDefinition[] DeathSpawns { get; set; } = [];
    public EquipmentDeathActionDefinition[] EquipmentDeathActions { get; set; } = [];
    public QuestEncounterDefinition[] QuestEncounters { get; set; } = [];
    public SelectedSummonSite[] SelectedSummons { get; set; } = [];

    public static PlayfieldNpcContentCatalog Load(string root, int playfieldId)
    {
        if (string.IsNullOrWhiteSpace(root) || playfieldId <= 0) return Empty;
        string path = Path.Combine(root, GameDataPaths.PlayfieldNpcsRelativePath(playfieldId));
        return File.Exists(path) ? Parse(File.ReadAllText(path), playfieldId) : Empty;
    }

    public static PlayfieldNpcContentCatalog Parse(string json, int expectedPlayfieldId)
    {
        PlayfieldNpcContentCatalog content = JsonSerializer.Deserialize<PlayfieldNpcContentCatalog>(
            json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true })
            ?? throw new InvalidDataException("Playfield NPC content is null.");
        content.Validate(expectedPlayfieldId);
        return content;
    }

    public void Validate(int expectedPlayfieldId)
    {
        if (SchemaVersion != 1 || PlayfieldId != expectedPlayfieldId || Npcs == null || StandaloneShops == null
            || DeathSpawns == null || EquipmentDeathActions == null || QuestEncounters == null || SelectedSummons == null)
            throw new InvalidDataException("Unsupported or incomplete playfield NPC content document.");

        if (NativeQuestProps == null || NativeQuestProps.Any(x => x.Key <= 0 || x.Value >= 0)
            || NativeQuestProps.Values.Distinct().Count() != NativeQuestProps.Count)
            throw new InvalidDataException("Invalid or duplicate native quest prop placement.");

        var vendorPoints = new HashSet<string>(StringComparer.Ordinal);
        var nativeShops = new HashSet<int>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var identities = new HashSet<int>();
        var shopIdentities = new HashSet<int>();
        foreach (WorldNpcDefinition npc in Npcs)
        {
            if (npc == null || npc.PlayfieldId != PlayfieldId || string.IsNullOrWhiteSpace(npc.Key)
                || !keys.Add(npc.Key) || npc.InstanceId <= 0 || !identities.Add(npc.InstanceId)
                || string.IsNullOrWhiteSpace(npc.Name) || npc.Stats == null || npc.Textures == null
                || npc.Meshes == null || npc.Presentation == null)
                throw new InvalidDataException("Invalid or duplicate playfield NPC definition.");

            RequireTransform(npc.Position, npc.Rotation, npc.Key);
            if (npc.Textures.Any(t => t == null || t.Place < 0 || t.Id < 0)
                || npc.Meshes.Any(m => m == null))
                throw new InvalidDataException("Invalid playfield NPC appearance: " + npc.Key);

            if (npc.VendorSpawnPoint is { } point && (string.IsNullOrWhiteSpace(point)
                || point != SpawnPointKey.Normalize(point) || !vendorPoints.Add(point)
                || npc.Vendor == null || npc.Stats.GetValueOrDefault((int)CharacterStat.MonsterData) <= 0))
                throw new InvalidDataException("Invalid or duplicate vendor spawn binding: " + npc.Key);
            if (npc.Vendor != null)
            {
                RequireVendor(npc.Vendor);
                if (!shopIdentities.Add(npc.Vendor.InstanceId))
                    throw new InvalidDataException("Duplicate playfield shop identity.");
            }
        }

        foreach (WorldStandaloneShopDefinition shop in StandaloneShops)
        {
            if (shop == null || shop.PlayfieldId != PlayfieldId || string.IsNullOrWhiteSpace(shop.Key)
                || !keys.Add(shop.Key) || string.IsNullOrWhiteSpace(shop.Provenance))
                throw new InvalidDataException("Invalid or duplicate standalone shop definition.");

            RequireTransform(shop.Position, shop.Rotation, shop.Key);
            if (shop.NativeInstance is int instance && (instance >= 0 || !nativeShops.Add(instance)))
                throw new InvalidDataException("Invalid or duplicate native shop placement: " + shop.Key);
            RequireVendor(shop.Vendor);
            if (!shopIdentities.Add(shop.Vendor.InstanceId))
                throw new InvalidDataException("Duplicate playfield shop identity.");
        }

        var encounters = new HashSet<string>(StringComparer.Ordinal);
        foreach (QuestEncounterDefinition encounter in QuestEncounters)
        {
            if (encounter == null || !encounter.IsValid() || !encounters.Add(encounter.Key))
                throw new InvalidDataException($"Invalid or duplicate quest encounter in playfield {PlayfieldId}.");
        }

        var summonTargets = new HashSet<int>();
        foreach (SelectedSummonSite site in SelectedSummons)
        {
            if (site == null || site.TargetTemplateId <= 0 || !summonTargets.Add(site.TargetTemplateId)
                || string.IsNullOrWhiteSpace(site.PlacementHash) || !site.PlacementHash.All(char.IsAsciiLetterOrDigit)
                || !float.IsFinite(site.UseRange) || site.UseRange <= 0
                || site.Position is not { Length: 3 } || site.Position.Any(v => !float.IsFinite(v))
                || site.FacingDegrees is < 0 or > 360 || string.IsNullOrWhiteSpace(site.Provenance))
                throw new InvalidDataException($"Invalid or duplicate selected summon site in playfield {PlayfieldId}.");
        }

        var spawnPoints = new HashSet<string>(StringComparer.Ordinal);
        foreach (HashSpawnDeathSpawnDefinition deathSpawn in DeathSpawns)
        {
            if (deathSpawn == null || string.IsNullOrWhiteSpace(deathSpawn.SpawnPoint)
                || deathSpawn.SpawnPoint != SpawnPointKey.Normalize(deathSpawn.SpawnPoint)
                || !spawnPoints.Add(deathSpawn.SpawnPoint)
                || string.IsNullOrWhiteSpace(deathSpawn.SuccessorHash)
                || deathSpawn.SpawnPoint.StartsWith(deathSpawn.SuccessorHash + "@", StringComparison.Ordinal)
                || deathSpawn.SuccessorLevel <= 0 || deathSpawn.DelaySeconds < 0
                || deathSpawn.PositionOffset is not { Length: 3 } || deathSpawn.PositionOffset.Any(v => !float.IsFinite(v))
                || deathSpawn.FacingDegrees is < 0 or > 360
                || deathSpawn.TerminationItemIds is not { Length: 2 }
                || deathSpawn.TerminationItemIds[0] <= 0 || deathSpawn.TerminationItemIds[1] < deathSpawn.TerminationItemIds[0]
                || string.IsNullOrWhiteSpace(deathSpawn.Provenance))
                throw new InvalidDataException($"Invalid or duplicate death spawn binding in playfield {PlayfieldId}.");
        }
        var deathActionSources = new HashSet<string>(StringComparer.Ordinal);
        foreach (EquipmentDeathActionDefinition action in EquipmentDeathActions)
        {
            if (action == null || string.IsNullOrWhiteSpace(action.SourceHash)
                || action.SourceHash.Length > 8 || !action.SourceHash.All(char.IsAsciiLetterOrDigit)
                || !deathActionSources.Add(action.SourceHash)
                || action.TerminationItemIds is not { Length: 2 }
                || action.TerminationItemIds[0] <= 0 || action.TerminationItemIds[1] <= 0
                || action.ChancePercent is < 1 or > 100 || string.IsNullOrWhiteSpace(action.Provenance))
                throw new InvalidDataException($"Invalid or duplicate equipment death action in playfield {PlayfieldId}.");
        }
    }

    internal static void RequireTransform(float[] position, float[] rotation, string key)
    {
        if (position is not { Length: 3 } || position.Any(v => !float.IsFinite(v))
            || rotation is not { Length: 4 } || rotation.Any(v => !float.IsFinite(v))
            || rotation.All(v => v == 0)) throw new InvalidDataException("Invalid playfield NPC transform: " + key);
    }

    internal static void RequireVendor(WorldVendorDefinition vendor)
    {
        if (!IsValidVendor(vendor))
            throw new InvalidDataException("Invalid vendor identity, template, sell modifier or stock.");
    }

    internal static bool IsValidVendor(WorldVendorDefinition? vendor)
        => vendor is { InstanceId: > 0, TemplateId: > 0, Stock.Length: > 0 }
            && vendor.SellModifier is not <= 0
            && !vendor.Stock.Where((row, index) => row == null || row.Slot != index
            || row.LowId <= 0 || row.HighId <= 0 || row.Quality <= 0 || row.ServiceNanoId < 0
            || row.CrystalNanoId is <= 0 || row.MinimumRecipientLevel is <= 0
            || (row.ServiceNanoId == 0 && (row.CrystalNanoId.HasValue || row.MinimumRecipientLevel.HasValue))).Any();
}

/// <summary>One placed target and its combat landing for native selected-object summon programs.</summary>
public sealed record SelectedSummonSite
{
    public required int TargetTemplateId { get; init; }
    public required string PlacementHash { get; init; }
    public required float UseRange { get; init; }
    public required float[] Position { get; init; }
    public required int FacingDegrees { get; init; }
    public required string Provenance { get; init; }
}

/// <summary>Enables the equipped termination program for one placed NPC leaf in this playfield.</summary>
public sealed record EquipmentDeathActionDefinition
{
    public required string SourceHash { get; init; }
    public required int[] TerminationItemIds { get; init; }
    public required int ChancePercent { get; init; }
    public required string Provenance { get; init; }
}

/// <summary>One authored successor for a specific world spawn point and its equipped termination effect.</summary>
public sealed record HashSpawnDeathSpawnDefinition
{
    public required string SpawnPoint { get; init; }
    public required string SuccessorHash { get; init; }
    public required int SuccessorLevel { get; init; }
    public required float[] PositionOffset { get; init; }
    public required int FacingDegrees { get; init; }
    public required int DelaySeconds { get; init; }
    public required int[] TerminationItemIds { get; init; }
    public required string Provenance { get; init; }
}
