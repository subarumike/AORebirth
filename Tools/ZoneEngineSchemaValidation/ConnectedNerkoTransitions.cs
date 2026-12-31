#if MISSION_CHEST_CONNECTED_TESTS
using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.World.Contracts;
using AORebirth.World.Pathfinding;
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
    const int CentralGateway = 6013;

    sealed record GatewayTrial(CollisionRoute Route, FixturePosition Landing, FixturePosition Fallback,
        int Device = 0, Vector3? Placement = null, Vector3? Return = null)
    {
        public int Model => Route.Arguments[1];
        public bool Raid => Model == 6015;
    }

    public static void ValidateNerkoTransitions(string mode, string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "gateway-disposable-only");
        fixture.ConfigureOwnedWorld(multiplayer: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);

        bool complete = mode == "--run-connected-nerko-transitions";
        GatewayTrial[] routes = mode switch
        {
            "--run-connected-elder-hall" => [ElderGateway()],
            "--run-connected-named-appearance" => NamedGateways(),
            "--run-connected-nerko-transitions" => [ElderGateway(), .. NamedGateways()],
            _ => throw new FixtureFailure("unknown-gateway-scope")
        };
        string gameData = GameDataPaths.ResolveRuntimeRoot();
        DestinationsCatalog.Instance.ConfigureRoot(gameData);
        var logger = new SilentLogger();
        var data = new GameDataStore(logger, TeleportDestinationCatalog.Load(gameData, logger));
        var templates = new ItemTemplateCatalog(data, logger);
        var dao = new MySqlCharacterPersistenceDao(fixture.Open);
        var inventory = new MySqlInventoryRepository(logger, dao);
        var claims = new Dictionary<int, GatewayClaim>();
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var parties = new List<(GatewayTrial Site, CollisionTrial First, CollisionTrial Other, CollisionTrial Fresh)>();
        int nextId = 32110;
        using (var source = CreatePlacedTraversalWorld(CentralGateway, data.GetPlayfieldGeometry(CentralGateway),
            data, logger, templates))
        {
            foreach (var site in routes)
            {
                Require(TryFindPlacedApproach(source, site.Route, ZoneTriggerKind.TargetVicinity, out var outside,
                    out var inside, out _, out string reason), $"gateway-{site.Model}-approach-{reason}");
                CollisionTrial Seed(bool fullRaid = false)
                {
                    var lead = new PortalActor(nextId, CentralGateway, outside, Level: 220, Expansions: 2047);
                    nextId += 2;
                    IEnumerable<PortalActor> actors = [lead, lead with { Id = lead.Id + 1 }];
                    if (fullRaid)
                        actors = actors.Concat(ElderGuests(lead));
                    foreach (var actor in actors)
                    {
                        SeedPortalActor(connection, password, actor, inventory, templates);
                        if (complete)
                            PrepareGatewayFighter(connection, actor.Id, site.Raid ? outside : new(358, 311, 411));
                        Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                            "gateway-ordinary-character");
                        if (site.Raid && complete)
                            Require(FixtureSql.Scalar(connection, $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Instance={actor.Id} AND Type=50000 AND StatId={(int)CharacterStat.NPCFamily}") == 0,
                                "elder-player-family");
                    }
                    return new CollisionTrial(site.Route, lead, inside, site.Model, site.Landing);
                }
                var first = Seed(fullRaid: complete && site.Raid);
                parties.Add((site, first, complete ? Seed() : first, Seed()));
            }
        }
        data.ReleasePlayfieldCache(CentralGateway);

        int firstZone = 0;
        foreach (bool cold in new[] { false, true })
        {
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData);
            Require(!cold || zone.Id != firstZone, "gateway-distinct-zone-process");
            firstZone = zone.Id;
            foreach (var (site, first, other, fresh) in parties)
            {
                if (cold)
                {
                    // The former resident must not enter a stale slot, even after a new Zone starts.
                    var former = first.Actor with { Id = first.Actor.Id + 1 };
                    using var restored = EnterPortalActor(fixture, password, out _, former);
                    CheckGatewayExterior(restored, former, site.Fallback);
                    if (complete)
                    {
                        claims[site.Model].CheckLogin(restored, dao, "cold-restart");
                        if (site.Raid)
                            GatewayParty.CheckElderLock(restored, former);
                    }
                    ChestLogout(restored, connection, former.Id);
                    Console.WriteLine($"GATEWAY_COLD_FALLBACK={site.Model} CHARACTER={former.Id}");
                }
                using var primary = new GatewayParty(site, cold ? fresh : first, fixture, password);
                primary.Enter(cold ? "cold-restart" : "arrival", fullRaid: !cold && complete && site.Raid);
                if (!cold)
                {
                    primary.Reconnect();
                    if (complete)
                    {
                        using var parallel = new GatewayParty(site, other, fixture, password);
                        parallel.Enter("independent");
                        primary.CheckSeparate(parallel);
                        if (site.Raid)
                        {
                            primary.AdmitLateMembers(parallel);
                            parallel.WipeAndReenter(primary);
                            claims.Add(site.Model, primary.CompleteElderEncounter(parallel, gameData, templates, dao));
                        }
                        else
                            claims.Add(site.Model, primary.CompleteEncounter(parallel, gameData, templates, dao));
                        parallel.Logout(connection);
                    }
                }
                primary.Logout(connection, expectSavedInstance: !cold);
            }
            zone.Stop();
            login.Stop();
            world.Stop();
        }
        if (complete || mode == "--run-connected-elder-hall")
            Console.WriteLine("CONNECTED_ELDER_HALL=PASS GM=0 ENTRY=6013->6015 RECONNECT=YES COLD_RESTART=YES");
        if (complete || mode == "--run-connected-named-appearance")
            Console.WriteLine("CONNECTED_NAMED_APPEARANCE=PASS GM=0 TEAM=YES ENTRY=6013->6061,6013->6017 RECONNECT=YES COLD_RESTART=YES");
        if (complete)
            Console.WriteLine("CONNECTED_NERKO_TRANSITIONS=PASS GM=0 TWO_TEAMS=YES TWO_RAIDS=YES");
    }

    static IEnumerable<PortalActor> ElderGuests(PortalActor leader)
        // Exercise the level boundary of the completion effect within a normal raid.
        => Enumerable.Range(100, 10).Select(offset => leader with
            { Id = leader.Id + offset, Level = offset == 109 ? 209 : leader.Level });

    // Only offline, disposable character stats. All entry, damage, death, item and transfer actions run in Zone.
    static void PrepareGatewayFighter(MySqlConnection connection, int owner, FixturePosition save)
    {
        (CharacterStat, int)[] stats =
        [
            (CharacterStat.BodyDevelopment, 3_000_000), (CharacterStat.Health, 8_000_000),
            (CharacterStat.MartialArts, 5000), (CharacterStat.PhysicalInit, 2000),
            (CharacterStat.MeleeDamageModifier, 5_000_000), (CharacterStat.DMSModifier, 100_000),
            (CharacterStat.ResurrectDest, CentralGateway), (CharacterStat.SavePointX, (int)MathF.Round(save.X * 100)),
            (CharacterStat.SavePointY, (int)MathF.Round(save.Y * 100)), (CharacterStat.SavePointZ, (int)MathF.Round(save.Z * 100))
        ];
        foreach (var (stat, value) in stats)
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
    }

    static void CheckGatewayExterior(ConnectedWireClient wire, PortalActor actor, FixturePosition target, float heightTolerance = 0.05f)
    {
        var self = ReadPortalSelf(wire, actor);
        var field = wire.Received.OfType<PlayfieldAnarchyFMessage>().Last();
        Console.WriteLine($"GATEWAY_EXTERIOR={actor.Id} INSTANCE={self.PlayfieldId} XYZ={self.Coordinates.X:R},{self.Coordinates.Y:R},{self.Coordinates.Z:R}");
        Require(self.PlayfieldId == CentralGateway && field.PlayfieldId2.Instance == CentralGateway
            && field.PlayfieldId1.Type == IdentityType.Playfield1 && field.PlayfieldId1.Instance == CentralGateway
            && field.PlayfieldX == 100000 && field.PlayfieldZ == 100000
            && Near(self.Coordinates, target, 0.03f) && Math.Abs(self.Coordinates.Y - target.Y) < heightTolerance
            && DistanceSquared(field.CharacterCoordinates, self.Coordinates) < 0.01f, "gateway-exterior-location");
    }

    sealed partial class GatewayParty(GatewayTrial site, CollisionTrial trial, DisposableSchemaDatabase fixture,
        string password) : IDisposable
    {
        readonly PortalActor lead = trial.Actor;
        readonly PortalActor mate = trial.Actor with { Id = trial.Actor.Id + 1 };
        ConnectedWireClient leader = null!, peer = null!;
        ZoneLoginMessage ticket = null!, mateTicket = null!;
        ConnectedFullCharacterRaid? raid;
        int instance;
        SimpleCharFullUpdateMessage boss = null!;

        sealed class Guest(PortalActor actor, ZoneLoginMessage ticket, ConnectedWireClient wire)
        {
            public readonly PortalActor Actor = actor;
            public readonly ZoneLoginMessage Ticket = ticket;
            public ConnectedWireClient Wire = wire;
        }

        readonly List<Guest> guests = [];

        ConnectedFullCharacterRaid ElderRoster(int subgroup)
        {
            var roster = new[] { lead, mate }.Concat(guests.Select(g => g.Actor))
                .Select((actor, index) => (actor.Id, $"PortalFixture{actor.Id}", index / 6)).ToArray();
            // Subgroup one has no ordinary team leader in the v26 header.
            return new ConnectedFullCharacterRaid(subgroup == 0 ? lead.Character : Identity.None, subgroup,
                roster, memberLevel: lead.Level,
                levels: guests.ToDictionary(g => g.Actor.Id, g => g.Actor.Level));
        }

        void FormElderRaid()
        {
            foreach (var actor in ElderGuests(lead))
            {
                var wire = EnterPortalActor(fixture, password, out var auth, actor);
                guests.Add(new Guest(actor, auth, wire));
                WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                    lease.GetProperty("character").GetInt32() == actor.Id
                    && lease.GetProperty("name").GetString() == $"PortalFixture{actor.Id}"
                    && lease.GetProperty("state").GetString() == "InPlay"
                    && lease.GetProperty("playfield").GetInt32() == CentralGateway)
                    ? "ready" : null, "elder-guest-presence");
                InvitePortalActor(leader, lead, wire, actor);
            }

            // Leave while outside. A former invite must not authorize a later crossing.
            var last = guests[^1];
            last.Wire.Send(new CharacterActionMessage { Identity = last.Actor.Character,
                Action = CharacterActionType.LeaveTeam }, last.Actor.Id);
            leader.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.TeamMemberLeft
                && m.Target == last.Actor.Character, PortalPacketDeadline);
            DeniedApproach(last.Wire, last.Actor, leader, "former-member");
            InvitePortalActor(leader, lead, last.Wire, last.Actor);
            Console.WriteLine($"ELDER_MEMBERSHIP=REJOINED CHARACTER={last.Actor.Id}");
        }

        public void AdmitLateMembers(GatewayParty other)
        {
            Require(site.Raid && guests.Count == 10, "elder-roster");
            for (int i = 0; i < guests.Count; i++)
            {
                var guest = guests[i];
                guest.Wire = Cross(guest.Wire, guest.Actor, guest.Ticket, ElderRoster((i + 2) / 6));
                if (!guest.Wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == boss.Identity))
                    guest.Wire.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == boss.Identity, PortalPacketDeadline, trace: false);
                Require(!guest.Wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == other.boss.Identity),
                    "elder-guest-other-instance");
            }
            var ids = guests.Select(g => g.Actor.Id).Append(lead.Id).Append(mate.Id).ToHashSet();
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray()
                .Where(lease => lease.GetProperty("state").GetString() == "InPlay"
                    && !lease.GetProperty("linkDead").GetBoolean() && lease.GetProperty("playfield").GetInt32() == instance)
                .Select(lease => lease.GetProperty("character").GetInt32()).ToHashSet().SetEquals(ids)
                ? "resident" : null, "elder-raid-residents");
            Drain(other.leader);
            Require(!other.leader.Received.OfType<SimpleCharFullUpdateMessage>()
                .Any(m => ids.Contains(m.Identity.Instance)), "elder-late-arrival-leak");
            Console.WriteLine($"ELDER_ADMITTED={ids.Count} INSTANCE={instance} SUBGROUPS=6,6 LAST={guests[^1].Actor.Id}");
        }

        public void WipeAndReenter(GatewayParty occupied)
        {
            // Exercise the ordinary death, transfer and vacancy paths in the parallel raid.
            // This is a controlled wipe at the entrance, not an assertion about a combat timer.
            int emptied = instance;
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("playfields").EnumerateArray()
                .Any(p => p.GetProperty("playfield").GetInt32() == emptied) ? "assigned" : null,
                "elder-missing-world-assignment");
            var priorSpirit = boss.Identity;
            var players = new[] { (Wire: leader, Actor: lead), (Wire: peer, Actor: mate) };
            foreach (var (wire, actor) in players)
                wire.Send(new ChatCmdMessage { Identity = actor.Character, Target = Identity.None, Command = "terminate" }, actor.Id);
            foreach (var (wire, actor) in players)
            {
                wire.Wait<ChatTextMessage>(m => m.Text.Contains("Self termination started", StringComparison.Ordinal), trace: false);
                wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == actor.Character,
                    TimeSpan.FromSeconds(90), trace: false);
            }
            leader = Follow(leader, ticket, raid);
            peer = Follow(peer, mateTicket, raid);
            CheckGatewayExterior(leader, lead, lead.Source);
            CheckGatewayExterior(peer, mate, mate.Source);
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray()
                .All(lease => lease.GetProperty("playfield").GetInt32() != emptied)
                ? "vacant" : null, "elder-wipe-vacancy");

            // Like the workshop return, the first trigger sample after zone grace
            // adopts existing overlaps. Stay outside until both sessions are ready
            // and the maximum four-second grace plus a simulation tick has elapsed.
            WaitForGatewayPresence();
            var exterior = System.Diagnostics.Stopwatch.StartNew();
            Thread.Sleep(TimeSpan.FromSeconds(4.5));
            foreach (var (wire, actor) in new[] { (leader, lead), (peer, mate) })
            {
                wire.Send(new CharacterActionMessage { Identity = actor.Character, Target = actor.Character,
                    Action = CharacterActionType.InfoRequest }, actor.Id);
                wire.Wait<InfoPacketMessage>(m => m.Identity == actor.Character, PortalPacketDeadline, trace: false);
                Require(!wire.Received.Any(m => m is N3TeleportMessage or ZoneRedirectionMessage),
                    "elder-premature-reentry");
            }
            Console.WriteLine($"ELDER_EXTERIOR_READY={lead.Id},{mate.Id} ELAPSED_MS={exterior.ElapsedMilliseconds}");

            instance = 0;
            leader = Cross(leader, lead, ticket);
            peer = Cross(peer, mate, mateTicket);
            Observe("after-wipe");
            Require(instance != emptied && priorSpirit != boss.Identity, "elder-vacant-instance-reused");
            CheckSeparate(occupied);
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("playfields").EnumerateArray()
                .All(p => p.GetProperty("playfield").GetInt32() != emptied) ? "released" : null,
                "elder-wiped-assignment-not-released", TimeSpan.FromSeconds(75));
            Console.WriteLine($"ELDER_WIPE={emptied} REENTERED={instance} NEW_SPIRIT={boss.Identity.Instance}");
        }

        void WaitForGatewayPresence()
        {
            var actors = new[] { lead, mate };
            WaitForTeamWorldStatus(fixture, state => actors.All(actor =>
                state.GetProperty("leases").EnumerateArray().Any(lease =>
                    lease.GetProperty("character").GetInt32() == actor.Id
                    && lease.GetProperty("name").GetString() == $"PortalFixture{actor.Id}"
                    && lease.GetProperty("state").GetString() == "InPlay"
                    && lease.GetProperty("playfield").GetInt32() == CentralGateway))
                    ? "ready" : null, "gateway-team-presence");
        }

        public void Enter(string phase, bool fullRaid = false)
        {
            peer = EnterPortalActor(fixture, password, out mateTicket, mate);
            leader = EnterPortalActor(fixture, password, out ticket, lead);
            Require(ReadPortalSelf(leader, lead).PlayfieldId == CentralGateway
                && ReadPortalSelf(peer, mate).PlayfieldId == CentralGateway, "gateway-start");
            WaitForGatewayPresence();
            if (phase == "arrival" && !site.Raid)
                DeniedApproach();
            InvitePortalActor(leader, lead, peer, mate);
            if (site.Raid)
            {
                if (phase == "arrival")
                    DeniedApproach();
                leader.Send(new RaidCmdMessage { Identity = lead.Character, Command = 1 }, lead.Id);
                peer.Wait<RaidMessage>(m => m.Identity == mate.Character, PortalPacketDeadline);
                if (fullRaid)
                    FormElderRaid();
                raid = ElderRoster(0);
            }
            leader = Cross(leader, lead, ticket);
            peer = Cross(peer, mate, mateTicket);
            Observe(phase);
            Require(leader.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == mate.Character)
                && peer.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == lead.Character),
                "gateway-team-visibility");
            Console.WriteLine($"GATEWAY_PHASE={phase} MODEL={site.Model} INSTANCE={instance} LEADER={lead.Id} MEMBER={mate.Id}");
        }

        // A second ordinary character witnesses both moves. Require a response from the
        // same source connection before retrying as an eligible team or raid.
        void DeniedApproach() => DeniedApproach(leader, lead, peer, site.Raid ? "team" : "solo");

        void DeniedApproach(ConnectedWireClient actorWire, PortalActor actor, ConnectedWireClient observer, string party)
        {
            foreach (var point in new[] { trial.Inside, lead.Source })
            {
                MovePortalActor(actorWire, actor, point);
                observer.Wait<CharDCMoveMessage>(m => m.Identity == actor.Character && Near(m.Coordinates, point, 0.1f),
                    PortalPacketDeadline, trace: false);
                Thread.Sleep(TimeSpan.FromMilliseconds(600));
            }
            actorWire.Send(new CharacterActionMessage { Identity = actor.Character, Target = actor.Character,
                Action = CharacterActionType.InfoRequest }, actor.Id);
            actorWire.Wait<InfoPacketMessage>(m => m.Identity == actor.Character, trace: false);
            Require(!actorWire.Received.OfType<N3TeleportMessage>().Any(), "gateway-unauthorized-entry");
            Console.WriteLine($"GATEWAY_DENIED={site.Model} PARTY={party}");
        }

        ConnectedWireClient Cross(ConnectedWireClient source, PortalActor actor, ZoneLoginMessage auth,
            ConnectedFullCharacterRaid? roster = null)
        {
            MovePortalActor(source, actor, trial.Inside);
            var teleport = source.Wait<N3TeleportMessage>(m => m.Identity == actor.Character, PortalPacketDeadline);
            int id = teleport.ChangePlayfield.Instance;
            Console.WriteLine($"GATEWAY_N3={actor.Id} MODEL={teleport.Playfield.Instance} INSTANCE={id} LINE={teleport.Playfield2.Instance} XYZ={teleport.Destination.X:R},{teleport.Destination.Y:R},{teleport.Destination.Z:R}");
            Require(RaidPlayfieldIds.TryGetResource(id, out int resource) && resource == site.Model
                && (instance == 0 || instance == id) && (int)teleport.Playfield.Type == 51102
                && teleport.Playfield.Instance == site.Model && teleport.GameServerId == 2 && teleport.SgId == 0
                && teleport.ChangePlayfield.Type == IdentityType.Playfield2 && teleport.Playfield2.Type == IdentityType.Playfield3
                && teleport.Playfield2.Instance == trial.Route.Arguments[5]
                && teleport.Payload.SequenceEqual(new byte[] { 0x3f, 0, 0, 0, 0, 0, 0, 0 })
                && Near(teleport.Destination, trial.Inside, 0.15f), "gateway-entry-proxy");
            instance = id;
            var arrival = Follow(source, auth, roster ?? raid);
            try
            {
                CheckInterior(arrival, actor, atDoor: true);
                return arrival;
            }
            catch { arrival.Dispose(); throw; }
        }

        ConnectedWireClient Follow(ConnectedWireClient source, ZoneLoginMessage auth, ConnectedFullCharacterRaid? roster = null)
        {
            var redirect = source.Wait<ZoneRedirectionMessage>(timeout: PortalPacketDeadline);
            Require(IPAddress.IsLoopback(redirect.ServerIpAddress) && redirect.ServerPort == fixture.ZonePort
                && source.Received.OfType<N3TeleportMessage>().Count(m => m.Identity.Instance == auth.CharacterId) == 1,
                "gateway-single-owned-transfer");
            source.Dispose();
            return EnterChestTicket(auth, redirect.ServerPort, observeCorpsePrefixes: true, expectedRaid: roster);
        }

        void CheckInterior(ConnectedWireClient wire, PortalActor actor, bool atDoor)
        {
            wire.ReceiveWhileMoving();
            VerifyInterior(wire, actor, atDoor);
        }

        void VerifyInterior(ConnectedWireClient wire, PortalActor actor, bool atDoor)
        {
            var self = ReadPortalSelf(wire, actor);
            var field = wire.Received.OfType<PlayfieldAnarchyFMessage>().Last();
            Console.WriteLine($"GATEWAY_ARRIVAL={actor.Id} MODEL={field.PlayfieldId1.Instance} INSTANCE={field.PlayfieldId2.Instance} SELF={self.PlayfieldId} XYZ={self.Coordinates.X:R},{self.Coordinates.Y:R},{self.Coordinates.Z:R}");
            Require(field.PlayfieldId2.Type == IdentityType.Playfield2 && field.PlayfieldId2.Instance == instance
                && field.Identity == field.PlayfieldId2 && field.PlayfieldId1.Instance == site.Model
                && (int)field.PlayfieldId1.Type == 51102 && field.Unknown3 == 2 && field.Unknown4 == 0
                && field.PlayfieldX == -1 && field.PlayfieldZ == -1 && field.GeneratorPayload is { Length: >= 8 } generated
                && BinaryPrimitives.ReadInt32BigEndian(generated) == 51069
                && BinaryPrimitives.ReadInt32BigEndian(generated.AsSpan(4)) == (site.Raid ? site.Model : 1),
                "gateway-interior-generator");
            Require(self.PlayfieldId == instance && DistanceSquared(field.CharacterCoordinates, self.Coordinates) < 0.01f
                && (!atDoor || Near(self.Coordinates, trial.Landing, 0.03f)
                    && Math.Abs(self.Coordinates.Y - trial.Landing.Y) < (site.Raid ? 0.05f : 0.001f)), "gateway-interior-location");
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == actor.Id && lease.GetProperty("state").GetString() == "InPlay"
                && !lease.GetProperty("linkDead").GetBoolean() && lease.GetProperty("playfield").GetInt32() == instance)
                ? "resident" : null, "gateway-world-instance-ownership");
        }

        void Observe(string phase)
        {
            if (site.Raid)
                ObserveElderSpirit(leader, phase, instance);
            else
                ObserveNamedAppearance(leader, trial, phase, instance);
            var name = site.Raid ? "Xan Spirit of Redemption" : trial.Route.Id;
            boss = leader.Received.OfType<SimpleCharFullUpdateMessage>().First(m => m.Name == name);
            if (!peer.Received.OfType<SimpleCharFullUpdateMessage>().Any(m => m.Identity == boss.Identity))
                peer.Wait<SimpleCharFullUpdateMessage>(m => m.Identity == boss.Identity, PortalPacketDeadline);
            Drain(peer);
            NoCompletion(leader);
            NoCompletion(peer);
        }

        public void Reconnect()
        {
            var expected = boss.Identity;
            leader.Dispose();
            WaitForTeamWorldStatus(fixture, world => world.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == lead.Id && lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == instance)
                ? "link-dead" : null, "gateway-link-dead");
            ticket = Authorize(fixture, password, lead.Account, lead.Id, awaitLoginOnlineClear: false);
            leader = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true, expectedRaid: raid);
            CheckInterior(leader, lead, atDoor: false);
            Observe("reconnect");
            Require(expected == boss.Identity, "gateway-reconnect-replaced-actor");
            Console.WriteLine($"GATEWAY_RECONNECT={lead.Id} INSTANCE={instance} NPC={expected.Instance}");
        }

        public void CheckSeparate(GatewayParty other)
        {
            Drain(leader);
            Drain(other.leader);
            Require(instance != other.instance && boss.Identity != other.boss.Identity
                && !leader.Received.OfType<SimpleCharFullUpdateMessage>().Any(m =>
                    m.Identity == other.lead.Character || m.Identity == other.mate.Character || m.Identity == other.boss.Identity)
                && !other.leader.Received.OfType<SimpleCharFullUpdateMessage>().Any(m =>
                    m.Identity == lead.Character || m.Identity == mate.Character || m.Identity == boss.Identity),
                "gateway-cross-instance-visibility");
            Console.WriteLine($"GATEWAY_ISOLATION={site.Model} FIRST={instance} SECOND={other.instance}");
        }

        bool Device(SimpleItemFullUpdateMessage m)
            => m.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemTemplateID && stat.Value2 == site.Device);

        static bool Spirit(SimpleCharFullUpdateMessage m) => m.Name == "Watchful Spirit" && m.Level == 300;

        static void Drain(ConnectedWireClient wire) => _ = wire.ObserveFor(TimeSpan.FromMilliseconds(500)).Count();

        void NoCompletion(ConnectedWireClient wire)
            => Require(!wire.Received.OfType<SimpleItemFullUpdateMessage>().Any(Device)
                && !wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(Spirit), "gateway-unearned-completion");

        void KillGatewayActor(NavMeshPathfinder mesh, ref Vector3 position)
        {
            Console.WriteLine($"GATEWAY_ATTACK={site.Model} BOSS={boss.Identity.Instance} XYZ={boss.Coordinates.X:R},{boss.Coordinates.Y:R},{boss.Coordinates.Z:R}");
            // The initial full update can be several patrol steps old after the other party enters.
            // Track the live actor over the same wire used for the death and completion assertions.
            bool Defeated(CharacterActionMessage m) => m.Identity == boss.Identity && m.Action == CharacterActionType.Death;
            var fight = System.Diagnostics.Stopwatch.StartNew();
            while (!leader.Received.OfType<CharacterActionMessage>().Any(Defeated))
            {
                Require(fight.Elapsed < TimeSpan.FromSeconds(75), "gateway-boss-death-timeout");
                var target = leader.Received.OfType<FollowTargetMessage>().LastOrDefault(m => m.Identity == boss.Identity)?.Info switch
                {
                    FollowCoordinateInfo path => path.EndCoordinates,
                    FollowStopInfo stop => stop.Coordinates,
                    FollowPositionInfo move => move.Coordinates,
                    _ => boss.Coordinates
                };
                position = WalkArete(leader, lead.Id, mesh, position, target, 1.25f);
                Drain(leader);
                if (leader.Received.OfType<CharacterActionMessage>().Any(Defeated))
                    break;
                Console.WriteLine($"GATEWAY_APPROACH={lead.Id} AT={position.X:R},{position.Z:R} TARGET={target.X:R},{target.Z:R}");
                AttackDreadlochNpc(leader, lead.Id, boss.Identity);
                if (leader.ObserveFor(TimeSpan.FromSeconds(5)).OfType<CharacterActionMessage>().Any(Defeated))
                    break;
            }
            Console.WriteLine($"GATEWAY_DEFEATED={site.Model} ACTOR={boss.Name} ID={boss.Identity.Instance}");
        }

        public GatewayClaim CompleteEncounter(GatewayParty other, string gameData,
            ItemTemplateCatalog catalog, MySqlCharacterPersistenceDao dao)
        {
            Require(NavMeshPathfinder.TryLoad(gameData, site.Model, out var loaded, out var error),
                "gateway-navigation-" + error);
            using var mesh = loaded!;
            var position = PlayerCoordinates(leader, lead.Id);
            KillGatewayActor(mesh, ref position);
            var item = leader.Received.OfType<SimpleItemFullUpdateMessage>().FirstOrDefault(Device)
                ?? leader.Wait<SimpleItemFullUpdateMessage>(Device, PortalPacketDeadline);
            Require(item.Instance == 0 && item.Playfield == instance && DistanceSquared(item.Coordinate, site.Placement!) < 0.001f
                && item.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID2 && s.Value2 == site.Device),
                "gateway-exit-template-placement");
            Console.WriteLine($"GATEWAY_DEVICE={site.Device} PF={item.Playfield} XYZ={item.Coordinate.X:R},{item.Coordinate.Y:R},{item.Coordinate.Z:R}");
            var spirit = leader.Wait<SimpleCharFullUpdateMessage>(Spirit, PortalPacketDeadline);
            Require(spirit.PlayfieldId == instance && spirit.MonsterData == 217022 && spirit.Health == 373334
                && Math.Abs(spirit.Coordinates.X - item.Coordinate.X - 1) < 0.05f
                && Math.Abs(spirit.Coordinates.Z - item.Coordinate.Z - 1) < 0.05f
                && Math.Abs(spirit.Coordinates.Y - trial.Landing.Y) < 0.001f, "gateway-spirit-placement");
            Console.WriteLine($"GATEWAY_DEATH={boss.Identity.Instance} INSTANCE={instance} EXIT={site.Device}:{item.Identity.Instance} XYZ={item.Coordinate.X},{item.Coordinate.Y},{item.Coordinate.Z} SPIRIT={spirit.Identity.Instance} XYZ={spirit.Coordinates.X},{spirit.Coordinates.Y},{spirit.Coordinates.Z}");
            var claim = InspectGatewayLoot(other, mesh, ref position, catalog, dao);
            WalkArete(leader, lead.Id, mesh, position, spirit.Coordinates, 1.3f);
            leader.Send(new LookAtMessage { Identity = lead.Character, Target = spirit.Identity, ReturnInfo = 1 }, lead.Id);
            leader.Send(new CharacterActionMessage { Identity = lead.Character, Target = spirit.Identity,
                Action = CharacterActionType.InfoRequest }, lead.Id);
            var inspect = leader.Wait<InfoPacketMessage>(m => m.Identity == spirit.Identity);
            Require(inspect.Info is CharacterInfoPacket { Health: 373334, MaxHealth: 373334 },
                "gateway-watchful-spirit-inspection");
            Console.WriteLine($"GATEWAY_INSPECT={site.Model} SPIRIT={spirit.Identity.Instance} HP={spirit.Health}");
            foreach (var wire in new[] { leader, peer })
            {
                Drain(wire);
                Require(wire.Received.OfType<SimpleItemFullUpdateMessage>().Where(Device).Select(m => m.Identity)
                    .Distinct().SequenceEqual(new[] { item.Identity })
                    && wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(Spirit).Select(m => m.Identity)
                    .Distinct().SequenceEqual(new[] { spirit.Identity }), "gateway-completion-not-unique");
            }
            // Try the real item identity from another instance. No dialogue or teleport should leak.
            RebindGatewayLooter(claim, dao);
            SendChestUse(other.leader, item.Identity, other.lead.Id);
            Drain(other.leader);
            Drain(other.peer);
            other.NoCompletion(other.leader);
            other.NoCompletion(other.peer);
            Require(!other.leader.Received.OfType<N3TeleportMessage>().Any(), "gateway-foreign-device-use");
            SendChestUse(leader, item.Identity, lead.Id);
            SendChestUse(leader, item.Identity, lead.Id);
            leader = Return(leader, lead, ticket, site.Return!, ejected: false);
            SendChestUse(leader, item.Identity, lead.Id);
            Drain(leader);
            Require(!leader.Received.OfType<N3TeleportMessage>().Any(), "gateway-stale-device-use");
            if (site.Model == 6017)
                other.VerifyPlayerDeath();
            other.LeaveTeam();
            return claim;
        }

        GatewayClaim InspectGatewayLoot(GatewayParty other, NavMeshPathfinder mesh, ref Vector3 position,
            ItemTemplateCatalog catalog, MySqlCharacterPersistenceDao dao)
        {
            var corpse = leader.Received.OfType<ConnectedCorpseObservation>().FirstOrDefault(c => c.DeadNpc == boss.Identity)
                ?? leader.Wait<ConnectedCorpseObservation>(c => c.DeadNpc == boss.Identity, PortalPacketDeadline, trace: false);
            Require(corpse.PlayfieldId == instance && corpse.Name == "Remains of " + boss.Name,
                "gateway-boss-corpse-source");
            Drain(peer);
            Require(peer.Received.OfType<ConnectedCorpseObservation>().Any(c => c.DeadNpc == boss.Identity
                && c.Identity == corpse.Identity && c.PlayfieldId == instance), "gateway-team-corpse-visibility");
            SendChestUse(other.leader, corpse.Identity, other.lead.Id);
            other.leader.Wait<GenericCmdMessage>(m => m.Action == GenericCmdAction.Use && m.Temp1 == 2
                && m.Target.Contains(corpse.Identity), PortalPacketDeadline, trace: false);
            Drain(other.peer);
            foreach (var wire in new[] { other.leader, other.peer })
                Require(!wire.Received.OfType<ConnectedCorpseObservation>().Any(c => c.DeadNpc == boss.Identity)
                    && !wire.Received.OfType<InventoryUpdateMessage>().Any(m => m.BagIdentity == corpse.Identity),
                    "gateway-foreign-corpse");

            position = WalkArete(leader, lead.Id, mesh, position, corpse.Position, 1.25f);
            var first = OpenGatewayCorpse(leader, lead.Id, corpse.Identity);
            CheckGatewayDrops(site.Model, first, catalog);
            CloseGatewayCorpse(leader, lead.Id, corpse.Identity);
            WalkArete(peer, mate.Id, mesh, PlayerCoordinates(peer, mate.Id), corpse.Position, 1.25f);
            var shared = OpenGatewayCorpse(peer, mate.Id, corpse.Identity);
            CheckGatewayContents(shared, first.Entries);
            var claim = ClaimGatewayDrop(peer, mate.Id, shared, dao);
            var remaining = OpenGatewayCorpse(leader, lead.Id, corpse.Identity);
            CheckGatewayContents(remaining, first.Entries.Where(e => e.Slotnumber != claim.Entry.Slotnumber));
            CloseGatewayCorpse(leader, lead.Id, corpse.Identity);
            foreach (int id in new[] { lead.Id, other.lead.Id, other.mate.Id })
                Require(!dao.LoadCarriedItems(id).Any(row => row.InstanceId == claim.Entry.Identity.Instance),
                    "gateway-loot-owner-leak");
            int duplicates = first.Entries.Length - first.Entries.Select(e => (e.LowId, e.HighId, e.Quality)).Distinct().Count();
            Console.WriteLine($"GATEWAY_LOOT={site.Model} BOSS={boss.Identity.Instance} CORPSE={corpse.Identity.Instance} COUNT={first.Entries.Length} DUPLICATE_TUPLES={duplicates} TAKEN={claim.Entry.Identity.Instance} REMAINING={remaining.Entries.Length} PEER={mate.Id} FOREIGN_DENIED=YES REPLAY_DENIED=YES");
            return claim;
        }

        void RebindGatewayLooter(GatewayClaim claim, MySqlCharacterPersistenceDao dao)
        {
            peer.Dispose();
            WaitForTeamWorldStatus(fixture, world => world.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == mate.Id && lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == instance)
                ? "link-dead" : null, "gateway-looter-link-dead");
            mateTicket = Authorize(fixture, password, mate.Account, mate.Id, awaitLoginOnlineClear: false);
            peer = EnterChestTicket(mateTicket, fixture.ZonePort, observeCorpsePrefixes: true, expectedRaid: raid);
            CheckInterior(peer, mate, atDoor: false);
            claim.CheckLogin(peer, dao, "reconnect");
        }

        ConnectedWireClient Return(ConnectedWireClient source, PortalActor actor, ZoneLoginMessage auth,
            Vector3 raw, bool ejected, bool leftRaid = false)
        {
            var teleport = source.Wait<N3TeleportMessage>(m => m.Identity == actor.Character, PortalPacketDeadline, trace: false);
            var bytes = teleport.Payload;
            Console.WriteLine($"GATEWAY_RETURN={actor.Id} DEVICE={!ejected} PROXY={(int)teleport.Playfield.Type}:{teleport.Playfield.Instance} LOCALIZER={(int)teleport.Playfield2.Type}:{teleport.Playfield2.Instance} TAIL={Convert.ToHexString(bytes)}");
            Require(teleport.Playfield.Type == IdentityType.Playfield1 && teleport.Playfield.Instance == CentralGateway
                && teleport.GameServerId == 0 && teleport.SgId == 0 && teleport.ChangePlayfield.Type == IdentityType.Playfield2
                && teleport.ChangePlayfield.Instance == CentralGateway && (int)teleport.Playfield2.Type == (ejected ? 100010 : 0)
                && teleport.Playfield2.Instance == 0 && bytes.Length == 12
                && Math.Abs(BinaryPrimitives.ReadSingleBigEndian(bytes) - raw.X) < 0.01f
                && Math.Abs(BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(4)) - raw.Y) < 0.01f
                && Math.Abs(BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(8)) - raw.Z) < 0.01f,
                "gateway-return-identity-and-tail");
            var arrival = Follow(source, auth, leftRaid ? null : raid);
            try
            {
                arrival.ReceiveWhileMoving();
                if (ejected || site.Raid || site.Model == 6017)
                    CheckGatewayExterior(arrival, actor, ejected || site.Raid ? site.Fallback : new(358, 310.905f, 411), 0.001f);
                else
                {
                    // The beacon's own coordinates differ from the recorded membership return.
                    var self = ReadPortalSelf(arrival, actor);
                    Require(self.PlayfieldId == CentralGateway && Near(self.Coordinates, new(518, 311, 315), 0.03f),
                        "gateway-beacon-native-endpoint");
                    Console.WriteLine($"GATEWAY_BEACON={actor.Id} XYZ={self.Coordinates.X:R},{self.Coordinates.Y:R},{self.Coordinates.Z:R}");
                }
                return arrival;
            }
            catch { arrival.Dispose(); throw; }
        }

        void VerifyPlayerDeath()
        {
            peer.Send(new ChatCmdMessage { Identity = mate.Character, Target = Identity.None, Command = "terminate" }, mate.Id);
            peer.Wait<ChatTextMessage>(m => m.Text.Contains("Self termination started", StringComparison.Ordinal), trace: false);
            peer.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == mate.Character,
                TimeSpan.FromSeconds(90), trace: false);
            peer = Follow(peer, mateTicket);
            CheckGatewayExterior(peer, mate, new(358, 310.905f, 411));
            Console.WriteLine($"GATEWAY_PLAYER_DEATH={mate.Id} SAVE_POINT={CentralGateway}");
        }

        void LeaveTeam()
        {
            leader.Send(new CharacterActionMessage { Identity = lead.Character, Action = CharacterActionType.LeaveTeam }, lead.Id);
            FollowTeamRemoval(peerInside: site.Model == 6061);
        }

        void FollowTeamRemoval(bool peerInside)
        {
            var raw = new Vector3(site.Fallback.X, site.Model == 6017 ? 310.904816f : 310.915863f, site.Fallback.Z);
            leader.Wait<FeedbackMessage>(m => m.CategoryId == 110 && m.MessageId == 16638438, PortalPacketDeadline);
            leader = Return(leader, lead, ticket, raw, ejected: true);
            if (peerInside)
                peer = Return(peer, mate, mateTicket, raw, ejected: true);
            Console.WriteLine($"GATEWAY_MEMBERSHIP_LOSS={site.Model} INSTANCE={instance}");
        }

        public void Logout(MySqlConnection connection, bool expectSavedInstance = false)
        {
            foreach (var guest in guests)
                ChestLogout(guest.Wire, connection, guest.Actor.Id);
            ChestLogout(peer, connection, mate.Id);
            if (expectSavedInstance)
                Require(ReadPortalPosition(connection, mate.Id, instance) != null, "gateway-stale-private-slot-was-not-saved");
            // A two-member team dissolves when the peer logs out. Follow the resulting
            // redirect before asking the remaining character to log out on the exterior.
            if (!site.Raid && ReadPortalSelf(leader, lead).PlayfieldId == instance)
                FollowTeamRemoval(peerInside: false);
            ChestLogout(leader, connection, lead.Id);
        }

        public void Dispose()
        {
            foreach (var guest in guests)
                guest.Wire.Dispose();
            peer?.Dispose();
            leader?.Dispose();
        }
    }
}
#endif
