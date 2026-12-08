using System.Net;
using System.Net.Sockets;
using System.Text;
using MySqlConnector;

enum WorldKillXpBoundary
{
    EncounterEnqueue,
    PendingRead,
    ProgressionConsume,
    ProgressionCommitReply,
    CheckpointAfterProgression
}

/// <summary>Pauses one exact operation on the owned disposable database's plaintext loopback transport.</summary>
sealed class WorldKillXpSqlFence : IDisposable
{
    readonly DisposableSchemaDatabase fixture;
    readonly WorldKillXpBoundary boundary;
    readonly string? checkpointCommand;
    readonly int targetPort;
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource shutdown = new();
    readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource pendingReadReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<Task> connections = [];
    readonly Task accept;
    int armed;
    int deathCommitted;
    int progressionCommitted;
    bool disposed;

    public WorldKillXpSqlFence(DisposableSchemaDatabase fixture, WorldKillXpBoundary boundary,
        int? checkpointCharacter = null)
    {
        this.fixture = fixture;
        this.boundary = boundary;
        if (checkpointCharacter is int character)
            checkpointCommand = FormattableString.Invariant($"SELECT Online FROM characters WHERE Id={character} FOR UPDATE");
        MySqlConnectionStringBuilder target = new(fixture.ConnectionString);
        if (target.Server != "127.0.0.1" || target.Port == 0
            || target.Database != DisposableSchemaDatabase.DatabaseName || target.SslMode != MySqlSslMode.Disabled
            || target.UseCompression)
            throw new FixtureFailure("world-kill-xp-fence-target-not-disposable-plaintext-loopback");
        targetPort = checked((int)target.Port);
        listener.Start();
        accept = AcceptAsync();
    }

    public bool ProgressionCommitted => Volatile.Read(ref progressionCommitted) != 0;

    public string ConnectionFor(DisposableSchemaDatabase owner)
    {
        if (!ReferenceEquals(owner, fixture))
            throw new FixtureFailure("world-kill-xp-fence-owner-mismatch");
        return new MySqlConnectionStringBuilder(owner.ConnectionString)
        {
            Port = checked((uint)((IPEndPoint)listener.LocalEndpoint).Port)
        }.ConnectionString;
    }

    public void Arm() => Volatile.Write(ref armed, 1);

    public void WaitForBoundary()
    {
        try { reached.Task.WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult(); }
        catch (TimeoutException) { throw new FixtureFailure("world-kill-xp-sql-fence-timeout-" + boundary); }
    }

    public void ReleasePendingRead()
    {
        if (boundary != WorldKillXpBoundary.PendingRead || !reached.Task.IsCompletedSuccessfully)
            throw new FixtureFailure("world-kill-xp-pending-read-boundary-not-held");
        Volatile.Write(ref armed, 0);
        pendingReadReleased.TrySetResult();
    }

    async Task AcceptAsync()
    {
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(shutdown.Token).ConfigureAwait(false);
                connections.Add(RelayAsync(client));
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
        catch (SocketException) when (shutdown.IsCancellationRequested) { }
    }

