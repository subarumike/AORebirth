namespace AORebirth.Interfaces.Persistence.World;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
}
