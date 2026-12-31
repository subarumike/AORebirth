namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AORebirth.Core.GameData;
using AORebirth.DungeonGenerator;
using AORebirth.World.Collision;
using ZoneEngine_New.Core.Quests.Dungeons;

/// <summary>Resolves private, content-addressed original dungeon resources from the selected GameData tree.</summary>
internal sealed class RetainedDungeonContent(string gameDataRoot)
{
    internal const string Folder = "Missions/DungeonContent";
    internal const string CurrentFile = Folder + "/Current.json";
    const string IdentityHeader = "AORebirth dungeon content v1\n";

    const int MaxRetainedStyles = 16;
    readonly RetainedResourceCache<DungeonContentReference, FrozenDungeonStyle> _retained = new(MaxRetainedStyles);
    readonly RetainedMissionNpcContent _npcs = new(gameDataRoot);

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true,
        PropertyNameCaseInsensitive = true
    };

    internal static void ValidatePackage(string gameDataRoot)
    {
        if (GameDataContentProvider.ReadCanonicalFile(gameDataRoot, CurrentFile) is not { } indexBytes)
            return;

        byte[] generationBytes = GameDataContentProvider.ReadCanonicalFile(gameDataRoot, DungeonLayoutGenerator.GenerationFileName)
            ?? throw new InvalidDataException("The retained dungeon index requires a dungeon generation policy.");
        byte[] doorBytes = GameDataContentProvider.ReadCanonicalFile(gameDataRoot, DungeonLayoutGenerator.DoorStylesFileName)
            ?? throw new InvalidDataException("The retained dungeon index requires active dungeon door styles.");
        var policy = DungeonGenerationPolicy.Parse(generationBytes);
        var index = DungeonContentIndex.Parse(indexBytes, policy);
        string generationIdentity = Hash(generationBytes);
        string doorIdentity = Hash(doorBytes);
        var reader = new RetainedDungeonContent(gameDataRoot);
        foreach ((int style, string identity) in index.Bundles)
        {
            FrozenDungeonStyle retained = reader.Resolve(new DungeonContentReference(
                DungeonContentReference.SupportedSchemaVersion, style, identity));
            if (retained.GenerationSha != generationIdentity || retained.DoorSha != doorIdentity)
                throw new InvalidDataException($"Retained dungeon style {style} does not match the active generation or door styles.");
        }
    }

    internal FrozenDungeonStyle Resolve(DungeonContentReference reference) => Resolve(reference, out _);

    internal FrozenDungeonStyle Resolve(DungeonContentReference reference, out NpcTemplateCatalog npcTemplates)
    {
        if (!reference.IsValid)
            throw new InvalidDataException("Invalid retained dungeon content reference.");

        FrozenDungeonStyle style = _retained.Get(reference, Load);
        npcTemplates = _npcs.Resolve(style.NpcContentIdentity);
        return style;
    }

    FrozenDungeonStyle Load(DungeonContentReference reference)
    {
        int style = reference.StyleId;
        string directory = Folder + "/" + reference.Sha256;
        string styleFolder = "Playfields/" + style.ToString(CultureInfo.InvariantCulture) + "/";
        string[] required =
        [
            DungeonLayoutGenerator.GenerationFileName, DungeonLayoutGenerator.DoorStylesFileName, DungeonEntranceMap.FileName,
            GameDataPaths.DynelCollisionFileName, "NpcCatalog.json",
            styleFolder + GameDataPaths.MetadataFileName, styleFolder + GameDataPaths.RoomsFileName,
            styleFolder + GameDataPaths.DistrictsFileName, styleFolder + GameDataPaths.SurfacesFileName,
            styleFolder + "DCGA.png", styleFolder + "GNDA.png"
        ];
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var identity = new StringBuilder(IdentityHeader);
        foreach (string path in required.Order(StringComparer.Ordinal))
        {
            byte[] file = GameDataContentProvider.ReadCanonicalFile(gameDataRoot, directory + "/" + path)
                ?? throw new InvalidDataException($"Retained dungeon content {reference.Sha256} is missing '{path}'.");
            if (file.Length == 0)
                throw new InvalidDataException($"Retained dungeon content {reference.Sha256} has an empty '{path}'.");
            bytes.Add(path, file);
            identity.Append(path).Append(' ').Append(Hash(file)).Append('\n');
        }

        if (!string.Equals(Hash(Encoding.UTF8.GetBytes(identity.ToString())), reference.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException($"Retained dungeon content digest mismatch for style {style}: {reference.Sha256}.");

        byte[] generationBytes = bytes[DungeonLayoutGenerator.GenerationFileName];
        byte[] doorBytes = bytes[DungeonLayoutGenerator.DoorStylesFileName];
        DungeonGenerationPolicy policy = DungeonGenerationPolicy.Parse(generationBytes);
        DungeonDoorStyle door = DungeonGenerationContent.ParseDoors(doorBytes).TryGetValue(style, out var styleDoor)
            ? styleDoor : throw new InvalidDataException($"Retained dungeon content has no door style for {style}.");

        string districtsPath = styleFolder + GameDataPaths.DistrictsFileName;
        var districts = JsonSerializer.Deserialize<PlayfieldDistrictsData>(bytes[districtsPath], JsonOptions)
            ?? throw new InvalidDataException($"Invalid retained district data for style {style}.");
        if (districts.SchemaVersion != PlayfieldDistrictsData.SupportedSchemaVersion || districts.RecordId != style
            || districts.Districts is not { Length: > 0 }
            || districts.Districts.Select(district => district.DistrictIndex).Distinct().Count() != districts.Districts.Length)
            throw new InvalidDataException($"Invalid retained district definitions in '{districtsPath}'.");

        var dynel = JsonSerializer.Deserialize<DynelCollisionData>(bytes[GameDataPaths.DynelCollisionFileName], JsonOptions);
        if (dynel?.SchemaVersion != DynelCollisionData.SupportedSchemaVersion
            || dynel.PlayerSphere is not { Radius: > 0, CenterY: > 0 } player
            || !float.IsFinite(player.Radius) || !float.IsFinite(player.CenterY))
            throw new InvalidDataException("Retained dungeon content has no valid player collision sphere.");

        DungeonStyleCatalog catalog = DungeonStyleCatalog.Load(style, name => bytes[styleFolder + name]);
        var entrances = DungeonEntranceMap.Parse(bytes[DungeonEntranceMap.FileName], style);
        return new(reference, Hash(generationBytes), Hash(doorBytes), Path.Combine(gameDataRoot, directory), policy, door,
            catalog, StyleRoomSet.Load(catalog, entrances), districts,
            districts.Districts.ToImmutableDictionary(district => district.DistrictIndex), player,
            RetainedMissionNpcContent.ReadStyleDependency(bytes[RetainedMissionNpcContent.ReferenceFile]));
    }

    // A mission with no encounters needs only the original room resources. Pin the
    // exact physical inputs and reject drift instead of silently changing an active map.
    internal AssignedStyle ReadAssignedStyle(int style, string expectedMapHash)
    {
        string prefix = GameDataPaths.PlayfieldRelativeDirectory(style).Replace('\\', '/') + "/";
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var identity = new StringBuilder(IdentityHeader);
        foreach (string name in new[] { DungeonEntranceMap.FileName, GameDataPaths.MetadataFileName,
                     GameDataPaths.RoomsFileName, GameDataPaths.DistrictsFileName, GameDataPaths.SurfacesFileName,
                     "DCGA.png", "GNDA.png" })
        {
            string path = name == DungeonEntranceMap.FileName ? name : prefix + name;
            var data = GameDataContentProvider.ReadCanonicalFile(gameDataRoot, path);
            if (data is not { Length: > 0 })
                throw new InvalidDataException($"Missing original dungeon resource {path}.");
            files.Add(name, data);
            identity.Append(path).Append(' ').Append(Hash(data)).Append('\n');
        }
        var map = files[DungeonEntranceMap.FileName];
        if (Hash(map) != expectedMapHash || !DungeonGenerationContent.ParseDoors(map).TryGetValue(style, out var doors))
            throw new InvalidDataException("The dungeon entrance snapshot changed or has no door binding.");
        var catalog = DungeonStyleCatalog.Load(style, name => files[name]);
        var rooms = StyleRoomSet.Load(catalog, DungeonEntranceMap.Parse(map, style));
        var districts = JsonSerializer.Deserialize<PlayfieldDistrictsData>(files[GameDataPaths.DistrictsFileName], JsonOptions);
        if (districts?.SchemaVersion != PlayfieldDistrictsData.SupportedSchemaVersion || districts.RecordId != style
            || districts.Districts is not { Length: > 0 } || districts.Districts.Length != rooms.All.Count
            || rooms.All.Any(room => !catalog.SurfacePayloads.ContainsKey(room.RoomId)))
            throw new InvalidDataException("Assigned dungeon room resources do not match.");
        return new AssignedStyle(catalog, rooms, doors, districts, Hash(Encoding.UTF8.GetBytes(identity.ToString())));
    }

    internal sealed record AssignedStyle(DungeonStyleCatalog Catalog, StyleRoomSet Rooms, DungeonDoorStyle Doors,
        PlayfieldDistrictsData Districts, string Digest);

    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

internal sealed record FrozenDungeonStyle(DungeonContentReference Reference, string GenerationSha, string DoorSha,
    string Root, DungeonGenerationPolicy Policy, DungeonDoorStyle Doors, DungeonStyleCatalog Catalog,
    StyleRoomSet RoomSet, PlayfieldDistrictsData Districts, ImmutableDictionary<int, PlayfieldDistrictEntry> DistrictByIndex,
    CollisionSphereData PlayerSphere, string NpcContentIdentity);