    async Task RelayAsync(TcpClient client)
    {
        using (client)
        using (var database = new TcpClient { NoDelay = true })
        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token))
        {
            try
            {
                client.NoDelay = true;
                await database.ConnectAsync(IPAddress.Loopback, targetPort, stop.Token).ConfigureAwait(false);
                using NetworkStream game = client.GetStream();
                using NetworkStream sql = database.GetStream();
                var transaction = new Transaction();
                Task outgoing = PumpAsync(game, sql, true, transaction, stop.Token);
                Task incoming = PumpAsync(sql, game, false, transaction, stop.Token);
                await Task.WhenAny(outgoing, incoming).ConfigureAwait(false);
                stop.Cancel();
                await Task.WhenAll(outgoing, incoming).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (IOException) { } // Owned connection closed, including crash injection.
            catch (SocketException) when (stop.IsCancellationRequested) { }
        }
    }

    async Task PumpAsync(NetworkStream source, NetworkStream destination, bool toDatabase,
        Transaction transaction, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        while (!cancellationToken.IsCancellationRequested)
        {
            await source.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            int size = header[0] | (header[1] << 8) | (header[2] << 16);
            var payload = new byte[size];
            await source.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
            if (size != 0)
            {
                if (toDatabase && header[3] == 0)
                {
                    if (payload[0] == 0x03) // COM_QUERY
                    {
                        // These queries have no attributes. Negotiating QUERY_ATTRIBUTES adds the 0-count, 1-set prefix.
                        int offset = size > 3 && payload[1] == 0 && payload[2] == 1 ? 3 : 1;
                        await InspectCommandAsync(Encoding.UTF8.GetString(payload, offset, size - offset),
                            transaction, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (!toDatabase && header[3] == 1)
                {
                    int commit = Interlocked.Exchange(ref transaction.AwaitingCommitReply, 0);
                    if (commit != 0 && payload[0] == 0x00) // MySQL accepted COMMIT.
                    {
                        if (commit == Transaction.Encounter)
                            Volatile.Write(ref deathCommitted, 1);
                        else
                        {
                            Volatile.Write(ref progressionCommitted, 1);
                            await PauseAsync(WorldKillXpBoundary.ProgressionCommitReply, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }
            await destination.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await destination.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        }
    }

    async Task InspectCommandAsync(string sql, Transaction transaction, CancellationToken cancellationToken)
    {
        if (sql.StartsWith("INSERT INTO character_world_kill_xp ", StringComparison.OrdinalIgnoreCase))
        {
            transaction.Kind = Transaction.Encounter;
            await PauseAsync(WorldKillXpBoundary.EncounterEnqueue, cancellationToken).ConfigureAwait(false);
        }
        else if (Volatile.Read(ref deathCommitted) != 0
            && sql.StartsWith("SELECT QueueId,OperationId,AwardGrants FROM character_world_kill_xp", StringComparison.OrdinalIgnoreCase))
        {
            await PauseAsync(WorldKillXpBoundary.PendingRead, cancellationToken).ConfigureAwait(false);
        }
        else if (sql.StartsWith("DELETE FROM character_world_kill_xp WHERE QueueId=", StringComparison.OrdinalIgnoreCase))
        {
            transaction.Kind = Transaction.Progression;
            await PauseAsync(WorldKillXpBoundary.ProgressionConsume, cancellationToken).ConfigureAwait(false);
        }
        else if (sql.Trim().TrimEnd(';').Equals("COMMIT", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Exchange(ref transaction.AwaitingCommitReply, transaction.Kind);
            transaction.Kind = 0;
        }
        else if (sql.Trim().TrimEnd(';').Equals("ROLLBACK", StringComparison.OrdinalIgnoreCase))
        {
            transaction.Kind = 0;
        }
        else if (ProgressionCommitted && checkpointCommand != null
            && sql.TrimEnd(';').Equals(checkpointCommand, StringComparison.OrdinalIgnoreCase))
        {
            await PauseAsync(WorldKillXpBoundary.CheckpointAfterProgression, cancellationToken).ConfigureAwait(false);
        }
    }

    async Task PauseAsync(WorldKillXpBoundary point, CancellationToken cancellationToken)
    {
        if (boundary != point || Volatile.Read(ref armed) == 0)
            return;
        reached.TrySetResult();
        // Crash fixtures close the relay without release. The comparison fixture can resume the pending read.
        if (point == WorldKillXpBoundary.PendingRead)
            await pendingReadReleased.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        else
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        shutdown.Cancel();
        listener.Stop();
        accept.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        Task.WhenAll(connections).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        shutdown.Dispose();
    }

    sealed class Transaction
    {
        public const int Encounter = 1;
        public const int Progression = 2;
        public int Kind;
        public int AwaitingCommitReply;
    }
}
