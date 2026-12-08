#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Quests;
using AORebirth.Database.Domain.World;
using AORebirth.Interfaces.Persistence.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    public static void ValidateDreadlochPersistence(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        Require(Path.IsPathFullyQualified(gameData) && File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)),
            "dreadloch-durable-fixture-gamedata");
        string passwords = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "dreadloch-persistence-" + fixture.FixtureId);
        var dao = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
        ValidateDreadlochLifecycleStorage(dao, fixture, connection);
        PrepareDreadlochFixture(fixture, connection, passwords, logLocality: true);
        var data = new GameDataStore(new SilentLogger());
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true,
            artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        for (int index = 0; index < DreadlochSites.Length; index++)
        {
            DreadlochSite site = DreadlochSites[index];
            PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns.Single(spawn => spawn.HashText == site.TowerHash);
            RunDurableDreadlochSite(site, placement, abruptly: index == 0);
        }
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_DREADLOCH_PERSISTENCE=PASS CAMPS=2 STOP_MODES=ABRUPT,GRACEFUL PRODUCTION_CONTACT=NO");

        void RunDurableDreadlochSite(DreadlochSite site, PlayfieldSpawnEntry placement, bool abruptly)
        {
            var scope = new WorldSpawnScope(site.Playfield, site.Playfield);
            string stopMode = abruptly ? "ABRUPT" : "GRACEFUL";
            var quests = new MySqlCharacterQuestDao(fixture.Open);
            long assignedAt = DateTime.UtcNow.Ticks;
            quests.SaveCharacterQuest(new CharacterQuestRow
            {
                CharacterId = Owner,
                QuestId = site.Quest,
                State = (int)QuestState.Active,
                RequiredCount = 1,
                AssignedAtUtcTicks = assignedAt,
                UpdatedAtUtcTicks = assignedAt,
            });
            SeedDreadlochFighters(connection);
            WorldSpawnLifecycleState pending;
            int firstPid;
            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            using (var first = Start("pending"))
            {
                firstPid = first.Id;
                using (var player = Enter())
                {
                    SimpleCharFullUpdateMessage tower = FindDreadlochNpc(player, site.TowerName);
                    VerifyNaturalDreadlochTower(site, placement, tower);
                    AttackDreadlochNpc(player, Owner, tower.Identity);
                    player.Wait<CharacterActionMessage>(action => action.Identity == tower.Identity
                        && action.Action == CharacterActionType.Death);
                    if (abruptly)
                        first.Abort();
                }
                if (!abruptly)
                    first.Stop();
                pending = Read().Single().Value;
                Require(pending.Phase == WorldSpawnPhase.PendingSuccessor && pending.DeadlineUtc.HasValue,
                    "dreadloch-process-stopped-before-successor-activation");
            }
            ResetFixtureAccountAfterStop();

            // Normal attacks still traverse combat, but this stage keeps the agent alive to verify its HP and kill attribution.
            SetPlayerDamage(30_000);
            WorldSpawnLifecycleState injured;
            int activePid;
            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            using (var active = Start("active"))
            {
                activePid = active.Id;
                using (var player = Enter())
                {
                    SimpleCharFullUpdateMessage agent = FindDreadlochNpc(player, site.AgentName);
                    Require(active.Id != firstPid && DateTime.UtcNow >= pending.DeadlineUtc && IsAgent(agent),
                        "dreadloch-pending-successor-recovered-after-deadline");
                    AssertActors(player, towers: 0, agents: 1);
                    Console.WriteLine($"DREADLOCH_PERSISTENCE_PHASE=PASS SITE={site.Playfield} PHASE=PENDING MODE={stopMode} OLD_PID={firstPid} NEW_PID={active.Id} CYCLE={pending.Cycle} DEADLINE={pending.DeadlineUtc:O}");

                    if (abruptly)
                    {
                        MoveDreadlochFighter(player, Owner, agent.Coordinates);
                        AttackDreadlochNpc(player, Owner, agent.Identity);
                        Until(() => HasPlayerDamage(Read().Single().Value, agent.Health),
                            "dreadloch-active-damage-checkpoint");
                        active.Abort();
                    }
                    else
                    {
                        DrainInFlightCheckpoint(active, player, agent);
                    }
                }
                injured = Read().Single().Value;
                Require(injured.Phase == WorldSpawnPhase.ActiveSuccessor && injured.Cycle == pending.Cycle
                    && injured.Health is > 0 && injured.Damage?.Any(entry => entry.Instance == Owner && entry.IsPlayer) == true,
                    "dreadloch-active-checkpoint-preserved");
            }
            ResetFixtureAccountAfterStop();

            SeedDreadlochFighters(connection);
            WorldSpawnLifecycleState cooldown;
            int cooldownPid;
            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            using (var finishing = Start("kill"))
            {
                cooldownPid = finishing.Id;
                using (var player = Enter())
                {
                    SimpleCharFullUpdateMessage agent = FindDreadlochNpc(player, site.AgentName);
                    Require(finishing.Id != activePid && IsAgent(agent) && (long)agent.Health - agent.HealthDamage == injured.Health,
                        "dreadloch-active-agent-hp-restored");
                    AssertActors(player, towers: 0, agents: 1);
                    Console.WriteLine($"DREADLOCH_PERSISTENCE_PHASE=PASS SITE={site.Playfield} PHASE=ACTIVE MODE={stopMode} OLD_PID={activePid} NEW_PID={finishing.Id} CYCLE={injured.Cycle} HEALTH={injured.Health}");

                    MoveDreadlochFighter(player, Owner, agent.Coordinates);
                    DateTime killWindowStart = DateTime.UtcNow;
                    AttackDreadlochNpc(player, Owner, agent.Identity);
                    var corpse = player.Wait<ConnectedCorpseObservation>(message => message.PlayfieldId == site.Playfield
                        && message.DeadNpc == agent.Identity && message.Name == "Remains of " + site.AgentName);
                    MoveDreadlochFighter(player, Owner, corpse.Position);
                    SendChestUse(player, corpse.Identity, Owner);
                    var loot = player.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse.Identity);
                    Require(loot.Entries.Count(entry => entry.LowId == 267106 && entry.HighId == 267106 && entry.Quality == 1) == 1,
                        "dreadloch-recovered-cycle-loot-once");
                    Until(HasQuestCredit, "dreadloch-recovered-cycle-quest");
                    cooldown = Read().Single().Value;
                    Require(cooldown.Phase == WorldSpawnPhase.Cooldown && cooldown.Cycle == pending.Cycle
                        && cooldown.DeadlineUtc >= killWindowStart.AddSeconds(placement.RespawnTime)
                        && cooldown.DeadlineUtc <= DateTime.UtcNow.AddSeconds(placement.RespawnTime),
                        "dreadloch-persisted-death-cooldown-original-duration");
                    if (abruptly)
                        finishing.Abort();
                }
                if (!abruptly)
                    finishing.Stop();
            }
            ResetFixtureAccountAfterStop();

            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            using (var quiet = Start("cooldown"))
            {
                using (var player = Enter())
                {
                    player.Wait<SimpleCharFullUpdateMessage>(message => message.MonsterData != 0, TimeSpan.FromSeconds(12), trace: false);
                    WaitForDreadlochEntries(player);
                    AssertActors(player, towers: 0, agents: 0);
                    WorldSpawnLifecycleState unchanged = Read().Single().Value;
                    Require(quiet.Id != cooldownPid && unchanged.Version == cooldown.Version
                        && unchanged.DeadlineUtc == cooldown.DeadlineUtc && HasQuestCredit()
                        && player.Received.OfType<ConnectedCorpseObservation>()
                            .Where(message => message.Name == "Remains of " + site.AgentName)
                            .Select(message => message.Identity).Distinct().Count() == 1,
                        "dreadloch-unexpired-cooldown-rehydrated");
                    Console.WriteLine($"DREADLOCH_PERSISTENCE_PHASE=PASS SITE={site.Playfield} PHASE=COOLDOWN MODE={stopMode} OLD_PID={cooldownPid} NEW_PID={quiet.Id} CYCLE={unchanged.Cycle} DEADLINE={unchanged.DeadlineUtc:O}");
                }
                quiet.Stop();
            }

            // Simulate time passing during downtime using the same absolute deadline consumed by the runtime.
            AccelerateFixtureCooldown(dao, site.Playfield);
            SeedDreadlochLocation(connection, site.Playfield, placement.Position);
            using var reopened = Start("expired");
            using (var player = Enter())
            {
                VerifyNaturalDreadlochTower(site, placement, FindDreadlochNpc(player, site.TowerName));
                WaitForDreadlochEntries(player);
                AssertActors(player, towers: 1, agents: 0);
                WorldSpawnLifecycleState ready = Read().Single().Value;
                Require(ready.Phase == WorldSpawnPhase.Ready && ready.Cycle == pending.Cycle
                    && ready.DeadlineUtc == null && HasQuestCredit(), "dreadloch-expired-cooldown-reopened-once");
                Console.WriteLine($"DREADLOCH_PERSISTENCE_PHASE=PASS SITE={site.Playfield} PHASE=EXPIRED_DOWNTIME ZONE_PID={reopened.Id} CYCLE={ready.Cycle}");
            }
            reopened.Stop();

            ConnectedEngineProcess Start(string phase) => new(zoneBinary, false, fixture, gameData,
                instanceName: $"{site.Playfield}-{phase}", artifactDirectory: artifacts);

            ConnectedWireClient Enter()
            {
                var player = EnterChest(fixture, passwords, out _, observeCorpsePrefixes: true);
                VerifyDreadlochPlayfield(player, site.Playfield);
                return player;
            }

            IReadOnlyDictionary<string, WorldSpawnLifecycleState> Read()
                => dao.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult();

            bool IsAgent(SimpleCharFullUpdateMessage message)
                => message.Name == site.AgentName && message.MonsterData == site.AgentMonsterData && message.Level == 300;

            bool HasQuestCredit()
                => quests.LoadForCharacter(Owner).Any(row => row.QuestId == site.Quest && row.AssignedAtUtcTicks == assignedAt
                    && row.Progress == 1 && row.State == (int)QuestState.Completed);

            static bool HasPlayerDamage(WorldSpawnLifecycleState checkpoint, long originalHealth)
                => checkpoint.Phase == WorldSpawnPhase.ActiveSuccessor && checkpoint.Health is > 0
                    && checkpoint.Health < originalHealth
                    && checkpoint.Damage?.Any(entry => entry.Instance == Owner && entry.IsPlayer) == true;

            void DrainInFlightCheckpoint(ConnectedEngineProcess zone, ConnectedWireClient player, SimpleCharFullUpdateMessage agent)
            {
                using var blocking = fixture.Open();
                using var transaction = blocking.BeginTransaction();
                using var held = new MySqlCommand(
                    "SELECT Version FROM world_spawn_lifecycle WHERE Playfield=@field AND Instance=@instance FOR UPDATE",
                    blocking, transaction);
                held.Parameters.AddWithValue("@field", scope.Playfield);
                held.Parameters.AddWithValue("@instance", scope.Instance);
                var previousVersion = Convert.ToInt64(held.ExecuteScalar());
                MoveDreadlochFighter(player, Owner, agent.Coordinates);
                AttackDreadlochNpc(player, Owner, agent.Identity);
                player.Wait<AttackInfoMessage>(hit => hit.Identity == ChestCharacter(Owner) && hit.Target == agent.Identity
                    && hit.Unknown5 is (int)HitType.Normal or (int)HitType.Critical or (int)HitType.Glancing);

                Task shutdown = Task.Run(() => zone.Stop());
                Thread.Sleep(TimeSpan.FromMilliseconds(1500));
                Require(!shutdown.IsCompleted, "dreadloch-graceful-stop-waits-for-accepted-checkpoint");
                transaction.Commit();
                shutdown.GetAwaiter().GetResult();

                WorldSpawnLifecycleState afterStop = Read().Single().Value;
                Require(afterStop.Version > previousVersion && HasPlayerDamage(afterStop, agent.Health),
                    "dreadloch-graceful-stop-drained-accepted-damage");
                Console.WriteLine($"DREADLOCH_GRACEFUL_DRAIN=PASS SITE={site.Playfield} BEFORE_VERSION={previousVersion} COMMITTED_VERSION={afterStop.Version}");
            }

            void AssertActors(ConnectedWireClient player, int towers, int agents)
            {
                var seen = player.Received.OfType<SimpleCharFullUpdateMessage>().ToArray();
                Require(seen.Where(item => item.Name == site.TowerName).Select(item => item.Identity).Distinct().Count() == towers
                    && seen.Where(IsAgent).Select(item => item.Identity).Distinct().Count() == agents,
                    "dreadloch-persistence-encounter-actor-count");
            }

            void ResetFixtureAccountAfterStop()
            {
                if (abruptly)
                {
                    // Release only this fixture's authentication row. This test exercises world-state recovery,
                    // independently of stale character-login recovery.
                    FixtureSql.Execute(connection, $"UPDATE characters SET Online=0 WHERE Id={Owner}");
                }
                else
                {
                    Until(() => FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters WHERE Id={Owner} AND Online=0") == 1,
                        "dreadloch-owned-clean-stop-releases-player");
                }
            }

            void SetPlayerDamage(int bonus)
                => FixtureSql.Execute(connection, $"UPDATE stats SET StatValue={bonus} WHERE Type=50000 AND Instance={Owner}"
                    + $" AND StatId={(int)CharacterStat.MeleeDamageModifier}");
        }
    }

    static void WaitForDreadlochEntries(ConnectedWireClient client)
    {
        try
        {
            client.Wait<SimpleCharFullUpdateMessage>(_ => false, TimeSpan.FromSeconds(3), trace: false);
        }
        catch (FixtureFailure error) when (error.Message is "connected-packet-timeout-SimpleCharFullUpdateMessage"
            or "connected-read-failed-waiting-SimpleCharFullUpdateMessage-TimedOut")
        {
        }
    }

    static void ValidateDreadlochLifecycleStorage(MySqlWorldSpawnLifecycleDao dao, DisposableSchemaDatabase fixture,
        MySqlConnection connection)
    {
        var scope = new WorldSpawnScope(900001, 900002);
        const string placement = "TEST@10.0,10.0,10.0";
        DateTime at = DateTime.UtcNow.AddMinutes(1);
        var a = new WorldSpawnLifecycleState(1, Guid.NewGuid(), 1, WorldSpawnPhase.PendingSuccessor,
            "TEST", 15, at, null, null);
        var b = a with { Operation = Guid.NewGuid() };
        Task<bool> attempt1 = dao.TryCommitAsync(scope, placement, 0, a, CancellationToken.None);
        Task<bool> attempt2 = dao.TryCommitAsync(scope, placement, 0, b, CancellationToken.None);
        bool[] results = Task.WhenAll(attempt1, attempt2).GetAwaiter().GetResult();
        Require(results.Count(committed => committed) == 1, "world-lifecycle-cas-insert-race");
        WorldSpawnLifecycleState winner = results[0] ? a : b;
        Require(dao.TryCommitAsync(scope, placement, 0, winner, CancellationToken.None).GetAwaiter().GetResult(),
            "world-lifecycle-idempotent-operation");
        Require(dao.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult().Single().Value == winner
            && dao.LoadAsync(scope with { Instance = scope.Instance + 1 }, CancellationToken.None).GetAwaiter().GetResult().Count == 0,
            "world-lifecycle-durable-deadline-and-instance-isolation");

        const string rollbackFile = "AORebirth/Libraries/Source/AORebirth.Database/Rollbacks/20261207_world_spawn_lifecycle_empty_only.sql";
        bool refused = false;
        try
        {
            RunDreadlochRollbackScript(connection, rollbackFile);
        }
        catch (MySqlException error) when (error.SqlState == "45000")
        {
            refused = true;
        }
        finally
        {
            FixtureSql.Execute(connection, "DROP PROCEDURE IF EXISTS aorebirth_world_spawn_lifecycle_empty_rollback");
        }
        Require(refused && dao.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult().Single().Value == winner,
            "world-lifecycle-empty-only-rollback-protects-rows");
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName, "world-lifecycle-rollback-disposable-database");
        FixtureSql.Execute(connection, $"DELETE FROM world_spawn_lifecycle WHERE Playfield={scope.Playfield} AND Instance={scope.Instance}");
        // The migration ledger accepts a contiguous prefix. Roll back the newer empty table first.
        RunDreadlochRollbackScript(connection, WorldKillXpRollbackFile);
        RunDreadlochRollbackScript(connection, WorldCorpseRollbackFile);
        RunDreadlochRollbackScript(connection, rollbackFile);
        Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM information_schema.TABLES "
            + "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='world_spawn_lifecycle'") == 0,
            "world-lifecycle-empty-rollback-drops-only-owned-table");
        Require(MigrationSmoke.Run(fixture, ["migrate", "--expected-database", DisposableSchemaDatabase.DatabaseName,
            "--acknowledge-backup", "--acknowledge-engines-stopped"], Console.Out) == 0,
            "world-lifecycle-empty-rollback-reapply");
        Console.WriteLine("DREADLOCH_LIFECYCLE_STORAGE=PASS VERSION_CAS=YES RETRY_IDENTICAL=YES INSTANCE_SCOPE=YES POPULATED_ROLLBACK_REFUSED=YES EMPTY_ROLLBACK_AND_REAPPLY=YES");

    }

    static void RunDreadlochRollbackScript(MySqlConnection connection, string rollbackFile)
    {
        string script = File.ReadAllText(Path.Combine(RepositoryRoot(), rollbackFile));
        string sql = string.Join('\n', script.Split('\n').Where(line => !line.TrimStart().StartsWith("DELIMITER", StringComparison.Ordinal)));
        foreach (string statement in sql.Split("$$", StringSplitOptions.RemoveEmptyEntries))
            if (!string.IsNullOrWhiteSpace(statement)) FixtureSql.Execute(connection, statement);
    }
}
#endif
