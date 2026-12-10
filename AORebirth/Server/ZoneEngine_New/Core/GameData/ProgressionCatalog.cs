namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using AORebirth.Core.GameData;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>The denomination of an authored progression reward, before source-specific modifiers.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProgressionRewardUnit { Experience, ShadowKnowledge, LevelPercent }

/// <summary>One immutable source for XP level rows and the editable shadowknowledge conversion policy.</summary>
public sealed record ProgressionCatalog(ImmutableSortedDictionary<int, XpLevelEntry> Levels, ShadowKnowledgePolicy? ShadowKnowledge)
{
    public const string FileName = "Progression.json";
    internal const string ModuleId = "CharacterProgression";
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<ProgressionCatalog>>> Slots = new();
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() } };

    public static ProgressionCatalog Empty { get; } = new(ImmutableSortedDictionary<int, XpLevelEntry>.Empty, null);

    public int ShadowFloor(int level)
    {
        int floor = 0;
        int first = ShadowKnowledge?.FirstLevel ?? 200;
        foreach (var pair in Levels)
            if (pair.Key >= first && pair.Key < level)
                floor = checked(floor + pair.Value.NextLevelXp);
        return floor;
    }

    internal static ContentSlot<ProgressionCatalog> Register(GameDataContentProvider provider)
        => Slots.GetValue(provider, static owner => new(() => owner.Register(new ContentModule<ProgressionCatalog>(
            ModuleId, 1, [new(GameDataPaths.XpFileName, Required: false, AllowOverride: true),
                new(FileName, Required: false, AllowOverride: true)], [], Load)))).Value;

    static ProgressionCatalog Load(ContentInputs inputs)
    {
        var xp = inputs.Optional(GameDataPaths.XpFileName);
        var policy = inputs.Optional(FileName);
        return Parse(xp, policy);
    }

    internal static ProgressionCatalog Parse(ReadOnlyMemory<byte>? xp, ReadOnlyMemory<byte>? policy)
    {
        var levels = ImmutableSortedDictionary.CreateBuilder<int, XpLevelEntry>();
        if (xp is { } bytes)
        {
            using var document = JsonDocument.Parse(bytes);
            int floor = 0;
            var rows = new SortedDictionary<int, LevelRow>();
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, NoKillXpFamilyCatalog.PropertyName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!int.TryParse(property.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int level) || level < 1)
                    throw new InvalidDataException("Xp.json contains an unsupported progression key: " + property.Name);
                var row = property.Value.Deserialize<LevelRow>(JsonOptions)
                    ?? throw new InvalidDataException("Xp.json has an empty level row.");
                if (row.NextLevelXp < 0 || row.KillAward < 0 || row.XPKillRange < 0 || !rows.TryAdd(level, row))
                    throw new InvalidDataException("Invalid or duplicate XP level: " + level);
            }
            foreach ((int level, LevelRow row) in rows)
            {
                levels.Add(level, new XpLevelEntry { Level = level, FloorXp = floor,
                    NextLevelXp = row.NextLevelXp, KillAward = row.KillAward, XpKillRange = row.XPKillRange });
                floor = checked(floor + row.NextLevelXp);
            }
        }
        ShadowKnowledgePolicy? shadow = policy is { } policyBytes
            ? JsonSerializer.Deserialize<ShadowKnowledgePolicy>(policyBytes.Span, JsonOptions)
                ?? throw new InvalidDataException("Progression.json is empty.")
            : null;
        shadow?.Validate(levels);
        return new(levels.ToImmutable(), shadow);
    }

    sealed class LevelRow
    {
        public int KillAward { get; init; }
        public int NextLevelXp { get; init; }
        public int XPKillRange { get; init; }
    }
}

/// <summary>Numbers and source eligibility are authored in canonical Progression.json, never supplied by a caller fallback.</summary>
public sealed record ShadowKnowledgePolicy
{
    public int Version { get; init; }
    public int FirstLevel { get; init; }
    public int MaximumLevel { get; init; }
    public int XpPerSk { get; init; }
    public int MaximumFaction { get; init; }
    public bool PoolAtMaximumLevel { get; init; }
    public bool RubikaKillResearch { get; init; }
    public bool QuestShadowKnowledge { get; init; }
    public bool DailyShadowKnowledge { get; init; }
    public bool QuestFactionScaling { get; init; }
    public bool DailyFactionScaling { get; init; }
    public ImmutableDictionary<int, CharacterStat> FactionStats { get; init; } = ImmutableDictionary<int, CharacterStat>.Empty;

    internal void Validate(ImmutableSortedDictionary<int, XpLevelEntry>.Builder levels)
    {
        // The client itself changes currency at 200 and stops shadowlevels at 220.
        if (Version != 1 || FirstLevel != 200 || MaximumLevel != 220 || XpPerSk <= 0 || MaximumFaction <= 0
            || FactionStats.Count != 3 || new HashSet<CharacterStat>(FactionStats.Values).Count != 3
            || !FactionStats.ContainsKey(0) || !FactionStats.ContainsKey(1) || !FactionStats.ContainsKey(2))
            throw new InvalidDataException("Invalid or unsupported shadowknowledge policy.");
        foreach (CharacterStat stat in FactionStats.Values)
            if (stat is not (CharacterStat.GOS or CharacterStat.ClanRedeemed or CharacterStat.OTUnredeemed))
                throw new InvalidDataException("Unsupported shadowknowledge faction stat.");
        for (int level = FirstLevel; level <= MaximumLevel; level++)
            if (!levels.TryGetValue(level, out XpLevelEntry? row) || (level < MaximumLevel && row.NextLevelXp <= 0))
                throw new InvalidDataException("Incomplete shadowlevel table: " + level);
    }

    /// <summary>Native Gamecode GetSKForXP: round the coefficient to float, multiply, truncate, then floor at zero.</summary>
    internal int ConvertXp(long xp, int faction)
    {
        float coefficient = (float)(Math.Clamp(faction, 0, MaximumFaction) * (double)(float)(1.0 / XpPerSk) / MaximumFaction);
        return (int)Math.Clamp(Math.Truncate(coefficient * (double)xp), 0, int.MaxValue);
    }

    internal int ScaleSk(long sk, int faction)
        => (int)Math.Clamp(sk * (long)Math.Clamp(faction, 0, MaximumFaction) / MaximumFaction, 0, int.MaxValue);
}
