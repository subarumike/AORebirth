namespace AORebirth.Database.Domain.World;

using System;
using System.Collections.Generic;
using System.Data;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Database.Domain.Characters;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;

using MySqlConnector;

using SmokeLounge.AOtomation.Messaging.GameData;

public sealed partial class MySqlWorldSpawnLifecycleDao
{
    private const int CorpseExpiryBatchSize = 64;

    public Task<WorldSpawnCorpse> AllocateCorpseAsync(WorldSpawnCorpse draft, CancellationToken cancellationToken)
        => Task.Run(() =>
        {
            Func<int> allocate = allocateIdentity ?? throw new InvalidOperationException("Missing shared item identity allocator.");
            int id = allocate();
            foreach (PersistedItemData loot in draft.Items)
            {
                loot.InstanceId = allocate();
                loot.ContainerInstance = id;
            }
            return draft with { Id = id };
        }, cancellationToken);

    private static async Task InsertCorpseAsync(MySqlConnection connection, MySqlTransaction transaction,
        WorldSpawnScope scope, Guid operation, WorldSpawnCorpse corpse, CancellationToken cancellationToken)
    {
        if (corpse.Id <= 0 || corpse.Opened || corpse.Credits < 0 || corpse.ExpiresAtUtc.Kind != DateTimeKind.Utc
            || corpse.ExpiresAtUtc <= corpse.Appearance.PublishAtUtc)
            throw new ArgumentException("Invalid initial world corpse state.", nameof(corpse));

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO world_spawn_corpses "
            + "(CorpseId,Playfield,Instance,OperationId,ExpiresAtUtcTicks,Credits,Appearance)"
            + " VALUES (@corpse,@playfield,@instance,@operation,@expires,@credits,@appearance)";
        BindScope(command, scope);
        command.Parameters.AddWithValue("@corpse", corpse.Id);
        command.Parameters.AddWithValue("@operation", operation.ToByteArray());
        command.Parameters.AddWithValue("@expires", corpse.ExpiresAtUtc.Ticks);
        command.Parameters.AddWithValue("@credits", corpse.Credits);
        command.Parameters.AddWithValue("@appearance", JsonSerializer.Serialize(corpse.Appearance));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        foreach (PersistedItemData item in corpse.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.ContainerType != (int)IdentityType.Corpse || item.ContainerInstance != corpse.Id)
                throw new ArgumentException("A world corpse item must be owned by that corpse.", nameof(corpse));
            // This method is reached only through the off-tick lifecycle writer.
            MySqlCharacterPersistenceDao.WriteItem(connection, transaction, item);
        }
    }

    public async Task<IReadOnlyList<WorldSpawnCorpse>> LoadCorpsesAsync(
        WorldSpawnScope scope, DateTime nowUtc, CancellationToken cancellationToken)
    {
        // The caller awaits this during off-tick playfield construction.
        await using var connection = createConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using MySqlTransaction transaction =
            await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
        await ExpireCorpsesAsync(connection, transaction, scope, nowUtc, null, cancellationToken).ConfigureAwait(false);

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CorpseId,Appearance,ExpiresAtUtcTicks,Credits,Opened FROM world_spawn_corpses "
            + "WHERE " + ScopePredicate + " AND ExpiresAtUtcTicks>@now";
        BindScope(command, scope);
        command.Parameters.AddWithValue("@now", nowUtc.Ticks);
        var candidates = new List<WorldSpawnCorpse>();
        await using (MySqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                int id = reader.GetInt32(0);
                var appearance = JsonSerializer.Deserialize<WorldCorpseAppearance>(reader.GetString(1))
                    ?? throw new InvalidOperationException($"Missing appearance of durable world corpse {id}.");
                candidates.Add(new WorldSpawnCorpse(id, appearance,
                    new DateTime(reader.GetInt64(2), DateTimeKind.Utc), reader.GetInt32(3), reader.GetBoolean(4), []));
            }
        }

        var corpses = new List<WorldSpawnCorpse>(candidates.Count);
        using var items = connection.CreateCommand();
        items.Transaction = transaction;
        items.CommandText = "SELECT " + MySqlCharacterPersistenceDao.ItemColumns
            + " FROM item_instances WHERE ContainerType=@type AND ContainerInstance=@corpse ORDER BY ContainerPlacement";
        items.Parameters.AddWithValue("@type", (int)IdentityType.Corpse);
        var idParameter = items.Parameters.AddWithValue("@corpse", 0);
        foreach (WorldSpawnCorpse corpse in candidates)
        {
            idParameter.Value = corpse.Id;
            var rows = new List<PersistedItemData>();
            await using MySqlDataReader reader = await items.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                rows.Add(MySqlCharacterPersistenceDao.ReadItem(reader));
            if (!corpse.Opened || rows.Count != 0)
                corpses.Add(corpse with { Items = rows.ToArray() });
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return corpses;
    }

    public Task ExpireCorpseAsync(WorldSpawnScope scope, int corpseId, DateTime nowUtc, CancellationToken cancellationToken)
        => Task.Run(() => RunCorpseExpiryAsync(scope, corpseId, nowUtc, cancellationToken), cancellationToken);

    public Task<int> SweepExpiredCorpsesAsync(DateTime nowUtc, CancellationToken cancellationToken)
        => RunCorpseExpiryAsync(null, null, nowUtc, cancellationToken);

    private async Task<int> RunCorpseExpiryAsync(WorldSpawnScope? scope, int? corpseId, DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        await using var connection = createConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using MySqlTransaction transaction =
            await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int removed = await ExpireCorpsesAsync(connection, transaction, scope, nowUtc, corpseId, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return removed;
    }

    private static async Task<int> ExpireCorpsesAsync(MySqlConnection connection, MySqlTransaction transaction,
        WorldSpawnScope? scope, DateTime nowUtc, int? corpseId, CancellationToken cancellationToken)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Corpse expiry cutoff must use UTC.", nameof(nowUtc));
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        string predicate = "ExpiresAtUtcTicks<=@now";
        if (scope.HasValue)
        {
            predicate += " AND " + ScopePredicate;
            BindScope(command, scope.Value);
        }
        if (corpseId.HasValue)
        {
            predicate += " AND CorpseId=@corpse";
            command.Parameters.AddWithValue("@corpse", corpseId.Value);
        }
        command.Parameters.AddWithValue("@now", nowUtc.Ticks);
        command.Parameters.AddWithValue("@limit", CorpseExpiryBatchSize);
        // Cash claims lock corpse metadata before inventory, so expiry uses the same order.
        command.CommandText = "SELECT CorpseId FROM world_spawn_corpses WHERE " + predicate
            + " ORDER BY ExpiresAtUtcTicks,CorpseId LIMIT @limit FOR UPDATE";
        var expired = new List<int>(CorpseExpiryBatchSize);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                expired.Add(reader.GetInt32(0));
        }
        if (expired.Count == 0)
            return 0;

        command.Parameters.Clear();
        string[] ids = new string[expired.Count];
        for (int i = 0; i < expired.Count; i++)
        {
            ids[i] = "@id" + i;
            command.Parameters.AddWithValue(ids[i], expired[i]);
        }
        string owned = " IN (" + string.Join(",", ids) + ")";
        command.Parameters.AddWithValue("@type", (int)IdentityType.Corpse);
        command.CommandText = "DELETE FROM item_instances WHERE ContainerType=@type AND ContainerInstance" + owned;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        command.CommandText = "DELETE FROM world_spawn_corpses WHERE CorpseId" + owned;
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
