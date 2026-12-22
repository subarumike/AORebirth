using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using AORebirth.Core.Encryption;
using AORebirth.Database.Domain.Characters;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Quests;
using NavPoint = System.Numerics.Vector3;

static partial class ConnectedAcceptanceSmoke
{
    const int ArrivalHall = 4604;
    const string RexObjective = "Terminate 5 Malfunctioning Cleaning Robots";

    sealed record AreteCharacter(string Account, string Name, int Profession, int Id);

    static void ValidateCanonicalArete(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection, string gameDataRoot)
    {
        string artifacts = Path.Combine(RepositoryRoot(), ".local", "arete-acceptance", fixture.FixtureId);
        Directory.CreateDirectory(artifacts);
        Console.WriteLine("CONNECTED_ARETE_ARTIFACTS=" + artifacts);

        var config = XDocument.Load(fixture.ConfigPath);
        config.Root!.SetElementValue("LoginPort", fixture.LoginPort);
        config.Save(fixture.ConfigPath);
        string? scenario = Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_SCENARIO");
        bool splitPaid = scenario == "paid-split";
        bool paidScenario = scenario == "paid" || splitPaid;
        fixture.ConfigureOwnedWorld(multiplayer: scenario is "team" or "story-team" || splitPaid);

        using var packageData = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(gameDataRoot, "StartPackages.json")));
        var packages = packageData.RootElement.GetProperty("packages").EnumerateArray()
            .ToDictionary(package => package.GetProperty("professionId").GetInt32(), package => package.GetProperty("items"));
        var professions = packages.Keys.Order().ToArray();
        Require(professions.Length == 14, "arete-fourteen-professions");
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_PROFESSION") is { } selected)
        {
            var restricted = new List<int>();
            foreach (string value in selected.Split(',', StringSplitOptions.TrimEntries))
            {
                Require(int.TryParse(value, out int profession) && professions.Contains(profession)
                    && !restricted.Contains(profession), "arete-profession-scope");
                restricted.Add(profession);
            }
            professions = restricted.Order().ToArray();
        }
        Require(NavMeshPathfinder.TryLoad(gameDataRoot, ArrivalHall, out var hallNavigation, out _),
            "arete-arrival-hall-navigation");
        Require(NavMeshPathfinder.TryLoad(gameDataRoot, AretePlayfield, out var areteNavigation, out _),
            "arete-zone-navigation");
        bool supportedScenario = scenario is null or "story" or "intro" or "marcus" or "paid" or "insurance"
            || ((scenario is "rex" or "technology" or "reward-reconnect" || splitPaid) && professions.SequenceEqual([1]));
#if MISSION_CHEST_CONNECTED_TESTS
        supportedScenario |= scenario == "team" && (professions.SequenceEqual([1, 2]) || professions.SequenceEqual([1, 2, 3]));
        supportedScenario |= scenario == "story-team" && professions.Length == 2;
