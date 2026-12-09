#if MISSION_CHEST_CONNECTED_TESTS
using System.Globalization;
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Quests;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed record RejectedPredecessorProgress(int Level, int Xp, int Axp, int Invaders);

    public static void ValidateWorldKillXpRejectedPredecessor(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const string alienHash = "ARTPOD";
        const int alienLevel = 20;
        const int firstCharacter = 9951;
        var leadBefore = new RejectedPredecessorProgress(7, 26100, 0, 0);
        var peerBefore = new RejectedPredecessorProgress(1, 0, 0, 0);
        var expectedLead = new RejectedPredecessorProgress(8, 26650, 150, 1);
        var expectedPeer = new RejectedPredecessorProgress(1, 145, 0, 0);
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName && Path.IsPathFullyQualified(gameData)
            && File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)),
            "rejected-predecessor-explicit-disposable-fixture");

        DreadlochSite site = DreadlochSites.Single(row => row.Playfield == 665);
        var data = new GameDataStore(new SilentLogger());
        PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns
            .Single(spawn => spawn.HashText == site.TowerHash);
        string placementKey = data.GetPlayfieldNpcs(site.Playfield).DeathSpawns.Single(binding =>
            binding.SpawnPoint.StartsWith(site.TowerHash + "@", StringComparison.Ordinal)).SpawnPoint;
        Require(data.TryResolveMobTemplate(alienHash, alienLevel, out var alien)
            && alien.Stats.GetValueOrDefault((int)CharacterStat.NPCFamily) == 220
            && alien.Stats.GetValueOrDefault((int)CharacterStat.Level) == alienLevel
            && alien.Stats.GetValueOrDefault((int)CharacterStat.XP) == 0,
            "rejected-predecessor-authored-alien-reference");

        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "world-kill-xp-rejected-predecessor-" + fixture.FixtureId);
        PrepareDreadlochFixture(fixture, connection, password);
        var quests = new MySqlCharacterQuestDao(fixture.Open);
        var roster = Enumerable.Range(firstCharacter, 6)
            .Select(owner => (Owner: owner, Account: "RejectDread" + owner)).ToArray();
        SeedBackpackPlayers(connection, password, roster);
        SeedDreadlochFighters(connection, roster.Select(player => player.Owner).ToArray());
        FixtureSql.Execute(connection, $"UPDATE login SET GM=1 WHERE Id IN ({string.Join(",", roster.Select(player => player.Owner))})");

        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        var reference = Trial("ordinary-reference", 0, reject: false, terminate: false);
        var live = Trial("rejected-live-unacknowledged", 2, reject: true, terminate: false);
        var recovered = Trial("rejected-crash-recovery", 4, reject: true, terminate: true);
        Require(live == reference && recovered == reference, "rejected-predecessor-ordinary-sequential-parity");
        login.Stop();
        world.Stop();
        Console.WriteLine("WORLD_KILL_XP_REJECTED_PREDECESSOR=PASS LIVE_AND_RESTART=YES TEAM_DEPARTURE_AFTER_KILL=YES "
            + "LIVE_UNCERTAIN_ORDINARY_COMMIT=YES ORDINARY_SEQUENTIAL_PARITY=YES REPEATED_AUTHENTICATION=YES PRODUCTION_CONTACT=NO");

        (RejectedPredecessorProgress Lead, RejectedPredecessorProgress Peer) Trial(string name, int pair,
            bool reject, bool terminate)
        {
            var lead = roster[pair];
            var peer = roster[pair + 1];
            Prepare(lead.Owner, leadBefore);
            Prepare(peer.Owner, peerBefore);
            string operation = "";
            int towerActor = 0;
            int rejections = 0;
            int stoppedPid = 0;
            bool constraintInstalled = false;
            try
            {
                using var fence = reject ? new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.RejectedPredecessor) : null;
                using var zone = Start(name, fence);
                using (var leadWire = Enter(lead))
                using (var peerWire = Enter(peer))
                {
                    FormWorldKillXpTeam(leadWire, peerWire, lead.Owner, peer.Owner);
                    var tower = FindDreadlochNpc(leadWire, site.TowerName);
                    VerifyNaturalDreadlochTower(site, placement, tower);
                    towerActor = tower.Identity.Instance;
                    var victim = SpawnWorldKillXpComparisonAlien(leadWire, lead.Owner, alienHash, alien.Name, alienLevel);

                    if (fence != null)
                    {
                        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
                        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
                            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port,
                            "rejected-predecessor-constraint-target-must-be-owned-loopback");
                        FixtureSql.Execute(connection, $"""
                            ALTER TABLE world_spawn_corpses ADD CONSTRAINT {WorldKillXpSqlFence.PredecessorConstraint}
                            CHECK (Playfield <> {site.Playfield} OR Instance <> {site.Playfield}
                                OR JSON_EXTRACT(Appearance,'$.OwnerInstance') <> {towerActor})
                            """);
                        constraintInstalled = true;
                        fence.Arm();
                        MoveDreadlochFighter(leadWire, lead.Owner, tower.Coordinates);
                        AttackDreadlochNpc(leadWire, lead.Owner, tower.Identity);
                        fence.WaitForBoundary();
                        VerifyUnpaid();
                    }

                    MoveDreadlochFighter(leadWire, lead.Owner, victim.Coordinates);
                    AttackDreadlochNpc(leadWire, lead.Owner, victim.Identity);
                    ReadWorldKillXpMessage(leadWire, (CharacterActionMessage message) =>
                        message.Action == CharacterActionType.Death && message.Identity == victim.Identity);
                    Identity teammate = ChestCharacter(peer.Owner);
                    peerWire.Send(new CharacterActionMessage { Identity = teammate, Action = CharacterActionType.LeaveTeam }, peer.Owner);
                    ReadWorldKillXpMessage(leadWire, (CharacterActionMessage message) =>
                        message.Action == CharacterActionType.TeamMemberLeft && message.Target == teammate);

                    if (fence != null)
                    {
                        VerifyUnpaid();
                        Require(!leadWire.Received.OfType<CharacterActionMessage>().Any(message =>
                            message.Action == CharacterActionType.Death && message.Identity == tower.Identity),
                            "rejected-predecessor-tower-death-published-before-commit");
                        fence.ReleaseRejectedPredecessor();
                        fence.WaitForOrdinaryEnqueueCommit();
                        rejections = fence.PredecessorRejections;
                        Require(rejections > 0, "rejected-predecessor-no-definitive-mysql-rejection");
                        operation = ReadOrdinaryOperation(lead.Owner, peer.Owner);
                        VerifyRejectedTower();
                        Require(Read(lead.Owner) == leadBefore && Read(peer.Owner) == peerBefore,
                            "rejected-predecessor-progression-published-before-ordinary-commit-reply");
                        Console.WriteLine($"WORLD_KILL_XP_REJECTED_PREDECESSOR_QUEUE=PASS MODE={name} ZONE_PID={zone.Id} "
                            + $"TOWER={towerActor} ORDINARY={victim.Identity.Instance} MYSQL_3819={rejections} "
                            + $"ORDINARY_OPERATION={operation} PENDING=2 TEAM_DEPARTURE_AFTER_DEATH=YES");
                        if (terminate)
                        {
                            stoppedPid = zone.Id;
                            zone.Abort();
                            fence.Dispose();
                        }
                        else
                        {
                            Guid committedOperation = new(Convert.FromHexString(operation));
                            fence.DisconnectAfterOrdinaryEnqueueCommit();
                            zone.WaitForObservedLine(line => line.Contains(committedOperation.ToString(), StringComparison.OrdinalIgnoreCase)
                                && line.Contains("CharacterPersistenceCommitOutcomeUnknownException", StringComparison.Ordinal),
                                TimeSpan.FromSeconds(15), "rejected-predecessor-live-commit-uncertainty-not-observed");
                        }
                    }

                    if (!terminate)
                    {
                        VerifyPublished(leadWire, peerWire);
                        if (fence != null)
                        {
                            Require(fence.OrdinaryAwardInserts == 2 && !zone.HasExited,
                                "rejected-predecessor-uncertain-ordinary-commit-retried");
                            Console.WriteLine($"WORLD_KILL_XP_UNCERTAIN_ORDINARY_COMMIT=PASS ZONE_PID={zone.Id} "
                                + $"OPERATION={operation} DATABASE_ACCEPTED=YES ACKNOWLEDGED=NO INSERTS=2");
                        }
                    }
                }

                if (reject && !terminate)
                    zone.StopAfterRejectedEncounter();
                else if (!terminate)
                    zone.Stop();
            }
            finally
            {
                if (constraintInstalled)
                    FixtureSql.Execute(connection,
                        $"ALTER TABLE world_spawn_corpses DROP CHECK {WorldKillXpSqlFence.PredecessorConstraint}");
            }

            VerifyRejectedTower();
            if (terminate)
            {
                Require(ReadOrdinaryOperation(lead.Owner, peer.Owner) == operation
                    && Read(lead.Owner) == leadBefore && Read(peer.Owner) == peerBefore,
                    "rejected-predecessor-durable-ordinary-operation-did-not-survive");
                int deliveryPid;
                using (var zone = Start(name + "-delivery"))
                {
                    deliveryPid = zone.Id;
                    Require(deliveryPid != stoppedPid, "rejected-predecessor-recovery-requires-distinct-zone");
                    using (var leadWire = Enter(lead))
                    using (var peerWire = Enter(peer))
                        VerifyPublished(leadWire, peerWire);
                    zone.Stop();
                }
                VerifyDurableProgress();
                using (var zone = Start(name + "-repeat"))
                {
                    Require(zone.Id != deliveryPid, "rejected-predecessor-repeat-requires-distinct-zone");
                    using (var leadWire = Enter(lead))
                    using (var peerWire = Enter(peer))
                    {
                        VerifyFresh(leadWire, lead.Owner, expectedLead);
                        VerifyFresh(peerWire, peer.Owner, expectedPeer);
                        Require(!leadWire.Received.OfType<NewLevelMessage>().Any()
                            && !peerWire.Received.OfType<NewLevelMessage>().Any(),
                            "rejected-predecessor-ordinary-award-replayed");
                    }
                    zone.Stop();
                }
            }

            var result = VerifyDurableProgress();
            Console.WriteLine($"WORLD_KILL_XP_REJECTED_PREDECESSOR_TRIAL=PASS MODE={name} REJECTIONS={rejections} "
                + $"LEAD_LEVEL={result.Lead.Level} LEAD_XP={result.Lead.Xp} LEAD_AXP={result.Lead.Axp} LEAD_INVADERS={result.Lead.Invaders} "
                + $"PEER_LEVEL={result.Peer.Level} PEER_XP={result.Peer.Xp} PEER_AXP={result.Peer.Axp} PEER_INVADERS={result.Peer.Invaders} PENDING=0");
            return result;

            (RejectedPredecessorProgress Lead, RejectedPredecessorProgress Peer) VerifyDurableProgress()
            {
                var leadProgress = Read(lead.Owner);
                var peerProgress = Read(peer.Owner);
                Require(leadProgress == expectedLead && peerProgress == expectedPeer && Pending() == 0,
                    $"rejected-predecessor-final-state-{name}-lead-{leadProgress}-peer-{peerProgress}");
                VerifyProgressBars(lead.Owner, leadProgress.Level);
                VerifyProgressBars(peer.Owner, peerProgress.Level);
                return (leadProgress, peerProgress);
            }

            void VerifyProgressBars(int owner, int level)
            {
                Require(data.TryGetXpLevel(level, out var bar)
                    && GetStat(owner, CharacterStat.LastXP) == bar.FloorXp
                    && GetStat(owner, CharacterStat.NextXP) == bar.FloorXp + bar.NextLevelXp
                    && GetStat(owner, CharacterStat.AlienLevel) == 0
                    && GetStat(owner, CharacterStat.DeathXpPool) == 0,
                    "rejected-predecessor-persisted-progression-bars");
            }

            int Pending() => (int)FixtureSql.Scalar(connection,
                $"SELECT COUNT(*) FROM character_world_kill_xp WHERE CharacterId IN ({lead.Owner},{peer.Owner})");

            void VerifyUnpaid()
            {
                VerifyRejectedTower();
                Require(Pending() == 0 && Read(lead.Owner) == leadBefore && Read(peer.Owner) == peerBefore,
                    "rejected-predecessor-uncommitted-award-or-progression");
            }

            void VerifyRejectedTower()
            {
                using var state = new MySqlCommand("""
                    SELECT COUNT(*) FROM world_spawn_lifecycle
                    WHERE Playfield=@Playfield AND Instance=@Playfield AND Placement=@Placement
                    """, connection);
                state.Parameters.AddWithValue("@Playfield", site.Playfield);
                state.Parameters.AddWithValue("@Placement", placementKey);
                using var corpse = new MySqlCommand("""
                    SELECT COUNT(*) FROM world_spawn_corpses
                    WHERE Playfield=@Playfield AND Instance=@Playfield AND JSON_EXTRACT(Appearance,'$.OwnerInstance')=@Actor
                    """, connection);
                corpse.Parameters.AddWithValue("@Playfield", site.Playfield);
                corpse.Parameters.AddWithValue("@Actor", towerActor);
                Require(Convert.ToInt32(state.ExecuteScalar()) == 0 && Convert.ToInt32(corpse.ExecuteScalar()) == 0
                    && new[] { lead.Owner, peer.Owner }.All(owner => quests.LoadForCharacter(owner).Single(row =>
                        row.QuestId == site.Quest) is { State: (int)QuestState.Active, Progress: 0 }),
                    "rejected-predecessor-failed-tower-created-lifecycle-corpse-or-quest-credit");
            }

            void VerifyPublished(ConnectedWireClient leadWire, ConnectedWireClient peerWire)
            {
                ReadWorldKillXpMessage(leadWire, (NewLevelMessage message) => message.Identity == ChestCharacter(lead.Owner)
                    && message.Level == expectedLead.Level && message.Xp == expectedLead.Xp);
                ReadWorldKillXpMessage(leadWire, (StatMessage message) => message.Identity == ChestCharacter(lead.Owner)
                    && message.Stats.Any(stat => stat.Value1 == CharacterStat.AlienXP && stat.Value2 == expectedLead.Axp));
                ReadWorldKillXpMessage(peerWire, (StatMessage message) => message.Identity == ChestCharacter(peer.Owner)
                    && message.Stats.Any(stat => stat.Value1 == CharacterStat.XP && stat.Value2 == expectedPeer.Xp));
                Require(!leadWire.Received.OfType<SimpleCharFullUpdateMessage>().Any(message => message.Name == site.AgentName)
                    && !peerWire.Received.OfType<SimpleCharFullUpdateMessage>().Any(message => message.Name == site.AgentName),
                    "rejected-predecessor-failed-tower-spawned-successor");
            }
        }

        ConnectedEngineProcess Start(string name, WorldKillXpSqlFence? fence = null)
            => new(zoneBinary, false, fixture, gameData, instanceName: name, artifactDirectory: artifacts,
                retainOutput: line => line.Contains("lifecycle write rejected", StringComparison.OrdinalIgnoreCase)
                    || line.Contains(WorldKillXpSqlFence.PredecessorConstraint, StringComparison.Ordinal)
                    || line.Contains("hash-spawn death hash=" + site.TowerHash, StringComparison.Ordinal)
                    || line.Contains("CharacterPersistenceCommitOutcomeUnknownException", StringComparison.Ordinal),
                worldKillXpFence: fence);

        ConnectedWireClient Enter((int Owner, string Account) player)
        {
            var wire = EnterChest(fixture, password, out _, player.Account, player.Owner, observeCorpsePrefixes: true);
            try
            {
                VerifyDreadlochPlayfield(wire, site.Playfield);
                return wire;
            }
            catch
            {
                wire.Dispose();
                throw;
            }
        }

        void Prepare(int owner, RejectedPredecessorProgress progress)
        {
            SeedDreadlochLocation(connection, site.Playfield, placement.Position, owner);
            Require(data.TryGetXpLevel(progress.Level, out var bar), "rejected-predecessor-fixture-level-catalog");
            foreach ((CharacterStat stat, int value) in new[]
            {
                (CharacterStat.Level, progress.Level), (CharacterStat.XP, progress.Xp),
                (CharacterStat.LastXP, bar.FloorXp), (CharacterStat.NextXP, bar.FloorXp + bar.NextLevelXp),
                (CharacterStat.AlienXP, 0), (CharacterStat.AlienLevel, 0), (CharacterStat.InvadersKilled, 0),
                (CharacterStat.DeathXpPool, 0)
            })
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat},{value}) "
                    + "ON DUPLICATE KEY UPDATE StatValue=VALUES(StatValue)");
            long now = DateTime.UtcNow.Ticks;
            quests.SaveCharacterQuest(new CharacterQuestRow
            {
                CharacterId = owner, QuestId = site.Quest, State = (int)QuestState.Active, RequiredCount = 1,
                AssignedAtUtcTicks = now, UpdatedAtUtcTicks = now
            });
        }

        string ReadOrdinaryOperation(int lead, int peer)
        {
            using var command = new MySqlCommand($"""
                SELECT HEX(OperationId),COUNT(*) AS Recipients FROM character_world_kill_xp
                WHERE CharacterId IN ({lead},{peer}) GROUP BY OperationId
                """, connection);
            using var rows = command.ExecuteReader();
            Require(rows.Read() && rows.GetInt32(1) == 2, "rejected-predecessor-exactly-two-ordinary-recipients");
            string operation = rows.GetString(0);
            Require(!rows.Read(), "rejected-predecessor-extra-operation-for-recipients");
            return operation;
        }

        RejectedPredecessorProgress Read(int owner) => new(GetStat(owner, CharacterStat.Level), GetStat(owner, CharacterStat.XP),
            GetStat(owner, CharacterStat.AlienXP), GetStat(owner, CharacterStat.InvadersKilled));

        int GetStat(int owner, CharacterStat stat) => (int)FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}");

        void VerifyFresh(ConnectedWireClient client, int actor, RejectedPredecessorProgress expected)
        {
            var full = client.Received.OfType<FullCharacterMessage>()
                .Single(message => message.Identity == ChestCharacter(actor));
            Require(Stat(CharacterStat.Level) == expected.Level && Stat(CharacterStat.XP) == expected.Xp
                && Stat(CharacterStat.AlienXP) == expected.Axp && Stat(CharacterStat.InvadersKilled) == expected.Invaders,
                "rejected-predecessor-fresh-authenticated-progress");

            long Stat(CharacterStat stat) => full.Stats2.Where(entry => entry.Value1 == (int)stat)
                .Select(entry => (long)entry.Value2).FirstOrDefault();
        }
    }
}
#endif
