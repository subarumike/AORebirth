#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Interfaces.Persistence.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    public static void ValidateTimedArmor(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        const int nano = 224422, spinner = 224400;
        const int back = 0x11 + (int)AORebirth.Enums.ArmorSlots.Back - 1;
        string root = GameDataPaths.ResolveRuntimeRoot();
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName
            && GameDataPaths.ResolveOverrideRoot() == null, "timed-armor-fixture");
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        PrepareDreadlochFixture(fixture, connection, password);
        var dao = new MySqlCharacterPersistenceDao(fixture.Open);
        var data = new GameDataStore(new SilentLogger());
        dao.SaveStats(Owner, new Dictionary<CharacterStat, int>
        {
            [CharacterStat.Level] = 220, [CharacterStat.XP] = data.Progression.Levels[200].FloorXp,
            [CharacterStat.SK] = data.Progression.ShadowFloor(220),
            [CharacterStat.Profession] = (int)Profession.Fixer, [CharacterStat.Specialization] = 15,
            [CharacterStat.Expansion] = 2, [CharacterStat.GmLevel] = 1, [CharacterStat.SpaceTime] = 2100,
            [CharacterStat.BiologicalMetamorphosis] = 2100, [CharacterStat.MaterialMetamorphosis] = 2100,
            [CharacterStat.Agility] = 1200, [CharacterStat.Sense] = 1200, [CharacterStat.NanoPool] = 4000,
            [CharacterStat.CurrentNano] = 10000, [CharacterStat.Health] = 5000
        }.Select(p => new CharacterStatData { StatId = (int)p.Key, StatValue = p.Value }).ToArray());
        FixtureSql.Execute(connection, $"INSERT INTO charactersuploadednanos(CharacterId,NanoId) VALUES({Owner},{nano})");
        var actor = ChestCharacter(Owner);
        long deadline = 0;
        int id = 0;
        const string select = "SELECT COUNT(*) FROM item_instances WHERE HighId=224400";
        void Verify(ConnectedWireClient client, IdentityType type, int placement)
        {
            var item = client.Received.OfType<FullCharacterMessage>().Single().InventorySlots.Single(x => x.ItemHighId == spinner);
            Require(item.Identity.Instance == id && item.Placement == placement && item.Count == 1, "timed-armor-wire-slot");
            var row = dao.LoadCarriedItems(Owner).Single(x => x.HighId == spinner);
            Require(row.InstanceId == id && row.ExpiresAtUtcTicks == deadline && row.ContainerType == (int)type
                && row.ContainerPlacement == placement && row.StackCount == 1 && FixtureSql.Scalar(connection, select) == 1, "timed-armor-row");
            Console.WriteLine($"SPINNER_RELOADED page={type} slot={placement} instance={id} deadline={deadline}");
        }

        using (var world = new ConnectedEngineProcess(worldBinary, false, fixture, root, world: true))
        using (var login = new ConnectedEngineProcess(loginBinary, true, fixture, root))
        {
            using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root))
            {
                Console.WriteLine($"SPINNER_CAST zone={zone.Id}");
                using (var client = EnterChest(fixture, password, out _))
                {
                    long first = DateTime.UtcNow.AddHours(6).Ticks;
                    client.Send(new CharacterActionMessage { Identity = actor, Action = CharacterActionType.CastNano,
                        Parameter2 = nano, Target = actor }, Owner);
                    client.Wait<AddTemplateMessage>(m => m.HighId == spinner && m.Count == 1, TimeSpan.FromSeconds(30));
                    ChestLogout(client, connection);
                    var granted = dao.LoadCarriedItems(Owner).Single(x => x.HighId == spinner);
                    deadline = granted.ExpiresAtUtcTicks ?? 0;
                    id = granted.InstanceId;
                    Require(id > 0 && deadline >= first && deadline <= DateTime.UtcNow.AddHours(6).Ticks, "timed-armor-lifetime");
                }
                using (var bag = EnterChest(fixture, password, out var ticket))
                {
                    Verify(bag, IdentityType.Inventory, 64);
                    Command(bag, ".tp 100 0 100 800");
                    bag.Wait<N3TeleportMessage>();
                    bag.Wait<ZoneRedirectionMessage>();
                    using var next = EnterChestTicket(fixture, ticket);
                    Verify(next, IdentityType.Inventory, 64);
                    next.Send(new GenericCmdMessage { Identity = actor, Action = GenericCmdAction.Use,
                        Target = [new Identity { Type = IdentityType.Inventory, Instance = 64 }] }, Owner);
                    next.Wait<ContainerAddItemMessage>(m => m.TargetPlacement == back);
                    Command(next, ".tp 100 0 100 4582");
                    next.Wait<N3TeleportMessage>();
                    next.Wait<ZoneRedirectionMessage>();
                    using var worn = EnterChestTicket(fixture, ticket);
                    Verify(worn, IdentityType.ArmorPage, back);
                    ChestLogout(worn, connection);
                }
                zone.Stop();
            }
            using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root))
            {
                Console.WriteLine($"SPINNER_RESTART zone={zone.Id}");
                using var worn = EnterChest(fixture, password, out _);
                Verify(worn, IdentityType.ArmorPage, back);
                ChestLogout(worn, connection);
                zone.Stop();
            }
            login.Stop();
            world.Stop();
        }

        // Exercise the actual rollback refusal, then simulate elapsed offline time in this fixture only.
        string sql = File.ReadAllText(Path.Combine(RepositoryRoot(),
            "AORebirth/Libraries/Source/AORebirth.Database/Rollbacks/20261226_item_expiry_empty_only.sql"));
        string[] commands = sql.Split("$$", StringSplitOptions.TrimEntries);
        FixtureSql.Execute(connection, commands[1]);
        FixtureSql.Execute(connection, commands[2]);
        try
        {
            FixtureSql.Execute(connection, commands[3]);
            throw new FixtureFailure("expiry-rollback-dropped-live-item");
        }
        catch (MySqlException error) when (error.SqlState == "45000") { }
        FixtureSql.Execute(connection, $"UPDATE item_instances SET ExpiresAtUtcTicks=1 WHERE InstanceId={id}");
        Require(!dao.LoadCarriedItems(Owner).Any(x => x.InstanceId == id)
            && !dao.LoadCarriedItems(Owner).Any(x => x.InstanceId == id)
            && FixtureSql.Scalar(connection, select + " AND ContainerType=0 AND ContainerPlacement=InstanceId") == 1,
            "timed-armor-offline-expiry");
        FixtureSql.Execute(connection, commands[3]);
        FixtureSql.Execute(connection, commands[4]);
        Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='item_instances' AND COLUMN_NAME='ExpiresAtUtcTicks'") == 0, "expiry-rollback");
        Console.WriteLine("CONNECTED_TIMED_ARMOR=PASS CAST=224422 GRANT=224400 ZONING=2 RESTART=1 EXPIRED=1 ROLLBACK=PASS");
    }
}
#endif
