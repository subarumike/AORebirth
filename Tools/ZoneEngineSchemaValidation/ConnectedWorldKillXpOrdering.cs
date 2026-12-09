#if MISSION_CHEST_CONNECTED_TESTS
using System.Globalization;
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    sealed record XpOrderingCase(string Name, int LeadLevel, int LeadXp, int PeerLevel, int PeerXp, int VictimLevel,
        int LeadAfterTower, int PeerAfterTower, XpOrderingProgress LeadFinal, XpOrderingProgress PeerFinal);

    sealed record XpOrderingProgress(int Level, int Xp, int AlienXp, int Invaders);

    public static void ValidateWorldKillXpOrdering(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const string alienHash = "ARTPOD";
        const int alienFamily = 220;
        const int firstCharacter = 9925;
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        Require(Path.IsPathFullyQualified(gameData) && File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)),
            "world-kill-xp-ordering-explicit-fixture-gamedata");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "world-kill-xp-ordering-" + fixture.FixtureId);
        PrepareDreadlochFixture(fixture, connection, password);
        var data = new GameDataStore(new SilentLogger());
        var lifecycle = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
        string configuredRules = Path.Combine(Directory.GetParent(gameData)!.FullName, "Config", GameplaySettings.ConfigFileName);
        if (!File.Exists(configuredRules))
            configuredRules = Path.Combine(Path.GetDirectoryName(zoneBinary)!, "Config", GameplaySettings.ConfigFileName);
        GameplayXp rules = GameplaySettings.Load(configuredRules).Xp;
        Require(data.TryGetXpLevel(4, out var lowVictim) && lowVictim.KillAward == 169,
            "world-kill-xp-ordering-grey-boundary-victim-base");
        int peerShare = (int)(lowVictim.KillAward * rules.MemberPercent(2) / 100);
        int scaledPeerShare = (int)Math.Round(peerShare * (1 - 4 * rules.KillPercentPerLevelDifference / 100),
            MidpointRounding.AwayFromZero);
        int peerAwardWithSide = (int)(scaledPeerShare * (1 + rules.SideBonusPercent / 100));
        Console.WriteLine(FormattableString.Invariant(
            $"WORLD_KILL_XP_GREY_REFERENCE PEER_BASE={peerShare} PEER_SCALED={scaledPeerShare} SIDE_PERCENT={rules.SideBonusPercent} PEER_FINAL_AWARD={peerAwardWithSide}"));
        XpOrderingCase[] cases =
        [
            new("TEAM_THRESHOLD", 7, 26100, 1, 0, 20, 26650, 145,
                new(8, 27250, 150, 1), new(1, 145, 0, 0)),
            new("GREY_THRESHOLD", 8, 32100, 8, 26150, 4, 32700, 26750,
                new(9, 32701, 0, 0), new(8, 26750 + peerAwardWithSide, 150, 1))
        ];
        var roster = Enumerable.Range(firstCharacter, cases.Length * 4)
            .Select(owner => (Owner: owner, Account: "OrderDread" + owner)).ToArray();
        SeedBackpackPlayers(connection, password, roster);
        SeedDreadlochFighters(connection, roster.Select(player => player.Owner).ToArray());
        FixtureSql.Execute(connection, $"UPDATE login SET GM=1 WHERE Id IN ({string.Join(",", roster.Select(player => player.Owner))})");

        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        for (int index = 0; index < cases.Length; index++)
        {
            DreadlochSite site = DreadlochSites[index];
            XpOrderingCase scenario = cases[index];
            PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns
                .Single(spawn => spawn.HashText == site.TowerHash);
            Require(data.TryResolveMobTemplate(alienHash, scenario.VictimLevel, out var alien)
                && alien.Stats.TryGetValue((int)CharacterStat.NPCFamily, out int family) && family == alienFamily
                && alien.Stats.TryGetValue((int)CharacterStat.Level, out int level) && level == scenario.VictimLevel
                && alien.Stats.GetValueOrDefault((int)CharacterStat.XP) == 0,
                "world-kill-xp-ordering-authored-ordinary-alien");
            var sequential = ExecuteTrial(site, placement, scenario, alien.Name, roster[index * 4], roster[index * 4 + 1], false);
            AccelerateFixtureCooldown(lifecycle, site.Playfield);
            var overlap = ExecuteTrial(site, placement, scenario, alien.Name, roster[index * 4 + 2], roster[index * 4 + 3], true);
            Require(overlap == sequential, "world-kill-xp-ordering-sequential-parity-" + scenario.Name);
            Console.WriteLine($"WORLD_KILL_XP_SEQUENTIAL_PARITY=PASS CASE={scenario.Name} PLAYFIELD={site.Playfield} "
                + $"LEAD_LEVEL={overlap.Lead.Level} LEAD_XP={overlap.Lead.Xp} LEAD_AXP={overlap.Lead.AlienXp} "
                + $"PEER_LEVEL={overlap.Peer.Level} PEER_XP={overlap.Peer.Xp} PEER_AXP={overlap.Peer.AlienXp}");
        }
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_WORLD_KILL_XP_ORDERING=PASS CASES=2 DURABLE_THEN_ORDINARY_KILLS=YES PRODUCTION_CONTACT=NO");

        (XpOrderingProgress Lead, XpOrderingProgress Peer) ExecuteTrial(DreadlochSite site, PlayfieldSpawnEntry placement,
            XpOrderingCase scenario, string alienName, (int Owner, string Account) lead, (int Owner, string Account) peer,
            bool overlap)
        {
            string mode = overlap ? "overlap" : "sequential";
            Prepare(lead.Owner, scenario.LeadLevel, scenario.LeadXp);
            Prepare(peer.Owner, scenario.PeerLevel, scenario.PeerXp);
            SeedDreadlochLocation(connection, site.Playfield, placement.Position, lead.Owner);
            SeedDreadlochLocation(connection, site.Playfield, placement.Position, peer.Owner);
            using var fence = overlap ? new WorldKillXpSqlFence(fixture, WorldKillXpBoundary.PendingRead) : null;
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData,
                instanceName: $"{site.Playfield}-{mode}", artifactDirectory: artifacts, worldKillXpFence: fence);
            using (var leadWire = EnterChest(fixture, password, out _, lead.Account, lead.Owner, observeCorpsePrefixes: true))
            using (var peerWire = EnterChest(fixture, password, out _, peer.Account, peer.Owner, observeCorpsePrefixes: true))
            {
                VerifyDreadlochPlayfield(leadWire, site.Playfield);
                VerifyDreadlochPlayfield(peerWire, site.Playfield);
                Require(Read(lead.Owner) == new XpOrderingProgress(scenario.LeadLevel, scenario.LeadXp, 0, 0)
                    && Read(peer.Owner) == new XpOrderingProgress(scenario.PeerLevel, scenario.PeerXp, 0, 0),
                    "world-kill-xp-ordering-baseline");
                FormWorldKillXpTeam(leadWire, peerWire, lead.Owner, peer.Owner);
                SimpleCharFullUpdateMessage tower = FindDreadlochNpc(leadWire, site.TowerName);
                VerifyNaturalDreadlochTower(site, placement, tower);
                SimpleCharFullUpdateMessage victim = SpawnWorldKillXpComparisonAlien(
                    leadWire, lead.Owner, alienHash, alienName, scenario.VictimLevel);

                fence?.Arm();
                Kill(tower);
                string towerOperation = "";
                if (fence == null)
                {
                    ReadFirstAward();
                    Until(() => Pending() == 0 && Read(lead.Owner).Xp == scenario.LeadAfterTower
                        && Read(peer.Owner).Xp == scenario.PeerAfterTower, "world-kill-xp-ordering-sequential-first-award");
                }
                else
                {
                    fence.WaitForBoundary();
                    towerOperation = ReadTowerOperation(tower.Identity.Instance);
                    RequireFirstAwardPending(towerOperation);
                }

                Kill(victim);
                if (fence != null)
                {
                    int secondRecipients = scenario.PeerAfterTower == scenario.PeerFinal.Xp ? 1 : 2;
                    Until(() => Pending() == 2 + secondRecipients, "world-kill-xp-ordering-ordinary-award-queued");
                    RequireFirstAwardPending(towerOperation);
                    Console.WriteLine($"WORLD_KILL_XP_OVERLAP_OBSERVED CASE={scenario.Name} PLAYFIELD={site.Playfield} "
                        + $"ZONE_PID={zone.Id} TOWER={tower.Identity.Instance} ORDINARY_ALIEN={victim.Identity.Instance} "
                        + $"SECOND_DEATH_WIRE=YES FIRST_OPERATION={towerOperation} FIRST_AWARDS_PENDING=2 SECOND_AWARDS_PENDING={secondRecipients}");
                    fence.ReleasePendingRead();
                    ReadFirstAward();
                }

                ReadStatPacket(leadWire, lead.Owner, CharacterStat.XP, scenario.LeadFinal.Xp);
                if (scenario.PeerAfterTower != scenario.PeerFinal.Xp)
                    ReadStatPacket(peerWire, peer.Owner, CharacterStat.XP, scenario.PeerFinal.Xp);
                if (scenario.LeadFinal.AlienXp > 0)
                    ReadStatPacket(leadWire, lead.Owner, CharacterStat.AlienXP, scenario.LeadFinal.AlienXp);
                if (scenario.PeerFinal.AlienXp > 0)
                    ReadStatPacket(peerWire, peer.Owner, CharacterStat.AlienXP, scenario.PeerFinal.AlienXp);

                // Complete the actual tower cycle so the cold backend can advance the next trial's cooldown.
                SimpleCharFullUpdateMessage agent = FindDreadlochNpc(leadWire, site.AgentName);
                Kill(agent);
                ReadWorldKillXpMessage(leadWire, (ConnectedCorpseObservation corpse) => corpse.DeadNpc == agent.Identity);

                void Kill(SimpleCharFullUpdateMessage npc)
                {
                    MoveDreadlochFighter(leadWire, lead.Owner, npc.Coordinates);
                    AttackDreadlochNpc(leadWire, lead.Owner, npc.Identity);
                    ReadWorldKillXpMessage(leadWire, (CharacterActionMessage message) =>
                        message.Identity == npc.Identity && message.Action == CharacterActionType.Death);
                }

                void ReadFirstAward()
                {
                    var advanced = ReadWorldKillXpMessage(leadWire, (NewLevelMessage message) =>
                        message.Identity == ChestCharacter(lead.Owner) && message.Level == scenario.LeadLevel + 1);
                    Require(advanced.Xp == scenario.LeadAfterTower,
                        "world-kill-xp-ordering-first-kill-level-message");
                    ReadStatPacket(peerWire, peer.Owner, CharacterStat.XP, scenario.PeerAfterTower);
                }

                void RequireFirstAwardPending(string operation)
                {
                    using var command = new MySqlCommand($"""
                        SELECT COUNT(*) FROM character_world_kill_xp
                        WHERE OperationId=UNHEX(@Operation) AND CharacterId IN ({lead.Owner},{peer.Owner})
                        """, connection);
                    command.Parameters.AddWithValue("@Operation", operation);
                    Require(Convert.ToInt32(command.ExecuteScalar()) == 2
                        && Read(lead.Owner) == new XpOrderingProgress(scenario.LeadLevel, scenario.LeadXp, 0, 0)
                        && Read(peer.Owner) == new XpOrderingProgress(scenario.PeerLevel, scenario.PeerXp, 0, 0)
                        && !leadWire.Received.OfType<NewLevelMessage>().Any(message => message.Identity == ChestCharacter(lead.Owner)),
                        "world-kill-xp-ordering-first-durability-fence");
                }
            }
            zone.Stop();
            var result = (Lead: Read(lead.Owner), Peer: Read(peer.Owner));
            Require(result == (scenario.LeadFinal, scenario.PeerFinal) && Pending() == 0,
                $"world-kill-xp-ordering-durable-{scenario.Name}-{mode}-lead-{result.Lead}-peer-{result.Peer}");
            Console.WriteLine($"WORLD_KILL_XP_ORDERING_TRIAL=PASS CASE={scenario.Name} MODE={mode} "
                + $"PLAYFIELD={site.Playfield} ZONE_PID={zone.Id} PENDING=0");

            string ReadTowerOperation(int tower)
            {
                using var command = new MySqlCommand($"""
                    SELECT CAST(HEX(corpse.OperationId) AS CHAR) FROM world_spawn_corpses AS corpse
                    JOIN character_world_kill_xp AS pending ON pending.OperationId=corpse.OperationId
                    WHERE corpse.Playfield={site.Playfield} AND corpse.Instance={site.Playfield}
                    AND JSON_EXTRACT(corpse.Appearance,'$.OwnerInstance')={tower} AND pending.CharacterId={lead.Owner}
                    """, connection);
                return command.ExecuteScalar() as string
                    ?? throw new FixtureFailure("world-kill-xp-ordering-tower-operation-missing");
            }

            int Pending() => (int)FixtureSql.Scalar(connection,
                $"SELECT COUNT(*) FROM character_world_kill_xp WHERE CharacterId IN ({lead.Owner},{peer.Owner})");
            return result;
        }

        void Prepare(int owner, int level, int xp)
        {
            Require(data.TryGetXpLevel(level, out XpLevelEntry bar), "world-kill-xp-ordering-character-level-catalog");
            foreach ((CharacterStat stat, int value) in new[]
            {
                (CharacterStat.Level, level), (CharacterStat.XP, xp), (CharacterStat.LastXP, bar.FloorXp),
                (CharacterStat.NextXP, bar.FloorXp + bar.NextLevelXp), (CharacterStat.AlienXP, 0),
                (CharacterStat.AlienLevel, 0), (CharacterStat.InvadersKilled, 0), (CharacterStat.DeathXpPool, 0)
            })
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat},{value}) "
                    + "ON DUPLICATE KEY UPDATE StatValue=VALUES(StatValue)");
        }

        XpOrderingProgress Read(int owner) => new(Stat(owner, CharacterStat.Level), Stat(owner, CharacterStat.XP),
            Stat(owner, CharacterStat.AlienXP), Stat(owner, CharacterStat.InvadersKilled));

        int Stat(int owner, CharacterStat type) => (int)FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)type}");

        void ReadStatPacket(ConnectedWireClient client, int owner, CharacterStat stat, int value)
        {
            Identity identity = ChestCharacter(owner);
            try
            {
                ReadWorldKillXpMessage(client, (StatMessage message) => message.Identity == identity
                    && message.Stats.Any(entry => entry.Value1 == stat && entry.Value2 == value));
            }
            catch (FixtureFailure error)
            {
                var observed = client.Received.OfType<StatMessage>().Where(message => message.Identity == identity)
                    .SelectMany(message => message.Stats).Where(entry => entry.Value1 == stat).Select(entry => entry.Value2);
                throw new FixtureFailure($"{error.Message}-owner-{owner}-stat-{stat}-expected-{value}"
                    + $"-wire-{string.Join(",", observed)}-durable-{Stat(owner, stat)}");
            }
        }

    }

    static SimpleCharFullUpdateMessage SpawnWorldKillXpComparisonAlien(ConnectedWireClient client, int owner,
        string hash, string name, int level)
    {
        client.Send(new TextMessage
        {
            Message = new ChatMessage { Text = FormattableString.Invariant($".spawn {hash} {level}") }
        }, owner);
        string confirmation = client.Wait<ChatTextMessage>(message =>
            message.Text.StartsWith("Spawned " + name + " id=", StringComparison.Ordinal)).Text;
        const string identityMarker = " id=";
        int identityStart = confirmation.IndexOf(identityMarker, StringComparison.Ordinal) + identityMarker.Length;
        int identityEnd = confirmation.IndexOf(' ', identityStart);
        int alienId = int.Parse(confirmation.AsSpan(identityStart, identityEnd - identityStart), CultureInfo.InvariantCulture);
        SimpleCharFullUpdateMessage victim = ReadWorldKillXpMessage(client, (SimpleCharFullUpdateMessage message) =>
            message.Identity.Instance == alienId && message.Name == name);
        Require(victim.Level == level, "world-kill-xp-ordering-actual-ordinary-alien-level");
        return victim;
    }

    static T ReadWorldKillXpMessage<T>(ConnectedWireClient client, Func<T, bool> match) where T : MessageBody
        => client.Received.OfType<T>().FirstOrDefault(match) ?? client.Wait(match, TimeSpan.FromSeconds(30), trace: false);
}
#endif
