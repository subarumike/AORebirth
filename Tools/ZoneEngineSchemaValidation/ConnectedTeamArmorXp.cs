#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using AORebirth.Interfaces.Persistence.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

static partial class ConnectedAcceptanceSmoke
{
    public static void ValidateTeamArmorXp(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection, bool stale)
    {
        Require(connection.Database == DisposableSchemaDatabase.DatabaseName, "team-armor-disposable-only");
        string root = GameDataPaths.ResolveRuntimeRoot();
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        PrepareDreadlochFixture(fixture, connection, password, multiplayer: true);
        const int third = 9938;
        const string thirdAccount = "ThirdArmor";
        SeedBackpackPlayers(connection, password, (third, thirdAccount));
        int[] ids = [Owner, ChestPeerOwner, third];
        SeedDreadlochFighters(connection, ids);
        var dao = new MySqlCharacterPersistenceDao(fixture.Open);
        var inventory = new MySqlInventoryRepository(new SilentLogger(), dao);
        var data = new GameDataStore(new SilentLogger());
        var templates = new ItemTemplateCatalog(data, new SilentLogger());
        const string hash = "ARTPOD";
        const int level = 20;
        Require(data.TryResolveMobTemplate(hash, level, out var victim), "team-armor-ordinary-victim");
        // Use an ordinary spawned mob, not a world tower with its own durable death transaction.
        foreach (int id in ids)
        {
            dao.SaveStats(id, new Dictionary<CharacterStat, int>
            {
                [CharacterStat.Level] = 1, [CharacterStat.XP] = id == Owner ? 1400 : 0,
                [CharacterStat.NextXP] = 1450, [CharacterStat.LastXP] = 0, [CharacterStat.SK] = 0,
                [CharacterStat.PersonalResearchGoal] = 0, [CharacterStat.PersonalResearchLevel] = 0,
                [CharacterStat.Intelligence] = 100, [CharacterStat.Psychic] = 100,
                [CharacterStat.ClanRedeemed] = 0, [CharacterStat.DeathXpPool] = 0
            }.Select(p => new CharacterStatData { StatId = (int)p.Key, StatValue = p.Value }).ToArray());
        }
        int gloves = inventory.LeaseInstanceIdBlock(2);
        const int hands = 16 + (int)AORebirth.Enums.ArmorSlots.Hands;
        const int feet = 16 + (int)AORebirth.Enums.ArmorSlots.Feet;
        Seed(gloves, 163426, hands);
        Seed(gloves + 1, 163422, feet);
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, root, world: true);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, root);
        using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root))
        {
            Console.WriteLine($"TEAM_ARMOR_LOGIN STALE={stale}");
            using (var original = EnterChest(fixture, password, out _))
                ChestLogout(original, connection);
            using var reconnect = EnterChest(fixture, password, out var ticket);
            reconnect.Send(new ClientMoveItemToInventoryMessage
            {
                Identity = ChestCharacter(Owner), SourceContainer = new Identity { Type = IdentityType.ArmorPage, Instance = hands },
                TargetPlacement = 64
            }, Owner);
            reconnect.Wait<ContainerAddItemMessage>(m => m.TargetPlacement == 64);
            Require(inventory.GetCarriedItems(Owner).Any(i => i.InstanceId == gloves
                && i.ContainerType == (int)IdentityType.Inventory && i.ContainerPlacement == 64), "team-armor-removed");
            Command(reconnect, ".tp 100 0 100 800");
            reconnect.Wait<N3TeleportMessage>();
            reconnect.Wait<ZoneRedirectionMessage>();
            using var away = EnterChestTicket(fixture, ticket);
            away.Send(new ClientMoveItemToInventoryMessage
            {
                Identity = ChestCharacter(Owner), SourceContainer = new Identity { Type = IdentityType.Inventory, Instance = 64 },
                TargetPlacement = hands
            }, Owner);
            away.Wait<ContainerAddItemMessage>(m => m.TargetPlacement == hands);
            CheckArmor(1);
            Command(away, ".tp 100 0 100 4582");
            away.Wait<N3TeleportMessage>();
            away.Wait<ZoneRedirectionMessage>();
            using var lead = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
            using var peer = EnterChest(fixture, password, out _, ChestPeerAccount, ChestPeerOwner, observeCorpsePrefixes: true);
            using var last = EnterChest(fixture, password, out _, thirdAccount, third, observeCorpsePrefixes: true);
            // The local CharInPlay reply precedes the presence card used for World team invitations.
            WaitForTeamWorldStatus(fixture, state => ids.All(id => state.GetProperty("leases").EnumerateArray()
                .Any(lease => lease.GetProperty("character").GetInt32() == id
                    && lease.GetProperty("name").GetString() == $"BackpackFixture{id}"
                    && lease.GetProperty("state").GetString() == "InPlay"
                    && !lease.GetProperty("linkDead").GetBoolean()
                    && lease.GetProperty("playfield").GetInt32() == 4582))
                ? "ready" : null, "team-armor-world-presence");
            FormWorldKillXpTeam(lead, peer);
            FormWorldKillXpTeam(lead, last, Owner, third);
            CheckArmor(1);
            if (stale)
                ChangeFixtureQuality(1, 3);
            Console.WriteLine("TEAM_ARMOR_REEQUIP_AND_ZONE=PASS");
            Kill(lead);
            if (!stale)
                Observe(lead, Owner, 1545);
            Observe(peer, ChestPeerOwner, 145);
            Observe(last, third, 145);
            Console.WriteLine("TEAM_ARMOR_PEER_XP_WIRE=PASS");
            ChestLogout(last, connection, third);
            ChestLogout(peer, connection, ChestPeerOwner);
            if (!stale)
                ChestLogout(lead, connection);
            zone.Stop();
        }
        if (stale)
        {
            var head = dao.LoadPendingWorldKillXp(Owner).Single();
            Require(head.OperationId != Guid.Empty && head.Progression?.Qualities.Count == 2,
                "team-armor-durable-head");
            Verify(pending: true);
            // Undo only the injected stale QL in the stopped disposable fixture. No XP is granted by the test.
            ChangeFixtureQuality(3, 1);
            FixtureSql.Execute(connection, $"UPDATE characters SET Online=0 WHERE Id={Owner}");
            using var recovery = new ConnectedEngineProcess(zoneBinary, false, fixture, root);
            using var recovered = EnterChest(fixture, password, out _);
            Observe(recovered, Owner, 1545);
            ChestLogout(recovered, connection);
            recovery.Stop();
        }
        Verify();
        using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root))
        {
            foreach (var (id, account) in new[] { (Owner, Account), (ChestPeerOwner, ChestPeerAccount), (third, thirdAccount) })
            {
                using var wire = EnterChest(fixture, password, out _, account, id);
                Require(!wire.Received.OfType<NewLevelMessage>().Any(), "team-armor-level-replayed");
                ChestLogout(wire, connection, id);
            }
            zone.Stop();
        }
        Verify();
        Console.WriteLine($"CONNECTED_TEAM_ARMOR_XP=PASS RECIPIENTS=3 RECONNECT=YES ZONE=YES RESTART=YES STALE={stale}");

        void ChangeFixtureQuality(int expected, int next)
        {
            using var command = new MySqlCommand("UPDATE item_instances SET Quality=@next WHERE InstanceId=@id "
                + "AND ContainerInstance=@owner AND ContainerType=@page AND ContainerPlacement=@slot AND Quality=@expected", connection);
            command.Parameters.AddWithValue("@id", gloves + 1);
            command.Parameters.AddWithValue("@owner", Owner);
            command.Parameters.AddWithValue("@page", (int)IdentityType.ArmorPage);
            command.Parameters.AddWithValue("@slot", feet);
            command.Parameters.AddWithValue("@expected", expected);
            command.Parameters.AddWithValue("@next", next);
            Require(command.ExecuteNonQuery() == 1, "team-armor-inject-or-undo-ql");
        }

        void Kill(ConnectedWireClient lead)
        {
            var mob = SpawnWorldKillXpComparisonAlien(lead, Owner, hash, victim.Name, level);
            MoveDreadlochFighter(lead, Owner, mob.Coordinates);
            AttackDreadlochNpc(lead, Owner, mob.Identity);
            // A stale QL quarantines the wearer. In that trial observe the kill via both peer sockets.
            if (!stale)
                ReadWorldKillXpMessage(lead, (CharacterActionMessage m) =>
                    m.Identity == mob.Identity && m.Action == CharacterActionType.Death);
        }

        void Observe(ConnectedWireClient wire, int owner, int xp)
        {
            try
            {
                ReadWorldKillXpMessage(wire, (StatMessage m) => m.Identity == ChestCharacter(owner)
                    && m.Stats.Any(s => s.Value1 == CharacterStat.XP && s.Value2 == xp));
            }
            catch (FixtureFailure)
            {
                foreach (int id in ids)
                {
                    var value = FixtureSql.Scalar(connection,
                        $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={id} AND StatId={(int)CharacterStat.XP}");
                    Console.WriteLine($"TEAM_ARMOR_OBSERVE char={id} xp={value} pending={dao.LoadPendingWorldKillXp(id).Count}");
                }
                throw;
            }
        }

        void Seed(int instance, int low, int slot)
        {
            var item = templates.Require(low);
            Require(item.Name.StartsWith("Living Cyber Armor", StringComparison.OrdinalIgnoreCase)
                && templates.Require(low + 1).Name == item.Name, "team-armor-original-template");
            inventory.Insert(new ItemInstanceRecord
            {
                InstanceId = instance, ContainerType = (int)IdentityType.ArmorPage, ContainerInstance = Owner,
                ContainerPlacement = slot, ItemType = item.ItemType, LowId = low, HighId = low + 1,
                Quality = 1, StackCount = 1
            });
        }

        void CheckArmor(int quality)
        {
            var items = inventory.GetCarriedItems(Owner);
            foreach (var (id, slot) in new[] { (gloves, hands), (gloves + 1, feet) })
                Require(items.Any(i => i.InstanceId == id && i.Quality == quality && i.ContainerPlacement == slot
                    && i.ContainerType == (int)IdentityType.ArmorPage), $"team-armor-ql-{id}-{quality}");
        }

        void Verify(bool pending = false)
        {
            if (pending)
            {
                var pieces = inventory.GetCarriedItems(Owner);
                Require(pieces.Single(i => i.InstanceId == gloves).Quality == 1
                    && pieces.Single(i => i.InstanceId == gloves + 1).Quality == 3, "team-armor-no-partial-update");
            }
            else
                CheckArmor(2);
            foreach (int id in ids)
            {
                long Stat(CharacterStat stat) => FixtureSql.Scalar(connection,
                    $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Instance={id} AND Type=50000 AND StatId={(int)stat}");
                bool waiting = id == Owner && pending;
                Require(Stat(CharacterStat.XP) == (id != Owner ? 145 : waiting ? 1400 : 1545)
                    && Stat(CharacterStat.Level) == (id == Owner && !pending ? 2 : 1) && Stat(CharacterStat.SK) == 0
                    && Stat(CharacterStat.ClanRedeemed) == 0 && Stat(CharacterStat.PersonalResearchGoal) == 0
                    && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characterresearch WHERE CharacterId={id}") == 0
                    && dao.LoadPendingWorldKillXp(id).Count == (waiting ? 1 : 0), $"team-armor-progression-{id}");
            }
        }
    }
}
#endif
