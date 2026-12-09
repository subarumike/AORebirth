namespace AORebirth.Interfaces.Persistence.World;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Interfaces.Persistence.Characters;

public enum WorldSpawnPhase : byte
{
    Ready,
    PendingSuccessor,
    ActiveSuccessor,
    Cooldown
}

public readonly record struct WorldSpawnScope(int Playfield, int Instance);

public readonly record struct WorldSpawnDamage(int IdentityType, int Instance, int Damage, bool IsPlayer);

public sealed record WorldSpawnLifecycleState(
    long Version,
    Guid Operation,
    long Cycle,
    WorldSpawnPhase Phase,
    string? SuccessorHash,
    int? SuccessorLevel,
    DateTime? DeadlineUtc,
    int? Health,
    WorldSpawnDamage[]? Damage);

public readonly record struct WorldCorpseTexture(int Place, int Id, int Unknown);

public readonly record struct WorldCorpseMaterial(string Material, int Texture, int Unknown1, int Unknown2);

public sealed record WorldCorpseAppearance(
    string TemplateHash, int Level, string Name, int OwnerType, int OwnerInstance, int LootWinner,
    float X, float Y, float Z, float HeadingX, float HeadingY, float HeadingZ, float HeadingW,
    bool WoreRobe, double CollisionRadius, int TimeExistCentiseconds, DateTime PublishAtUtc, DateTime ReservedUntilUtc,
    KeyValuePair<int, int>[] Stats, WorldCorpseTexture[] Textures, WorldCorpseMaterial[] Materials);

public sealed record WorldSpawnCorpse(
    int Id, WorldCorpseAppearance Appearance, DateTime ExpiresAtUtc, int Credits, bool Opened,
    PersistedItemData[] Items);

public sealed record WorldSpawnCommitResult(bool Committed, IReadOnlyList<WorldQuestKillProgress> QuestProgress);

/// <summary>The death transaction began committing, but the store could not acknowledge its outcome.</summary>
public sealed class WorldSpawnCommitOutcomeUnknownException(Exception inner)
    : Exception("The world spawn death commit outcome is unknown.", inner);

/// <summary>Durable progress of authored world spawns, scoped to their resource and instance.</summary>
public interface IWorldSpawnLifecycleDao
{
    Task<IReadOnlyDictionary<string, WorldSpawnLifecycleState>> LoadAsync(
        WorldSpawnScope scope, CancellationToken cancellationToken);

    /// <summary>
    /// Writes one version atomically. Version zero expects an absent row. Repeating the same
    /// operation after a lost database response succeeds only while that operation is current.
    /// </summary>
    Task<bool> TryCommitAsync(WorldSpawnScope scope, string placement, long expectedVersion,
        WorldSpawnLifecycleState next, CancellationToken cancellationToken);

    Task<WorldSpawnCommitResult> CommitDeathAsync(WorldSpawnScope scope, string placement, long expectedVersion,
        WorldSpawnLifecycleState next, WorldSpawnCorpse corpse, IReadOnlyList<WorldQuestKillCredit> questCredits,
        IReadOnlyList<WorldKillXpAward> experience, CancellationToken cancellationToken);

    Task<IReadOnlyList<WorldSpawnCorpse>> LoadCorpsesAsync(
        WorldSpawnScope scope, DateTime nowUtc, CancellationToken cancellationToken);

    Task<WorldSpawnCorpse> AllocateCorpseAsync(WorldSpawnCorpse draft, CancellationToken cancellationToken);

    Task ExpireCorpseAsync(WorldSpawnScope scope, int corpseId, DateTime nowUtc, CancellationToken cancellationToken);

    /// <summary>Removes one bounded oldest-first batch, including corpses from unloaded scopes.</summary>
    Task<int> SweepExpiredCorpsesAsync(DateTime nowUtc, CancellationToken cancellationToken);
}