#endif
        Require(supportedScenario, "arete-extra-scenario-profession-scope");
        int? advanceProfession = null;
        if (Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_ADVANCE_PROFESSION") is { } selectedAdvance)
        {
            int.TryParse(selectedAdvance, out int profession);
            Require(scenario == "story-team" && professions.Contains(profession), "arete-advanced-story-profession-scope");
            advanceProfession = profession;
            Console.WriteLine($"CONNECTED_ARETE_ADVANCED_STORY_SCOPE PROFESSION={profession}");
        }
        var players = new List<AreteCharacter>();
        var storyFailures = new List<int>();
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        foreach (int profession in professions)
        {
            string account = "aretecheck" + profession;
            string name = "Ascender" + (char)('a' + profession);
            using var insert = new MySqlCommand(
                "INSERT INTO login (CreationDate,Email,FirstName,LastName,Username,Password,AllowedCharacters,Flags,AccountFlags,Expansions,GM)"
                + " VALUES ('2026-10-24','fixture@invalid','','',@account,@password,6,0,0,2047,0)", connection);
            insert.Parameters.AddWithValue("@account", account);
            insert.Parameters.AddWithValue("@password", PasswordHash.CreateHash(password));
            insert.ExecuteNonQuery();
            players.Add(new(account, name, profession, 0));
        }

        var inventory = new MySqlInventoryRepository(new SilentLogger(),
            new MySqlCharacterPersistenceDao(() => fixture.Open()));
        using (var world = Start(worldBinary, world: true))
        using (var login = Start(loginBinary, login: true))
        using (var zone = Start(zoneBinary))
        {
            for (int i = 0; i < players.Count; i++)
            {
                var player = players[i];
                using (var creator = OpenAuthenticatedLogin(fixture, password, player.Account, out var empty))
                {
                    Require(empty.Characters.Length == 0, "arete-creation-account-must-be-empty");
                    creator.Send(new CreateCharacterMessage
                    {
                        Unknown1 = new byte[49], Name = player.Name, Breed = Breed.Solitus, Gender = Gender.Male,
                        Profession = (Profession)player.Profession, Level = 1, AreaName = "Rubi-Ka",
                        HeadMesh = 40107, MonsterScale = 100, Fatness = Fatness.Normal, StarterArea = StarterArea.RubiKa
                    });
                    player = player with { Id = creator.Wait<CharacterCreatedMessage>().CharacterId };
                    Require(player.Id > 0, "arete-creation-result-id");
                    players[i] = player;
                }
                Require(StoredPlayfield(player.Id) == ArrivalHall, "arete-created-in-arrival-hall");
                VerifyPackage(player);

                ZoneLoginMessage ticket;
                using (var hall = EnterChest(fixture, password, out ticket, player.Account, player.Id))
                    FollowArrivalHallGuide(hall, player);
                using (var arete = EnterChestTicket(fixture, ticket))
                {
                    var rex = FindAreteActor(arete, "Rex Larsson");
                    WalkArete(arete, player.Id, areteNavigation!, PlayerCoordinates(arete, player.Id), rex.Coordinates);
                    OpenAreteDialogue(arete, player.Id, rex.Identity);
                    AnswerAreteDialogue(arete, player.Id, rex.Identity, "telling you any of my secrets");
                    AnswerAreteDialogue(arete, player.Id, rex.Identity, "Tell me who to talk to");
                    AnswerAreteDialogue(arete, player.Id, rex.Identity, "I'll do it if you promise");
                    RequireRexJournal(arete);
                    ChestLogout(arete, connection, player.Id);
                }
                Require(StoredPlayfield(player.Id) == AretePlayfield, "arete-arrival-durable-playfield");
                Console.WriteLine($"CONNECTED_ARETE_PROFESSION=PASS ID={player.Profession} CREATION=PASS PACKAGE=PASS ARRIVAL=PASS REX_QUEST=PASS");
                if (paidScenario) VerifyPaidDeparture(player);
            }
            zone.Stop();
            login.Stop();
            world.Stop();
        }
        if (paidScenario)
        {
            if (splitPaid) VerifyColdPaidArrival(players.Single());
            Console.WriteLine($"CONNECTED_ARETE_PAID_ROUTE=PASS CHARACTERS={players.Count} CONNECTION=LOOPBACK");
            return;
        }

        bool coldDatabase = Environment.GetEnvironmentVariable("AO_REBIRTH_CONNECTED_ARETE_RESTART_DB") == "1";
        if (coldDatabase) RestartDatabase();
        AreteMarcusState? rewardCheckpoint = null;

        using (var world = Start(worldBinary, world: true))
        using (var login = Start(loginBinary, login: true))
        using (var zone = Start(zoneBinary))
        {
            foreach (var player in players)
            {
                using var restored = EnterChest(fixture, password, out var restoredTicket, player.Account, player.Id,
                    observeCorpsePrefixes: scenario is "story" or "story-team" or "intro" or "marcus" or "insurance"
                        or "technology" or "reward-reconnect");
                RequireRexJournal(restored);
                VerifyPackage(player);
                Require(StoredPlayfield(player.Id) == AretePlayfield, "arete-reconnect-durable-playfield");
                if (coldDatabase)
                    Console.WriteLine($"CONNECTED_ARETE_COLD_MYSQL_RESTORE=PASS PROFESSION={player.Profession} PACKAGE=PASS JOURNAL=PASS");
                var reward = scenario == "rex" ? CompleteConnectedRex(restored, player, areteNavigation!, connection, inventory) : default;
                if (scenario == "technology")
                {
                    restored.ReceiveWhileMoving();
                    new ConnectedAreteJourney(restored, player, areteNavigation!, connection, inventory, gameDataRoot)
                        .VerifyTechnologyPurchases();
                    ChestLogout(restored, connection, player.Id);
                    continue;
                }
                if (scenario == "reward-reconnect")
                {
                    VerifyConnectedMarcusRewardReconnect(restored, player, fixture, password, areteNavigation!,
                        connection, inventory, gameDataRoot);
                    rewardCheckpoint = ReadMarcusState(connection, inventory, player.Id);
                    continue;
                }
                if (scenario == "insurance")
                {
                    restored.ReceiveWhileMoving();
                    var advancing = new ConnectedAreteJourney(restored, player, areteNavigation!, connection, inventory, gameDataRoot);
                    var savePoint = advancing.ThroughInsuranceSave();
                    using var renewed = RestoreAreteCheckpoint(restored, player, fixture, password, connection, inventory,
                        "Patrick's Insurance Demonstration", disconnect: false, out _);
                    var recovered = new ConnectedAreteJourney(renewed, player, areteNavigation!, connection, inventory, gameDataRoot);
                    recovered.ObservePatrickDeathAndRecovery(savePoint);
                    ChestLogout(renewed, connection, player.Id);
                    continue;
                }
                if (scenario is "story" or "story-team" or "intro" or "marcus")
                {
                    string scope = advanceProfession != null && advanceProfession != player.Profession ? "support" : scenario;
                    try { VerifyStory(restored, restoredTicket, player, scope); }
                    catch (FixtureFailure failure)
                    {
                        storyFailures.Add(player.Profession);
                        Console.WriteLine($"CONNECTED_ARETE_STORY_STAGE=FAIL PROFESSION={player.Profession} FAILURE={failure.Message}");
                        Console.WriteLine(failure.StackTrace);
                    }
                    continue;
                }
                ChestLogout(restored, connection, player.Id);
                if (scenario == "rex")
                {
                    long Stat(CharacterStat stat) => FixtureSql.Scalar(connection,
                        $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={player.Id} AND StatId={(int)stat}");
                    Require(Stat(CharacterStat.Cash) == reward.Cash && Stat(CharacterStat.XP) == reward.Experience,
                        "arete-rex-repeated-request-durable-rewards");
                }
            }
#if MISSION_CHEST_CONNECTED_TESTS
            if (scenario == "team")
                VerifyConnectedAreteTeam(fixture, password, players, areteNavigation!, connection, inventory, zone.Name);
            int? journeyScope = advanceProfession;
            int? linkDeadProfession = null;
            bool teamReady = storyFailures.Count == 0;
            if (scenario == "story-team" && journeyScope == null && storyFailures.Count == 1
                && players.All(player => StoredPlayfield(player.Id) == AretePlayfield))
            {
                journeyScope = players.Single(player => !storyFailures.Contains(player.Profession)).Profession;
                linkDeadProfession = storyFailures[0];
                teamReady = true;
                Console.WriteLine($"CONNECTED_ARETE_TEAM_STORY_REMAINING PROFESSION={journeyScope}");
            }
            if (scenario == "story-team" && teamReady)
                VerifyConnectedAreteStoryTeam(fixture, password, players, areteNavigation!, connection, inventory,
                    gameDataRoot, zone.Name, journeyScope, linkDeadProfession, (wire, player) =>
                    {
                        if (journeyScope == null || journeyScope == player.Profession)
                            AdvanceAfterBill(wire, player);
                    });
#endif
            zone.Stop();
            login.Stop();
            world.Stop();
        }
        if (rewardCheckpoint is { } checkpoint)
        {
            RestartDatabase();
            using var world = Start(worldBinary, world: true);
            using var login = Start(loginBinary, login: true);
            using var zone = Start(zoneBinary);
            var player = players.Single();
            using var coldWire = EnterChest(fixture, password, out _, player.Account, player.Id);
            RequireJournal(coldWire, "Talk to Flint Novak");
            var character = coldWire.Received.OfType<FullCharacterMessage>().Single(message => message.Identity == ChestCharacter(player.Id));
            var current = ReadMarcusState(connection, inventory, player.Id);
            Require(MatchesCheckpoint(current)
                && DistanceSquared(current.Position, PlayerCoordinates(coldWire, player.Id)) <= 0.04f
                && character.InventorySlots.Count(item => item.ItemLowId == 296569 && item.Identity.Instance == current.Handoff) == 1
                && character.InventorySlots.All(item => item.ItemLowId != 296780),
                "arete-marcus-cold-reward-checkpoint");
            ChestLogout(coldWire, connection, player.Id);
            Require(MatchesCheckpoint(ReadMarcusState(connection, inventory, player.Id)), "arete-marcus-cold-durable-checkpoint");
            zone.Stop();
            login.Stop();
            world.Stop();
            Console.WriteLine($"CONNECTED_ARETE_MARCUS_COLD_RESTORE=PASS PROFESSION={player.Profession} "
                + "MYSQL=RESTARTED ENGINES=RESTARTED JOURNAL=FLINT INVENTORY=PASS CASH_XP_LEVEL=PASS");

            bool MatchesCheckpoint(AreteMarcusState state) => state.Playfield == AretePlayfield
                && DistanceSquared(state.Position, checkpoint.Position) <= 0.04f
                && (state with { Position = checkpoint.Position }) == checkpoint;
        }
        Require(storyFailures.Count == 0, "arete-story-failed-professions-" + string.Join(",", storyFailures));
        Console.WriteLine($"CONNECTED_ARETE_CANONICAL=PASS PROFESSIONS={players.Count} REX_ACCEPTANCE={players.Count} COLD_ENGINE_RESTORE={players.Count} CONNECTION=LOOPBACK ORIGINAL_CLIENT=NOT_EXERCISED");

        void FollowArrivalHallGuide(ConnectedWireClient hall, AreteCharacter player)
        {
            Vector3 position = WalkArete(hall, player.Id, hallNavigation!, PlayerCoordinates(hall, player.Id),
                new Vector3 { X = 195, Y = 1.2326086f, Z = 162.1f });
            var guide = FindAreteActor(hall, "Neutral Observer");
            WalkArete(hall, player.Id, hallNavigation!, position, guide.Coordinates);
            OpenAreteDialogue(hall, player.Id, guide.Identity);
            AnswerAreteDialogue(hall, player.Id, guide.Identity, "Take me to Arete Landing");
            var hop = hall.Wait<N3TeleportMessage>(message => message.ChangePlayfield.Instance == AretePlayfield);
            Require(Math.Abs(hop.Destination.X - 3609.1f) < 0.02f && Math.Abs(hop.Destination.Z - 786.8f) < 0.02f,
                "arete-arrival-native-landing");
            RequireOwnedRedirect(hall);
        }

        void RequireOwnedRedirect(ConnectedWireClient wire)
        {
            var endpoint = wire.Wait<ZoneRedirectionMessage>();
            Require(endpoint.ServerIpAddress.Equals(IPAddress.Loopback) && endpoint.ServerPort == fixture.ZonePort,
                "arete-arrival-owned-endpoint");
        }

        void VerifyStory(ConnectedWireClient first, ZoneLoginMessage ticket, AreteCharacter player, string scope)
        {
            try { VerifyStoryFromRex(first, player, scope); }
            catch (FixtureFailure failure) when (failure.Message.StartsWith($"arete-journey-unexpected-zone field={ArrivalHall} ",
                StringComparison.Ordinal) && FixtureSql.Scalar(connection,
                    $"SELECT State FROM characterquests WHERE CharacterId={player.Id} AND QuestId='B18C'") == (int)QuestState.Active)
            {
                RequireOwnedRedirect(first);
                first.Dispose();
                long creditedKills = RexKills();
                using (var hall = EnterChestTicket(fixture, ticket))
                {
                    RequireRexJournal(hall);
                    Require(DistanceSquared(PlayerCoordinates(hall, player.Id), new Vector3(204.6f, 1f, 257.5f)) <= 1f,
                        "arete-rex-death-arrival-hall-spawn");
                    ChestLogout(hall, connection, player.Id);
                }
                Require(StoredPlayfield(player.Id) == ArrivalHall && RexKills() == creditedKills,
                    "arete-rex-death-arrival-hall-restored");
                using (var hall = EnterChest(fixture, password, out ticket, player.Account, player.Id))
                {
                    RequireRexJournal(hall);
                    FollowArrivalHallGuide(hall, player);
                }
                using var landing = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
                RequireRexJournal(landing);
                Require(RexKills() == creditedKills, "arete-rex-death-retained-kills");
                Console.WriteLine($"CONNECTED_ARETE_REX_UNSAVED_RECOVERY=PASS PROFESSION={player.Profession} KILL_COUNT={creditedKills}");
                VerifyStoryFromRex(landing, player, scope);
            }

            long RexKills() => FixtureSql.Scalar(connection,
                $"SELECT Progress FROM characterquests WHERE CharacterId={player.Id} AND QuestId='B18C'");
        }

        void VerifyStoryFromRex(ConnectedWireClient first, AreteCharacter player, string scope)
        {
            first.ReceiveWhileMoving();
            var journey = new ConnectedAreteJourney(first, player, areteNavigation!, connection, inventory, gameDataRoot);
            journey.ThroughMarcus();
            using var afterMarcus = RestoreAreteCheckpoint(first, player, fixture, password, connection, inventory,
                "Talk to Flint Novak", disconnect: false, out _);
            journey = new ConnectedAreteJourney(afterMarcus, player, areteNavigation!, connection, inventory, gameDataRoot);
            if (scope == "support") journey.PrepareStoryTeamSupport();
            if (scope is "story" or "intro") journey.ThroughBill();
            if (scope == "story-team")
            {
                journey.AcceptKneebreakerAssignment(insureJunkyard: true);
                Console.WriteLine($"CONNECTED_ARETE_BILL_DISCONNECT PROFESSION={player.Profession}");
                return;
            }
            if (scope != "story")
            {
                ChestLogout(afterMarcus, connection, player.Id);
                return;
            }
            AdvanceAfterBill(afterMarcus, player);
        }

        void AdvanceAfterBill(ConnectedWireClient prior, AreteCharacter player)
        {
            using var afterBill = RestoreAreteCheckpoint(prior, player, fixture, password, connection, inventory,
                "Talk to Stan Goodman", disconnect: true, out var ticket);
            var journey = new ConnectedAreteJourney(afterBill, player, areteNavigation!, connection, inventory, gameDataRoot);
            journey.ThroughVernon();
            if (player.Profession == (int)Profession.Shade)
                journey.ThroughShadeTutorial();
            else
                journey.ThroughStandardTutorial();
            journey.CompleteStoryAuthorization();
            journey.TravelToIcc(ticket, fixture);
            journey.VerifyStoryCompletionAfterDeparture();
            Console.WriteLine($"CONNECTED_ARETE_STORY=PASS PROFESSION={player.Profession} ICC=655");
        }

        void VerifyPaidDeparture(AreteCharacter player)
        {
            using (var unfundedWire = EnterChest(fixture, password, out _, player.Account, player.Id, observeCorpsePrefixes: true))
            {
                unfundedWire.ReceiveWhileMoving();
                var unfunded = new ConnectedAreteJourney(unfundedWire, player, areteNavigation!, connection, inventory, gameDataRoot);
                unfunded.EquipStarterWeapon();
                unfunded.ApproachHammondByRoad();
                unfunded.PayForPassage(funded: false);
                unfunded.VerifyUnauthorizedGate();
                ChestLogout(unfundedWire, connection, player.Id);
            }
            // Only the starting balance is arranged for the explicit paid-transaction case. Authorization comes from live trade.
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES "
                + $"(50000,{player.Id},{(int)CharacterStat.Cash},15000) ON DUPLICATE KEY UPDATE StatValue=15000");
            using var funded = EnterChest(fixture, password, out var ticket, player.Account, player.Id, observeCorpsePrefixes: true);
            funded.ReceiveWhileMoving();
            var paid = new ConnectedAreteJourney(funded, player, areteNavigation!, connection, inventory, gameDataRoot);
            paid.PayForPassage(funded: true);
            using var iccZone = splitPaid ? new ConnectedEngineProcess(zoneBinary, login: false, fixture, gameDataRoot,
                zonePort: fixture.SecondZonePort, instanceName: "arete-icc-destination", artifactDirectory: artifacts,
                retainOutput: KeepArrivalEvidence) : null;
            paid.TravelToIcc(ticket, fixture, expectedPort: iccZone?.Port);
            if (iccZone != null)
            {
                iccZone.Stop();
                Console.WriteLine("CONNECTED_ARETE_CROSS_INSTANCE_TRANSFER=PASS SOURCE=ARETE DESTINATION=ICC");
            }
        }

        void VerifyColdPaidArrival(AreteCharacter player)
        {
            int owner = player.Id;
            var beforeItems = Contents();
            long[] beforeStats = Stats();
            RestartDatabase();
            using var world = Start(worldBinary, world: true);
            using var login = Start(loginBinary, login: true);
            using var zone = Start(zoneBinary);
            using var coldWire = EnterChest(fixture, password, out _, player.Account, owner);
            var full = coldWire.Received.OfType<FullCharacterMessage>().Single(message => message.Identity == ChestCharacter(owner));
            Require(StoredPlayfield(owner) == 655
                && DistanceSquared(PlayerCoordinates(coldWire, owner), new Vector3(3337f, 36f, 866f)) <= 4f
                && beforeItems.All(item => full.InventorySlots.Any(slot => slot.Identity.Instance == item.InstanceId
                    && slot.Placement == item.ContainerPlacement && slot.ItemLowId == item.LowId && slot.ItemHighId == item.HighId
                    && slot.Quality == item.Quality && slot.Count == item.StackCount)),
                "arete-cold-icc-admission-and-inventory");
            ChestLogout(coldWire, connection, owner);
            Require(StoredPlayfield(owner) == 655 && beforeItems.SequenceEqual(Contents()) && beforeStats.SequenceEqual(Stats()),
                "arete-cold-icc-durable-progression");
            zone.Stop();
            login.Stop();
            world.Stop();
            Console.WriteLine($"CONNECTED_ARETE_ICC_COLD_RESTORE=PASS PROFESSION={player.Profession} PLAYFIELD=655 MYSQL=RESTARTED ENGINES=RESTARTED");

            (int InstanceId, int ContainerType, int ContainerPlacement, int LowId, int HighId, int Quality, int StackCount)[] Contents()
                => inventory.GetCarriedItems(owner).OrderBy(item => item.InstanceId).Select(item =>
                    (item.InstanceId, item.ContainerType, item.ContainerPlacement, item.LowId, item.HighId, item.Quality, (int)item.StackCount)).ToArray();

            long[] Stats() => new[] { CharacterStat.Cash, CharacterStat.XP, CharacterStat.Level, CharacterStat.MissionBits14 }
                .Select(stat => FixtureSql.Scalar(connection,
                    $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}")).ToArray();
        }

        ConnectedEngineProcess Start(string binary, bool login = false, bool world = false)
        {
            try { return StartOwned(); }
            catch (FixtureFailure failure) when (!login && !world && failure.Message == "connected-engine-exited-before-ready-zone")
            {
                // The constructor has already retired the failed process and retained its role log.
                Console.WriteLine("CONNECTED_ARETE_ZONE_STARTUP_RETRY REASON=EXIT_BEFORE_READY ATTEMPT=2");
                return StartOwned();
            }

            ConnectedEngineProcess StartOwned()
                => new(binary, login, fixture, gameDataRoot, world: world, zonePort: login || world ? null : fixture.ZonePort,
                    artifactDirectory: artifacts, retainOutput: KeepArrivalEvidence);
        }

        static bool KeepArrivalEvidence(string line)
            => line.Contains("arrived playfield", StringComparison.Ordinal)
                || line.Contains("Character snapshot character=", StringComparison.Ordinal)
                || line.Contains("ZoneLogin completed", StringComparison.Ordinal)
                || line.Contains("ZoneReconnect completed", StringComparison.Ordinal)
            || line.Contains("Player respawn character=", StringComparison.Ordinal)
            || line.Contains("Rejected CharDCMove hop character=", StringComparison.Ordinal);

        void RestartDatabase()
        {
            connection.Close();
            MySqlConnection.ClearPool(connection);
            fixture.RestartOwnedMysql();
            connection.ConnectionString = fixture.ConnectionString;
            connection.Open();
            Require(connection.Database == DisposableSchemaDatabase.DatabaseName, "arete-mysql-restart-schema");
        }

        long StoredPlayfield(int id) => FixtureSql.Scalar(connection, $"SELECT Playfield FROM characters WHERE Id={id}");

        void VerifyPackage(AreteCharacter player)
        {
            var contents = inventory.GetCarriedItems(player.Id);
            JsonElement expected = packages[player.Profession];
            Require(contents.Count == expected.GetArrayLength(), "arete-starter-inventory-count");
            foreach (var item in expected.EnumerateArray())
            {
                int slot = item.GetProperty("placement").GetInt32();
                int low = item.GetProperty("lowId").GetInt32();
                int high = item.GetProperty("highId").GetInt32();
                if (item.TryGetProperty("genderTemplates", out var variants))
                {
                    foreach (var variant in variants.EnumerateArray())
                        if (variant.GetProperty("gender").GetInt32() == (int)Gender.Male)
                            low = high = variant.GetProperty("templateId").GetInt32();
                }
                Require(contents.Any(row => row.ContainerPlacement == slot && row.LowId == low && row.HighId == high
                    && row.Quality == item.GetProperty("quality").GetInt32() && row.StackCount == item.GetProperty("count").GetInt32()),
                    $"arete-starter-inventory-profession-{player.Profession}-slot-{slot}");
            }
            Require(FixtureSql.Scalar(connection, $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={player.Id} AND StatId={(int)CharacterStat.Profession}")
                == player.Profession, "arete-profession-stored");
        }
    }

    static void RequireRexJournal(ConnectedWireClient client) => RequireJournal(client, RexObjective);

    static void RequireJournal(ConnectedWireClient client, string objective)
    {
        bool Matches(QuestFullUpdateMessage message)
            => message.Quests.Any(quest => quest.LongInfo?.StartsWith(objective, StringComparison.Ordinal) == true);
        if (!client.Received.OfType<QuestFullUpdateMessage>().Any(Matches))
            client.Wait<QuestFullUpdateMessage>(Matches);
    }

    static SimpleCharFullUpdateMessage FindAreteActor(ConnectedWireClient client, string name)
        => client.Received.OfType<SimpleCharFullUpdateMessage>().LastOrDefault(actor => actor.Name == name)
            ?? client.Wait<SimpleCharFullUpdateMessage>(actor => actor.Name == name, trace: false);

    static Vector3 PlayerCoordinates(ConnectedWireClient client, int owner)
        => client.Received.OfType<SimpleCharFullUpdateMessage>().Last(actor => actor.Identity == ChestCharacter(owner)).Coordinates;

    static Vector3 WalkArete(ConnectedWireClient client, int owner, NavMeshPathfinder navigation, Vector3 from, Vector3 target,
        float stopWithin = 2f, Func<TimeSpan, bool>? keepWalking = null)
    {
        var start = new NavPoint(from.X, from.Y, from.Z);
        var destination = new NavPoint(target.X, target.Y, target.Z);
        if (NavPoint.Distance(start, destination) <= stopWithin)
            return from;
        Require(navigation.TrySnap(destination, out var end) && NavPoint.Distance(end, destination) < 3.5f,
            "arete-walk-no-nearby-destination");
        var route = new List<NavPoint>();
        Require(navigation.TryFindPath(start, end, route) && route.Count > 0 && NavPoint.Distance(route[^1], end) < 1f,
            $"connected-arete-walk-path-missing from=({from.X:F2},{from.Y:F2},{from.Z:F2}) to=({target.X:F2},{target.Y:F2},{target.Z:F2})");

        const float stepMeters = 3f;
        const float metersPerSecond = 4f;
        foreach (NavPoint waypoint in route)
        {
            float distance = NavPoint.Distance(start, waypoint);
            int steps = (int)Math.Ceiling(distance / stepMeters);
            for (int step = 1; step <= steps; step++)
            {
                var point = NavPoint.Lerp(start, waypoint, (float)step / steps);
                var interval = TimeSpan.FromSeconds(distance / steps / metersPerSecond);
                if (keepWalking == null)
                    Thread.Sleep(interval);
                else if (!keepWalking(interval))
                    return from;
                MoveArete(client, owner, new Vector3 { X = point.X, Y = point.Y, Z = point.Z });
                if (NavPoint.Distance(point, destination) <= stopWithin)
                    return new Vector3(point.X, point.Y, point.Z);
            }
            start = waypoint;
        }
        return new Vector3 { X = start.X, Y = start.Y, Z = start.Z };
    }

    static void MoveArete(ConnectedWireClient client, int owner, Vector3 position)
        => client.Send(new CharDCMoveMessage
        {
            Identity = ChestCharacter(owner), MoveType = (byte)MovementAction.Update, Coordinates = position,
            Heading = new Quaternion { W = 1 }
        }, owner);

    static void OpenAreteDialogue(ConnectedWireClient client, int owner, Identity target)
        => client.Send(new KnuBotOpenChatWindowMessage { Identity = ChestCharacter(owner), Target = target }, owner);

    static void AnswerAreteDialogue(ConnectedWireClient client, int owner, Identity target, string fragment)
    {
        var options = client.Wait<KnuBotAnswerListMessage>(message => message.Target == target && message.DialogOptions.Any(
            option => option.Text.Contains(fragment, StringComparison.OrdinalIgnoreCase))).DialogOptions;
        int answer = Array.FindIndex(options, option => option.Text.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        client.Send(new KnuBotAnswerMessage { Identity = ChestCharacter(owner), Target = target, Answer = answer }, owner);
    }
}
