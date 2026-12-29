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
        DisposableSchemaDatabase fixture, MySqlConnection connection, string scenario)
    {
        var endpoint = new MySqlConnectionStringBuilder(connection.ConnectionString);
        Require(endpoint.Server == "127.0.0.1" && endpoint.Database == DisposableSchemaDatabase.DatabaseName
            && endpoint.Port == new MySqlConnectionStringBuilder(fixture.ConnectionString).Port, "team-armor-disposable-only");
        // The original xp and stale scenarios use GM teleports to test ticketed zoning.
        bool zoning = scenario is "xp" or "stale";
        bool stale = scenario is "stale" or "ordinary-stale";
        bool normal = scenario == "normal";
        string root = GameDataPaths.ResolveRuntimeRoot();
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        PrepareDreadlochFixture(fixture, connection, password, multiplayer: true);
        const int third = 9938;
        const string thirdAccount = "ThirdArmor";
        const int spawner = 9939;
        const string spawnerAccount = "ArmorSetup";
        if (zoning)
            SeedBackpackPlayers(connection, password, (third, thirdAccount));
        else
            SeedBackpackPlayers(connection, password, (third, thirdAccount), (spawner, spawnerAccount));
        int[] ids = [Owner, ChestPeerOwner, third];
        SeedDreadlochFighters(connection, ids);
        if (!zoning)
        {
            // Only the separate, unteamed fixture actor can spawn a target. None of the recipients has GM privileges.
            FixtureSql.Execute(connection, $"UPDATE login SET GM=0 WHERE Id IN ({Owner},{ChestPeerOwner},{third})");
            FixtureSql.Execute(connection, $"UPDATE login SET GM=1 WHERE Id={spawner}");
            FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{spawner},{(int)CharacterStat.GmLevel},1)");
        }
        int[] wearers = normal ? [] : scenario == "multiple" ? [Owner, ChestPeerOwner] : [Owner];
        int Initial(int id) => wearers.Contains(id) ? 1400 : 0;
        int kills = zoning || stale ? 1 : 2;
        // The level-20 target caps each award at 10% of the recipient's current bar.
        int ExpectedXp(int id, int kill) => Initial(id) + (kill == 2 && wearers.Contains(id) ? 145 + 260 : kill * 145);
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
                [CharacterStat.Level] = 1, [CharacterStat.XP] = Initial(id), [CharacterStat.GmLevel] = zoning ? 1 : 0,
                [CharacterStat.NextXP] = 1450, [CharacterStat.LastXP] = 0, [CharacterStat.SK] = 0,
                [CharacterStat.PersonalResearchGoal] = 0, [CharacterStat.PersonalResearchLevel] = 0,
                [CharacterStat.Intelligence] = 100, [CharacterStat.Psychic] = 100,
                [CharacterStat.ClanRedeemed] = 0, [CharacterStat.DeathXpPool] = 0
            }.Select(p => new CharacterStatData { StatId = (int)p.Key, StatValue = p.Value }).ToArray());
        }
        int gloves = normal ? 0 : inventory.LeaseInstanceIdBlock(2 * wearers.Length);
        const int hands = 16 + (int)AORebirth.Enums.ArmorSlots.Hands;
        const int feet = 16 + (int)AORebirth.Enums.ArmorSlots.Feet;
        for (int i = 0; i < wearers.Length; i++)
        {
            Seed(wearers[i], gloves + i * 2, 163426, hands);
            Seed(wearers[i], gloves + i * 2 + 1, 163422, feet);
        }
        foreach (int id in ids)
        {
            if (!zoning)
                Require(FixtureSql.Scalar(connection, $"SELECT GM FROM login WHERE Id={id}") == 0
                    && Stat(id, CharacterStat.GmLevel) == 0, $"team-armor-ordinary-{id}");
            Report(id, "before");
        }
        using var world = new ConnectedEngineProcess(worldBinary, false, fixture, root, world: true);
        using var login = new ConnectedEngineProcess(loginBinary, true, fixture, root);
        using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root))
        {
            Console.WriteLine($"TEAM_ARMOR_LOGIN STALE={stale} SCENARIO={scenario} WEARERS={wearers.Length}");
            using var setup = zoning ? null : EnterChest(fixture, password, out _, spawnerAccount, spawner, observeCorpsePrefixes: true);
            using var lead = EnterLeader();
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
            if (zoning)
                Console.WriteLine("TEAM_ARMOR_REEQUIP_AND_ZONE=PASS");
            for (int kill = 1; kill <= kills; kill++)
            {
                try
                {
                    var mob = SpawnWorldKillXpComparisonAlien(setup ?? lead, zoning ? Owner : spawner, hash, victim.Name, level);
                    if (!zoning)
                        ReadWorldKillXpMessage(lead, (SimpleCharFullUpdateMessage m) => m.Identity == mob.Identity);
                    MoveDreadlochFighter(lead, Owner, mob.Coordinates);
                    AttackDreadlochNpc(lead, Owner, mob.Identity);
                    if (zoning && !stale)
                        ReadWorldKillXpMessage(lead, (CharacterActionMessage m) =>
                            m.Identity == mob.Identity && m.Action == CharacterActionType.Death);
                    // A stale QL can quarantine the wearer. Observe the death on a peer's independent connection.
                    ReadWorldKillXpMessage(peer, (CharacterActionMessage m) =>
                        m.Identity == mob.Identity && m.Action == CharacterActionType.Death);
                    Console.WriteLine($"TEAM_ARMOR_KILL={kill} NPC={mob.Identity.Instance}");
                    Observe(peer, ChestPeerOwner, ExpectedXp(ChestPeerOwner, kill));
                    Observe(last, third, ExpectedXp(third, kill));
                    if (!stale)
                        Observe(lead, Owner, ExpectedXp(Owner, kill));
                }
                finally
                {
                    foreach (int id in ids)
                        Report(id, $"kill-{kill}");
                }
            }
            Console.WriteLine("TEAM_ARMOR_PEER_XP_WIRE=PASS");
            if (setup != null)
                ChestLogout(setup, connection, spawner);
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
        if (zoning)
            Console.WriteLine($"CONNECTED_TEAM_ARMOR_XP=PASS RECIPIENTS=3 RECONNECT=YES ZONE=YES RESTART=YES STALE={stale}");
        else
            Console.WriteLine($"CONNECTED_TEAM_ARMOR_XP=PASS SCENARIO={scenario} RECIPIENTS=3 GM=0 KILLS={kills} RECONNECT=YES RESTART=YES STALE={stale}");

        ConnectedWireClient EnterLeader()
        {
            if (normal)
                return EnterChest(fixture, password, out _, observeCorpsePrefixes: true);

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
            if (zoning)
            {
                Command(reconnect, ".tp 100 0 100 800");
                reconnect.Wait<N3TeleportMessage>();
                reconnect.Wait<ZoneRedirectionMessage>();
            }
            using var otherZone = zoning ? EnterChestTicket(fixture, ticket) : null;
            var equip = otherZone ?? reconnect;
            equip.Send(new ClientMoveItemToInventoryMessage
            {
                Identity = ChestCharacter(Owner), SourceContainer = new Identity { Type = IdentityType.Inventory, Instance = 64 },
                TargetPlacement = hands
            }, Owner);
            equip.Wait<ContainerAddItemMessage>(m => m.TargetPlacement == hands);
            CheckArmor(1);
            if (!zoning)
            {
                ChestLogout(reconnect, connection);
                return EnterChest(fixture, password, out _, observeCorpsePrefixes: true);
            }
            Command(equip, ".tp 100 0 100 4582");
            equip.Wait<N3TeleportMessage>();
            equip.Wait<ZoneRedirectionMessage>();
            return EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
        }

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

        long Stat(int owner, CharacterStat stat) => FixtureSql.Scalar(connection,
            $"SELECT COALESCE(MAX(StatValue),0) FROM stats WHERE Instance={owner} AND Type=50000 AND StatId={(int)stat}");

        void Report(int owner, string phase)
        {
            long pending = FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM character_world_kill_xp WHERE CharacterId={owner}");
            Console.WriteLine($"TEAM_ARMOR_RESULT scenario={scenario} phase={phase} char={owner} xp={Stat(owner, CharacterStat.XP)} "
                + $"level={Stat(owner, CharacterStat.Level)} pending={pending} wearer={wearers.Contains(owner)}");
        }

        void Observe(ConnectedWireClient wire, int owner, int xp)
        {
            try
            {
                ReadWorldKillXpMessage(wire, (StatMessage m) => m.Identity == ChestCharacter(owner)
                    && m.Stats.Any(s => s.Value1 == CharacterStat.XP && s.Value2 == xp));
                Console.WriteLine($"TEAM_ARMOR_WIRE char={owner} xp={xp}");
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

        void Seed(int owner, int instance, int low, int slot)
        {
            var item = templates.Require(low);
            Require(item.Name.StartsWith("Living Cyber Armor", StringComparison.OrdinalIgnoreCase)
                && templates.Require(low + 1).Name == item.Name, "team-armor-original-template");
            inventory.Insert(new ItemInstanceRecord
            {
                InstanceId = instance, ContainerType = (int)IdentityType.ArmorPage, ContainerInstance = owner,
                ContainerPlacement = slot, ItemType = item.ItemType, LowId = low, HighId = low + 1,
                Quality = 1, StackCount = 1
            });
        }

        void CheckArmor(int quality)
        {
            for (int i = 0; i < wearers.Length; i++)
            {
                var items = inventory.GetCarriedItems(wearers[i]);
                foreach (var (id, slot) in new[] { (gloves + i * 2, hands), (gloves + i * 2 + 1, feet) })
                    Require(items.Any(item => item.InstanceId == id && item.Quality == quality && item.ContainerPlacement == slot
                        && item.ContainerType == (int)IdentityType.ArmorPage), $"team-armor-ql-{id}-{quality}");
                Console.WriteLine($"TEAM_ARMOR_QL char={wearers[i]} hands={quality} feet={quality}");
            }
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
                bool waiting = id == Owner && pending;
                Report(id, pending ? "failed-delivery" : "verified");
                Require(Stat(id, CharacterStat.XP) == (waiting ? Initial(id) : ExpectedXp(id, kills))
                    && Stat(id, CharacterStat.Level) == (wearers.Contains(id) && !waiting ? 2 : 1)
                    && Stat(id, CharacterStat.SK) == 0 && (zoning || Stat(id, CharacterStat.GmLevel) == 0)
                    && Stat(id, CharacterStat.ClanRedeemed) == 0 && Stat(id, CharacterStat.PersonalResearchGoal) == 0
                    && FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM characterresearch WHERE CharacterId={id}") == 0
                    && dao.LoadPendingWorldKillXp(id).Count == (waiting ? 1 : 0), $"team-armor-progression-{id}");
            }
        }
    }
}
#endif
