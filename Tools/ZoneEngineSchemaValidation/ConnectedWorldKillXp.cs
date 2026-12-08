#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Quests;
using AORebirth.Database.Domain.World;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    const string WorldKillXpRollbackFile =
        "AORebirth/Libraries/Source/AORebirth.Database/Rollbacks/20261208_world_spawn_kill_xp_empty_only.sql";

    public static void ValidateWorldKillXp(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int cappedTowerXp = 145;
        const int preLevelXp = 1400;
        const int baseIp = 37;
        const int spentIp = 100;
        const int levelOneIp = 1500;
        const int levelTwoIp = 5500;
        const int initialCash = 1234;
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        Require(Path.IsPathFullyQualified(gameData) && File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)),
            "world-kill-xp-fixture-gamedata");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "world-kill-xp-" + fixture.FixtureId);
        PrepareDreadlochFixture(fixture, connection, password, logLocality: true);
        SeedDreadlochFighters(connection);
        ValidateWorldKillXpRollback(fixture, connection);
        var data = new GameDataStore(new SilentLogger());
        Require(data.TryGetXpLevel(1, out var levelOne) && levelOne.NextLevelXp == 1450,
            "world-kill-xp-fixture-reviewed-level-one");
        Require(data.TryGetXpLevel(2, out var levelTwo) && levelTwo.FloorXp == 1450,
            "world-kill-xp-fixture-reviewed-level-two");
        var lifecycle = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
        var quests = new MySqlCharacterQuestDao(fixture.Open);
        ValidateWorldCorpseColdScopeCleanup(lifecycle, connection);
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true,
            artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        foreach (DreadlochSite site in DreadlochSites)
            VerifySite(site);
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_WORLD_KILL_XP=PASS CAMPS=2 CRASH_BOUNDARIES=5 TEAM_RECIPIENTS_PER_CAMP=2 REPEATED_REENTRY=YES PRODUCTION_CONTACT=NO");

        void VerifySite(DreadlochSite site)
        {
            var scope = new WorldSpawnScope(site.Playfield, site.Playfield);
            PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns.Single(row => row.HashText == site.TowerHash);
            foreach (int recipient in new[] { Owner, ChestPeerOwner })
            {
                SetStat(recipient, CharacterStat.Level, 1);
                SetStat(recipient, CharacterStat.XP, recipient == Owner ? 0 : preLevelXp);
                SetStat(recipient, CharacterStat.IP, baseIp);
                SetStat(recipient, CharacterStat.UsedIP, spentIp);
                SetStat(recipient, CharacterStat.LastXP, 0);
                SetStat(recipient, CharacterStat.NextXP, 1450);
                quests.SaveCharacterQuest(new CharacterQuestRow
                {
                    CharacterId = recipient, QuestId = site.Quest, State = (int)QuestState.Active,
                    RequiredCount = 1, AssignedAtUtcTicks = DateTime.UtcNow.Ticks, UpdatedAtUtcTicks = DateTime.UtcNow.Ticks
                });
            }
            VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 0);

            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.EncounterEnqueue))
            using (var zone = Start("before-death-commit", fence))
            using (var lead = Enter(Owner, Account))
            {
                VerifyFresh(lead, Owner, 0, 1, levelOneIp);
                SimpleCharFullUpdateMessage tower = FindDreadlochNpc(lead, site.TowerName);
                VerifyNaturalDreadlochTower(site, placement, tower);
                fence.Arm();
                AttackDreadlochNpc(lead, Owner, tower.Identity);
                fence.WaitForBoundary();
                VerifyUncommittedDeath();
                Abort(zone, fence);
                VerifyUncommittedDeath();
                Evidence("BEFORE_DEATH_COMMIT", zone.Id, pending: 0);
            }

            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.PendingRead))
            using (var zone = Start("after-death-before-delivery", fence))
            using (var lead = Enter(Owner, Account))
            using (var peer = Enter(ChestPeerOwner, ChestPeerAccount))
            {
                VerifyFresh(peer, ChestPeerOwner, preLevelXp, 1, levelOneIp);
                FormWorldKillXpTeam(lead, peer);
                SimpleCharFullUpdateMessage tower = FindDreadlochNpc(lead, site.TowerName);
                fence.Arm();
                Parallel.Invoke(() => AttackDreadlochNpc(lead, Owner, tower.Identity),
                    () => AttackDreadlochNpc(peer, ChestPeerOwner, tower.Identity));
                fence.WaitForBoundary();
                VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 2);
                Require(FixtureSql.Scalar(connection, $"""
                    SELECT COUNT(*) FROM character_world_kill_xp AS xp
                    JOIN world_spawn_corpses AS corpse ON corpse.OperationId=xp.OperationId
                    WHERE corpse.Playfield={scope.Playfield} AND corpse.Instance={scope.Instance}
                    AND xp.CharacterId IN ({Owner},{ChestPeerOwner})
                    """) == 2, "world-kill-xp-team-awards-share-committed-death-identity");
                Abort(zone, fence);
                VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 2);
                Evidence("AFTER_DEATH_BEFORE_DELIVERY", zone.Id, pending: 2);
            }

            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.ProgressionConsume))
            using (var zone = Start("during-progression", fence))
            {
                fence.Arm();
                using var lead = Enter(Owner, Account);
                fence.WaitForBoundary();
                VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 2);
                Abort(zone, fence);
                VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 2);
                Evidence("DURING_PROGRESSION_PERSISTENCE", zone.Id, pending: 2);
            }

            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.ProgressionCommitReply))
            using (var zone = Start("after-progress-commit-before-wire", fence))
            {
                fence.Arm();
                using var lead = Enter(Owner, Account);
                fence.WaitForBoundary();
                Require(fence.ProgressionCommitted, "world-kill-xp-database-commit-reply-missing");
                VerifyStored(leadXp: cappedTowerXp, peerXp: preLevelXp, peerLevel: 1, pending: 1);
                // The database's success reply is still held. The Zone persistence call cannot have returned.
                Abort(zone, fence);
                VerifyStored(leadXp: cappedTowerXp, peerXp: preLevelXp, peerLevel: 1, pending: 1);
                Evidence("AFTER_PROGRESSION_COMMIT_BEFORE_NOTIFICATION", zone.Id, pending: 1);
            }

            using (var fence = new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.CheckpointAfterProgression,
                checkpointCharacter: ChestPeerOwner))
            using (var zone = Start("after-wire-before-checkpoint", fence))
            using (var lead = Enter(Owner, Account))
            {
                VerifyFresh(lead, Owner, cappedTowerXp, 1, levelOneIp);
                fence.Arm();
                using var peer = Enter(ChestPeerOwner, ChestPeerAccount);
                VerifyLevelNotification(peer, ChestPeerOwner, cappedTowerXp, preLevelXp + cappedTowerXp);
                Require(fence.ProgressionCommitted, "world-kill-xp-published-without-committed-progression");
                VerifyStored(leadXp: cappedTowerXp, peerXp: preLevelXp + cappedTowerXp, peerLevel: 2, pending: 0);
                // Queue an ordinary location checkpoint after the authoritative XP packet.
                MoveDreadlochFighter(peer, ChestPeerOwner,
                    new Vector3(placement.Position[0] + 5, placement.Position[1], placement.Position[2]));
                fence.WaitForBoundary();
                Abort(zone, fence);
                VerifyStored(leadXp: cappedTowerXp, peerXp: preLevelXp + cappedTowerXp, peerLevel: 2, pending: 0);
                Evidence("AFTER_NOTIFICATION_BEFORE_ORDINARY_CHECKPOINT", zone.Id, pending: 0);
            }

            using (var zone = Start("repeat-recovery"))
            {
                using (var lead = Enter(Owner, Account))
                using (var peer = Enter(ChestPeerOwner, ChestPeerAccount))
                {
                    VerifyFresh(lead, Owner, cappedTowerXp, 1, levelOneIp);
                    VerifyFresh(peer, ChestPeerOwner, preLevelXp + cappedTowerXp, 2, levelTwoIp);
                    Require(lead.Received.OfType<NewLevelMessage>().Count() == 0
                        && peer.Received.OfType<NewLevelMessage>().Count() == 0, "world-kill-xp-reentry-replayed-level-notification");
                    // Drop the fixture roster before reusing both clients in the next camp.
                    Identity member = ChestCharacter(ChestPeerOwner);
                    if (lead.Received.OfType<TeamMemberMessage>().Any(message => message.Member == member))
                    {
                        peer.Send(new CharacterActionMessage { Identity = member, Action = CharacterActionType.LeaveTeam }, ChestPeerOwner);
                        lead.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TeamMemberLeft
                            && message.Target == member, TimeSpan.FromSeconds(10), trace: false);
                    }
                }
                zone.Stop();
                VerifyStored(leadXp: cappedTowerXp, peerXp: preLevelXp + cappedTowerXp, peerLevel: 2, pending: 0);
                Evidence("REPEATED_RECOVERY", zone.Id, pending: 0);
            }

            if (site == DreadlochSites[^1])
                VerifyQueuedAwards();

            void VerifyQueuedAwards()
            {
                const int firstRaw = 100;
                const int secondRaw = 1000;
                const double cap = 10;
                Guid first = new("0cc93236-0dd8-41b1-a577-455f3aebece2");
                Guid second = new("c66f19a1-6b67-434d-89b0-aad6956f1fea");
                int firstGain = Math.Min(firstRaw, levelOne.NextLevelXp / 10);
                int secondGain = Math.Min(secondRaw, levelTwo.NextLevelXp / 10);
                int finalXp = preLevelXp + firstGain + secondGain;
                using var enqueue = new MySqlCommand("INSERT INTO character_world_kill_xp (OperationId,CharacterId,AwardGrants) "
                    + "VALUES (@Operation,@Character,@Grants)", connection);
                // Seed distinct committed operations together on the disposable schema. The camp tests above
                // cover real death transactions; this check isolates delivery order when a recipient reconnects.
                SetStat(Owner, CharacterStat.XP, preLevelXp);
                foreach ((Guid operation, int raw) in new[] { (first, firstRaw), (second, secondRaw) })
                {
                    enqueue.Parameters.Clear();
                    enqueue.Parameters.AddWithValue("@Operation", operation.ToByteArray());
                    enqueue.Parameters.AddWithValue("@Character", Owner);
                    enqueue.Parameters.AddWithValue("@Grants", JsonSerializer.Serialize(
                        new[] { new WorldKillXpGrant(false, raw, raw, cap, false) }));
                    Require(enqueue.ExecuteNonQuery() == 1, "world-kill-xp-fixture-enqueue-ordered-award");
                }
                VerifyStored(preLevelXp, preLevelXp + cappedTowerXp, peerLevel: 2, pending: 2);
                using (var zone = Start("ordered-awards"))
                {
                    using (var lead = Enter(Owner, Account))
                    {
                        VerifyLevelNotification(lead, Owner, firstGain, preLevelXp + firstGain);
                        VerifyXpNotification(lead, ChestCharacter(Owner), finalXp);
                    }
                    zone.Stop();
                }
                using (var zone = Start("ordered-awards-reentry"))
                {
                    using (var lead = Enter(Owner, Account))
                    {
                        VerifyFresh(lead, Owner, finalXp, 2, levelTwoIp);
                        Require(!lead.Received.OfType<NewLevelMessage>().Any(), "world-kill-xp-ordered-awards-replayed");
                    }
                    zone.Stop();
                }
                VerifyStored(finalXp, preLevelXp + cappedTowerXp, peerLevel: 2, pending: 0, leadLevel: 2);
                Console.WriteLine($"WORLD_KILL_XP_QUEUE_ORDER=PASS SEED=DISPOSABLE_PENDING_ROWS "
                    + $"OPERATIONS={first},{second} GAINS={firstGain},{secondGain} XP={finalXp} LEVEL=2 REENTRY=YES");
            }

            ConnectedEngineProcess Start(string name, WorldKillXpSqlFence? fence = null)
            {
                FixtureSql.Execute(connection, $"UPDATE characters SET Online=0 WHERE Id IN ({Owner},{ChestPeerOwner})");
                SeedDreadlochLocation(connection, site.Playfield, placement.Position);
                return new ConnectedEngineProcess(zoneBinary, false, fixture, gameData,
                    instanceName: $"{site.Playfield}-{name}", artifactDirectory: artifacts,
                    retainOutput: line => line.Contains("World kill XP", StringComparison.Ordinal),
                    worldKillXpFence: fence);
            }

            ConnectedWireClient Enter(int owner, string account)
            {
                var wire = EnterChest(fixture, password, out _, account, owner, observeCorpsePrefixes: true);
                VerifyDreadlochPlayfield(wire, site.Playfield);
                return wire;
            }

            void VerifyUncommittedDeath()
            {
                VerifyStored(leadXp: 0, peerXp: preLevelXp, peerLevel: 1, pending: 0);
                Require(lifecycle.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult().Count == 0
                    && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM world_spawn_corpses WHERE Playfield={scope.Playfield}") == 0,
                    "world-kill-xp-uncommitted-death-leaked-lifecycle-or-corpse");
            }

            void VerifyStored(int leadXp, int peerXp, int peerLevel, int pending, int leadLevel = 1)
            {
                Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM character_world_kill_xp") == pending,
                    "world-kill-xp-unexpected-pending-count");
                foreach ((int owner, int xp, int level) in new[] { (Owner, leadXp, leadLevel), (ChestPeerOwner, peerXp, peerLevel) })
                {
                    Require(ReadStat(owner, CharacterStat.XP) == xp && ReadStat(owner, CharacterStat.Level) == level
                        && ReadStat(owner, CharacterStat.IP) == baseIp && ReadStat(owner, CharacterStat.UsedIP) == spentIp
                        && ReadStat(owner, CharacterStat.Cash) == initialCash,
                        $"world-kill-xp-incorrect-stored-progression-{site.Playfield}-{owner}-{xp}-{level}");
                    // A paused death or progression transaction can hold this character's row lock.
                    // Observe committed inventory without acquiring the hydration DAO's ownership lock.
                    Require(FixtureSql.Scalar(connection, $"""
                        SELECT COUNT(*) FROM item_instances WHERE ContainerInstance={owner}
                        AND ContainerType IN ({(int)IdentityType.Inventory},{(int)IdentityType.WeaponPage},
                            {(int)IdentityType.ArmorPage},{(int)IdentityType.ImplantPage},
                            {(int)IdentityType.SocialPage},{(int)IdentityType.OverflowWindow})
                        """) == 0
                        && quests.LoadForCharacter(owner).Single(row => row.QuestId == site.Quest) is
                            { State: (int)QuestState.Active, Progress: 0 },
                        "world-kill-xp-tower-changed-carried-inventory-or-agent-quest");
                }
            }

            void VerifyFresh(ConnectedWireClient player, int character, int xp, int level, int earnedIp)
            {
                FullCharacterMessage wire = player.Received.OfType<FullCharacterMessage>()
                    .Single(message => message.Identity == ChestCharacter(character));
                Require(Stat(CharacterStat.XP) == xp && Stat(CharacterStat.Level) == level
                    && Stat(CharacterStat.IP) == earnedIp + baseIp - spentIp && Stat(CharacterStat.Cash) == initialCash
                    && !wire.InventorySlots.Any(slot => slot.ItemLowId != 0),
                    $"world-kill-xp-fresh-authenticated-snapshot-{site.Playfield}-{character}-{xp}-{level}");

                int Stat(CharacterStat stat) => checked((int)wire.Stats2.Single(row => row.Value1 == (int)stat).Value2);
            }

            void VerifyLevelNotification(ConnectedWireClient player, int recipient, int gain, int xp)
            {
                Identity character = ChestCharacter(recipient);
                bool Match(NewLevelMessage message) => message.Identity == character && message.Level == 2;
                NewLevelMessage level = player.Received.OfType<NewLevelMessage>().FirstOrDefault(Match)
                    ?? player.Wait<NewLevelMessage>(Match, TimeSpan.FromSeconds(15), trace: false);
                Require(level.Xp == xp && level.Ip == levelTwoIp + baseIp - spentIp
                    && level.LastXp == gain, "world-kill-xp-authoritative-level-ip-overflow");
                VerifyXpNotification(player, character, xp);
            }

            static void VerifyXpNotification(ConnectedWireClient player, Identity character, int xp)
            {
                bool Match(StatMessage message) => message.Identity == character
                    && message.Stats.Any(row => row.Value1 == CharacterStat.XP && row.Value2 == xp);
                if (!player.Received.OfType<StatMessage>().Any(Match))
                    player.Wait<StatMessage>(Match, TimeSpan.FromSeconds(15), trace: false);
            }

            void Evidence(string phase, int zoneId, int pending)
                => Console.WriteLine($"WORLD_KILL_XP_BOUNDARY=PASS PLAYFIELD={site.Playfield} PHASE={phase} PID={zoneId}"
                    + $" PENDING={pending} XP={ReadStat(Owner, CharacterStat.XP)},{ReadStat(ChestPeerOwner, CharacterStat.XP)}"
                    + $" LEVEL={ReadStat(Owner, CharacterStat.Level)},{ReadStat(ChestPeerOwner, CharacterStat.Level)}");
        }

        int ReadStat(int character, CharacterStat stat) => (int)FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type=50000 AND Instance={character} AND StatId={(int)stat}");

        void SetStat(int character, CharacterStat stat, int value) => FixtureSql.Execute(connection,
            $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{character},{(int)stat},{value}) "
            + "ON DUPLICATE KEY UPDATE StatValue=VALUES(StatValue)");

        static void Abort(ConnectedEngineProcess zone, WorldKillXpSqlFence fence)
        {
            zone.Abort();
            fence.Dispose();
        }
    }

    static void FormWorldKillXpTeam(ConnectedWireClient lead, ConnectedWireClient peer,
        int leadOwner = Owner, int peerOwner = ChestPeerOwner)
    {
        Identity leader = ChestCharacter(leadOwner);
        Identity member = ChestCharacter(peerOwner);
        lead.Send(new CharacterActionMessage
        { Identity = leader, Action = CharacterActionType.TeamRequestInvite, Target = member }, leadOwner);
        peer.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TeamRequestInvite && message.Target == leader);
        peer.Send(new CharacterActionMessage
        { Identity = member, Action = CharacterActionType.TeamRequestReply, Target = leader, Parameter2 = 1 }, peerOwner);
        lead.Wait<TeamMemberMessage>(message => message.Member == member);
        peer.Wait<TeamMemberMessage>(message => message.Member == leader);
    }

    static void ValidateWorldKillXpRollback(DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM character_world_kill_xp") == 0,
            "world-kill-xp-rollback-empty-disposable-schema");
        FixtureSql.Execute(connection, "INSERT INTO character_world_kill_xp (OperationId,CharacterId,AwardGrants) "
            + $"VALUES (UNHEX('00000000000000000000000000000001'),{Owner},'[]')");
        bool refused = false;
        try
        {
            RunDreadlochRollbackScript(connection, WorldKillXpRollbackFile);
        }
        catch (MySqlException error) when (error.SqlState == "45000")
        {
            refused = true;
        }
        finally
        {
            FixtureSql.Execute(connection, "DROP PROCEDURE IF EXISTS aorebirth_world_spawn_kill_xp_empty_rollback");
        }
        Require(refused && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM character_world_kill_xp") == 1,
            "world-kill-xp-rollback-preserves-unpaid-awards");
        FixtureSql.Execute(connection, $"DELETE FROM character_world_kill_xp WHERE CharacterId={Owner} "
            + "AND OperationId=UNHEX('00000000000000000000000000000001')");
        RunDreadlochRollbackScript(connection, WorldKillXpRollbackFile);
        Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM information_schema.TABLES "
            + "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='character_world_kill_xp'") == 0,
            "world-kill-xp-rollback-empty-table-removed");
        Require(MigrationSmoke.Run(fixture, ["migrate", "--expected-database", DisposableSchemaDatabase.DatabaseName,
            "--acknowledge-backup", "--acknowledge-engines-stopped"], Console.Out) == 0
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM character_world_kill_xp") == 0,
            "world-kill-xp-rollback-migration-reapplied");
        Console.WriteLine("WORLD_KILL_XP_MIGRATION=PASS POPULATED_ROLLBACK_REFUSED=YES EMPTY_ROLLBACK_AND_REAPPLY=YES");
    }

    static void ValidateWorldCorpseColdScopeCleanup(MySqlWorldSpawnLifecycleDao lifecycle, MySqlConnection connection)
    {
        const int coldPlayfield = 900001;
        const int coldInstance = 900002;
        const int past = 900003;
        const int cutoff = 900004;
        const int future = 900005;
        const int expiredItem = 900006;
        const int movedItem = 900007;
        const int futureItem = 900008;
        int corpse = (int)IdentityType.Corpse;
        int inventory = (int)IdentityType.Inventory;
        DateTime now = DateTime.UtcNow;
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM world_spawn_corpses") == 0,
            "world-corpse-sweep-owned-empty-fixture");
        FixtureSql.Execute(connection, "INSERT INTO world_spawn_corpses "
            + "(CorpseId,Playfield,Instance,OperationId,ExpiresAtUtcTicks,Credits,Appearance) VALUES "
            + $"({past},{coldPlayfield},{coldInstance},UNHEX('00000000000000000000000000000001'),{now.AddTicks(-1).Ticks},0,'{{}}'),"
            + $"({cutoff},{coldPlayfield},{coldInstance},UNHEX('00000000000000000000000000000002'),{now.Ticks},0,'{{}}'),"
            + $"({future},{coldPlayfield},{coldInstance},UNHEX('00000000000000000000000000000003'),{now.AddMinutes(1).Ticks},0,'{{}}')");
        FixtureSql.Execute(connection, "INSERT INTO item_instances "
            + "(InstanceId,ContainerType,ContainerInstance,ContainerPlacement,ItemType,LowId,HighId,Quality,StackCount,Source) VALUES "
            + $"({expiredItem},{corpse},{past},1,0,267106,267106,1,1,1),"
            + $"({movedItem},{inventory},{Owner},80,0,267106,267106,1,1,1),"
            + $"({futureItem},{corpse},{future},1,0,267106,267106,1,1,1)");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Require(lifecycle.SweepExpiredCorpsesAsync(now, timeout.Token).GetAwaiter().GetResult() == 2
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM world_spawn_corpses") == 1
            && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM world_spawn_corpses WHERE CorpseId={future}") == 1
            && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM item_instances WHERE InstanceId={expiredItem}") == 0
            && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM item_instances WHERE InstanceId IN ({movedItem},{futureItem})") == 2
            && lifecycle.SweepExpiredCorpsesAsync(now, timeout.Token).GetAwaiter().GetResult() == 0,
            "world-corpse-sweep-cold-scope-cutoff-and-item-ownership");
        FixtureSql.Execute(connection, $"DELETE FROM item_instances WHERE InstanceId IN ({movedItem},{futureItem})");
        FixtureSql.Execute(connection, $"DELETE FROM world_spawn_corpses WHERE CorpseId={future}");
        Console.WriteLine("WORLD_CORPSE_STORAGE_CLEANUP=PASS COLD_SCOPE=YES INCLUSIVE_CUTOFF=YES ITEM_OWNERSHIP=YES REPEATED_SWEEP_NO_OP=YES");
    }
}
#endif
