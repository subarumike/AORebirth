#if MISSION_CHEST_CONNECTED_TESTS
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;

static partial class ConnectedAcceptanceSmoke
{
    // Two provisioned cities share one model and identical saved positions. This
    // checks login, visibility and the native entrance separately from raids.
    public static void ValidateCities(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int model = 6010, cityA = 1909000, cityB = 1909001;
        const int orgA = 103630, orgB = 103631;
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "cities-disposable-only");
        fixture.ConfigureOwnedWorld(multiplayer: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "organizations", "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);

        string gameData = GameDataPaths.ResolveRuntimeRoot();
        DestinationsCatalog.Instance.ConfigureRoot(gameData);
        var logger = new SilentLogger();
        var data = new GameDataStore(logger, TeleportDestinationCatalog.Load(gameData, logger));
        var items = new ItemTemplateCatalog(data, logger);
        var persistence = new MySqlCharacterPersistenceDao(fixture.Open);
        var inventory = new MySqlInventoryRepository(logger, persistence);
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string overlay = Path.Combine(fixture.DirectoryPath, "city-admission");
        PortalActor Actor(int id, int city) => new(id, city, new(1160.8f, 7.532607f, 1222f),
            Side: 2, Level: 220, Expansions: 2047);
        var first = Actor(32630, cityA);
        var second = Actor(32631, cityB);
        var member = Actor(32632, cityA);
        var stale = Actor(32633, cityA);
        var former = Actor(32636, cityB);
        var residents = new[] { first, second, member };
        var actors = new[] { first, second, member, stale };
        var saved = new Dictionary<int, FixturePosition>();
        int Org(PortalActor actor) => actor == first || actor == member ? orgA : orgB;
        foreach (var actor in actors.Append(former))
        {
            SeedPortalActor(connection, password, actor, inventory, items);
            int rank = actor == first || actor == second ? 0 : 1;
            foreach (var (stat, value) in new[] { (CharacterStat.Clan, Org(actor)), (CharacterStat.ClanLevel, rank) })
                FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{actor.Id},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "cities-ordinary-character");
        }
        foreach (var owner in new[] { first, second })
        {
            FixtureSql.Execute(connection, $"INSERT INTO organizations (Id,Creation,Name,LeaderId,GovernmentForm,CityID) VALUES ({Org(owner)},UTC_TIMESTAMP(),'CityOrg{owner.Id}',{owner.Id},1,{owner.Playfield})");
            string dir = Path.Combine(overlay, "Playfields", owner.Playfield.ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "CityHouses.json"), JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 2, PlayfieldId = owner.Playfield, ResourceId = model,
                OwnerOrganizationId = Org(owner), Houses = Array.Empty<object>()
            }));
        }

        var traveler = Actor(32634, 655) with { Source = new(3113.4f, 51.49f, 826.47f) };
        var witness = Actor(32635, 655) with { Source = new(3114f, 51.49f, 826.47f) };
        foreach (var actor in new[] { traveler, witness })
        {
            SeedPortalActor(connection, password, actor, inventory, items);
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "cities-shuttle-ordinary");
        }
        foreach (var (stat, value) in new[] { (CharacterStat.Clan, orgB), (CharacterStat.ClanLevel, 1) })
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{traveler.Id},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");

        // Multi-playfield sessions use the fixture's bounded initial and recent engine logs.
        string artifacts = Path.Combine(ArtifactRoot(), Path.GetFileName(fixture.DirectoryPath));
        int previous = 0;
        foreach (bool cold in new[] { false, true })
        {
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData, artifactDirectory: artifacts, gameDataOverride: overlay);
            Require(zone.Id != previous, "cities-distinct-zone-process");
            previous = zone.Id;
            using (var a = EnterPortalActor(fixture, password, out _, first))
            using (var b = EnterPortalActor(fixture, password, out _, second))
            using (var companion = EnterPortalActor(fixture, password, out _, member))
            {
                Check(a, first);
                Check(b, second);
                Check(companion, member);
                var ticket = Authorize(fixture, password, stale.Account, stale.Id);
                using (var rejected = new ConnectedWireClient(fixture.ZonePort))
                {
                    rejected.Send(ticket);
                    Require(rejected.AdmissionRejected(stale.Id)
                        && !rejected.Received.OfType<PlayfieldAnarchyFMessage>().Any()
                        && !rejected.Received.OfType<SimpleCharFullUpdateMessage>().Any()
                        && !rejected.Received.OfType<PlayfieldAllCitiesMessage>().Any(), "cities-stale-login-disclosed");
                }
                Require(FixtureSql.Scalar(connection, $"SELECT Online FROM characters WHERE Id={stale.Id}") == 0,
                    "cities-stale-ownership");
                WaitForTeamWorldStatus(fixture, state => residents.All(actor =>
                    state.GetProperty("leases").EnumerateArray().Any(lease =>
                        lease.GetProperty("character").GetInt32() == actor.Id && lease.GetProperty("state").GetString() == "InPlay"
                        && !lease.GetProperty("linkDead").GetBoolean() && lease.GetProperty("playfield").GetInt32() == actor.Playfield))
                    ? "resident" : null, "cities-simultaneous-world-leases");
                Observe(a, first);
                Observe(companion, member);
                Observe(b, second);
                WalkIntoCity(b, cold);
                if (!cold)
                {
                    using var admitted = EnterPortalActor(fixture, password, out _, former);
                    Check(admitted, former);
                    ChestLogout(admitted, connection, former.Id);
                }
                else
                    VerifyRemovedMember();
                ChestLogout(companion, connection, member.Id);
                ChestLogout(b, connection, second.Id);
                ChestLogout(a, connection, first.Id);
            }
            zone.Stop();
            login.Stop();
            world.Stop();
            if (!cold)
            {
                Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters WHERE Id={former.Id} AND Playfield={cityB} AND Online=0") == 1,
                    "cities-former-member-saved-inside");
                foreach (var resident in residents.Append(traveler))
                {
                    int city = resident == traveler ? cityB : resident.Playfield;
                    var location = ReadPortalPosition(connection, resident.Id, city)
                        ?? throw new FixtureFailure("cities-missing-saved-resident");
                    saved.Add(resident.Id, location);
                    Console.WriteLine($"CITY_SAVED={resident.Id} PF={city} XYZ={location.X:R},{location.Y:R},{location.Z:R}");
                    // Nobody moved after arriving on this line. Allow the precision of the stored coordinates.
                    Require(MathF.Abs(location.X - first.Source.X) < 0.01f
                        && MathF.Abs(location.Z - first.Source.Z) < 0.01f, "cities-idle-drift");
                }
                Require(persistence.LoadOrganizationId(former.Id) == orgB, "cities-former-membership");
                persistence.ClearOrganizationMembership(former.Id);
                Require(persistence.LoadOrganizationId(former.Id) == 0, "cities-former-removed");
            }
            else
                Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters WHERE Id={former.Id} AND Playfield=655 AND Online=0 AND ABS(X-3122.5)<0.1 AND ABS(Z-826)<0.1") == 1,
                    "cities-former-persisted-exit");
            foreach (var actor in actors)
                Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characters WHERE Id={actor.Id} AND Playfield={actor.Playfield} AND Online=0") == 1,
                    "cities-saved-location");
            Console.WriteLine($"CITY_ROUND={cold} MODEL={model} INSTANCES={cityA},{cityB} RESIDENTS=3 STALE=DENIED");
        }
        Console.WriteLine("CONNECTED_CITIES=PASS GM=0 SAVED_CITY=YES ORGS=2 MEMBER=YES ISOLATED=YES COLD=YES SHUTTLE=YES");

        void VerifyRemovedMember()
        {
            void Outside(ConnectedWireClient wire)
            {
                // PF6010's own walk-out is PF655 line 15, including its configured 1.5 m clearance.
                var field = wire.Received.OfType<PlayfieldAnarchyFMessage>().Single();
                var self = ReadPortalSelf(wire, former);
                Require(field.PlayfieldId1.Type == IdentityType.Playfield1 && field.PlayfieldId1.Instance == 655
                    && field.PlayfieldId2.Instance == 655 && field.Unknown4 == 0 && self.PlayfieldId == 655
                    && Near(self.Coordinates, new(3122.5f, 51.45f, 826), 0.1f)
                    && MathF.Abs(self.Coordinates.Y - 51.45f) < 0.25f
                    && !wire.Received.OfType<PlayfieldAllCitiesMessage>().Any(m => m.Identity.Instance == cityB)
                    && !wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.PlayfieldId == cityB),
                    "cities-former-exterior");
            }

            using (var moved = EnterPortalActor(fixture, password, out _, former))
                Outside(moved);
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == former.Id && lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == 655)
                ? "outside" : null, "cities-former-link-dead");
            var ticket = Authorize(fixture, password, former.Account, former.Id, awaitLoginOnlineClear: false);
            using var restored = EnterChestTicket(ticket, fixture.ZonePort);
            Outside(restored);
            ChestLogout(restored, connection, former.Id);
            Console.WriteLine($"CITY_MEMBER_REMOVED={former.Id} SAVED={cityB} EXIT=655 LINE=15 RECONNECT=YES");
        }

        void WalkIntoCity(ConnectedWireClient cityResident, bool cold)
        {
            var landed = traveler with { Playfield = cityB, Source = second.Source };
            if (cold)
            {
                using var restored = EnterPortalActor(fixture, password, out _, landed);
                Check(restored, landed);
                Observe(restored, landed);
                ChestLogout(restored, connection, landed.Id);
                return;
            }

            using var guest = EnterPortalActor(fixture, password, out _, witness);
            using var source = EnterPortalActor(fixture, password, out var ticket, traveler);
            guest.ReceiveWhileMoving();
            source.ReceiveWhileMoving();
            Require(ReadPortalSelf(source, traveler).PlayfieldId == 655
                && ReadPortalSelf(guest, witness).PlayfieldId == 655, "cities-outside");
            WaitForTeamWorldStatus(fixture, state => new[] { traveler, witness }.All(actor =>
                state.GetProperty("leases").EnumerateArray().Any(lease =>
                    lease.GetProperty("character").GetInt32() == actor.Id && lease.GetProperty("state").GetString() == "InPlay"
                    && lease.GetProperty("playfield").GetInt32() == 655))
                ? "ready" : null, "cities-shuttle-presence");

            // PF655 Door C017028F, approached from the east. The walk-in also has
            // three quest destinations. This character holds none of those quests.
            var inside = new FixturePosition(3112.1f, 51.49f, 826.47f);
            MovePortalActor(guest, witness, witness.Source);
            Thread.Sleep(TimeSpan.FromMilliseconds(350));
            MovePortalActor(guest, witness, inside);
            source.Wait<CharDCMoveMessage>(m => m.Identity == witness.Character && Near(m.Coordinates, inside, 0.1f),
                PortalPacketDeadline, trace: false);
            guest.Wait<ChatTextMessage>(m => m.Text.Contains("You need an organization", StringComparison.Ordinal),
                PortalPacketDeadline, trace: false);
            MovePortalActor(guest, witness, witness.Source);
            source.Wait<CharDCMoveMessage>(m => m.Identity == witness.Character && Near(m.Coordinates, witness.Source, 0.1f),
                PortalPacketDeadline, trace: false);
            Require(!guest.Received.OfType<N3TeleportMessage>().Any(m => m.Identity == witness.Character),
                "cities-ineligible-shuttle");

            // Both the nonmember and the org member approach solo. In all three
            // retail entries the character's final SocialStatus before zoning is 4.
            Require(source.Received.OfType<StatMessage>().Where(m => m.Identity == traveler.Character)
                .SelectMany(m => m.Stats).Any(stat => stat.Value1 == CharacterStat.SocialStatus && stat.Value2 == 4),
                "cities-solo-status");
            MovePortalActor(source, traveler, inside);
            var teleport = source.Wait<N3TeleportMessage>(m => m.Identity == traveler.Character, PortalPacketDeadline, trace: false);
            Require(teleport.Playfield.Type == IdentityType.PlayfieldDoor && teleport.Playfield.Instance == model
                && teleport.GameServerId == 0 && teleport.SgId == orgB && teleport.ChangePlayfield.Type == IdentityType.Playfield2
                && teleport.ChangePlayfield.Instance == cityB && teleport.Playfield2.Type == IdentityType.Playfield3
                && teleport.Playfield2.Instance == ((1 << 16) | model) && Near(teleport.Destination, inside, 0.15f)
                && teleport.Payload.SequenceEqual(new byte[] { 0x3f, 0, 0, 0, 0, 0, 0, 0 }), "cities-shuttle-route");
            var redirect = source.Wait<ZoneRedirectionMessage>(timeout: PortalPacketDeadline, trace: false);
            Require(IPAddress.IsLoopback(redirect.ServerIpAddress) && redirect.ServerPort == fixture.ZonePort
                && source.Received.OfType<N3TeleportMessage>().Count(m => m.Identity == traveler.Character) == 1,
                "cities-single-redirect");
            source.Dispose();
            using var arrival = EnterChestTicket(ticket, redirect.ServerPort);
            Check(arrival, landed);
            var self = ReadPortalSelf(arrival, landed);
            Require(MathF.Abs(self.Coordinates.Y - landed.Source.Y) < 0.1f, "cities-shuttle-floor");
            Observe(arrival, landed);
            cityResident.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == landed.Character, PortalPacketDeadline, trace: false);
            Console.WriteLine($"CITY_WALKIN={traveler.Id} FROM=655 TO={cityB} MODEL={model} X={self.Coordinates.X:R} Y={self.Coordinates.Y:R} Z={self.Coordinates.Z:R}");
            ChestLogout(arrival, connection, landed.Id);
            ChestLogout(guest, connection, witness.Id);
        }

        void Check(ConnectedWireClient client, PortalActor actor)
        {
            client.ReceiveWhileMoving();
            var field = client.Received.OfType<PlayfieldAnarchyFMessage>().Single();
            var self = ReadPortalSelf(client, actor);
            Console.WriteLine($"CITY_ACTOR={actor.Id} MODEL={field.PlayfieldId1.Instance} CITY={field.PlayfieldId2.Instance} ORG={field.Unknown4} SELF={self.PlayfieldId}");
            Require(field.PlayfieldId1.Type == IdentityType.PlayfieldDoor && field.PlayfieldId1.Instance == model
                && field.PlayfieldId2.Type == IdentityType.Playfield2 && field.PlayfieldId2.Instance == actor.Playfield
                && field.Identity == field.PlayfieldId2 && field.Unknown3 == 0 && field.Unknown4 == Org(actor)
                && field.PlayfieldX == -1 && field.PlayfieldZ == -1 && field.GeneratorPayload is { Length: 80 } generator
                && BinaryPrimitives.ReadInt32BigEndian(generator) == (int)IdentityType.PrivatePlayfieldGenerator
                && BinaryPrimitives.ReadInt32BigEndian(generator.AsSpan(16)) == 3, "cities-generated-instance");
            var houses = client.Received.OfType<PlayfieldAllCitiesMessage>().Single();
            Console.WriteLine($"CITY_ROSTER={actor.Id} PF={houses.Identity.Type}/{houses.Identity.Instance} BYTES={houses.Payload?.Length ?? 0} XYZ={self.Coordinates.X:R},{self.Coordinates.Y:R},{self.Coordinates.Z:R}");
            Require(houses.Identity == field.Identity, "cities-roster-identity");
            Require(houses.Payload is not { Length: > 0 }, "cities-empty-roster");
            Require(self.PlayfieldId == actor.Playfield, "cities-self-playfield");
            Require(Near(self.Coordinates, actor.Source, 0.1f), "cities-self-location");
            if (saved.TryGetValue(actor.Id, out var previous))
                Require(Near(self.Coordinates, previous, 0.1f), "cities-restored-location");
            client.Send(new LookAtMessage { Identity = actor.Character, Target = actor.Character, ReturnInfo = 0 }, actor.Id);
            var info = client.Wait<InfoPacketMessage>(m => m.Identity == actor.Character, trace: false);
            Require(info.Type == InfoPacketType.CharacterOrg && info.Info is CharacterInfoPacket org
                && org.OrganizationId == Org(actor) && org.CityPlayfieldId == actor.Playfield, "cities-member-inspect");
        }

        void Observe(ConnectedWireClient client, PortalActor actor)
        {
            _ = client.ObserveFor(TimeSpan.FromMilliseconds(500)).Count();
            var visible = client.Received.OfType<SimpleCharFullUpdateMessage>().Select(m => m.Identity).ToHashSet();
            foreach (var other in actors)
                Require(visible.Contains(other.Character) == (other != stale && other.Playfield == actor.Playfield),
                    $"cities-visibility-{actor.Id}-{other.Id}");
        }
    }
}
#endif
