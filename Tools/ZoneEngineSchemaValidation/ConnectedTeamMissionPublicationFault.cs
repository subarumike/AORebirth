#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Missions;
using AORebirth.Database.Domain.Quests;
using AORebirth.Interfaces.Persistence.Missions;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Quests.Dungeons;

static partial class ConnectedAcceptanceSmoke
{
    static void ValidateTeamCrashBeforePublication(TeamMissionClient lead, TeamMissionClient peer, Identity terminal,
        DisposableSchemaDatabase fixture, MySqlConnection connection, string password, RestartTeamZone restartZone,
        MySqlMissionDao missions, MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory,
        Action<string, object> record)
    {
        Require(lead.Port == fixture.ZonePort && peer.Port == fixture.SecondZonePort,
            "team-mission-crash-fixture-requires-split");
        WaitForOwnedTeamLeases([lead, peer], fixture);
        GeneratedMissionOffer offer = SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, record));
        string[] prior = quests.LoadGeneratedForCharacter(lead.Owner).Select(row => row.QuestId).ToArray();
        using var observer = OpenTeamFixtureLockObserver(fixture);
        using var offerFence = fixture.Open();
        using var peerFence = fixture.Open();
        long offerConnectionId = FixtureSql.Scalar(offerFence, "SELECT CONNECTION_ID()");
        long peerConnectionId = FixtureSql.Scalar(peerFence, "SELECT CONNECTION_ID()");
        using var offerLock = offerFence.BeginTransaction();
        using var peerLock = peerFence.BeginTransaction();
        LockTeamFixtureOffer(offerFence, offerLock, lead.Owner, offer);
        using var lockPeer = new MySqlCommand("SELECT Id FROM characters WHERE Id=@peer FOR UPDATE", peerFence, peerLock)
        { CommandTimeout = 4 };
        lockPeer.Parameters.AddWithValue("@peer", peer.Owner);

        var elapsed = Stopwatch.StartNew();
        SendTeamAccept(lead, offer);
        // The coordinator already owns both character rows by the time it needs the exact offer row.
        long coordinator = WaitForTeamFixtureLockWaiter(observer, offerConnectionId, "generatedmissionoffers",
            "UPDATE generatedmissionoffers", "team-mission-crash-coordinator-never-reached-dao-claim", timeoutSeconds: 8);
        double firstDaoFenceMs = elapsed.Elapsed.TotalMilliseconds;
        Task<object?> queuedPeerLock = lockPeer.ExecuteScalarAsync();
        Require(WaitForTeamFixtureLockWaiter(observer, coordinator, "characters", "SELECT Id FROM characters",
            "team-mission-crash-character-fence-was-not-queued", peerConnectionId) == peerConnectionId,
            "team-mission-crash-incorrect-character-fence");
        offerLock.Rollback();
        Require(Convert.ToInt32(queuedPeerLock.GetAwaiter().GetResult()) == peer.Owner, "team-mission-crash-character-fence-lost");

        GeneratedQuestRow row = quests.LoadGeneratedForCharacter(lead.Owner).Single(quest => !prior.Contains(quest.QuestId));
        if (!QuestDungeonParameters.TryParse(row.AcgBuildingGeneratorJson, out QuestDungeonParameters parameters)
            || parameters.TeamRoster is not { IsValid: true } roster)
            throw new FixtureFailure("team-mission-crash-committed-roster-unreadable");
        int peerKey = roster.KeyFor(peer.Owner);
        using var durableKey = new MySqlCommand("SELECT COUNT(*) FROM item_instances WHERE InstanceId=@key AND ContainerInstance=@owner",
            observer) { CommandTimeout = 2 };
        durableKey.Parameters.AddWithValue("@key", peerKey);
        durableKey.Parameters.AddWithValue("@owner", peer.Owner);
        Require(roster.CharacterIds.Order().SequenceEqual(new[] { lead.Owner, peer.Owner }.Order())
            && quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 2 && Convert.ToInt32(durableKey.ExecuteScalar()) == 1,
            "team-mission-crash-grant-not-durable-before-publication");
        double commitObservedMs = elapsed.Elapsed.TotalMilliseconds;
        // The owning Zone cannot publish from a reservation until its production readback acquires this character row.
        WaitForTeamFixtureLockWaiter(observer, peerConnectionId, "characters", "SELECT Id FROM characters",
            "team-mission-crash-publish-did-not-reach-recipient-readback");
        double blockedPublicationMs = elapsed.Elapsed.TotalMilliseconds;
        string? durableAtLoss = null;
        ConnectedEngineProcess replacement = restartZone(peer.Port, () =>
        {
            peerLock.Rollback();
            durableAtLoss = TeamMissionDbSnapshot([lead, peer], quests, inventory);
        });
        RequireNoCrashedPeerGrant(peer, row, parameters, peerKey);
        record("team-mission-committed-recipient-lost-before-publication", new
        {
            row.QuestId, peer.Owner, originalPort = peer.Port, replacementPid = replacement.Id,
            peerKey, firstDaoFenceMs, commitObservedMs, blockedPublicationMs
        });

        // World holds sealed ownership for the ten-second commit window plus its eight-second recovery margin.
        WaitForTeamWorldStatus(fixture, state => elapsed.Elapsed >= TimeSpan.FromSeconds(19)
            && !state.GetProperty("leases").EnumerateArray().Any(lease => lease.GetProperty("character").GetInt32() == peer.Owner)
            ? "prior-lease-and-acceptance-fence-cleared" : null, "team-mission-crash-old-lease-not-released", TimeSpan.FromSeconds(25));
        peer.Dispose();
        peer.SignIn(fixture, password, awaitLoginOnlineClear: false);
        Require(peer.Port == replacement.Port, "team-mission-crash-recovery-not-on-replacement-zone");
        var leaderJournal = lead.Wire.Wait<QuestFullUpdateMessage>(message => message.Quests.Any(entry =>
            entry.Unknown28 == 1 && entry.UnknownId3.Instance == parameters.DungeonPlayfield));
        Identity journal = leaderJournal.Quests.Single().QuestId;
        bool Restored(QuestFullUpdateMessage update) => update.Quests.Any(entry => entry.QuestId == journal && entry.Unknown28 == 0);
        if (!peer.Wire.Received.OfType<QuestFullUpdateMessage>().Any(Restored))
            peer.Wire.Wait<QuestFullUpdateMessage>(Restored);
        bool RestoredKey(SimpleItemFullUpdateMessage update) => update.Identity.Type == IdentityType.MissionKey
            && update.Identity.Instance == peerKey && update.Instance == peer.Owner;
        if (!peer.Wire.Received.OfType<SimpleItemFullUpdateMessage>().Any(RestoredKey))
            peer.Wire.Wait<SimpleItemFullUpdateMessage>(RestoredKey);
        Require(durableAtLoss == TeamMissionDbSnapshot([lead, peer], quests, inventory)
            && quests.LoadKeyQuests(roster.KeyInstanceIds).Count == 2
            && missions.ReadCurrentOffer(lead.Owner, offer.OfferType, offer.OfferInstance, DateTime.UtcNow.Ticks) == null,
            "team-mission-crash-recovery-duplicated-or-lost-durable-grant");
        record("team-mission-crash-grant-recovered", new { row.QuestId, peer.Owner, peer.Port,
            key = roster.KeyFor(peer.Owner), restoredJournal = journal.Instance, recoveryMs = elapsed.Elapsed.TotalMilliseconds });
        AbandonConnectedTeam(lead, [lead, peer], new TeamAcceptedMission(row, parameters, journal), quests, inventory, record);
    }

    static void ValidateTeamAcceptanceAfterWorldLoss(TeamMissionClient lead, TeamMissionClient peer, Identity terminal,
        DisposableSchemaDatabase fixture, MySqlConnection connection, ConnectedEngineProcess world, MySqlMissionDao missions,
        MySqlCharacterQuestDao quests, MySqlCharacterPersistenceDao inventory, Action<string, object> record)
    {
        Require(world.Name == "world" && world.Port == fixture.WorldPort && lead.Port != peer.Port,
            "team-mission-world-loss-fixture-ownership");
        WaitForOwnedTeamLeases([lead, peer], fixture);
        GeneratedMissionOffer offer = SelectTeamOffer(RollTeamOffers(lead, terminal, missions, connection, 2, 2, record));
        string before = TeamMissionDbSnapshot([lead, peer], quests, inventory);
        long priorKeyLinks = FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM questdungeonkeys");
        using var observer = OpenTeamFixtureLockObserver(fixture);
        using var offerFence = fixture.Open();
        long offerConnectionId = FixtureSql.Scalar(offerFence, "SELECT CONNECTION_ID()");
        using var offerLock = offerFence.BeginTransaction();
        LockTeamFixtureOffer(offerFence, offerLock, lead.Owner, offer);

        var elapsed = Stopwatch.StartNew();
        SendTeamAccept(lead, offer);
        WaitForTeamFixtureLockWaiter(observer, offerConnectionId, "generatedmissionoffers", "UPDATE generatedmissionoffers",
            "team-mission-world-loss-coordinator-never-reached-sealed-dao-claim", timeoutSeconds: 8);
        double sealedMs = elapsed.Elapsed.TotalMilliseconds;
        // The existing World commit window is ten seconds. Start this wait after observing its
        // sealed coordinator at the real row lock so the deadline has certainly elapsed.
        var outage = Stopwatch.StartNew();
        Console.WriteLine($"CONNECTED_TEAM_INJECTED_WORLD_LOSS PID={world.Id} SEALED_AT_MS={sealedMs:F2}");
        world.Dispose();
        TimeSpan remaining = TimeSpan.FromSeconds(11) - outage.Elapsed;
        if (remaining > TimeSpan.Zero)
            Thread.Sleep(remaining);
        offerLock.Rollback();

        // The sealed coordinator locked this participant before trying to update the offer.
        // Acquiring the same row now waits for its commit or rollback, so the readback cannot race it.
        using (var completed = connection.BeginTransaction())
        using (var leaderRow = new MySqlCommand("SELECT Id FROM characters WHERE Id=@leader FOR UPDATE", connection, completed)
        { CommandTimeout = 5 })
        {
            leaderRow.Parameters.AddWithValue("@leader", lead.Owner);
            Require(Convert.ToInt32(leaderRow.ExecuteScalar()) == lead.Owner, "team-mission-world-loss-coordinator-barrier");
            completed.Rollback();
        }
        Require(before == TeamMissionDbSnapshot([lead, peer], quests, inventory)
            && priorKeyLinks == FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM questdungeonkeys")
            && missions.ReadCurrentOffer(lead.Owner, offer.OfferType, offer.OfferInstance, DateTime.UtcNow.Ticks) != null,
            "team-mission-world-loss-consumed-offer-or-changed-durable-quest-key-inventory");
        record("team-mission-world-loss-sealed-offer-preserved", new
        {
            offer = offer.OfferInstance, world.Id, leadPort = lead.Port, peerPort = peer.Port,
            sealedMs, authorityUnavailableMs = outage.Elapsed.TotalMilliseconds, unchangedDao = true
        });
    }

    static void LockTeamFixtureOffer(MySqlConnection connection, MySqlTransaction transaction, int owner, GeneratedMissionOffer offer)
    {
        using var command = new MySqlCommand("SELECT State FROM generatedmissionoffers WHERE OwnerId=@owner "
            + "AND OfferType=@type AND OfferInstance=@instance FOR UPDATE", connection, transaction) { CommandTimeout = 2 };
        command.Parameters.AddWithValue("@owner", owner);
        command.Parameters.AddWithValue("@type", offer.OfferType);
        command.Parameters.AddWithValue("@instance", offer.OfferInstance);
        Require(command.ExecuteScalar() != null, "team-mission-offer-fence-row-missing");
    }

    static void RequireNoCrashedPeerGrant(TeamMissionClient peer, GeneratedQuestRow row, QuestDungeonParameters parameters, int keyId)
    {
        bool IsGrant(MessageBody message) => message is SimpleItemFullUpdateMessage key && key.Identity.Instance == keyId
            || message is QuestFullUpdateMessage journal && journal.Quests.Any(entry =>
                entry.UnknownId3.Instance == parameters.DungeonPlayfield);
        Require(!peer.Wire.Received.Any(IsGrant), "team-mission-crash-grant-published-before-kill");
        try
        {
            peer.Wire.Wait<MessageBody>(IsGrant);
        }
        catch (FixtureFailure error) when (error.Message is "connected-read-failed-waiting-MessageBody-end-of-stream"
            or "connected-read-failed-waiting-MessageBody-ConnectionReset")
        {
            return;
        }
        throw new FixtureFailure("team-mission-crash-grant-published-before-kill-" + row.QuestId);
    }

    static MySqlConnection OpenTeamFixtureLockObserver(DisposableSchemaDatabase fixture)
    {
        var options = new MySqlConnectionStringBuilder(fixture.ConnectionString)
        {
            UserID = "root",
            DefaultCommandTimeout = 2,
            Pooling = false
        };
        Require(options.Server == "127.0.0.1" && options.Port > 0 && options.Database == DisposableSchemaDatabase.DatabaseName,
            "team-mission-lock-observer-not-disposable-loopback");
        var observer = new MySqlConnection(options.ConnectionString);
        try { observer.Open(); return observer; }
        catch { observer.Dispose(); throw; }
    }

    static long WaitForTeamFixtureLockWaiter(MySqlConnection observer, long blocker, string table, string statementPrefix,
        string failure, long? expectedWaiter = null, int timeoutSeconds = 2)
    {
        const string fixtureWaits = """
            FROM performance_schema.data_lock_waits AS waits
            JOIN performance_schema.data_locks AS locked
              ON locked.ENGINE = waits.ENGINE AND locked.ENGINE_LOCK_ID = waits.BLOCKING_ENGINE_LOCK_ID
            JOIN performance_schema.threads AS holder ON holder.THREAD_ID = waits.BLOCKING_THREAD_ID
            JOIN performance_schema.threads AS waiter ON waiter.THREAD_ID = waits.REQUESTING_THREAD_ID
            WHERE locked.OBJECT_SCHEMA = @schema AND locked.OBJECT_NAME = @table
            """;
        using var command = new MySqlCommand($"""
            SELECT waiter.PROCESSLIST_ID
            {fixtureWaits}
              AND holder.PROCESSLIST_ID = @blocker
              AND waiter.PROCESSLIST_INFO LIKE @prefix
              AND (@expected = 0 OR waiter.PROCESSLIST_ID = @expected)
            LIMIT 1
            """, observer) { CommandTimeout = 2 };
        command.Parameters.AddWithValue("@blocker", blocker);
        command.Parameters.AddWithValue("@schema", DisposableSchemaDatabase.DatabaseName);
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@prefix", statementPrefix + "%");
        command.Parameters.AddWithValue("@expected", expectedWaiter ?? 0);
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(timeoutSeconds))
        {
            if (command.ExecuteScalar() is { } waiter)
                return Convert.ToInt64(waiter);
            Thread.Sleep(20);
        }
        command.CommandText = $"""
            SELECT holder.PROCESSLIST_ID, waiter.PROCESSLIST_ID, locked.INDEX_NAME,
                COALESCE(waiter.PROCESSLIST_INFO LIKE @prefix, 0)
            {fixtureWaits}
            LIMIT 8
            """;
        using var reader = command.ExecuteReader();
        int observed = 0;
        while (reader.Read())
        {
            Console.WriteLine($"TEAM_FIXTURE_LOCK_WATCH TABLE={table} EXPECTED_BLOCKER={blocker} HOLDER={reader[0]}"
                + $" WAITER={reader[1]} INDEX={reader[2]} STATEMENT_PREFIX_MATCH={reader[3]}");
            observed++;
        }
        Console.WriteLine($"TEAM_FIXTURE_LOCK_WATCH TABLE={table} EXPECTED_BLOCKER={blocker} OBSERVED_WAITERS={observed}");
        throw new FixtureFailure(failure);
    }
}
#endif
