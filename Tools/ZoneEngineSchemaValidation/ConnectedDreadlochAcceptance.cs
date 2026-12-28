#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Xml.Linq;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Quests;
using AORebirth.Database.Domain.World;
using AORebirth.Interfaces.Persistence.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed record DreadlochSite(int Playfield, string TowerHash, string TowerName, string AgentName, uint AgentMonsterData, string Quest);
    static readonly DreadlochSite[] DreadlochSites =
    [
        new(665, "MYAL", "Mysterious Alien Tower", "Special Agent Deko", 267131, "AN55"),
        new(620, "UNAO", "Unexplained Alien Tower", "Special Agent Moxy", 267221, "AWBH")
    ];

    public static void ValidateDreadlochEncounters(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string? previousGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        string gameDataRoot = string.IsNullOrWhiteSpace(previousGameData)
            ? GameDataPaths.Resolve(Path.GetDirectoryName(zoneBinary)!)
            : Path.GetFullPath(previousGameData.Trim());
        Require(File.Exists(Path.Combine(gameDataRoot, GameDataPaths.ItemsFileName)), "dreadloch-gamedata-items-missing");

        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        try
        {
            Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, gameDataRoot);
            PrepareDreadlochFixture(fixture, connection, password);
            var data = new GameDataStore(new SilentLogger());
            var quests = new MySqlCharacterQuestDao(fixture.Open);
            var lifecycles = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameDataRoot, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameDataRoot);

            foreach (DreadlochSite site in DreadlochSites)
            {
                PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns
                    .Single(spawn => spawn.HashText == site.TowerHash);
                Require(placement.MinLevel == 250 && placement.MaxLevel == 250 && placement.RespawnTime == 7200,
                    "dreadloch-authored-tower-level-and-respawn");
                int previousZoneId = 0;
                for (int cycle = 1; cycle <= 2; cycle++)
                {
                    if (cycle > 1)
                        AccelerateFixtureCooldown(lifecycles, site.Playfield);
                    SeedDreadlochLocation(connection, site.Playfield, placement.Position);
                    SeedDreadlochFighters(connection);
                    long assignedAt = DateTime.UtcNow.Ticks;
                    quests.SaveCharacterQuest(new CharacterQuestRow
                    {
                        CharacterId = Owner,
                        QuestId = site.Quest,
                        Source = 0,
                        State = (int)QuestState.Active,
                        Progress = 0,
                        RequiredCount = 1,
                        AssignedAtUtcTicks = assignedAt,
                        UpdatedAtUtcTicks = assignedAt
                    });
                    using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot);
                    Require(zone.Id != previousZoneId, "dreadloch-zone-restart-must-use-distinct-process");
                    previousZoneId = zone.Id;
                    using (var primary = EnterChest(fixture, password, out _, observeCorpsePrefixes: true))
                    using (var companion = EnterChest(fixture, password, out _, ChestPeerAccount, ChestPeerOwner,
                        observeCorpsePrefixes: true))
                    {
                        world.WaitForPlayfieldAssignment(site.Playfield);
                        VerifyDreadlochCycle(site, placement, primary, companion);
                        Until(() => quests.LoadForCharacter(Owner).Any(row => row.QuestId == site.Quest
                                && row.AssignedAtUtcTicks == assignedAt && row.Progress == 1 && row.State == (int)QuestState.Completed),
                            "dreadloch-persisted-agent-quest-credit-" + site.Quest);
                        Console.WriteLine($"DREADLOCH_CYCLE_OBSERVED PLAYFIELD={site.Playfield} CYCLE={cycle} ZONE_PID={zone.Id} QUEST={site.Quest} PERSISTED_COMPLETION=YES");
                    }
                    // Socket disposal admits the owned process shutdown path even while nearby NPCs are attacking.
                    zone.Stop();
                    Until(() => FixtureSql.Scalar(connection,
                            $"SELECT COUNT(*) FROM characters WHERE Id IN ({Owner},{ChestPeerOwner}) AND Online=0") == 2,
                        "dreadloch-zone-stop-releases-fixture-characters");
                }
            }

            login.Stop();
            world.Stop();
            Console.WriteLine("CONNECTED_DREADLOCH_CYCLES=4 WIRE_CLIENTS_PER_CYCLE=2 ZONE_RESTART_PER_SITE=YES FIXTURE_COOLDOWN_ACCELERATED=YES RETAIL_CLIENT=NOT_EXERCISED PRODUCTION_CONTACT=NO");
        }
        finally
        {
            Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, previousGameData);
        }
    }

    static void AccelerateFixtureCooldown(IWorldSpawnLifecycleDao dao, int playfield)
    {
        var scope = new WorldSpawnScope(playfield, playfield);
        var row = dao.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult().Single();
        Require(row.Value.Phase == WorldSpawnPhase.Cooldown && row.Value.DeadlineUtc > DateTime.UtcNow,
            "dreadloch-fixture-requires-unexpired-cooldown");
        var expired = row.Value with
        {
            Version = row.Value.Version + 1,
            Operation = Guid.NewGuid(),
            DeadlineUtc = DateTime.UtcNow.AddSeconds(-1)
        };
        Require(dao.TryCommitAsync(scope, row.Key, row.Value.Version, expired, CancellationToken.None)
            .GetAwaiter().GetResult(), "dreadloch-fixture-expire-cooldown");
    }

    static void PrepareDreadlochFixture(DisposableSchemaDatabase fixture, MySqlConnection connection, string password,
        bool logLocality = false, bool multiplayer = false)
    {
        var config = XDocument.Load(fixture.ConfigPath);
        config.Root!.SetElementValue("LoginPort", fixture.LoginPort);
        if (logLocality)
            config.Root.SetElementValue("DebugInfoDetail", "Engine,Error,Locality");
        config.Save(fixture.ConfigPath);
        fixture.ConfigureOwnedWorld(multiplayer);

        EnsureChestFixtureTable(connection, "login", wholeFile: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);
        SeedBackpackPlayers(connection, password);
        FixtureSql.Execute(connection, $"UPDATE login SET GM=1 WHERE Id IN ({Owner},{ChestPeerOwner})");
    }

    static void SeedDreadlochLocation(MySqlConnection connection, int playfield, float[] position, int? owner = null)
    {
        using var update = new MySqlCommand("UPDATE characters SET Playfield=@field,X=@x,Y=@y,Z=@z WHERE Id IN (@first,@second)", connection);
        update.Parameters.AddWithValue("@first", owner ?? Owner);
        update.Parameters.AddWithValue("@second", owner ?? ChestPeerOwner);
        update.Parameters.AddWithValue("@field", playfield);
        update.Parameters.AddWithValue("@x", position[0] + 1.5f);
        update.Parameters.AddWithValue("@y", position[1]);
        update.Parameters.AddWithValue("@z", position[2]);
        update.ExecuteNonQuery();
    }

    static void VerifyDreadlochCycle(DreadlochSite site, PlayfieldSpawnEntry placement, ConnectedWireClient primary,
        ConnectedWireClient companion)
    {
        VerifyDreadlochPlayfield(primary, site.Playfield);
        VerifyDreadlochPlayfield(companion, site.Playfield);
        SimpleCharFullUpdateMessage tower = FindDreadlochNpc(primary, site.TowerName);
        SimpleCharFullUpdateMessage peerTower = FindDreadlochNpc(companion, site.TowerName);
        Require(tower.Identity == peerTower.Identity && tower.Level == 250 && tower.MonsterData == 260034
            && AtDreadlochPoint(tower.Coordinates, placement.Position[0], placement.Position[2], placement.Radius + 0.25f),
            "dreadloch-live-tower-identity-position");
        Console.WriteLine(FormattableString.Invariant(
            $"DREADLOCH_TOWER_OBSERVED PLAYFIELD={site.Playfield} TEMPLATE={site.TowerHash} INSTANCE={tower.Identity.Instance}"));

        VerifyDreadlochFighter(companion, Owner);
        VerifyDreadlochFighter(primary, ChestPeerOwner);
        Parallel.Invoke(() => AttackDreadlochNpc(primary, Owner, tower.Identity),
            () => AttackDreadlochNpc(companion, ChestPeerOwner, tower.Identity));
        SimpleCharFullUpdateMessage agent = FindDreadlochNpc(primary, site.AgentName);
        SimpleCharFullUpdateMessage peerAgent = FindDreadlochNpc(companion, site.AgentName);
        Require(agent.Identity == peerAgent.Identity && agent.Identity != tower.Identity
            && agent.Level == 300 && agent.MonsterData == site.AgentMonsterData
            && AtDreadlochPoint(agent.Coordinates, placement.Position[0] + 5, placement.Position[2], 0.25f),
            "dreadloch-live-agent-identity-position");

        MoveDreadlochFighter(primary, Owner, agent.Coordinates);
        AttackDreadlochNpc(primary, Owner, agent.Identity);
        ConnectedCorpseObservation corpse = primary.Wait<ConnectedCorpseObservation>(message =>
            message.PlayfieldId == site.Playfield && message.DeadNpc == agent.Identity
            && message.Name == "Remains of " + site.AgentName);
        MoveDreadlochFighter(primary, Owner, corpse.Position);
        SendChestUse(primary, corpse.Identity, Owner);
        InventoryUpdateMessage loot = primary.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse.Identity);
        Require(loot.Entries.Length > 0, "dreadloch-agent-loot-empty");
        Require(primary.Received.Concat(companion.Received).OfType<SimpleCharFullUpdateMessage>()
            .Where(message => message.Name == site.AgentName).Select(message => message.Identity).Distinct().Count() == 1,
            "dreadloch-duplicate-agent");
        Require(primary.Received.Concat(companion.Received).OfType<SimpleCharFullUpdateMessage>()
            .Where(message => message.Name == site.TowerName).Select(message => message.Identity).Distinct().Count() == 1,
            "dreadloch-tower-reset-premature");
        Console.WriteLine(FormattableString.Invariant(
            $"DREADLOCH_AGENT_OBSERVED PLAYFIELD={site.Playfield} NAME={site.AgentName} INSTANCE={agent.Identity.Instance} POSITION=({agent.Coordinates.X:R},{agent.Coordinates.Y:R},{agent.Coordinates.Z:R}) CORPSE={corpse.Identity.Instance} LOOT_ITEMS={loot.Entries.Length} DISTINCT_AGENTS=1"));
    }

    static SimpleCharFullUpdateMessage FindDreadlochNpc(ConnectedWireClient client, string name)
        => client.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(message => message.Name == name)
            ?? client.Wait<SimpleCharFullUpdateMessage>(message => message.Name == name);

    static void VerifyDreadlochPlayfield(ConnectedWireClient client, int playfield)
    {
        if (!client.Received.OfType<PlayfieldAnarchyFMessage>().Any(message => message.PlayfieldId2.Instance == playfield))
            client.Wait<PlayfieldAnarchyFMessage>(message => message.PlayfieldId2.Instance == playfield);
    }

    static bool AtDreadlochPoint(Vector3 coordinates, float x, float z, float radius)
    {
        float dx = coordinates.X - x;
        float dz = coordinates.Z - z;
        return dx * dx + dz * dz <= radius * radius;
    }

    static void SeedDreadlochFighters(MySqlConnection connection, params int[] owners)
    {
        // Readying the fixture before login keeps the first participant alive while the
        // second authenticates. Large Body Development survives the normal health rebase.
        (CharacterStat Stat, int Value)[] stats =
        [
            (CharacterStat.GmLevel, 1),
            (CharacterStat.BodyDevelopment, 5_000_000),
            (CharacterStat.Health, 10_000_000),
            (CharacterStat.MartialArts, 5000),
            (CharacterStat.PhysicalInit, 2000),
            (CharacterStat.MeleeDamageModifier, 2_000_000),
            (CharacterStat.DMSModifier, 100_000),
            (CharacterStat.DodgeRanged, 100_000),
            (CharacterStat.EvadeClsC, 100_000),
            (CharacterStat.DuckExp, 100_000),
            (CharacterStat.ProjectileAC, 500_000),
            (CharacterStat.MeleeAC, 500_000),
            (CharacterStat.EnergyAC, 500_000),
            (CharacterStat.ChemicalAC, 500_000),
            (CharacterStat.RadiationAC, 500_000),
            (CharacterStat.ColdAC, 500_000),
            (CharacterStat.PoisonAC, 500_000),
            (CharacterStat.FireAC, 500_000)
        ];
        if (owners.Length == 0)
            owners = [Owner, ChestPeerOwner];
        foreach (int owner in owners)
        {
            foreach ((CharacterStat stat, int value) in stats)
            {
                FixtureSql.Execute(connection,
                    $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
            }
        }
    }

    static void VerifyDreadlochFighter(ConnectedWireClient observer, int owner)
    {
        var identity = ChestCharacter(owner);
        SimpleCharFullUpdateMessage fighter = observer.Received.OfType<SimpleCharFullUpdateMessage>()
            .LastOrDefault(message => message.Identity == identity)
            ?? observer.Wait<SimpleCharFullUpdateMessage>(message => message.Identity == identity);
        Require(fighter.Health - fighter.HealthDamage >= 1_000_000, "dreadloch-fixture-survival-stats-not-loaded");
    }

    static void AttackDreadlochNpc(ConnectedWireClient client, int owner, Identity target)
        => client.Send(new AttackMessage { Identity = ChestCharacter(owner), Target = target, Action = 1 }, owner);

    static void MoveDreadlochFighter(ConnectedWireClient client, int owner, Vector3 position)
        => client.Send(new CharDCMoveMessage { Identity = ChestCharacter(owner), MoveType = (byte)MovementAction.Update,
            Heading = new Quaternion { W = 1 }, Coordinates = new Vector3(position.X - 1.5f, position.Y, position.Z) }, owner);
}
#endif
