#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;

static partial class ConnectedAcceptanceSmoke
{
    // Ordinary saved positions at two authored camps. No admission or instance policy is assumed.
    public static void ValidatePyramid(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int pyramid = 8020;
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "pyramid-disposable-only");
        fixture.ConfigureOwnedWorld(multiplayer: true);
        EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
        foreach (string table in new[] { "vendors", "vendortemplate", "shopinventorytemplates" })
            EnsureChestFixtureTable(connection, table);

        string gameData = GameDataPaths.ResolveRuntimeRoot();
        DestinationsCatalog.Instance.ConfigureRoot(gameData);
        var logger = new SilentLogger();
        var data = new GameDataStore(logger, TeleportDestinationCatalog.Load(gameData, logger));
        var templates = new ItemTemplateCatalog(data, logger);
        var inventory = new MySqlInventoryRepository(logger, new MySqlCharacterPersistenceDao(fixture.Open));
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var fighters = data.GetPlayfieldSpawns(pyramid).Spawns.Where(point => point.HashText == "BFBU").Take(2)
            .Select((point, i) => new PortalActor(32510 + i, pyramid,
                new(point.Position[0], point.Position[1], point.Position[2]), Level: 220, Expansions: 2047)).ToArray();
        Require(fighters.Length == 2, "pyramid-camps");
        foreach (var actor in fighters)
        {
            SeedPortalActor(connection, password, actor, inventory, templates);
            PrepareGatewayFighter(connection, actor.Id, new(358, 311, 411));
            // Keep the accelerated health and damage. One witness needs ordinary defenses
            // to verify the hostile area hit, independent of the other fighter's high defense.
            if (actor == fighters[0])
                FixtureSql.Execute(connection, $"UPDATE stats SET StatValue=0 WHERE Type=50000 AND Instance={actor.Id} AND StatId={(int)CharacterStat.DMSModifier}");
            Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM login l JOIN stats s ON s.Instance=l.Id WHERE l.Id={actor.Id} AND l.GM=0 AND s.Type=50000 AND s.StatId={(int)CharacterStat.GmLevel} AND s.StatValue=0") == 1,
                "pyramid-ordinary-character");
        }
        data.ReleasePlayfieldCache(pyramid);

        int firstZone = 0;
        foreach (var actor in fighters)
        {
            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameData, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameData);
            using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameData);
            Require(zone.Id != firstZone, "pyramid-distinct-zone-process");
            firstZone = zone.Id;

            Identity child;
            using (var wire = EnterChest(fixture, password, out _, actor.Account, actor.Id,
                observeCorpsePrefixes: true, fullCharacterTimeout: PortalSourceAdmissionDeadline))
            {
                var parent = PyramidActor(wire, actor, 17706, 93_334);
                Require(parent.ActiveNanos?.Count(n => n.NanoIdentity.Instance == 302845) == 1, "pyramid-parent-nano");
                Require(!wire.Received.OfType<SimpleCharFullUpdateMessage>().Any(IsBlumboSuccessor),
                    "pyramid-premature-successor");
                child = DefeatBlumbo(wire, actor, parent, requireHit: actor == fighters[0]);
            }
            WaitForTeamWorldStatus(fixture, state => state.GetProperty("leases").EnumerateArray().Any(lease =>
                lease.GetProperty("character").GetInt32() == actor.Id && lease.GetProperty("linkDead").GetBoolean()
                && lease.GetProperty("playfield").GetInt32() == pyramid) ? "link-dead" : null, "pyramid-link-dead");
            var ticket = Authorize(fixture, password, actor.Account, actor.Id, awaitLoginOnlineClear: false);
            using (var restored = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true))
            {
                var successor = PyramidActor(restored, actor, 302820, 2_800_000);
                Require(successor.Identity == child, "pyramid-reconnect-replaced-successor");
                AttackDreadlochNpc(restored, actor.Id, child);
                restored.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == child,
                    TimeSpan.FromSeconds(30), trace: false);
                restored.Wait<ConnectedCorpseObservation>(m => m.DeadNpc == child && m.PlayfieldId == pyramid,
                    TimeSpan.FromSeconds(15), trace: false);
                _ = restored.ObserveFor(TimeSpan.FromSeconds(2)).Count();
                Require(restored.Received.OfType<SimpleCharFullUpdateMessage>().Where(IsBlumboSuccessor)
                    .All(m => m.Identity == child), "pyramid-successor-recursion");
                Require(!restored.Received.OfType<CastNanoSpellMessage>().Any(m => m.Caster == child && m.NanoId == 302842),
                    "pyramid-reconnect-recast");
                ChestLogout(restored, connection, actor.Id);
            }
            zone.Stop();
            login.Stop();
            world.Stop();
        }
        Console.WriteLine("CONNECTED_PYRAMID=PASS GM=0 PF=8020 CAMPS=2 SAVED_POSITION=YES ACCELERATED=YES RECONNECT=YES COLD_RESTART=YES");
    }

    static bool IsBlumboSuccessor(SimpleCharFullUpdateMessage actor)
        => actor.Name == "Breiflabb Blumbo" && actor.MonsterData == 302820;

    static SimpleCharFullUpdateMessage PyramidActor(ConnectedWireClient wire, PortalActor actor, int monster, int health)
    {
        wire.ReceiveWhileMoving();
        var self = ReadPortalSelf(wire, actor);
        Require(self.PlayfieldId == actor.Playfield, "pyramid-saved-position");
        bool Match(SimpleCharFullUpdateMessage m) => m.PlayfieldId == actor.Playfield && m.Name == "Breiflabb Blumbo"
            && m.MonsterData == monster && DistanceSquared(m.Coordinates, self.Coordinates) < 100f;
        var target = wire.Received.OfType<SimpleCharFullUpdateMessage>().FirstOrDefault(Match)
            ?? wire.Wait<SimpleCharFullUpdateMessage>(Match, TimeSpan.FromSeconds(30), trace: false);
        _ = wire.ObserveFor(TimeSpan.FromMilliseconds(500)).Count();
        Require(target.Level == 300 && target.Health == health && wire.Received.OfType<SimpleCharFullUpdateMessage>()
            .Where(Match).All(m => m.Identity == target.Identity), "pyramid-instance-profile");
        Console.WriteLine($"PYRAMID_NPC={target.Identity.Instance} MD={target.MonsterData} HP={target.Health} LEVEL={target.Level} WITNESS={actor.Id}");
        return target;
    }

    static Identity DefeatBlumbo(ConnectedWireClient wire, PortalActor actor, SimpleCharFullUpdateMessage parent,
        bool requireHit)
    {
        AttackDreadlochNpc(wire, actor.Id, parent.Identity);
        var death = wire.Wait<CharacterActionMessage>(m => m.Action == CharacterActionType.Death && m.Identity == parent.Identity,
            TimeSpan.FromSeconds(30), trace: false);
        var removal = wire.Wait<BuffMessage>(m => m.Identity == parent.Identity && m.Action == 0 && m.NanoProgram.Instance == 302845,
            TimeSpan.FromSeconds(10), trace: false);
        var child = wire.Wait<SimpleCharFullUpdateMessage>(IsBlumboSuccessor, TimeSpan.FromSeconds(10), trace: false);
        var corpse = wire.Wait<ConnectedCorpseObservation>(m => m.DeadNpc == parent.Identity, TimeSpan.FromSeconds(10), trace: false);
        Require(child.Identity != parent.Identity && child.PlayfieldId == actor.Playfield && corpse.PlayfieldId == actor.Playfield
            && child.Level == 300 && child.Health == 2_800_000 && DistanceSquared(child.Coordinates, corpse.Position) < 0.0001f,
            "pyramid-succession");
        bool Startup(CastNanoSpellMessage m) => m.Caster == child.Identity && m.Target == child.Identity && m.NanoId == 302842;
        bool Area(AreaFormulaMessage m) => m.Identity == child.Identity && m.Unknown3 == child.Identity;
        var cast = wire.Wait<CastNanoSpellMessage>(Startup, TimeSpan.FromSeconds(10), trace: false);
        var duration = wire.Wait<CharacterActionMessage>(m => m.Identity == child.Identity
            && m.Action == CharacterActionType.SetNanoDuration && m.Target.Type == IdentityType.NanoProgram
            && m.Target.Instance == 302844, TimeSpan.FromSeconds(10), trace: false);
        Require(duration.Parameter1 == child.Identity.Instance && duration.Parameter2 == 2000, "pyramid-area-duration");
        var field = wire.Wait<AreaFormulaMessage>(m => Area(m) && m.Unknown2 == 302844, TimeSpan.FromSeconds(10), trace: false);
        Require(field.Unknown1.Count(id => id == child.Identity) == 1, "pyramid-child-area-target");

        // An attack on the retired parent must be harmless.
        AttackDreadlochNpc(wire, actor.Id, parent.Identity);
        wire.Wait<CharacterActionMessage>(m => m.Identity == actor.Character
            && m.Action == CharacterActionType.StartingAttackFailed && m.Parameter2 == 2,
            TimeSpan.FromSeconds(10), trace: false);
        _ = wire.ObserveFor(TimeSpan.FromSeconds(2)).Count();
        var stream = wire.Received;
        Require(stream.OfType<CharacterActionMessage>().Count(m => m.Identity == death.Identity && m.Action == death.Action) == 1
            && stream.OfType<BuffMessage>().Count(m => m.Identity == removal.Identity && m.Action == 0 && m.NanoProgram.Instance == 302845) == 1
            && stream.OfType<ConnectedCorpseObservation>().Count(m => m.DeadNpc == parent.Identity) == 1
            && stream.OfType<SimpleCharFullUpdateMessage>().Where(IsBlumboSuccessor).All(m => m.Identity == child.Identity)
            && stream.OfType<CastNanoSpellMessage>().Count(Startup) == 1
            && stream.OfType<AreaFormulaMessage>().Count(m => Area(m) && m.Unknown2 == 302844) == 1,
            "pyramid-repeated-transition");
        var damage = stream.OfType<AreaFormulaMessage>().Where(m => Area(m) && m.Unknown2 == 302843).ToArray();
        Require(damage.Length <= 1 && damage.All(m => stream.IndexOf(cast) < stream.IndexOf(m)
            && stream.IndexOf(m) < stream.IndexOf(field) && !m.Unknown1.Contains(child.Identity)), "pyramid-damage-order");
        if (requireHit)
        {
            var hit = stream.OfType<HealthDamageMessage>().Single(m => m.Identity == actor.Character
                && m.Target == child.Identity && m.Unknown2 < 0 && m.Unknown3 == (int)CharacterStat.MeleeAC
                && stream.IndexOf(m) > stream.IndexOf(cast) && stream.IndexOf(m) < stream.IndexOf(field));
            Require(damage.Length == 1 && damage[0].Unknown1.Contains(actor.Character)
                && stream.IndexOf(hit) < stream.IndexOf(damage[0]), "pyramid-hostile-area");
            Console.WriteLine($"PYRAMID_HIT={hit.Unknown2} STAT={hit.Unknown3} RECEIVER={actor.Id}");
        }
        Console.WriteLine($"PYRAMID_TRANSITION={parent.Identity.Instance}->{child.Identity.Instance} CORPSE={corpse.Identity.Instance} DEATH=1 REMOVED_302845=1 CAST_302842=1 AREA_302843={damage.Length} AREA_302844=1");
        return child.Identity;
    }
}
#endif
