namespace AORebirth.Database.Domain.World;

using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;

using MySqlConnector;

public sealed partial class MySqlWorldSpawnLifecycleDao(Func<MySqlConnection> createConnection, Func<int>? allocateIdentity = null)
    : IWorldSpawnLifecycleDao
{
    const string ScopePredicate = "Playfield=@playfield AND Instance=@instance";
    const string PlacementPredicate = ScopePredicate + " AND Placement=@placement";

    public async Task<IReadOnlyDictionary<string, WorldSpawnLifecycleState>> LoadAsync(
        WorldSpawnScope scope, CancellationToken cancellationToken)
    {
        await using var connection = createConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Placement,Version,OperationId,Cycle,Phase,SuccessorHash,SuccessorLevel,DeadlineUtcTicks,Health,Damage"
            + " FROM world_spawn_lifecycle WHERE " + ScopePredicate;
        BindScope(command, scope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<string, WorldSpawnLifecycleState>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(reader.GetString(0), new WorldSpawnLifecycleState(
                reader.GetInt64(1), new Guid(reader.GetFieldValue<byte[]>(2)), reader.GetInt64(3),
                (WorldSpawnPhase)reader.GetByte(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.IsDBNull(7) ? null : new DateTime(reader.GetInt64(7), DateTimeKind.Utc),
                reader.IsDBNull(8) ? null : reader.GetInt32(8),
                reader.IsDBNull(9) ? null : JsonSerializer.Deserialize<WorldSpawnDamage[]>(reader.GetString(9))));
        }
        return result;
    }

    public async Task<bool> TryCommitAsync(WorldSpawnScope scope, string placement, long expectedVersion,
        WorldSpawnLifecycleState next, CancellationToken cancellationToken)
        => (await CommitAsync(scope, placement, expectedVersion, next, null, [], [], cancellationToken)
            .ConfigureAwait(false)).Committed;

    public Task<WorldSpawnCommitResult> CommitDeathAsync(WorldSpawnScope scope, string placement, long expectedVersion,
        WorldSpawnLifecycleState next, WorldSpawnCorpse corpse, IReadOnlyList<WorldQuestKillCredit> questCredits,
        IReadOnlyList<WorldKillXpAward> experience, CancellationToken cancellationToken)
        => Task.Run(() => CommitAsync(scope, placement, expectedVersion, next, corpse, questCredits, experience, cancellationToken),
            cancellationToken);

    private async Task<WorldSpawnCommitResult> CommitAsync(WorldSpawnScope scope, string placement, long expectedVersion,
        WorldSpawnLifecycleState next, WorldSpawnCorpse? corpse, IReadOnlyList<WorldQuestKillCredit> questCredits,
        IReadOnlyList<WorldKillXpAward> experience, CancellationToken cancellationToken)
    {
        if (expectedVersion < 0 || next.Version != checked(expectedVersion + 1) || next.Operation == Guid.Empty)
            throw new ArgumentException("A lifecycle operation requires a new version and operation ID.", nameof(next));
        if (next.DeadlineUtc is DateTime deadline && deadline.Kind != DateTimeKind.Utc)
            throw new ArgumentException("World spawn deadlines must be UTC.", nameof(next));

        await using var connection = createConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using MySqlTransaction? transaction = corpse == null ? null
            : await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = expectedVersion == 0
            ? "INSERT INTO world_spawn_lifecycle "
                + "(Playfield,Instance,Placement,Version,OperationId,Cycle,Phase,SuccessorHash,SuccessorLevel,DeadlineUtcTicks,Health,Damage)"
                + " VALUES (@playfield,@instance,@placement,@version,@operation,@cycle,@phase,@hash,@level,@deadline,@health,@damage)"
            : "UPDATE world_spawn_lifecycle SET Version=@version,OperationId=@operation,Cycle=@cycle,Phase=@phase,"
                + "SuccessorHash=@hash,SuccessorLevel=@level,DeadlineUtcTicks=@deadline,Health=@health,Damage=@damage"
                + " WHERE " + PlacementPredicate + " AND Version=@expected";
        BindScope(command, scope);
        command.Parameters.AddWithValue("@placement", placement);
        command.Parameters.AddWithValue("@version", next.Version);
        command.Parameters.AddWithValue("@operation", next.Operation.ToByteArray());
        command.Parameters.AddWithValue("@cycle", next.Cycle);
        command.Parameters.AddWithValue("@phase", (byte)next.Phase);
        command.Parameters.AddWithValue("@hash", next.SuccessorHash);
        command.Parameters.AddWithValue("@level", next.SuccessorLevel);
        command.Parameters.AddWithValue("@deadline", next.DeadlineUtc?.Ticks);
        command.Parameters.AddWithValue("@health", next.Health);
        command.Parameters.AddWithValue("@damage", next.Damage == null ? null : JsonSerializer.Serialize(next.Damage));
        if (expectedVersion != 0)
            command.Parameters.AddWithValue("@expected", expectedVersion);

        int changed = 0;
        try
        {
            changed = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (MySqlException error) when (expectedVersion == 0 && error.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            // A racing writer or a retried insert owns this placement now. Read its operation ID.
        }

        if (changed == 1)
        {
            if (transaction == null)
                return new WorldSpawnCommitResult(true, []);
            if (experience.Count != 0)
                MySqlCharacterPersistenceDao.EnqueueWorldKillXp(connection, transaction, next.Operation, experience,
                    questCredits.Where(credit => credit.Completion).Select(credit => credit.CharacterId), cancellationToken);
            await InsertCorpseAsync(connection, transaction, scope, next.Operation, corpse!, cancellationToken)
                .ConfigureAwait(false);
            return await CommitQuestCreditsAsync(readOnly: false).ConfigureAwait(false);
        }

        using var verify = connection.CreateCommand();
        verify.Transaction = transaction;
        verify.CommandText = "SELECT 1 FROM world_spawn_lifecycle WHERE " + PlacementPredicate
            + " AND Version=@version AND OperationId=@operation";
        if (corpse != null)
        {
            verify.CommandText += " AND EXISTS (SELECT 1 FROM world_spawn_corpses WHERE CorpseId=@corpse AND OperationId=@operation)";
            verify.Parameters.AddWithValue("@corpse", corpse.Id);
        }
        BindScope(verify, scope);
        verify.Parameters.AddWithValue("@placement", placement);
        verify.Parameters.AddWithValue("@version", next.Version);
        verify.Parameters.AddWithValue("@operation", next.Operation.ToByteArray());
        if (await verify.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) == null)
            return new WorldSpawnCommitResult(false, []);
        return transaction == null ? new WorldSpawnCommitResult(true, [])
            : await CommitQuestCreditsAsync(readOnly: true).ConfigureAwait(false);

        async Task<WorldSpawnCommitResult> CommitQuestCreditsAsync(bool readOnly)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<WorldQuestKillProgress> progress =
                MySqlMissionDao.ApplyWorldKillCredits(connection, transaction!, next.Operation, questCredits, readOnly);
            if (readOnly)
                return new WorldSpawnCommitResult(true, progress);

            try
            {
                await transaction!.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                throw new WorldSpawnCommitOutcomeUnknownException(error);
            }
            return new WorldSpawnCommitResult(true, progress);
        }
    }

    static void BindScope(MySqlCommand command, WorldSpawnScope scope)
    {
        command.Parameters.AddWithValue("@playfield", scope.Playfield);
        command.Parameters.AddWithValue("@instance", scope.Instance);
    }
}
