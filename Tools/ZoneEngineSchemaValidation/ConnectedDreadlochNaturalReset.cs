#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    sealed record NaturalDreadlochCycle(DreadlochSite Site, PlayfieldSpawnEntry Placement, string Account, int Owner,
        long KillAttemptTimestamp, DateTime DueAtUtc, int MeritBoards);

    public static void ValidateNaturalDreadlochReset(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string? configuredGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        Require(!string.IsNullOrWhiteSpace(configuredGameData), "natural-reset-requires-explicit-isolated-gamedata");
        string gameData = Path.GetFullPath(configuredGameData!.Trim());
        Require(File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)), "natural-reset-gamedata-items-missing");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), "build-verify", "connected-dreadloch-natural-" + fixture.FixtureId);

        PrepareDreadlochFixture(fixture, connection, password, logLocality: true);
        var data = new GameDataStore(new SilentLogger());
        var participants = new[] { (Account, Owner), (ChestPeerAccount, ChestPeerOwner) };
        var camps = DreadlochSites.Select((site, index) => (Site: site, Participant: participants[index],
            Placement: data.GetPlayfieldSpawns(site.Playfield).Spawns.Single(spawn => spawn.HashText == site.TowerHash))).ToArray();
        foreach (var camp in camps)
        {
            Require(camp.Placement.RespawnTime == 7200, "natural-reset-requires-authored-7200-seconds");
            SeedDreadlochLocation(connection, camp.Site.Playfield, camp.Placement.Position, camp.Participant.Item2);
        }
        SeedDreadlochFighters(connection);

        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData, artifactDirectory: artifacts);
        // The fixture LoginEngine's first simultaneous handshakes can race MEF composition.
        NaturalDreadlochCycle[] cycles = camps.Select(camp =>
            StartNaturalDreadlochCycle(fixture, password, zone, camp.Site, camp.Placement,
                camp.Participant.Item1, camp.Participant.Item2)).ToArray();

        // The ordinary playfield unload requires ten minutes with no entered players.
        WaitForNaturalDreadlochTime(zone, cycles.Max(cycle => cycle.DueAtUtc) - TimeSpan.FromMinutes(111));
        foreach (NaturalDreadlochCycle cycle in cycles)
        {
            string idle = zone.WaitForObservedLine(line => line.Contains(
                $"Empty playfield unloaded playfield={cycle.Site.Playfield} ", StringComparison.Ordinal),
                TimeSpan.FromMinutes(6), "dreadloch-full-idle-unload-not-observed-" + cycle.Site.Playfield);
            Console.WriteLine($"DREADLOCH_IDLE_UNLOAD ZONE_PID={zone.Id} {idle.Trim()}");
        }

        WaitForNaturalDreadlochTime(zone, cycles.Min(cycle => cycle.DueAtUtc) - TimeSpan.FromSeconds(95), reportProgress: true);
        var reentryGate = new object();
        Task.WhenAll(cycles.Select(cycle => Task.Run(() => ObserveNaturalDreadlochReset(fixture, password, zone, cycle, reentryGate))))
            .GetAwaiter().GetResult();
        zone.Stop();
        login.Stop();
        world.Stop();
        foreach (NaturalDreadlochCycle cycle in cycles)
            Require(cycle.MeritBoards == 1, "dreadloch-corpse-exact-merit-board-267106-ql1-" + cycle.Site.Playfield);
        Console.WriteLine($"CONNECTED_DREADLOCH_NATURAL_RESET=PASS CAMPS={cycles.Length} ZONE_PID={zone.Id} " +
            "RETAIL_CLIENT=NOT_EXERCISED PRODUCTION_CONTACT=NO");
    }

    static NaturalDreadlochCycle StartNaturalDreadlochCycle(DisposableSchemaDatabase fixture, string password,
        ConnectedEngineProcess zone, DreadlochSite site, PlayfieldSpawnEntry placement, string account, int owner)
    {
        using var client = EnterChest(fixture, password, out _, account, owner);
        client.ObserveCorpsePrefixes = true;
        VerifyDreadlochPlayfield(client, site.Playfield);
        SimpleCharFullUpdateMessage tower = FindDreadlochNpc(client, site.TowerName);
        VerifyNaturalDreadlochTower(site, placement, tower);
        AttackDreadlochNpc(client, owner, tower.Identity);
        SimpleCharFullUpdateMessage agent = FindDreadlochNpc(client, site.AgentName);
        Require(agent.Identity != tower.Identity && agent.Level == 300 && agent.MonsterData == site.AgentMonsterData,
            "natural-reset-agent-identity-" + site.Playfield);
        MoveDreadlochFighter(client, owner, agent.Coordinates);
        long startTimestamp = Stopwatch.GetTimestamp();
        DateTime attackAtUtc = DateTime.UtcNow;
        AttackDreadlochNpc(client, owner, agent.Identity);
        ConnectedCorpseObservation corpse = client.Wait<ConnectedCorpseObservation>(message =>
            message.PlayfieldId == site.Playfield && message.DeadNpc == agent.Identity
            && message.Name == "Remains of " + site.AgentName);
        DateTime corpseAtUtc = DateTime.UtcNow;
        MoveDreadlochFighter(client, owner, corpse.Position);
        SendChestUse(client, corpse.Identity, owner);
        InventoryUpdateMessage loot = client.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse.Identity);
        int meritBoards = loot.Entries.Count(entry => entry.LowId == 267106 && entry.HighId == 267106 && entry.Quality == 1);
        Console.WriteLine($"DREADLOCH_MERIT_BOARD PLAYFIELD={site.Playfield} AGENT={agent.Identity.Instance} " +
            $"CORPSE={corpse.Identity.Instance} ITEM_ID=267106 QUALITY=1 COUNT={meritBoards}");

        string death = zone.WaitForObservedLine(line => line.Contains(
                $"Playfield {site.Playfield} hash-spawn death hash={site.TowerHash} ", StringComparison.Ordinal)
            && line.Contains($" id={agent.Identity.Instance} name={site.AgentName} nextSpawn=", StringComparison.Ordinal)
            && line.Contains($" respawnSec={placement.RespawnTime}", StringComparison.Ordinal),
            TimeSpan.FromSeconds(15), "dreadloch-natural-reset-death-deadline-missing-" + site.Playfield);
        const string deadlineMarker = " nextSpawn=";
        int deadlineStart = death.IndexOf(deadlineMarker, StringComparison.Ordinal) + deadlineMarker.Length;
        int deadlineEnd = death.IndexOf(' ', deadlineStart);
        DateTime dueAtUtc = DateTime.ParseExact(death[deadlineStart..deadlineEnd], "O", CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
        DateTime resetAtUtc = dueAtUtc - TimeSpan.FromSeconds(placement.RespawnTime);
        Require(resetAtUtc >= attackAtUtc && resetAtUtc <= corpseAtUtc,
            "dreadloch-reset-deadline-outside-agent-death-window-" + site.Playfield);
        Console.WriteLine($"DREADLOCH_NATURAL_RESET_STARTED PLAYFIELD={site.Playfield} ZONE_PID={zone.Id} " +
            $"AGENT_ATTACK_UTC={attackAtUtc:O} AGENT_CORPSE_UTC={corpseAtUtc:O} RESET_START_UTC={resetAtUtc:O} DUE_UTC={dueAtUtc:O}");
        return new NaturalDreadlochCycle(site, placement, account, owner, startTimestamp, dueAtUtc, meritBoards);
    }

    static void ObserveNaturalDreadlochReset(DisposableSchemaDatabase fixture, string password, ConnectedEngineProcess zone,
        NaturalDreadlochCycle cycle, object reentryGate)
    {
        DreadlochSite site = cycle.Site;
        PlayfieldSpawnEntry placement = cycle.Placement;
        WaitForNaturalDreadlochTime(zone, cycle.DueAtUtc - TimeSpan.FromSeconds(90));
        using var client = Reenter();
        VerifyDreadlochPlayfield(client, site.Playfield);
        bool IsNearbyNpc(SimpleCharFullUpdateMessage message) => message.MonsterData != 0
            && message.Name != site.TowerName && message.Name != site.AgentName
            && AtDreadlochPoint(message.Coordinates, placement.Position[0], placement.Position[2], 120f);
        if (!client.Received.OfType<SimpleCharFullUpdateMessage>().Any(IsNearbyNpc))
            client.Wait<SimpleCharFullUpdateMessage>(IsNearbyNpc, TimeSpan.FromSeconds(25), trace: false);
        Require(DateTime.UtcNow < cycle.DueAtUtc && !client.Received.OfType<SimpleCharFullUpdateMessage>()
                .Any(message => message.Name == site.TowerName || message.Name == site.AgentName),
            "dreadloch-encounter-present-before-natural-deadline-" + site.Playfield);
        Console.WriteLine($"DREADLOCH_PRE_DEADLINE_ABSENCE PLAYFIELD={site.Playfield} ZONE_PID={zone.Id} OBSERVED_UTC={DateTime.UtcNow:O}");

        SimpleCharFullUpdateMessage tower = client.Wait<SimpleCharFullUpdateMessage>(
            message => message.Name == site.TowerName, TimeSpan.FromMinutes(3), trace: false);
        DateTime observedAtUtc = DateTime.UtcNow;
        TimeSpan elapsed = Stopwatch.GetElapsedTime(cycle.KillAttemptTimestamp);
        Require(!zone.HasExited && observedAtUtc >= cycle.DueAtUtc && elapsed.TotalSeconds >= placement.RespawnTime,
            "dreadloch-natural-reset-premature-or-zone-replaced-" + site.Playfield);
        VerifyNaturalDreadlochTower(site, placement, tower);
        Require(!client.Received.OfType<SimpleCharFullUpdateMessage>().Any(message => message.Name == site.AgentName),
            "dreadloch-agent-reappeared-during-natural-reset-" + site.Playfield);
        Console.WriteLine(FormattableString.Invariant($"DREADLOCH_NATURAL_RESET=PASS PLAYFIELD={site.Playfield} ZONE_PID={zone.Id} ELAPSED_SECONDS={elapsed.TotalSeconds:F3} DUE_UTC={cycle.DueAtUtc:O} OBSERVED_UTC={observedAtUtc:O} TOWER={tower.Identity.Instance}"));

        ConnectedWireClient Reenter()
        {
            lock (reentryGate)
                return EnterChest(fixture, password, out _, cycle.Account, cycle.Owner);
        }
    }

    static void VerifyNaturalDreadlochTower(DreadlochSite site, PlayfieldSpawnEntry placement, SimpleCharFullUpdateMessage tower)
    {
        Require(tower.Level == placement.MinLevel && tower.MonsterData == 260034
            && AtDreadlochPoint(tower.Coordinates, placement.Position[0], placement.Position[2], placement.Radius + 0.25f),
            "dreadloch-natural-tower-identity-position-" + site.Playfield);
    }

    static void WaitForNaturalDreadlochTime(ConnectedEngineProcess zone, DateTime targetUtc, bool reportProgress = false)
    {
        DateTime nextReportUtc = DateTime.UtcNow.AddMinutes(5);
        while (DateTime.UtcNow < targetUtc)
        {
            Require(!zone.HasExited, "dreadloch-owned-zone-exited-during-natural-reset");
            if (reportProgress && DateTime.UtcNow >= nextReportUtc)
            {
                Console.WriteLine($"DREADLOCH_NATURAL_RESET_WAITING ZONE_PID={zone.Id} NEXT_REENTRY_UTC={targetUtc:O}");
                nextReportUtc = DateTime.UtcNow.AddMinutes(5);
            }
            TimeSpan remaining = targetUtc - DateTime.UtcNow;
            if (remaining > TimeSpan.Zero)
                Thread.Sleep(remaining < TimeSpan.FromSeconds(5) ? remaining : TimeSpan.FromSeconds(5));
        }
    }
}
#endif
