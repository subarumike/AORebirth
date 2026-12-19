namespace ZoneEngine_New.Core.GameData;

using System;
using System.Linq;

/// <summary>An authored conversation encounter in an ordinary team's private playfield.</summary>
public sealed record QuestEncounterDefinition
{
    public required string Key { get; init; }
    public required string Contact { get; init; }
    public required string[] ActiveQuests { get; init; }
    public required QuestEncounterActor[] Actors { get; init; }
    public required string Provenance { get; init; }
    public bool AllowContactAfterDefeat { get; init; }
    public string[] RepeatableQuests { get; init; } = [];
    public string[] RetireSpawnHashes { get; init; } = [];

    internal bool IsValid()
        => IsTag(Key, 64) && IsTag(Contact, 8) && !string.IsNullOrWhiteSpace(Provenance)
            && ActiveQuests is { Length: > 0 and <= 16 } && ActiveQuests.All(hash => IsTag(hash, 4) && hash.Length == 4)
            && ActiveQuests.Distinct(StringComparer.Ordinal).Count() == ActiveQuests.Length
            && Actors is { Length: > 0 and <= 12 } && Actors.All(actor => actor is not null && actor.IsValid())
            && Actors.Select(actor => actor.Hash).Distinct(StringComparer.Ordinal).Count() == Actors.Length
            && RepeatableQuests is { Length: <= 16 }
            && RepeatableQuests.All(hash => ActiveQuests.Contains(hash, StringComparer.Ordinal))
            && RepeatableQuests.Distinct(StringComparer.Ordinal).Count() == RepeatableQuests.Length
            && RetireSpawnHashes is { Length: <= 32 }
            && RetireSpawnHashes.All(hash => IsTag(hash, 8) && hash != Contact
                && Actors.All(actor => hash != actor.Hash && hash != actor.Reinforcements?.Hash))
            && RetireSpawnHashes.Distinct(StringComparer.Ordinal).Count() == RetireSpawnHashes.Length;

    internal bool HasValidRetirementReferences(IGameData data, int resource)
    {
        if (RetireSpawnHashes.Length == 0)
            return true;

        var placements = data.GetPlayfieldSpawns(resource).Spawns ?? [];
        var deathSpawns = data.GetPlayfieldNpcs(resource).DeathSpawns;
        foreach (string hash in RetireSpawnHashes)
        {
            var matching = placements.Where(point => point.HashText == hash).ToArray();
            if (matching.Length == 0 || !data.CanResolveMobHash(hash) || data.IsStaticSpawnHash(hash)
                || matching.Any(point => point.StaticTemplateId.HasValue || point.StandaloneShopKey != null
                    || point.NpcTemplateHash != null && point.NpcTemplateHash != hash)
                || deathSpawns.Any(binding => binding.SpawnPoint.StartsWith(hash + "@", StringComparison.Ordinal)))
                return false;
        }
        return true;
    }

    internal static bool IsTag(string value, int maximum)
        => value is { Length: > 0 } && value.Length <= maximum && value.All(char.IsAsciiLetterOrDigit);

    internal static bool IsPosition(float[] value)
        => value is { Length: 3 } && value.All(float.IsFinite);
}

public sealed record QuestEncounterActor
{
    public required string Hash { get; init; }
    public required int Level { get; init; }
    public required float[] Position { get; init; }
    public int FacingDegrees { get; init; }
    public int[] CombatNanos { get; init; } = [];
    public int CastIntervalSeconds { get; init; }
    public QuestEncounterReinforcements? Reinforcements { get; init; }

    internal bool IsValid()
        => QuestEncounterDefinition.IsTag(Hash, 8) && Level is >= 1 and <= 400
            && QuestEncounterDefinition.IsPosition(Position) && FacingDegrees is >= 0 and <= 360
            && CombatNanos is { Length: <= 8 } && CombatNanos.All(id => id > 0)
            && (CombatNanos.Length == 0 ? CastIntervalSeconds == 0 : CastIntervalSeconds is >= 1 and <= 3600)
            && (Reinforcements == null || Reinforcements.IsValid()
                && !string.Equals(Hash, Reinforcements.Hash, StringComparison.Ordinal));
}

/// <summary>Each health crossing can introduce one wave. Offsets are relative to the living actor.</summary>
public sealed record QuestEncounterReinforcements
{
    public required string Hash { get; init; }
    public required int Level { get; init; }
    public required int[] HealthThresholds { get; init; }
    public required float[][] Offsets { get; init; }

    internal bool IsValid()
        => QuestEncounterDefinition.IsTag(Hash, 8) && Level is >= 1 and <= 400
            && HealthThresholds is { Length: > 0 and <= 6 } && HealthThresholds.All(value => value is > 0 and < 100)
            && HealthThresholds.SequenceEqual(HealthThresholds.Distinct().OrderDescending())
            && Offsets is { Length: > 0 and <= 6 } && Offsets.All(QuestEncounterDefinition.IsPosition);
}
