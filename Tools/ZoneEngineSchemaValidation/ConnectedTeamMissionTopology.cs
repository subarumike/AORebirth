#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Core.Encryption;
using AORebirth.Core.GameData;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests.Dungeons;
using ZoneEngine_New.Core.WorldSimulation;
using WorldQuaternion = AORebirth.Core.Vector.Quaternion;
using WorldVector = AORebirth.Core.Vector.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    const int TeamLead = 9961;
    const int TeamPeer = 9962;
    const int TeamThird = 9963;
    const int TeamFourth = 9964;
    const int TeamOutsider = 9965;
    const int TeamOriginPlayfield = ChestOriginPlayfield;
    const int TeamRemotePlayfield = 4582;
    static readonly (float X, float Y, float Z) TeamRemoteLanding = (3283f, 68f, 951f);
    // Keep the existing guard longer than one 60-second Zone quest-dungeon sweep
    // so the fixture can reliably observe an unload during protection.
    const int TeamWorldHandoffSeconds = 90;
    const string TeamZoneA = "team-fixture-a";
    const string TeamZoneB = "team-fixture-b";

    static string TeamFixtureAccount(int owner) => "teamfixture" + owner;

    public static void VerifyTeamEnginePaths(string zone, string login, string world, string chat)
    {
        VerifyOwnedEnginePaths(zone, login, world);
        string build = Path.Combine(RepositoryRoot(), "AORebirth", "Built", "Debug");
        string actual = Path.GetFullPath(chat);
        Require(Path.IsPathFullyQualified(chat) && new FileInfo(actual).LinkTarget == null
            && new[] { "ChatEngine.exe", "ChatEngine.dll" }.Any(engine => string.Equals(
                Path.Combine(build, engine), actual, StringComparison.OrdinalIgnoreCase)),
            "team-chat-binary-must-belong-to-owning-checkout");
    }

    public static void ValidateTeamMissions(string zoneBinary, string loginBinary, string worldBinary, string chatBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string scope = Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_TEAM_MISSION_SCOPE") ?? "full";
        Require(scope is "full" or "recovery" or "world-loss" or "assigned" or "dungeon-identities", "team-mission-unsupported-validation-scope");
        Console.WriteLine("CONNECTED_TEAM_SCENARIO_SCOPE=" + scope);
        string? configuredGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        string gameDataRoot = string.IsNullOrWhiteSpace(configuredGameData)
            ? GameDataPaths.Resolve(Path.GetDirectoryName(zoneBinary)!)
            : Path.GetFullPath(configuredGameData.Trim());
        Require(Directory.Exists(gameDataRoot), "team-gamedata-root-missing");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifactDirectory = Path.Combine(RepositoryRoot(), "build-verify", "connected-team-" + fixture.FixtureId);
        Directory.CreateDirectory(artifactDirectory);
        string? previousConnection = Environment.GetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION");
        string? previousGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", fixture.ConnectionString);
            Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, gameDataRoot);
            fixture.ConfigureOwnedWorld(multiplayer: true);
            var gameData = new GameDataStore(new SilentLogger());
            if (scope == "dungeon-identities")
            {
                ValidateDungeonIdentities(zoneBinary, loginBinary, worldBinary, chatBinary,
                    fixture, connection, password, gameData, gameDataRoot, artifactDirectory);
                return;
            }
            bool assigned = scope == "assigned";
            Identity terminal = SeedTeamPlayers(connection, password, gameData, assigned);
            Console.WriteLine($"CONNECTED_TEAM_FIXTURE={fixture.FixtureId} ARTIFACT_DIRECTORY={artifactDirectory}");
            Console.WriteLine($"CONNECTED_TEAM_TEST_TIMEOUTS ENGINE_READY_SECONDS=60 ENGINE_STOP_SECONDS=30 WORLD_STATUS_SECONDS=15 WIRE_WAIT_SECONDS=30 ROUTE_RELEASE_SECONDS={TeamWorldHandoffSeconds + 15}");
            Console.WriteLine($"CONNECTED_TEAM_MYSQL LOOPBACK_PORT={new MySqlConnectionStringBuilder(fixture.ConnectionString).Port} LABEL=zone-schema-disposable");

            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameDataRoot, world: true,
                artifactDirectory: artifactDirectory, worldHandoffSeconds: TeamWorldHandoffSeconds);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameDataRoot, artifactDirectory: artifactDirectory);
            using var chat = new ConnectedEngineProcess(chatBinary, false, fixture, gameDataRoot, chat: true, artifactDirectory: artifactDirectory);
            using var zoneA = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, zonePort: fixture.ZonePort,
                instanceName: TeamZoneA, artifactDirectory: artifactDirectory);

            // Login/World choose the initial shared fixture playfield while only A serves zones.
            Authorize(fixture, password, TeamFixtureAccount(TeamThird), TeamThird);
            Require(TeamPlayfieldPort(fixture, assigned ? AssignedOrigin : TeamOriginPlayfield) == zoneA.Port, "team-initial-playfield-owner");

            using var zoneB = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, zonePort: fixture.SecondZonePort,
                instanceName: TeamZoneB, artifactDirectory: artifactDirectory);
            ConnectedEngineProcess[] engines = [world, login, chat, zoneA, zoneB];
            Require(engines.Select(engine => engine.Id).Distinct().Count() == engines.Length
                && engines.Select(engine => engine.Port).Distinct().Count() == engines.Length,
                "team-engine-processes-and-listeners-must-be-distinct");
            var registrations = WaitForTeamWorldStatus(fixture, state =>
            {
                var instances = state.GetProperty("instances").EnumerateArray().Where(instance =>
                    instance.GetProperty("connected").GetBoolean()).ToArray();
                return instances.Any(instance => instance.GetProperty("role").GetString() == "RoleChat")
                    && instances.Count(instance => instance.GetProperty("role").GetString() == "RoleZone") == 2
                    && instances.Any(instance => TeamWorldInstance(instance, zoneA))
                    && instances.Any(instance => TeamWorldInstance(instance, zoneB))
                    ? instances.Select(instance => instance.Clone()).ToArray() : null;
            }, "team-world-topology-registration");
            File.WriteAllText(Path.Combine(artifactDirectory, "topology.json"), JsonSerializer.Serialize(new
            {
                fixture = fixture.FixtureId,
                source = Git("rev-parse", "HEAD"),
                scope,
                engineProcesses = engines.Select(engine => new { engine.Name, engine.Id, engine.Port, engine.BinarySha256 }),
                worldRegistrations = registrations,
                worldStatusPort = fixture.WorldStatusPort,
                worldHandoffSeconds = TeamWorldHandoffSeconds,
                mysqlPort = new MySqlConnectionStringBuilder(fixture.ConnectionString).Port,
                originPlayfield = assigned ? AssignedOrigin : TeamOriginPlayfield,
                remotePlayfield = TeamRemotePlayfield,
                terminal = new { type = (int)terminal.Type, terminal.Instance }
            }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("CONNECTED_TEAM_TOPOLOGY=READY WORLD=1 LOGIN=1 CHAT=1 ZONES=2 MYSQL=1");

            ConnectedEngineProcess RestartZone(int port, Action? afterStop)
            {
                int position = Array.FindIndex(engines, engine => engine.Port == port
                    && (engine.Name is TeamZoneA or TeamZoneB));
                Require(position >= 0, "team-restart-refuses-unowned-zone");
                ConnectedEngineProcess previous = engines[position];
                var timer = Stopwatch.StartNew();
                Console.WriteLine($"CONNECTED_TEAM_INJECTED_ZONE_LOSS NAME={previous.Name} PID={previous.Id}");
                previous.Dispose();
                afterStop?.Invoke();
                WaitForTeamWorldStatus(fixture, state => state.GetProperty("instances").EnumerateArray().Any(instance =>
                    TeamWorldInstance(instance, previous) && instance.GetProperty("connected").GetBoolean())
                    ? null : "disconnected", "team-restart-world-did-not-observe-zone-loss");

                var replacement = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, zonePort: port,
                    instanceName: previous.Name, artifactDirectory: artifactDirectory);
                engines[position] = replacement;
                Require(replacement.Id != previous.Id, "team-restart-did-not-launch-a-new-pid");
                WaitForTeamWorldStatus(fixture, state => state.GetProperty("instances").EnumerateArray().Any(instance =>
                    TeamWorldInstance(instance, replacement) && instance.GetProperty("connected").GetBoolean())
                    ? "connected" : null, "team-restart-world-did-not-observe-replacement");
                File.AppendAllText(Path.Combine(artifactDirectory, "zone-restarts.jsonl"), JsonSerializer.Serialize(new
                {
                    replacement.Name, replacement.Port, previousPid = previous.Id, replacementPid = replacement.Id,
                    replacement.BinarySha256, restartToRegisteredMilliseconds = timer.Elapsed.TotalMilliseconds
                }) + Environment.NewLine);
                return replacement;
            }

            bool scenariosCompleted = false;
            try
            {
                RunTeamMissionScenarios(fixture, connection, world, zoneA, zoneB, password, terminal, artifactDirectory,
                    RestartZone, gameData, scope);
                scenariosCompleted = true;
            }
            finally
            {
                bool stopped = true;
                foreach (var engine in engines.Reverse())
                {
                    try { engine.Stop(); }
                    catch (FixtureFailure failure)
                    {
                        stopped = false;
                        Console.WriteLine($"CONNECTED_TEAM_STOP_FAILURE NAME={engine.Name} FAILURE={failure.Message}");
                    }
                    finally
                    {
                        if (engine != world && engine != login && engine != chat && engine != zoneA && engine != zoneB)
                            engine.Dispose();
                    }
                }
                if (!stopped && scenariosCompleted)
                    throw new FixtureFailure("team-clean-shutdown-failed");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", previousConnection);
            Environment.SetEnvironmentVariable(GameDataPaths.EnvironmentVariableName, previousGameData);
        }
    }

    static bool TeamWorldInstance(JsonElement instance, ConnectedEngineProcess engine) =>
        instance.GetProperty("name").GetString() == engine.Name
        && instance.GetProperty("endpoint").GetString() == $"127.0.0.1:{engine.Port}";

    static T WaitForTeamWorldStatus<T>(DisposableSchemaDatabase fixture, Func<JsonElement, T?> select, string failure,
        TimeSpan? timeout = null)
        where T : class
    {
        Require(fixture.WorldStatusPort > 0, "team-world-status-port-not-configured");
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        using var deadline = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(15));
        var endpoint = new Uri($"http://127.0.0.1:{fixture.WorldStatusPort}/status");
        try
        {
            while (!deadline.IsCancellationRequested)
            {
                try
                {
                    using var snapshot = JsonDocument.Parse(http.GetStringAsync(endpoint, deadline.Token).GetAwaiter().GetResult());
                    if (select(snapshot.RootElement.GetProperty("world")) is T result)
                        return result;
                }
                catch (HttpRequestException) { }
                Thread.Sleep(50);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        throw new FixtureFailure(failure);
    }

    static int TeamPlayfieldPort(DisposableSchemaDatabase fixture, int playfield)
    {
        string host = WaitForTeamWorldStatus(fixture, state => state.GetProperty("playfields").EnumerateArray()
            .Where(assignment => assignment.GetProperty("playfield").GetInt32() == playfield)
            .Select(assignment => assignment.GetProperty("instance").GetString()).SingleOrDefault(),
            "team-world-playfield-assignment-timeout-" + playfield);
        return host switch
        {
            TeamZoneA => fixture.ZonePort,
            TeamZoneB => fixture.SecondZonePort,
            _ => throw new FixtureFailure("team-world-assigned-unowned-zone-" + playfield)
        };
    }

    static (ZoneLoginMessage Ticket, int Port) AuthorizeTeam(DisposableSchemaDatabase fixture, string password, int owner,
        bool awaitLoginOnlineClear = true)
    {
        var ticket = Authorize(fixture, password, TeamFixtureAccount(owner), owner,
            port => port == fixture.ZonePort || port == fixture.SecondZonePort, out int issuedPort, awaitLoginOnlineClear);
        return (ticket, issuedPort);
    }

    static ConnectedWireClient EnterTeamTicket(ZoneLoginMessage ticket, int port) => EnterChestTicket(ticket, port);

    static int TeamInitialPlayfield(int owner)
        => owner is TeamPeer or TeamOutsider ? TeamRemotePlayfield : TeamOriginPlayfield;

    static (WorldVector Landing, float HorizontalDistance, float TriggerRadius) TeamEntranceApproach(
        GameDataStore gameData, QuestDungeonParameters parameters)
    {
        var dynel = gameData.GetPlayfieldGeometry(parameters.EntrancePlayfield).Dynels?.Dynels.SingleOrDefault(
            item => item.IdentityType == parameters.EntranceType && item.IdentityInstance == parameters.EntranceInstance)
            ?? throw new FixtureFailure("team-accepted-entrance-production-dynel-missing");
        var position = new WorldVector(dynel.Position.X, dynel.Position.Y, dynel.Position.Z);
        var heading = new WorldQuaternion(dynel.Heading.X, dynel.Heading.Y, dynel.Heading.Z, dynel.Heading.W);
        int mesh = 0;
        int scale = 0;
        if (dynel.Blob is { Length: > 12 })
        {
            try
            {
                var placed = new AODB.Common.RDBObjects.ItemBase().ReadDynelBlob(dynel.Blob);
                foreach (var stat in placed.AppliedStats)
                {
                    if (stat.Key == (int)CharacterStat.Mesh)
                        mesh = stat.Value;
                    else if (stat.Key == (int)CharacterStat.Scale)
                        scale = stat.Value;
                }
            }
            catch (Exception)
            {
                // The production entrance trigger also keeps the template defaults for unreadable overrides.
                mesh = 0;
                scale = 0;
            }
        }

        float triggerRadius = TriggerVolumeCatalog.MissionEntranceRadius;
        if (gameData.PlayerCollisionSphere is { } player
            && gameData.TryGetDynelCollisionSphere(dynel.TemplateId, mesh, scale, out float radius, out _))
            triggerRadius = radius + player.Radius;

        // Use the same real heading and standard clearance as the production dungeon exit.
        float clearance = Math.Max(PortalDoorLandingResolver.ExitDoorClearance, triggerRadius + 0.5f);
        WorldVector landing = PortalDoorLandingResolver.LandingInFront(position, heading, clearance);
        float horizontal = MathF.Sqrt(MathF.Pow(landing.xf - position.xf, 2) + MathF.Pow(landing.zf - position.zf, 2));
        Require(horizontal > triggerRadius && horizontal <= 10f,
            FormattableString.Invariant($"team-entrance-staging-distance-invalid-{horizontal:R}-trigger-{triggerRadius:R}"));
        return (landing, horizontal, triggerRadius);
    }

    const int AssignedOrigin = 4364;

    static Identity SeedTeamPlayers(MySqlConnection connection, string password, GameDataStore gameData, bool assigned, bool dungeonIdentities = false)
    {
        var terminal = gameData.GetPlayfieldGeometry(TeamOriginPlayfield).Dynels?.Dynels
            .FirstOrDefault(dynel => dynel.IdentityType == MissionTerminal.LiveIdentityType)
            ?? throw new FixtureFailure("team-live-origin-terminal-missing");
        EnsureChestFixtureTable(connection, "login", wholeFile: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);
        var stats = LifecycleSpawnFixture.Stats();
        stats[CharacterStat.Level] = 60;
        stats[CharacterStat.Side] = (int)Side.Omni;
        stats[CharacterStat.Cash] = 1000000;
        // Zone rebases the player vital from the actual BodyDevelopment stat after hydration.
        // Keep fixture participants alive while staging at real outdoor entrances with hostile spawns.
        stats[CharacterStat.BodyDevelopment] = 5000;
        stats[CharacterStat.Health] = stats[CharacterStat.MaxHealth] = MaxHealthCalculator.Compute(
            stats[CharacterStat.Breed], stats[CharacterStat.Profession], stats[CharacterStat.TitleLevel],
            stats[CharacterStat.Level], stats[CharacterStat.BodyDevelopment]);
        stats[CharacterStat.ExternalPlayfieldInstance] = stats[CharacterStat.ExternalDoorInstance] = 0;

        int[] owners = dungeonIdentities
            ? [.. IdentityCrews.SelectMany(pair => new[] { pair.Lead, pair.Peer }), TeamThird, TeamFourth, TeamOutsider]
            : [TeamLead, TeamPeer, TeamThird, TeamFourth, TeamOutsider];
        foreach (int owner in owners)
        {
            int gm = assigned || dungeonIdentities || owner == TeamOutsider ? 0 : 1;
            using var login = new MySqlCommand(
                "INSERT INTO login (Id,CreationDate,Email,FirstName,LastName,Username,Password,AllowedCharacters,Flags,AccountFlags,Expansions,GM) VALUES (@owner,'2026-10-24','fixture@invalid','','',@account,@hash,6,0,0,2047,@gm)", connection);
            login.Parameters.AddWithValue("@owner", owner);
            login.Parameters.AddWithValue("@account", TeamFixtureAccount(owner));
            login.Parameters.AddWithValue("@hash", PasswordHash.CreateHash(password));
            login.Parameters.AddWithValue("@gm", gm);
            login.ExecuteNonQuery();

            using var character = new MySqlCommand(
                "INSERT INTO characters (Id,Username,Name,FirstName,LastName,Playfield,X,Y,Z,HeadingW,HeadingX,HeadingY,HeadingZ,Online) VALUES (@owner,@account,@name,'','',@pf,@x,@y,@z,1,0,0,0,0)", connection);
            character.Parameters.AddWithValue("@owner", owner);
            character.Parameters.AddWithValue("@account", TeamFixtureAccount(owner));
            character.Parameters.AddWithValue("@name", "TeamF" + owner);
            int playfield = dungeonIdentities
                ? IdentityCrews.Any(pair => pair.Peer == owner) ? TeamRemotePlayfield : TeamOriginPlayfield
                : TeamInitialPlayfield(owner);
            (float X, float Y, float Z) landing = playfield == TeamRemotePlayfield
                ? TeamRemoteLanding : (terminal.Position.X, terminal.Position.Y, terminal.Position.Z);
            if (assigned || dungeonIdentities && IdentityCrews.Any(pair => pair.Lead == owner))
            {
                var point = gameData.GetPlayfieldSpawns(AssignedOrigin).Spawns!.Single(p => p.HashText == "UIRC");
                playfield = AssignedOrigin;
                landing = ((float)point.Position[0], (float)point.Position[1], (float)point.Position[2]);
            }
            character.Parameters.AddWithValue("@pf", playfield);
            character.Parameters.AddWithValue("@x", landing.X);
            character.Parameters.AddWithValue("@y", landing.Y);
            character.Parameters.AddWithValue("@z", landing.Z);
            character.ExecuteNonQuery();

            stats[CharacterStat.GmLevel] = gm;
            foreach (var stat in stats)
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat.Key},{stat.Value})");
        }

        if (assigned)
            return default;
        if (dungeonIdentities)
            return new Identity { Type = (IdentityType)terminal.IdentityType, Instance = terminal.IdentityInstance };
        // Put a non-GM roster candidate at capacity for the existing transaction's refusal path.
        const int inventoryOffset = 0x40;
        const int inventorySize = 30;
        var inventory = new MySqlInventoryRepository(new SilentLogger());
        int start = inventory.LeaseInstanceIdBlock(inventorySize);
        for (int slot = 0; slot < inventorySize; slot++)
            inventory.Insert(new ItemInstanceRecord
            {
                InstanceId = start + slot, ContainerType = (int)IdentityType.Inventory, ContainerInstance = TeamOutsider,
                ContainerPlacement = inventoryOffset + slot, ItemType = (int)IdentityType.MissionKey,
                LowId = 43384, HighId = 43384, Quality = 1, StackCount = 1, Source = AORebirth.Enums.ItemSource.Loot
            });

        return new Identity { Type = (IdentityType)terminal.IdentityType, Instance = terminal.IdentityInstance };
    }
}
#endif
