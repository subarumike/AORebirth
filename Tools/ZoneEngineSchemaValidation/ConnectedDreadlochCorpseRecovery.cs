#if MISSION_CHEST_CONNECTED_TESTS
using System.Diagnostics;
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
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    const string WorldCorpseRollbackFile =
        "AORebirth/Libraries/Source/AORebirth.Database/Rollbacks/20261208_world_spawn_corpses_empty_only.sql";

    public static void ValidateDreadlochCorpseRecovery(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int meritBoard = 267106;
        const int inventorySlot = 80;
        const int retrySlot = 81;
        string gameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName) ?? "";
        Require(Path.IsPathFullyQualified(gameData) && File.Exists(Path.Combine(gameData, GameDataPaths.ItemsFileName)),
            "dreadloch-corpse-fixture-gamedata");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "dreadloch-corpses-" + fixture.FixtureId);
        var lifecycle = new MySqlWorldSpawnLifecycleDao(() => new MySqlConnection(fixture.ConnectionString));
        var inventory = new MySqlCharacterPersistenceDao(fixture.Open);
        var quests = new MySqlCharacterQuestDao(fixture.Open);
        ValidateDreadlochCorpseRollback(fixture, connection);
        PrepareDreadlochFixture(fixture, connection, password, logLocality: true);
        SeedDreadlochFighters(connection);
        var data = new GameDataStore(new SilentLogger());
        string settingsName = Path.Combine("Config", GameplaySettings.ConfigFileName);
        string stagedSettings = Path.Combine(Directory.GetParent(gameData)!.FullName, settingsName);
        var xpSettings = GameplaySettings.Load(File.Exists(stagedSettings)
            ? stagedSettings : Path.Combine(Path.GetDirectoryName(zoneBinary)!, settingsName)).Xp;
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true,
            artifactDirectory: artifacts);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData, artifactDirectory: artifacts);
        ValidateSite(DreadlochSites[0], Account, Owner);
        ValidateSite(DreadlochSites[1], ChestPeerAccount, ChestPeerOwner);
        login.Stop();
        world.Stop();
        Console.WriteLine("CONNECTED_DREADLOCH_CORPSES=PASS CAMPS=2 CASH_WRITER_ABORTS_OBSERVED=2/2 PRODUCTION_CONTACT=NO");

        void ValidateSite(DreadlochSite site, string account, int owner)
        {
            var scope = new WorldSpawnScope(site.Playfield, site.Playfield);
            string remains = "Remains of " + site.AgentName;
            PlayfieldSpawnEntry placement = data.GetPlayfieldSpawns(site.Playfield).Spawns.Single(row => row.HashText == site.TowerHash);
            long assignedAt = DateTime.UtcNow.Ticks;
            quests.SaveCharacterQuest(new CharacterQuestRow
            {
                CharacterId = owner,
                QuestId = site.Quest,
                State = (int)QuestState.Active,
                RequiredCount = 1,
                AssignedAtUtcTicks = assignedAt,
                UpdatedAtUtcTicks = assignedAt,
            });
            Require(!CarriedItems().Any(row => row.LowId == meritBoard || row.ContainerPlacement is inventorySlot or retrySlot),
                "dreadloch-corpse-empty-destination");

            int initialXp;
            int dbXpBeforeExit;
            int dbXpAfterExit;
            int fighterLevel;
            int? fighterNextXp;
            int towerLevel;
            int? clientXpAfterDeath;
            using (var towerZone = Start("tower-xp"))
            using (var player = Enter())
            {
                SimpleCharFullUpdateMessage tower = FindDreadlochNpc(player, site.TowerName);
                VerifyNaturalDreadlochTower(site, placement, tower);
                towerLevel = tower.Level;
                fighterLevel = LoadedStat(player, CharacterStat.Level);
                fighterNextXp = LoadedStat(player, CharacterStat.NextXP);
                initialXp = LoadedStat(player, CharacterStat.XP);
                Require(initialXp == ReadStat(CharacterStat.XP), "dreadloch-tower-xp-baseline");
                int mark = player.Received.Count;
                AttackDreadlochNpc(player, owner, tower.Identity);
                player.Wait<CharacterActionMessage>(action => action.Identity == tower.Identity
                    && action.Action == CharacterActionType.Death);
                var award = player.Received.Skip(mark).OfType<StatMessage>().FirstOrDefault(IsXpChange);
                if (award == null)
                {
                    try { award = player.Wait<StatMessage>(IsXpChange, TimeSpan.FromSeconds(3), trace: false); }
                    catch (FixtureFailure error) when (error.Message is "connected-packet-timeout-StatMessage"
                        or "connected-read-failed-waiting-StatMessage-TimedOut") { }
                }
                clientXpAfterDeath = award == null ? null
                    : checked((int)award.Stats.Single(stat => stat.Value1 == CharacterStat.XP).Value2);
                dbXpBeforeExit = ReadStat(CharacterStat.XP);
                towerZone.Abort();
                dbXpAfterExit = ReadStat(CharacterStat.XP);
                Require(ReadLifecycle().Phase is WorldSpawnPhase.PendingSuccessor or WorldSpawnPhase.ActiveSuccessor,
                    "dreadloch-tower-terminal-state-recoverable");
            }

            using (var beforeCommit = Start("death-row-locked"))
            using (var player = Enter())
            {
                int recoveredXp = LoadedStat(player, CharacterStat.XP);
                string baseKillXp = data.TryGetXpLevel(towerLevel, out var towerXp)
                    ? towerXp.KillAward.ToString(System.Globalization.CultureInfo.InvariantCulture) : "CATALOG_UNAVAILABLE";
                int? levelBar = data.TryGetXpLevel(fighterLevel, out var fighterXp) ? fighterXp.NextLevelXp : null;
                long? killCap = levelBar is int bar && bar > 0 ? GameplayXpCaps.Of(xpSettings.Caps.KillXp, bar) : null;
                string result = clientXpAfterDeath == null ? "NO_WIRE_AWARD"
                    : recoveredXp == clientXpAfterDeath ? "RETAINED"
                    : recoveredXp == initialXp ? "LOST" : "DIVERGENT";
                Console.WriteLine(FormattableString.Invariant(
                    $"DREADLOCH_TOWER_XP_OBSERVATION={result} PLAYFIELD={site.Playfield} TOWER_LEVEL={towerLevel} BASE_KILL_XP={baseKillXp} FIGHTER_LEVEL={fighterLevel} WIRE_NEXT_XP={fighterNextXp} CATALOG_LEVEL_BAR={levelBar?.ToString() ?? "UNAVAILABLE"} KILL_CAP_PERCENT={xpSettings.Caps.KillXp} KILL_CAP={killCap?.ToString() ?? "UNAVAILABLE"} WIRE_BEFORE={initialXp} WIRE_AFTER={clientXpAfterDeath?.ToString() ?? "MISSING"} DB_BEFORE_EXIT={dbXpBeforeExit} DB_AFTER_EXIT={dbXpAfterExit} WIRE_AFTER_RESTART={recoveredXp} RECOVERED_LEVEL={LoadedStat(player, CharacterStat.Level)}"));
                SimpleCharFullUpdateMessage agent = FindDreadlochNpc(player, site.AgentName);
                Require(agent.MonsterData == site.AgentMonsterData, "dreadloch-corpse-agent-identity");
                WorldSpawnLifecycleState active = ReadLifecycle();
                Require(active.Phase == WorldSpawnPhase.ActiveSuccessor, "dreadloch-corpse-active-before-death");

                using var blocking = fixture.Open();
                using var transaction = blocking.BeginTransaction();
                using var held = new MySqlCommand(
                    $"SELECT Version FROM world_spawn_lifecycle WHERE Playfield={scope.Playfield} AND Instance={scope.Instance} FOR UPDATE",
                    blocking, transaction);
                Require(Convert.ToInt64(held.ExecuteScalar()) == active.Version, "dreadloch-corpse-locked-lifecycle-version");
                AttackAgent(player, agent);
                player.Wait<AttackInfoMessage>(hit => hit.Identity == ChestCharacter(owner)
                    && hit.Target == agent.Identity
                    && hit.Unknown5 is (int)HitType.Normal or (int)HitType.Critical or (int)HitType.Glancing);
                WaitForFixtureStatement("UPDATE world_spawn_lifecycle SET Version=%", "dreadloch-corpse-death-writer-waiting");
                beforeCommit.Abort();
                transaction.Rollback();
                WorldSpawnLifecycleState recovered = ReadLifecycle();
                Require(recovered.Version == active.Version && recovered.Operation == active.Operation
                    && recovered.Phase == WorldSpawnPhase.ActiveSuccessor && AgentCorpses().Length == 0
                    && HasQuestState(QuestState.Active, 0) && QuestLedgerRows() == 0,
                    "dreadloch-corpse-uncommitted-death-did-not-survive");
                Evidence("DEATH_WHILE_COMMIT_BLOCKED", beforeCommit.Id, "ACTIVE_RETAINED QUEST_PROGRESS=0");
            }

            using (var beforePublication = Start("death-before-publication"))
            using (var player = Enter())
            {
                SimpleCharFullUpdateMessage agent = FindDreadlochNpc(player, site.AgentName);
                AttackAgent(player, agent);
                player.Wait<CharacterActionMessage>(action => action.Identity == agent.Identity
                    && action.Action == CharacterActionType.Death, TimeSpan.FromSeconds(30));
                beforePublication.Abort();
                WorldSpawnCorpse[] saved = AgentCorpses();
                Require(saved.Length == 1 && ReadLifecycle().Phase == WorldSpawnPhase.Cooldown
                    && !player.Received.OfType<ConnectedCorpseObservation>().Any(message => message.Name == remains)
                    && !beforePublication.ReportedWorldCorpsePublication(saved[0].Id)
                    && (HasQuestState(QuestState.Active, 1) || HasQuestState(QuestState.Completed, 1))
                    && QuestLedgerRows() == 1,
                    "dreadloch-corpse-death-durable-before-publication");
                Evidence("DEATH_COMMITTED_BEFORE_PUBLICATION", beforePublication.Id, $"CORPSE={saved[0].Id} QUEST_PROGRESS=1");
            }

            WorldSpawnCorpse durable = AgentCorpses().Single();
            PersistedItemData board = durable.Items.Single(row => row.LowId == meritBoard && row.HighId == meritBoard
                && row.Quality == 1 && row.StackCount == 1);
            Require(!durable.Opened && durable.Appearance.LootWinner == owner
                && board.ContainerType == (int)IdentityType.Corpse && board.ContainerInstance == durable.Id,
                "dreadloch-corpse-original-loot-owner-and-reward");
            int credits = durable.Credits;
            if (credits == 0)
            {
                // Exercise the same persisted cash path with a nonzero balance on a no-cash roll.
                credits = 101;
                FixtureSql.Execute(connection, $"UPDATE world_spawn_corpses SET Credits={credits} WHERE CorpseId={durable.Id} AND Opened=0");
                Evidence("NONZERO_CASH_FIXTURE", 0, $"CORPSE={durable.Id} CREDITS={credits}");
            }

            int initialCash;
            using (var beforeOpen = Start("open-row-locked", durable.Appearance))
            using (var player = Enter())
            {
                VerifyAuthenticatedRead(player, inventorySlot);
                Until(() => HasQuestState(QuestState.Completed, 1), "dreadloch-corpse-quest-payout-before-cash-baseline");
                initialCash = ReadStat(CharacterStat.Cash);
                using var blocking = fixture.Open();
                using var transaction = blocking.BeginTransaction();
                using var held = new MySqlCommand(
                    $"SELECT CorpseId FROM world_spawn_corpses WHERE CorpseId={durable.Id} FOR UPDATE", blocking, transaction);
                Require(Convert.ToInt64(held.ExecuteScalar()) == durable.Id, "dreadloch-corpse-locked-cash-claim");
                Identity corpse = RequestRestoredCorpseOpen(player);
                var reply = Task.Run(() => ReadUseReply(player, corpse));
                try
                {
                    WaitForFixtureStatement("UPDATE world_spawn_corpses SET Opened=1,%", "dreadloch-corpse-cash-writer-waiting",
                        () => reply.IsCompletedSuccessfully ? reply.Result?.Temp1 : null);
                }
                finally
                {
                    beforeOpen.Abort();
                }
                GenericCmdMessage? interruptedReply = reply.GetAwaiter().GetResult();
                Require(interruptedReply?.Temp1 != 1, "dreadloch-corpse-acknowledged-locked-open");
                transaction.Rollback();
                Require(AgentCorpses().Single() is { Opened: false } unpaid && unpaid.Credits == credits
                    && ReadStat(CharacterStat.Cash) == initialCash, "dreadloch-corpse-uncommitted-cash-did-not-survive");
                Evidence("OPEN_WHILE_COMMIT_BLOCKED", beforeOpen.Id, $"CORPSE={durable.Id} CREDITS={credits}");
            }

            using (var beforeTake = Start("take-row-locked", durable.Appearance))
            using (var player = Enter())
            {
                InventoryUpdateMessage opened = OpenRestoredCorpse(player);
                Require(AfterOpening(opened) && ReadStat(CharacterStat.Cash) == initialCash + credits,
                    "dreadloch-corpse-cash-and-original-item-opened");
                Evidence("OPEN_WITHOUT_LOCK", beforeTake.Id, $"CORPSE={durable.Id} WIRE_ACK=1 CASH_BEFORE={initialCash} CASH_AFTER={ReadStat(CharacterStat.Cash)}");

                using var blocking = fixture.Open();
                using var transaction = blocking.BeginTransaction();
                using var held = new MySqlCommand(
                    $"SELECT InstanceId FROM item_instances WHERE InstanceId={board.InstanceId} FOR UPDATE", blocking, transaction);
                Require(Convert.ToInt64(held.ExecuteScalar()) == board.InstanceId, "dreadloch-corpse-locked-loot-instance");
                SendChestTake(player, opened, board, inventorySlot, owner);
                WaitForFixtureStatement("SELECT InstanceId FROM item_instances WHERE InstanceId=% FOR UPDATE",
                    "dreadloch-corpse-take-writer-waiting");
                beforeTake.Abort();
                transaction.Rollback();
                Require(AgentCorpses().Single().Items.Any(row => row.InstanceId == board.InstanceId)
                    && !CarriedItems().Any(row => row.InstanceId == board.InstanceId) && ReadStat(CharacterStat.Cash) == initialCash + credits,
                    "dreadloch-corpse-uncommitted-take-did-not-survive");
                Evidence("TAKE_WHILE_COMMIT_BLOCKED", beforeTake.Id, $"CORPSE={durable.Id} LOOT={board.InstanceId}");
            }

            InventoryUpdateMessage claimedFrom;
            using (var afterTake = Start("take-after-publication", durable.Appearance))
            using (var player = Enter())
            {
                InventoryUpdateMessage opened = OpenRestoredCorpse(player);
                Require(AfterOpening(opened) && ReadStat(CharacterStat.Cash) == initialCash + credits,
                    "dreadloch-corpse-reopen-does-not-pay-cash-again");
                TakeChestItem(player, opened, board, inventorySlot, owner);
                claimedFrom = opened;
                afterTake.Abort();
                VerifyClaim();
                Evidence("TAKE_COMMITTED_AND_ACKNOWLEDGED", afterTake.Id, $"CORPSE={durable.Id} LOOT={board.InstanceId}");
            }

            using (var afterRecovery = Start("take-recovery", durable.Appearance))
            {
                using (var player = Enter())
                {
                    PersistedItemData carried = VerifyClaim();
                    Require(player.Received.OfType<FullCharacterMessage>().Single(message => message.Identity == ChestCharacter(owner))
                        .InventorySlots.Count(slot => slot.Identity.Instance == carried.InstanceId && slot.Placement == inventorySlot
                            && slot.ItemLowId == carried.LowId && slot.ItemHighId == carried.HighId && slot.Quality == carried.Quality) == 1,
                        "dreadloch-corpse-reconnected-inventory-wire");
                    WorldSpawnCorpse[] remaining = AgentCorpses();
                    if (remaining.Length == 1)
                    {
                        InventoryUpdateMessage opened = OpenRestoredCorpse(player);
                        Require(!opened.Entries.Any(entry => entry.Identity.Instance == board.InstanceId),
                            "dreadloch-corpse-claimed-item-absent-from-restored-wire");
                        SendChestTake(player, opened, board, retrySlot, owner);
                    }
                    else
                    {
                        SendChestTake(player, claimedFrom, board, retrySlot, owner);
                    }
                    // The response to this same-session request follows processing of the stale take.
                    VerifyAuthenticatedRead(player, retrySlot);
                    Require(!player.Received.OfType<ContainerAddItemMessage>()
                        .Any(message => message.Identity == ChestCharacter(owner) && message.TargetPlacement == retrySlot),
                        "dreadloch-corpse-no-repeat-take-acknowledgement");
                    VerifyClaim();
                    Until(() => HasQuestState(QuestState.Completed, 1) && QuestLedgerRows() == 1,
                        "dreadloch-corpse-quest-credit-delivered-once");
                    Evidence("RESTART_AFTER_ACKNOWLEDGEMENT", afterRecovery.Id,
                        $"CORPSE={durable.Id} LOOT={board.InstanceId} CREDITS={credits} QUEST_PROGRESS=1");
                }
                afterRecovery.Stop();
            }

            ConnectedEngineProcess Start(string phase, WorldCorpseAppearance? corpse = null)
            {
                FixtureSql.Execute(connection, $"UPDATE characters SET Online=0 WHERE Id={owner}");
                float[] position = corpse == null ? placement.Position : [corpse.X, corpse.Y, corpse.Z];
                SeedDreadlochLocation(connection, site.Playfield, position, owner);
                return new ConnectedEngineProcess(zoneBinary, false, fixture, gameData,
                    instanceName: $"{site.Playfield}-{phase}", artifactDirectory: artifacts, retainOutput: RetainCorpseEvidence);
            }

            ConnectedWireClient Enter()
            {
                var player = EnterChest(fixture, password, out _, account, owner, observeCorpsePrefixes: true);
                VerifyDreadlochPlayfield(player, site.Playfield);
                return player;
            }

            void AttackAgent(ConnectedWireClient player, SimpleCharFullUpdateMessage agent)
            {
                MoveDreadlochFighter(player, owner, agent.Coordinates);
                AttackDreadlochNpc(player, owner, agent.Identity);
            }

            WorldSpawnLifecycleState ReadLifecycle()
                => lifecycle.LoadAsync(scope, CancellationToken.None).GetAwaiter().GetResult().Values.Single();

            bool HasQuestState(QuestState state, int progress)
                => quests.LoadForCharacter(owner).Any(row => row.QuestId == site.Quest && row.AssignedAtUtcTicks == assignedAt
                    && row.State == (int)state && row.Progress == progress);

            long QuestLedgerRows()
            {
                using var ledger = new MySqlCommand("SELECT COUNT(*) FROM missionrewardledger "
                    + "WHERE CharacterId=@character AND QuestId=@quest AND RewardType='CharacterQuestCompletion'", connection);
                ledger.Parameters.AddWithValue("@character", owner);
                ledger.Parameters.AddWithValue("@quest", site.Quest);
                return Convert.ToInt64(ledger.ExecuteScalar());
            }

            WorldSpawnCorpse[] AgentCorpses()
                => lifecycle.LoadCorpsesAsync(scope, DateTime.UtcNow, CancellationToken.None).GetAwaiter().GetResult()
                    .Where(row => row.Appearance.Name == remains).ToArray();

            PersistedItemData[] CarriedItems()
                => inventory.LoadCarriedItems(owner).Where(row => row.ContainerType == (int)IdentityType.Inventory).ToArray();

            int ReadStat(CharacterStat stat) => (int)FixtureSql.Scalar(connection,
                $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}");

            int LoadedStat(ConnectedWireClient player, CharacterStat stat) =>
                checked((int)player.Received.OfType<FullCharacterMessage>().Single(message => message.Identity == ChestCharacter(owner))
                    .Stats2.Single(value => value.Value1 == (int)stat).Value2);

            bool IsXpChange(StatMessage message) => message.Identity == ChestCharacter(owner)
                && message.Stats.Any(stat => stat.Value1 == CharacterStat.XP && stat.Value2 > initialXp);

            void WaitForFixtureStatement(string pattern, string code, Func<int?>? wireReply = null)
            {
                // The disposable account can see its own sessions. Holding the row prevents this
                // statement from finishing before the fixture observes and terminates the writer.
                using var command = new MySqlCommand("SELECT COUNT(*) FROM information_schema.PROCESSLIST "
                    + "WHERE ID<>CONNECTION_ID() AND DB=DATABASE() AND INFO LIKE @pattern", connection);
                command.Parameters.AddWithValue("@pattern", pattern);
                var clock = Stopwatch.StartNew();
                do
                {
                    if (Convert.ToInt64(command.ExecuteScalar()) > 0)
                        return;
                    if (wireReply?.Invoke() is int response)
                        throw new FixtureFailure($"connected-{code}-received-use-ack-{response}");
                    Thread.Sleep(50);
                } while (clock.Elapsed < TimeSpan.FromSeconds(15));
                using var diagnostic = new MySqlCommand("SELECT ID,COALESCE(STATE,''),LEFT(INFO,220) FROM information_schema.PROCESSLIST "
                    + "WHERE ID<>CONNECTION_ID() AND DB=DATABASE() AND (INFO LIKE '%world_spawn_%' "
                    + "OR INFO LIKE '%item_instances%' OR INFO LIKE '%characterquests%') LIMIT 8", connection);
                using var rows = diagnostic.ExecuteReader();
                while (rows.Read())
                    Console.WriteLine($"DREADLOCH_FIXTURE_WAIT SESSION={rows.GetInt64(0)} STATE={rows.GetString(1)} SQL={rows.GetString(2)}");
                throw new FixtureFailure($"connected-{code}-timeout");
            }

            void VerifyAuthenticatedRead(ConnectedWireClient player, int slot)
            {
                var empty = new Identity { Type = IdentityType.Inventory, Instance = slot };
                SendChestUse(player, empty, owner);
                Require(ReadUseReply(player, empty) is { Temp1: 2 }, "dreadloch-corpse-authenticated-use-roundtrip");
            }

            GenericCmdMessage? ReadUseReply(ConnectedWireClient player, Identity target)
            {
                try
                {
                    return player.Wait<GenericCmdMessage>(message => message.Identity == ChestCharacter(owner)
                        && message.Action == GenericCmdAction.Use && message.Target.Contains(target),
                        TimeSpan.FromSeconds(15), trace: false);
                }
                catch (FixtureFailure error) when (error.Message.StartsWith("connected-read-failed-waiting-GenericCmdMessage", StringComparison.Ordinal)
                    || error.Message == "connected-packet-timeout-GenericCmdMessage")
                {
                    return null;
                }
            }

            bool RetainCorpseEvidence(string line) => line.Contains($"GenericCmd recv char={owner} ", StringComparison.Ordinal)
                || line.Contains($"GenericCmd Use route char={owner} ", StringComparison.Ordinal)
                || line.Contains($"GenericCmd Use denied char={owner} ", StringComparison.Ordinal)
                || line.Contains("GenericCmd ignored:", StringComparison.Ordinal)
                || line.Contains("GenericCmd ack temp1=", StringComparison.Ordinal)
                || line.Contains("GenericCmd Use treating", StringComparison.Ordinal)
                || line.Contains("Failed to dispatch zone packet.", StringComparison.Ordinal)
                || line.Contains("Inventory action failed", StringComparison.Ordinal)
                || line.Contains("World corpse published", StringComparison.Ordinal);

            InventoryUpdateMessage OpenRestoredCorpse(ConnectedWireClient player)
            {
                int mark = player.Received.Count;
                Identity corpse = RequestRestoredCorpseOpen(player);
                GenericCmdMessage? ack = ReadUseReply(player, corpse);
                Console.WriteLine($"DREADLOCH_CORPSE_USE_ACK PLAYFIELD={site.Playfield} ACTOR={corpse} STATUS={ack?.Temp1.ToString() ?? "MISSING"}");
                Require(ack is { Temp1: 1 }, "dreadloch-corpse-confirmed-open");
                return player.Received.Skip(mark).OfType<InventoryUpdateMessage>().LastOrDefault(message => message.BagIdentity == corpse)
                    ?? player.Wait<InventoryUpdateMessage>(message => message.BagIdentity == corpse);
            }

            Identity RequestRestoredCorpseOpen(ConnectedWireClient player)
            {
                ConnectedCorpseObservation corpse = player.Received.OfType<ConnectedCorpseObservation>().FirstOrDefault(IsCorpse)
                    ?? player.Wait<ConnectedCorpseObservation>(IsCorpse);
                Require(AtDreadlochPoint(corpse.Position, durable.Appearance.X, durable.Appearance.Z, 0.25f),
                    "dreadloch-restored-corpse-persisted-position");
                Console.WriteLine($"DREADLOCH_CORPSE_USE_SENT PLAYFIELD={site.Playfield} OWNER={owner} ACTOR={corpse.Identity} DURABLE={durable.Id}");
                SendChestUse(player, corpse.Identity, owner);
                return corpse.Identity;

                bool IsCorpse(ConnectedCorpseObservation message) => message.PlayfieldId == site.Playfield
                    && message.Name == remains && message.DeadNpc.Instance == durable.Appearance.OwnerInstance;
            }

            bool AfterOpening(InventoryUpdateMessage opened)
                => opened.Entries.Count(entry => entry.Identity.Instance == board.InstanceId && entry.LowId == meritBoard
                    && entry.HighId == meritBoard && entry.Quality == board.Quality
                    && entry.Slotnumber == board.ContainerPlacement) == 1
                    && AgentCorpses().Single() is { Opened: true, Credits: 0 };

            PersistedItemData VerifyClaim()
            {
                PersistedItemData[] items = CarriedItems().Where(row => row.LowId == meritBoard).ToArray();
                Require(items.Length == 1 && items[0].InstanceId == board.InstanceId && items[0].HighId == board.HighId
                    && items[0].Quality == board.Quality && items[0].Source == board.Source
                    && items[0].StackCount == 1 && items[0].ContainerInstance == owner
                    && items[0].ContainerPlacement == inventorySlot && ReadStat(CharacterStat.Cash) == initialCash + credits
                    && !AgentCorpses().SelectMany(row => row.Items).Any(row => row.InstanceId == board.InstanceId),
                    "dreadloch-corpse-exactly-one-durable-item-and-cash");
                return items[0];
            }

            void Evidence(string boundary, int process, string details)
                => Console.WriteLine($"DREADLOCH_CORPSE_BOUNDARY=PASS PLAYFIELD={site.Playfield} BOUNDARY={boundary} PID={process} {details}");
        }
    }
    static void ValidateDreadlochCorpseRollback(DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const string migration = "20261208_world_spawn_corpses.sql";
        const int testCorpse = 900003;
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM world_spawn_corpses") == 0,
            "dreadloch-corpse-rollback-empty-disposable-schema");
        RunDreadlochRollbackScript(connection, WorldKillXpRollbackFile);
        FixtureSql.Execute(connection, "INSERT INTO world_spawn_corpses "
            + "(CorpseId,Playfield,Instance,OperationId,ExpiresAtUtcTicks,Credits,Appearance) "
            + $"VALUES ({testCorpse},900001,900002,UNHEX('00000000000000000000000000000001'),{DateTime.UtcNow.AddMinutes(1).Ticks},1,'{{}}')");
        bool refused = false;
        try
        {
            RunDreadlochRollbackScript(connection, WorldCorpseRollbackFile);
        }
        catch (MySqlException error) when (error.SqlState == "45000")
        {
            refused = true;
        }
        finally
        {
            FixtureSql.Execute(connection, "DROP PROCEDURE IF EXISTS aorebirth_world_spawn_corpses_empty_rollback");
        }
        Require(refused && MigrationRows() == 1
            && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM world_spawn_corpses WHERE CorpseId={testCorpse} AND Credits=1") == 1,
            "dreadloch-corpse-populated-rollback-protects-row-and-ledger");
        FixtureSql.Execute(connection, $"DELETE FROM world_spawn_corpses WHERE CorpseId={testCorpse}");
        RunDreadlochRollbackScript(connection, WorldCorpseRollbackFile);
        Require(MigrationRows() == 0 && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM information_schema.TABLES "
            + "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='world_spawn_corpses'") == 0,
            "dreadloch-corpse-empty-rollback-removes-table-and-ledger");
        Require(MigrationSmoke.Run(fixture, ["migrate", "--expected-database", DisposableSchemaDatabase.DatabaseName,
            "--acknowledge-backup", "--acknowledge-engines-stopped"], Console.Out) == 0 && MigrationRows() == 1
            && FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM world_spawn_corpses") == 0,
            "dreadloch-corpse-empty-rollback-reapply");
        Console.WriteLine("DREADLOCH_CORPSE_MIGRATION=PASS POPULATED_ROLLBACK_REFUSED=YES EMPTY_ROLLBACK_AND_REAPPLY=YES");

        long MigrationRows() => FixtureSql.Scalar(connection,
            $"SELECT COUNT(*) FROM schema_migrations WHERE MigrationName='{migration}'");
    }

}
#endif
