#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Database.Domain.Quests;
using AORebirth.Database.Domain.World;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed record NaturalDreadlochCycle(DreadlochSite Site, PlayfieldSpawnEntry Placement, string Account, int Owner,
        long KillAttemptTimestamp, DateTime DueAtUtc, int MeritBoards,
        ConnectedCorpseObservation Corpse, InventoryUpdateMessage Loot);

    sealed record DreadlochIdleCamp(DreadlochSite Site, PlayfieldSpawnEntry Placement, string Key);

    public static void ValidateNaturalDreadlochReset(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection, bool idleOnly = false)
    {
        string? configuredGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        Require(!string.IsNullOrWhiteSpace(configuredGameData), "natural-reset-requires-explicit-isolated-gamedata");
        string gameData = Path.GetFullPath(configuredGameData!.Trim());
        Require(File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)), "natural-reset-gamedata-items-missing");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        PrepareDreadlochFixture(fixture, connection, password, logLocality: true);
        var data = new GameDataStore(new SilentLogger());
        if (idleOnly)
        {
            ValidateRepeatedDreadlochIdle(zoneBinary, loginBinary, worldBinary, fixture, connection, gameData, data, password);
            return;
        }
        string artifacts = Path.Combine(RepositoryRoot(), "build-verify", "connected-dreadloch-natural-" + fixture.FixtureId);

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
        Task.WhenAll(cycles.Select(cycle => Task.Run(() =>
            ObserveNaturalDreadlochReset(fixture, password, zone, cycle, reentryGate, idleOnly: false)))).GetAwaiter().GetResult();

        zone.Stop();
        login.Stop();
        world.Stop();
        foreach (NaturalDreadlochCycle cycle in cycles)
            Require(cycle.MeritBoards == 1, "dreadloch-corpse-exact-merit-board-267106-ql1-" + cycle.Site.Playfield);
        Console.WriteLine($"CONNECTED_DREADLOCH_NATURAL_RESET=PASS CAMPS={cycles.Length} ZONE_PID={zone.Id} " +
            "RETAIL_CLIENT=NOT_EXERCISED PRODUCTION_CONTACT=NO");
    }

    static void ValidateRepeatedDreadlochIdle(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection, string gameData, GameDataStore data, string password)
    {
        const int rounds = 3;
        const int meritBoard = 267106;
        const int firstCharacter = 9911;
        var camps = DreadlochSites.Select(site => new DreadlochIdleCamp(site,
            data.GetPlayfieldSpawns(site.Playfield).Spawns.Single(spawn => spawn.HashText == site.TowerHash),
            data.GetPlayfieldNpcs(site.Playfield).DeathSpawns.Single(binding =>
                binding.SpawnPoint.StartsWith(site.TowerHash + "@", StringComparison.Ordinal)).SpawnPoint)).ToArray();
        Require(camps.All(camp => camp.Placement.RespawnTime == 7200), "dreadloch-idle-authored-7200-second-reset");
        // A fresh pair per camp and round keeps the combat and NCU seeds independent of link-dead sessions.
        var roster = Enumerable.Range(firstCharacter, rounds * camps.Length * 2)
            .Select(owner => (Owner: owner, Account: "IdleDread" + owner)).ToArray();
        SeedBackpackPlayers(connection, password, roster);
        FixtureSql.Execute(connection, $"UPDATE login SET GM=1 WHERE Id IN ({string.Join(",", roster.Select(player => player.Owner))})");
        SeedDreadlochFighters(connection, roster.Select(player => player.Owner).ToArray());
        var persistence = new MySqlCharacterPersistenceDao(fixture.Open);
        var nanos = new MySqlActiveNanoRepository(persistence);
        var quests = new MySqlCharacterQuestDao(fixture.Open);
        var lifecycle = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
        string artifacts = Path.Combine(RepositoryRoot(), "build-verify", "connected-dreadloch-idle-" + fixture.FixtureId);
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true, artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData, artifactDirectory: artifacts,
            retainOutput: line => line.Contains("Empty playfield unloaded playfield=", StringComparison.Ordinal)
                || camps.Any(camp => line.Contains($"Playfield {camp.Site.Playfield} hash-spawn death hash={camp.Site.TowerHash} ", StringComparison.Ordinal)
                    || line.Contains($"Playfield {camp.Site.Playfield} hash-spawn spawn hash={camp.Site.TowerHash} ", StringComparison.Ordinal)));
        var observedUnloads = new HashSet<string>(StringComparer.Ordinal);
        var reentryGate = new object();
        var previousCycles = new Dictionary<int, long>();
        var restoredTowers = new Dictionary<int, SimpleCharFullUpdateMessage>();
        var restoredTowerWitnesses = new Dictionary<int, ConnectedWireClient>();
        try
        {
            for (int round = 1; round <= rounds; round++)
            {
                var battles = new List<(DreadlochIdleCamp Camp, NaturalDreadlochCycle Cycle, WorldSpawnLifecycleState Cooldown,
                    long DisconnectedAt, int BoardInstance)>();
                for (int index = 0; index < camps.Length; index++)
                {
                    DreadlochIdleCamp camp = camps[index];
                    int participantIndex = ((round - 1) * camps.Length + index) * 2;
                    var primary = roster[participantIndex];
                    var companion = roster[participantIndex + 1];
                    restoredTowers.TryGetValue(camp.Site.Playfield, out SimpleCharFullUpdateMessage? restoredTower);
                    var (cycle, cooldown, board, durableCorpseId) = CompleteBattle(camp, primary, companion, restoredTower);
                    Require(cooldown.Cycle == previousCycles.GetValueOrDefault(camp.Site.Playfield) + 1,
                        "dreadloch-idle-cycle-sequence-" + camp.Site.Playfield);
                    previousCycles[camp.Site.Playfield] = cooldown.Cycle;
                    battles.Add((camp, cycle, cooldown, Stopwatch.GetTimestamp(), board));
                    Evidence(camp, round, "COMBAT_NCU_QUEST_AND_ITEM_COMMITTED",
                        $"CYCLE={cooldown.Cycle} OPERATION={cooldown.Operation} WIRE_CORPSE={cycle.Corpse.Identity.Instance} "
                        + $"DURABLE_CORPSE={durableCorpseId} BOARD={board} AUTHORED_DUE_UTC={cycle.DueAtUtc:O}");
                }

                var enteredBeforeExpiry = new Dictionary<int, long>();
                foreach (var battle in battles)
                {
                    (DreadlochIdleCamp camp, NaturalDreadlochCycle cycle, WorldSpawnLifecycleState cooldown,
                        long disconnectedAt, int boardInstance) = battle;
                    WaitForUnload(camp, round, "FIRST_NATURAL_UNLOAD", disconnectedAt);
                    ObserveNaturalDreadlochReset(fixture, password, zone, cycle, reentryGate, idleOnly: true);
                    enteredBeforeExpiry.Add(camp.Site.Playfield, Stopwatch.GetTimestamp());
                    Require(Read(camp) == cooldown && DateTime.UtcNow < cycle.DueAtUtc
                        && persistence.LoadCarriedItems(cycle.Owner).Count(row => row.InstanceId == boardInstance) == 1
                        && HasQuestCredit(cycle.Owner, camp.Site.Quest),
                        "dreadloch-idle-pre-expiration-changed-deadline-or-reward-" + camp.Site.Playfield);
                    Evidence(camp, round, "PRE_EXPIRATION_REENTRY",
                        $"CYCLE={cooldown.Cycle} VERSION={cooldown.Version} OPERATION={cooldown.Operation} DUE_UTC={cooldown.DeadlineUtc:O} TOWER=0 AGENT=0");
                }

                foreach (var (camp, cycle, cooldown, _, _) in battles)
                {
                    WaitForUnload(camp, round, "SECOND_NATURAL_UNLOAD", enteredBeforeExpiry[camp.Site.Playfield]);
                    Require(Read(camp) == cooldown && DateTime.UtcNow < cycle.DueAtUtc,
                        "dreadloch-idle-cold-deadline-changed-before-fixture-advance-" + camp.Site.Playfield);
                    // Advance only the disposable database, while this playfield is unloaded.
                    AccelerateFixtureCooldown(lifecycle, camp.Site.Playfield);
                    WorldSpawnLifecycleState expired = Read(camp);
                    Require(expired.Phase == WorldSpawnPhase.Cooldown && expired.Cycle == cooldown.Cycle
                        && expired.Version == cooldown.Version + 1 && expired.DeadlineUtc < DateTime.UtcNow,
                        "dreadloch-idle-fixture-deadline-advance-" + camp.Site.Playfield);
                    ObserveExpiredTower(camp, cycle, cooldown, expired, round);
                }
            }
        }
        finally
        {
            foreach (ConnectedWireClient witness in restoredTowerWitnesses.Values)
                witness.Dispose();
        }
        zone.Stop();
        login.Stop();
        world.Stop();
        Console.WriteLine($"CONNECTED_DREADLOCH_IDLE_LIFECYCLE=PASS CAMPS={camps.Length} ROUNDS_PER_CAMP={rounds} "
            + $"ZONE_PID={zone.Id} ZONE_SHA256={zone.BinarySha256} NATURAL_IDLE_SECONDS=600 "
            + "COOLDOWN_ADVANCED_AFTER_UNCHANGED_READ=YES RETAIL_CLIENT=NOT_EXERCISED PRODUCTION_CONTACT=NO");

        void ObserveExpiredTower(DreadlochIdleCamp camp, NaturalDreadlochCycle cycle, WorldSpawnLifecycleState cooldown,
            WorldSpawnLifecycleState expired, int round)
        {
            var client = EnterChest(fixture, password, out _, cycle.Account, cycle.Owner, observeCorpsePrefixes: true);
            bool retained = false;
            try
            {
                VerifyDreadlochPlayfield(client, camp.Site.Playfield);
                var tower = FindDreadlochNpc(client, camp.Site.TowerName);
                VerifyNaturalDreadlochTower(camp.Site, camp.Placement, tower);
                WaitForDreadlochEntries(client);
                var nearby = client.Received.OfType<SimpleCharFullUpdateMessage>().ToArray();
                WorldSpawnLifecycleState ready = Read(camp);
                Require(nearby.Where(message => message.Name == camp.Site.TowerName)
                        .Select(message => message.Identity).Distinct().Count() == 1
                    && !nearby.Any(message => message.Name == camp.Site.AgentName)
                    && ready.Phase == WorldSpawnPhase.Ready && ready.DeadlineUtc == null
                    && ready.Version == expired.Version + 1 && ready.Cycle == cooldown.Cycle,
                    "dreadloch-idle-post-expiration-not-exactly-one-restored-tower-" + camp.Site.Playfield);
                Evidence(camp, round, "POST_EXPIRATION_REENTRY",
                    $"CYCLE={ready.Cycle} VERSION={ready.Version} PROJECTED_DUE_UTC={expired.DeadlineUtc:O} "
                    + $"TOWER={DescribeDreadlochTower(tower)} DISTINCT_TOWERS=1 AGENT=0");
                Evidence(camp, round, "CYCLE_PASS", $"CYCLE={ready.Cycle}");
                if (round < rounds)
                {
                    // Keep the restored cell occupied until both new fighters see this same live tower.
                    restoredTowerWitnesses.Add(camp.Site.Playfield, client);
                    restoredTowers[camp.Site.Playfield] = tower;
                    retained = true;
                }
            }
            finally
            {
                if (!retained)
                    client.Dispose();
            }
        }

        (NaturalDreadlochCycle Cycle, WorldSpawnLifecycleState Cooldown, int Board, int DurableCorpseId) CompleteBattle(
            DreadlochIdleCamp camp,
            (int Owner, string Account) primary, (int Owner, string Account) companion,
            SimpleCharFullUpdateMessage? restoredTower)
        {
            foreach (int character in new[] { primary.Owner, companion.Owner })
                SeedDreadlochLocation(connection, camp.Site.Playfield, camp.Placement.Position, character);
            PrepareDreadlochNcuFighters(connection, nanos, primary.Owner, companion.Owner);
            long now = DateTime.UtcNow.Ticks;
            quests.SaveCharacterQuest(new CharacterQuestRow
            {
                CharacterId = primary.Owner, QuestId = camp.Site.Quest, State = (int)QuestState.Active,
                RequiredCount = 1, AssignedAtUtcTicks = now, UpdatedAtUtcTicks = now
            });
            using var lead = EnterChest(fixture, password, out _, primary.Account, primary.Owner, observeCorpsePrefixes: true);
            using var peer = EnterChest(fixture, password, out _, companion.Account, companion.Owner, observeCorpsePrefixes: true);
            SimpleCharFullUpdateMessage tower;
            if (restoredTower == null)
            {
                tower = FindDreadlochNpc(lead, camp.Site.TowerName);
                VerifyNaturalDreadlochTower(camp.Site, camp.Placement, tower);
            }
            else
            {
                tower = FindRestoredTower(lead, camp.Site, restoredTower);
                Require(tower.Name == camp.Site.TowerName && tower.Level == restoredTower.Level
                    && tower.MonsterData == restoredTower.MonsterData,
                    $"dreadloch-idle-restored-tower-identity-fields-changed-{camp.Site.Playfield}"
                    + $"-creation-{DescribeDreadlochTower(restoredTower)}-observed-{DescribeDreadlochTower(tower)}");
                Console.WriteLine($"DREADLOCH_IDLE_TOWER_REACQUIRED PLAYFIELD={camp.Site.Playfield} ZONE_PID={zone.Id} "
                    + $"CREATION={DescribeDreadlochTower(restoredTower)} OBSERVED={DescribeDreadlochTower(tower)} "
                    + $"IN_AUTHORED_CIRCLE={AtDreadlochPoint(tower.Coordinates, camp.Placement.Position[0], camp.Placement.Position[2], camp.Placement.Radius + 0.25f)}");
                FindRestoredTower(peer, camp.Site, restoredTower);
                if (restoredTowerWitnesses.Remove(camp.Site.Playfield, out ConnectedWireClient? witness))
                    witness.Dispose();
            }
            VerifyDreadlochNcuHit(camp.Site, lead, peer, primary.Owner, companion.Owner, tower);
            var agent = FindDreadlochNpc(lead, camp.Site.AgentName);
            Require(AtDreadlochPoint(agent.Coordinates, camp.Placement.Position[0] + 5, camp.Placement.Position[2], 0.25f),
                "dreadloch-idle-successor-authored-position-" + camp.Site.Playfield);
            NaturalDreadlochCycle cycle = FinishNaturalDreadlochCycle(lead, zone, camp.Site, camp.Placement,
                primary.Account, primary.Owner, agent);
            WaitForDreadlochEntries(lead);
            Require(lead.Received.OfType<SimpleCharFullUpdateMessage>().Where(message => message.Name == camp.Site.AgentName)
                .Select(message => message.Identity).Distinct().Count() == 1,
                "dreadloch-idle-successor-duplicated-" + camp.Site.Playfield);
            WorldSpawnLifecycleState cooldown = Read(camp);
            Require(cooldown.Phase == WorldSpawnPhase.Cooldown && cooldown.DeadlineUtc == cycle.DueAtUtc
                && cycle.MeritBoards == 1, "dreadloch-idle-agent-death-cooldown-and-loot-" + camp.Site.Playfield);
            var scope = new WorldSpawnScope(camp.Site.Playfield, camp.Site.Playfield);
            // The cooldown and the durable corpse were written by the same death transaction.
            using var lookup = new MySqlCommand("""
                SELECT CorpseId FROM world_spawn_corpses
                WHERE Playfield=@Playfield AND Instance=@Instance AND OperationId=@Operation
                """, connection);
            lookup.Parameters.AddWithValue("@Playfield", scope.Playfield);
            lookup.Parameters.AddWithValue("@Instance", scope.Instance);
            lookup.Parameters.AddWithValue("@Operation", cooldown.Operation.ToByteArray());
            int durableCorpseId = Convert.ToInt32(lookup.ExecuteScalar(), CultureInfo.InvariantCulture);
            Require(durableCorpseId > 0, "dreadloch-idle-corpse-missing-for-death-operation-" + cooldown.Operation);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var corpse = lifecycle.LoadCorpsesAsync(scope, DateTime.UtcNow, deadline.Token).GetAwaiter().GetResult()
                .Single(row => row.Id == durableCorpseId);
            Require(corpse.Opened && corpse.Appearance.OwnerType == (int)cycle.Corpse.DeadNpc.Type
                && corpse.Appearance.OwnerInstance == cycle.Corpse.DeadNpc.Instance && cycle.Corpse.DeadNpc == agent.Identity
                && corpse.Appearance.Name == cycle.Corpse.Name && corpse.Appearance.Level == agent.Level
                && corpse.Appearance.LootWinner == primary.Owner
                && AtDreadlochPoint(cycle.Corpse.Position, corpse.Appearance.X, corpse.Appearance.Z, 0.25f),
                "dreadloch-idle-durable-corpse-owner-and-open");
            PersistedItemData board = corpse.Items.Single(item => item.LowId == meritBoard && item.HighId == meritBoard
                && item.Quality == 1 && item.StackCount == 1 && item.ContainerInstance == durableCorpseId
                && item.ContainerType == (int)IdentityType.Corpse);
            Require(cycle.Loot.BagIdentity == cycle.Corpse.Identity
                && cycle.Loot.Entries.Count(entry => entry.Identity.Instance == board.InstanceId
                    && entry.LowId == board.LowId && entry.HighId == board.HighId && entry.Quality == board.Quality
                    && entry.Slotnumber == board.ContainerPlacement) == 1,
                "dreadloch-idle-merit-board-wire-and-durable-slot-disagree");
            TakeChestItem(lead, cycle.Loot, board, 80, primary.Owner);
            Until(() => HasQuestCredit(primary.Owner, camp.Site.Quest), "dreadloch-idle-durable-agent-quest");
            Require(persistence.LoadCarriedItems(primary.Owner).Count(item => item.InstanceId == board.InstanceId
                && item.ContainerPlacement == 80) == 1, "dreadloch-idle-durable-merit-board");
            return (cycle, cooldown, board.InstanceId, durableCorpseId);
        }

        bool HasQuestCredit(int character, string quest)
            => quests.LoadForCharacter(character).Any(row => row.QuestId == quest
                && row.State == (int)QuestState.Completed && row.Progress == 1);

        WorldSpawnLifecycleState Read(DreadlochIdleCamp camp)
        {
            int playfield = camp.Site.Playfield;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            IReadOnlyDictionary<string, WorldSpawnLifecycleState> states =
                lifecycle.LoadAsync(new(playfield, playfield), timeout.Token).GetAwaiter().GetResult();
            Require(states.TryGetValue(camp.Key, out WorldSpawnLifecycleState? state),
                "dreadloch-idle-lifecycle-row-missing-" + playfield);
            return state!;
        }

        void WaitForUnload(DreadlochIdleCamp camp, int round, string phase, long disconnectedAt)
        {
            string marker = $"Empty playfield unloaded playfield={camp.Site.Playfield} emptyLifetimeSeconds=600";
            string observed = zone.WaitForObservedLine(line => line.Contains(marker, StringComparison.Ordinal)
                && !observedUnloads.Contains(line), TimeSpan.FromMinutes(15),
                $"dreadloch-idle-unload-not-observed-{camp.Site.Playfield}-{round}-{phase}");
            observedUnloads.Add(observed);
            TimeSpan elapsed = Stopwatch.GetElapsedTime(disconnectedAt);
            Require(elapsed >= TimeSpan.FromMinutes(10), "dreadloch-idle-unloaded-before-natural-lifetime");
            Evidence(camp, round, phase, FormattableString.Invariant($"ELAPSED_SECONDS={elapsed.TotalSeconds:F3} LOG={observed.Trim()}"));
        }

        void Evidence(DreadlochIdleCamp camp, int round, string phase, string details)
        {
            Require(!zone.HasExited, $"dreadloch-idle-unexpected-zone-exit-{camp.Site.Playfield}-{round}-{phase}");
            Console.WriteLine($"DREADLOCH_IDLE_PHASE PLAYFIELD={camp.Site.Playfield} ROUND={round} ZONE_PID={zone.Id} PHASE={phase} {details}");
        }
    }

    static NaturalDreadlochCycle StartNaturalDreadlochCycle(DisposableSchemaDatabase fixture, string password,
        ConnectedEngineProcess zone, DreadlochSite site, PlayfieldSpawnEntry placement, string account, int owner)
    {
        using var client = EnterChest(fixture, password, out _, account, owner, observeCorpsePrefixes: true);
        VerifyDreadlochPlayfield(client, site.Playfield);
        SimpleCharFullUpdateMessage tower = FindDreadlochNpc(client, site.TowerName);
        VerifyNaturalDreadlochTower(site, placement, tower);
        AttackDreadlochNpc(client, owner, tower.Identity);
        SimpleCharFullUpdateMessage agent = FindDreadlochNpc(client, site.AgentName);
        Require(agent.Identity != tower.Identity && agent.Level == 300 && agent.MonsterData == site.AgentMonsterData,
            "natural-reset-agent-identity-" + site.Playfield);
        return FinishNaturalDreadlochCycle(client, zone, site, placement, account, owner, agent);
    }

    static NaturalDreadlochCycle FinishNaturalDreadlochCycle(ConnectedWireClient client, ConnectedEngineProcess zone,
        DreadlochSite site, PlayfieldSpawnEntry placement, string account, int owner, SimpleCharFullUpdateMessage agent)
    {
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
        return new NaturalDreadlochCycle(site, placement, account, owner, startTimestamp, dueAtUtc, meritBoards,
            corpse, loot);
    }

    static void ObserveNaturalDreadlochReset(DisposableSchemaDatabase fixture, string password, ConnectedEngineProcess zone,
        NaturalDreadlochCycle cycle, object reentryGate, bool idleOnly)
    {
        DreadlochSite site = cycle.Site;
        PlayfieldSpawnEntry placement = cycle.Placement;
        if (!idleOnly)
            WaitForNaturalDreadlochTime(zone, cycle.DueAtUtc - TimeSpan.FromSeconds(90));
        using var client = Reenter();
        VerifyDreadlochPlayfield(client, site.Playfield);
        bool IsNearbyNpc(SimpleCharFullUpdateMessage message) => message.MonsterData != 0
            && message.Name != site.TowerName && message.Name != site.AgentName
            && AtDreadlochPoint(message.Coordinates, placement.Position[0], placement.Position[2], 120f);
        if (!client.Received.OfType<SimpleCharFullUpdateMessage>().Any(IsNearbyNpc))
            client.Wait<SimpleCharFullUpdateMessage>(IsNearbyNpc, TimeSpan.FromSeconds(25), trace: false);
        if (idleOnly)
            WaitForDreadlochEntries(client);
        Require(!zone.HasExited && DateTime.UtcNow < cycle.DueAtUtc && !client.Received.OfType<SimpleCharFullUpdateMessage>()
                .Any(message => message.Name == site.TowerName || message.Name == site.AgentName),
            "dreadloch-encounter-present-before-natural-deadline-" + site.Playfield);
        string absence = idleOnly ? "DREADLOCH_IDLE_REENTRY_ABSENCE" : "DREADLOCH_PRE_DEADLINE_ABSENCE";
        Console.WriteLine($"{absence} PLAYFIELD={site.Playfield} ZONE_PID={zone.Id} OBSERVED_UTC={DateTime.UtcNow:O}");
        if (idleOnly)
            return;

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
                return EnterChest(fixture, password, out _, cycle.Account, cycle.Owner, observeCorpsePrefixes: true);
        }
    }

    static SimpleCharFullUpdateMessage FindRestoredTower(ConnectedWireClient client, DreadlochSite site,
        SimpleCharFullUpdateMessage restoredTower)
    {
        bool Match(SimpleCharFullUpdateMessage message) => message.Identity == restoredTower.Identity;
        try
        {
            return client.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(Match)
                ?? client.Wait<SimpleCharFullUpdateMessage>(Match, TimeSpan.FromSeconds(30), trace: false);
        }
        catch (FixtureFailure failure)
        {
            var candidates = client.Received.OfType<SimpleCharFullUpdateMessage>()
                .Where(message => message.Name == site.TowerName)
                .TakeLast(5).Select(DescribeDreadlochTower);
            throw new FixtureFailure($"dreadloch-idle-restored-tower-not-reacquired-{site.Playfield}"
                + $"-expected-{DescribeDreadlochTower(restoredTower)}-same-name-{string.Join("/", candidates)}-{failure.Message}");
        }
    }

    static string DescribeDreadlochTower(SimpleCharFullUpdateMessage tower)
        => FormattableString.Invariant(
            $"{tower.Identity.Instance},name={tower.Name},level={tower.Level},monsterData={tower.MonsterData},xyz=({tower.Coordinates.X:R},{tower.Coordinates.Y:R},{tower.Coordinates.Z:R})");

    static void VerifyNaturalDreadlochTower(DreadlochSite site, PlayfieldSpawnEntry placement, SimpleCharFullUpdateMessage tower)
    {
        Require(tower.Name == site.TowerName && tower.Level == placement.MinLevel && tower.MonsterData == 260034
            && AtDreadlochPoint(tower.Coordinates, placement.Position[0], placement.Position[2], placement.Radius + 0.25f),
            FormattableString.Invariant(
                $"dreadloch-natural-tower-identity-position-{site.Playfield}-expected-{site.TowerName},level={placement.MinLevel},monsterData=260034,xz=({placement.Position[0]:R},{placement.Position[2]:R}),radius={placement.Radius:R}-observed-{DescribeDreadlochTower(tower)}"));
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
