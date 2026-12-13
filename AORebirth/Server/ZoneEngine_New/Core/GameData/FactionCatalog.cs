namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using SmokeLounge.AOtomation.Messaging.GameData;

/// <summary>Signed native standings and identity-bound NPC rewards, loaded before combat.</summary>
public sealed record FactionCatalog
{
    public const string FileName = "Faction.json";
    internal const string ModuleId = "Faction";
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<FactionCatalog>>> Slots = new();
    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() } };

    public static FactionCatalog Empty { get; } = new();
    [JsonRequired] public int Version { get; init; }
    [JsonRequired] public int Expansion { get; init; }
    [JsonRequired] public ImmutableDictionary<CharacterStat, FactionCounter> Counters { get; init; } = ImmutableDictionary<CharacterStat, FactionCounter>.Empty;
    [JsonRequired] public ImmutableArray<int> NativeSetValues { get; init; } = [];
    [JsonRequired] public ImmutableArray<FactionKillPolicy> Kills { get; init; } = [];

    internal static ContentSlot<FactionCatalog> Register(GameDataContentProvider provider)
        => Slots.GetValue(provider, static owner => new(() =>
        {
            NpcTemplateContentDependency.Register(owner);
            return owner.Register(new ContentModule<FactionCatalog>(ModuleId, 1,
                [new(FileName, Required: false, AllowOverride: true)], ["NpcTemplates"],
                inputs => inputs.Optional(FileName) is { } bytes ? Parse(bytes) : Empty));
        })).Value;

    internal static FactionCatalog Parse(ReadOnlyMemory<byte> bytes)
    {
        FactionCatalog catalog = JsonSerializer.Deserialize<FactionCatalog>(bytes.Span, Options)
            ?? throw new InvalidDataException("Faction.json is empty.");
        if (catalog.Version != 1 || catalog.Expansion < 0 || catalog.Counters.Count != 13
            || catalog.NativeSetValues.IsDefaultOrEmpty || catalog.NativeSetValues.Distinct().Count() != catalog.NativeSetValues.Length)
            throw new InvalidDataException("Unsupported or incomplete faction policy.");
        foreach ((CharacterStat stat, FactionCounter counter) in catalog.Counters)
            if (!IsNativeCounter(stat) || counter.Initial != 0 || counter.Minimum >= counter.Initial || counter.Maximum <= counter.Initial)
                throw new InvalidDataException("Invalid native faction counter: " + stat);
        var ranges = new Dictionary<string, List<(int First, int Last)>>(StringComparer.Ordinal);
        foreach (FactionKillPolicy kill in catalog.Kills)
        {
            if (string.IsNullOrWhiteSpace(kill.Hash) || kill.MinimumLevel < 1 || kill.MaximumLevel < kill.MinimumLevel
                || kill.MonsterData <= 0 || kill.Sharing != "FullPerMember" || kill.AwardOrder != "AfterExperience"
                || kill.Rewards.IsDefaultOrEmpty || string.IsNullOrWhiteSpace(kill.Evidence))
                throw new InvalidDataException("Invalid faction NPC binding: " + kill.Hash);
            if (!ranges.TryGetValue(kill.Hash, out var bands))
                ranges.Add(kill.Hash, bands = []);
            if (bands.Any(b => b.First <= kill.MaximumLevel && b.Last >= kill.MinimumLevel))
                throw new InvalidDataException("Overlapping faction NPC bindings: " + kill.Hash);
            bands.Add((kill.MinimumLevel, kill.MaximumLevel));
            var seen = new HashSet<CharacterStat>();
            foreach (FactionChange change in kill.Rewards)
            {
                if (!seen.Add(change.Counter) || !catalog.Counters.TryGetValue(change.Counter, out FactionCounter? counter)
                    || change.Direction is not (-1 or 1) || change.MinimumAward < 0
                    || !ValidPercent(change.StandingPercent) || !ValidPercent(change.GapPercent)
                    || (change.Direction > 0 && (change.Ceiling <= counter.Initial || change.Ceiling > counter.Maximum)))
                    throw new InvalidDataException("Invalid faction change for " + kill.Hash);
            }
        }
        return catalog;
    }

    internal void ValidateNpcReferences(IGameData data)
    {
        foreach (FactionKillPolicy kill in Kills)
            foreach (int level in new[] { kill.MinimumLevel, kill.MaximumLevel })
                if (!data.TryResolveMobTemplate(kill.Hash, level, out var npc) || npc.UnresolvedPlaceholder
                    || !npc.Stats.TryGetValue((int)CharacterStat.MonsterData, out int body) || body != kill.MonsterData)
                    throw new InvalidDataException("Faction NPC identity does not resolve: " + kill.Hash);
    }

    internal FactionKillPolicy? Find(string? hash, int level, int monsterData, int expansion)
        => expansion == Expansion && hash is not null ? Kills.FirstOrDefault(k => k.Hash == hash
            && k.MinimumLevel <= level && k.MaximumLevel >= level && k.MonsterData == monsterData) : null;

    internal int Apply(FactionChange change, int current)
    {
        FactionCounter counter = Counters[change.Counter];
        long standing = Math.Abs((long)current);
        long amount = Math.Max(change.MinimumAward, (long)Math.Floor(standing * change.StandingPercent / 100));
        if (change.Direction > 0)
        {
            long gap = Math.Max(0L, (long)change.Ceiling - current);
            amount = Math.Min(amount, (long)Math.Floor(gap * change.GapPercent / 100));
        }
        if (amount == 0)
            return current;
        // A new reward never repairs an unrelated historical out-of-range input.
        return change.Direction > 0 ? (int)Math.Max(current, Math.Min((long)current + amount, counter.Maximum))
            : (int)Math.Min(current, Math.Max((long)current - amount, counter.Minimum));
    }

    internal bool CanSet(CharacterStat stat, int value)
        => Counters.TryGetValue(stat, out FactionCounter? counter) && NativeSetValues.Contains(value)
            && value >= counter.Minimum && value <= counter.Maximum;

    internal static bool IsNativeCounter(CharacterStat stat)
        => stat >= CharacterStat.OTArmedForces && stat <= CharacterStat.ClanRedeemed;

    static bool ValidPercent(double value) => double.IsFinite(value) && value >= 0 && value <= 100;
}

public sealed record FactionCounter(int Initial, int Minimum, int Maximum);

public sealed record FactionChange(CharacterStat Counter, int Direction, int Ceiling,
    double StandingPercent, double GapPercent, int MinimumAward);

public sealed record FactionKillPolicy
{
    public string Hash { get; init; } = "";
    public int MonsterData { get; init; }
    public int MinimumLevel { get; init; }
    public int MaximumLevel { get; init; }
    [JsonRequired] public bool AllowRaids { get; init; }
    public string Sharing { get; init; } = "";
    public string AwardOrder { get; init; } = "";
    public string Evidence { get; init; } = "";
    public ImmutableArray<FactionChange> Rewards { get; init; } = [];
}

/// <summary>Compatibility declaration for the existing NPC loader; no second file reader.</summary>
internal static class NpcTemplateContentDependency
{
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<bool>> Registrations = new();
    internal static void Register(GameDataContentProvider provider)
        => _ = Registrations.GetValue(provider, static owner => new(() =>
        {
            owner.RegisterCompatibility(new("NpcTemplates", "NpcTemplateCatalog", null, ["NpcTemplates.json"], []));
            return true;
        })).Value;
}
