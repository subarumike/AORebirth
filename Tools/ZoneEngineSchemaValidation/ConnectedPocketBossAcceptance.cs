#if MISSION_CHEST_CONNECTED_TESTS
using System.Security.Cryptography;
using System.Xml.Linq;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;

static partial class ConnectedAcceptanceSmoke
{
    // Independent PB-002 reward expectations, in order of ascending device level then playfield.
    sealed record PocketCase(int Crystal, string Name, int[] Pattern, (int Id, int Ql)[] Rewards);

    static readonly PocketCase[] PocketCases =
    [
            new(239588, "Wala", [242806, 239581, 239582, 239583, 239584, 239585, 239586, 239587], [(235482, 60), (236080, 60), (236095, 40), (236097, 60), (236128, 40), (236130, 60)]),
            new(231503, "Gracious Soul Dredge", [242684, 231496, 231497, 231498, 231499, 231500, 231501, 231502], [(219133, 140), (235584, 80), (235773, 140), (235774, 160), (235790, 150), (235791, 160), (235805, 120)]),
            new(231512, "Spiritless Soul Dredge", [242685, 231505, 231506, 231507, 231508, 231509, 231510, 231511], [(219134, 150), (235585, 90), (235806, 130), (235807, 140), (235808, 150), (235809, 160), (235824, 120)]),
            new(231530, "Adobe Suzerain", [242687, 231523, 231524, 231525, 231526, 231527, 231528, 231529], [(219135, 170), (235586, 110), (235792, 170), (235825, 150), (235826, 160), (235827, 170), (235842, 150)]),
            new(231539, "Iunmin", [242688, 231532, 231533, 231534, 231535, 231536, 231537, 231538], [(235413, 120), (235589, 150), (235843, 170), (235857, 120), (235858, 150), (235859, 170), (235874, 120)]),
            new(239498, "The Abysmal Lord", [242796, 239491, 239492, 239493, 239494, 239495, 239496, 239497], [(235756, 130)]),
            new(231899, "The Penumbral Spirit Hunter", [242728, 231892, 231893, 231894, 231895, 231896, 231897, 231898], [(235437, 180), (235590, 210), (235879, 210), (235895, 200), (235912, 180), (235913, 200), (235930, 180)]),
            new(231971, "Alatyr", [242735, 231964, 231965, 231966, 231967, 231968, 231969, 231970], [(235487, 180), (235625, 210), (236117, 180), (236118, 190), (236119, 210), (236136, 180), (236157, 180)]),
            new(232106, "Shake", [242750, 232099, 232100, 232101, 232102, 232103, 232104, 232105], [(235490, 240), (235611, 240), (236107, 240), (236120, 240), (236137, 240), (236159, 240), (236249, 240)]),
            new(231881, "Quondam", [242726, 231874, 231875, 231876, 231877, 231878, 231879, 231880], [(235419, 250), (235524, 260), (235830, 260), (235845, 240), (235860, 180), (235861, 200), (235862, 220)]),
            new(231827, "Defiler of Scheol", [242720, 231820, 231821, 231822, 231823, 231824, 231825, 231826], [(219137, 230)]),
            new(234161, "Agent of Decay", [242770, 234154, 234155, 234156, 234157, 234158, 234159, 234160], [(235847, 280)]),
            new(234215, "Bia", [242776, 234208, 234209, 234210, 234211, 234212, 234213, 234214], [(235899, 280)]),
            new(234161, "Agent of Decay", [242770, 234154, 234155, 234156, 234157, 234158, 234159, 234160], [(235847, 280)]),
    ];

    public static void ValidatePocketBosses(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string root = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName)!;
        Require(Path.IsPathFullyQualified(root) && GameDataPaths.ResolveOverrideRoot() == null, "pb-canonical-only");
        var data = new GameDataStore(new SilentLogger());
        var templates = new ItemTemplateCatalog(data, new SilentLogger());
        var points = new[] { 4310, 4320, 4321, 4328, 4389, 4505, 4540, 4544, 4605, 4872, 4880 }
            .SelectMany(field => data.GetPlayfieldSpawns(field).Spawns.Where(p => p.HashText == "JHBL")
                .Select(p => (field, p))).OrderBy(x => x.p.MinLevel).ThenBy(x => x.field).ToArray();
        Require(points.Length == PocketCases.Length, "pb-placement-count");
        int[] shops = [800, 566, 655];
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string? previous = Environment.GetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION");
        try
        {
            Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", fixture.ConnectionString);
            var config = XDocument.Load(fixture.ConfigPath);
            config.Root!.SetElementValue("LoginPort", fixture.LoginPort);
            config.Save(fixture.ConfigPath);
            fixture.ConfigureOwnedWorld();
            EnsureChestFixtureTable(connection, "login", wholeFile: true);
            EnsureChestFixtureTable(connection, "charactersperks", wholeFile: true);
            foreach (string table in new[] { "vendors", "vendortemplate", "shopinventorytemplates" })
                EnsureChestFixtureTable(connection, table);

            var gate = data.GetPlayfieldGeometry(4328).Dynels!.Dynels.Single(d => d.IdentityInstance == unchecked((int)0xC00410E8));
            var program = DynelEventSpells.WithOnUseFromDynel(templates.Require(gate.TemplateId), gate);
            Require(program.SpellList.TryGetValue(AORebirth.Enums.EventType.OnTargetInVicinity, out var routes)
                && routes.Any(row => row.FunctionType == (int)AORebirth.Enums.FunctionType.TeleportProxy2
                    && PortalDoorLandingResolver.TryParseProxyDestination(row.Arguments, 0, false, out var destination)
                    && destination.PlayfieldId == 4389), "pb-raid-pad");
            var inventory = new MySqlInventoryRepository(new SilentLogger());
            var actors = Enumerable.Range(0, points.Length).Select(i => (id: 41001 + i, account: "pocket" + i)).ToArray();
            const int companionId = 41015;
            const string companionName = "pocketcompanion";
            SeedBackpackPlayers(connection, password, [.. actors, (companionId, companionName)]);
            FixtureSql.Execute(connection, $"UPDATE stats SET StatValue=220 WHERE Instance={companionId} AND StatId={(int)CharacterStat.Level}");
            int next = inventory.LeaseInstanceIdBlock(actors.Length * 4);
            var results = new Dictionary<int, CraftRow>();
            var rewards = new Dictionary<int, CraftRow>();
            FixtureFailure? raidFailure = null;
            for (int i = 0; i < actors.Length; i++)
            {
                var (id, account) = actors[i];
                int shop = shops[i % shops.Length];
                var vendor = data.GetPlayfieldSpawns(shop).Spawns.Single(p => p.HashText == "SCMR");
                SeedDreadlochLocation(connection, shop, vendor.Position, id);
                void Set(CharacterStat stat, int value) =>
                    FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{id},{(int)stat},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");
                Set(CharacterStat.Level, 220);
                Set(CharacterStat.Cash, 500000000);
                Set(CharacterStat.Expansion, 171);
                Set(CharacterStat.NanoProgramming, 2000);
                Set(CharacterStat.QuantumFT, 1800);
                Set(CharacterStat.BodyDevelopment, 5000);
                Set(CharacterStat.Health, 40000);
                Set(CharacterStat.MartialArts, 2800);
                Set(CharacterStat.PhysicalInit, 2000);
                Set(CharacterStat.EvadeClsC, 2600);
                Set(CharacterStat.DodgeRanged, 2600);
                Set(CharacterStat.DuckExp, 2600);
                // Non-GM combat accelerator, matching the connected encounter fixture.
                Set(CharacterStat.MeleeDamageModifier, 500000);
                if (points[i].p.MinLevel == 270)
                {
                    // The live Pandemonium population is also hostile during the fixture.
                    // Use the connected encounter survival stats, without its GM mode.
                    Set(CharacterStat.BodyDevelopment, 5000000);
                    Set(CharacterStat.Health, 10000000);
                    Set(CharacterStat.DMSModifier, 100000);
                    Set(CharacterStat.MeleeDamageModifier, 2000000);
                }
                Set(CharacterStat.GmLevel, 0);
                for (int k = 0; k < 4; k++)
                {
                    int piece = PocketCases[i].Pattern[k];
                    var template = templates.Require(piece);
                    inventory.Insert(new ItemInstanceRecord
                    {
                        InstanceId = next++, ContainerType = (int)IdentityType.Inventory, ContainerInstance = id,
                        ContainerPlacement = 64 + k, ItemType = template.ItemType, LowId = piece, HighId = piece,
                        Quality = template.Quality, StackCount = 1, Source = ItemSource.Loot
                    });
                }
            }
            Require(FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM login WHERE GM<>0") == 0, "pb-non-gm");

            CraftRow[] Held(int id) => ReadCraftRows(connection, id).Where(r => r.Page == (int)IdentityType.Inventory).ToArray();
            void Phase(Action run)
            {
                using var world = new ConnectedEngineProcess(worldBinary, false, fixture, root, world: true);
                using var login = new ConnectedEngineProcess(loginBinary, true, fixture, root);
                using var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, root);
                Console.WriteLine($"PB_ZONE_PID={zone.Id}");
                run();
                zone.Stop();
                login.Stop();
                world.Stop();
            }

            Phase(() =>
            {
                for (int i = 0; i < actors.Length; i++)
                {
                    var (id, account) = actors[i];
                    var test = PocketCases[i];
                    int ql = templates.Require(test.Crystal).Quality;
                    int tier = (ql + 24) / 25 * 25;
                    Console.WriteLine($"PB_SHOP field={shops[i % shops.Length]} owner={id} crystal={test.Crystal} ql={ql} tier={tier}");
                    using var client = EnterChest(fixture, password, out _, account, id);
                    var merchant = FindDreadlochNpc(client, "Source Crystal Merchant");
                    void Buy(int low)
                    {
                        SendChestUse(client, merchant.Identity, id);
                        var stock = client.Wait<ShopUpdateMessage>();
                        var slots = stock.VendingMachineSlots;
                        int pick = Array.FindIndex(slots, s => s.ItemLowId == low && s.Quality == tier);
                        Require(pick >= 0, "pb-stock-" + low);
                        var trade = new TradeMessage { Identity = ChestCharacter(id), Target = stock.Identity,
                            Container = new Identity { Type = IdentityType.ShopInventory, Instance = pick }, Action = TradeAction.AddItem };
                        client.Send(trade, id);
                        trade.Action = TradeAction.Accept;
                        client.Send(trade, id);
                        client.Send(trade, id);
                        Until(() => Held(id).Count(r => r.Low == low && r.Quality == tier) == 1, "pb-purchase-" + low);
                    }
                    Buy(229603);
                    Buy(229659);
                    int[] pattern = test.Pattern;
                    int basis = pattern[0];
                    foreach (var pair in new[] { (pattern[1], pattern[4]), (pattern[2], pattern[5]),
                        (pattern[3], pattern[6]), (229603, pattern[7]), (229659, test.Crystal) })
                    {
                        var rows = Held(id);
                        DragCraftPair(client, id, rows.Single(r => r.Low == pair.Item1).Slot, rows.Single(r => r.Low == basis).Slot);
                        Until(() => Held(id).Any(r => r.Low == pair.Item2 && r.Quality == ql), "pb-craft-" + pair.Item2);
                        basis = pair.Item2;
                    }
                    var crystal = Held(id).Single();
                    results.Add(id, crystal);
                    PocketUse(client, id, crystal.Slot, merchant.Identity);
                    ChestLogout(client, connection, id);
                    Require(Held(id).Single() == crystal, "pb-invalid-consumed");
                    Console.WriteLine($"PB_CRAFT=PASS owner={id} result={crystal.Low} instance={crystal.Instance}");
                }
            });
            // Only the offline starting location changes between fixture phases. The same
            // item and character rows must come back through Login, World and Zone.
            float[] outside = [gate.Position.X + 4, gate.Position.Y, gate.Position.Z];
            SeedDreadlochLocation(connection, 4328, outside, companionId);
            for (int i = 0; i < actors.Length; i++)
            {
                if (points[i].field == 4389)
                    SeedDreadlochLocation(connection, 4328, outside, actors[i].id);
                else
                    SeedDreadlochLocation(connection, points[i].field, points[i].p.Position, actors[i].id);
            }

            Phase(() =>
            {
                ConnectedWireClient Connect(int i) => EnterChest(fixture, password, out _,
                    actors[i].account, actors[i].id, observeCorpsePrefixes: true);
                try
                {
                    // An orphaned 4389 save is correctly returned to Caina. Use the real raid gate.
                    int raid = actors.Length - 1;
                    Require(points[raid].field == 4389, "pb-raid-resource");
                    using var partner = EnterChest(fixture, password, out _, companionName, companionId);
                    var captain = actors[raid];
                    using var leader = EnterChest(fixture, password, out var ticket, captain.account, captain.id);
                    // Wait for both players to appear before sending the invitation.
                    void See(ConnectedWireClient viewer, int other)
                    {
                        bool IsOther(SimpleCharFullUpdateMessage m) => m.Identity == ChestCharacter(other);
                        if (!viewer.Received.OfType<SimpleCharFullUpdateMessage>().Any(IsOther))
                            viewer.Wait<SimpleCharFullUpdateMessage>(IsOther, trace: false);
                    }
                    See(leader, companionId);
                    See(partner, captain.id);
                    FormWorldKillXpTeam(leader, partner, captain.id, companionId);
                    leader.Send(new RaidCmdMessage { Identity = ChestCharacter(captain.id), Command = 1 }, captain.id);
                    leader.Wait<RaidMessage>();
                    Console.WriteLine("PB_RAID=FORMED");
                    // This is a vicinity event. Walk in from outside after converting the team.
                    leader.ReceiveWhileMoving();
                    ZoneRedirectionMessage? redirect = null;
                    for (int step = 1; step <= 6 && redirect == null; step++)
                    {
                        MoveDreadlochFighter(leader, captain.id, new Vector3(gate.Position.X + 1.5f + (6 - step) * (5.5f / 6),
                            gate.Position.Y, gate.Position.Z));
                        redirect = leader.ObserveFor(TimeSpan.FromMilliseconds(350)).OfType<ZoneRedirectionMessage>().FirstOrDefault();
                    }
                    var endpoint = redirect ?? leader.Wait<ZoneRedirectionMessage>(timeout: TimeSpan.FromSeconds(60), trace: false);
                    Require(endpoint.ServerIpAddress.Equals(System.Net.IPAddress.Loopback) && endpoint.ServerPort == fixture.ZonePort, "pb-raid-redirect");
                    using var inside = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
                    VerifyDreadlochPlayfield(inside, 4389);
                    Console.WriteLine("PB_RAID=INSIDE");
                    float[] pos = points[raid].p.Position;
                    See(inside, captain.id);
                    var start = PlayerCoordinates(inside, captain.id);
                    int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Pow(pos[0] - start.X, 2) + Math.Pow(pos[2] - start.Z, 2))));
                    Console.WriteLine($"PB_RAID_WALK={steps}");
                    for (int step = 1; step <= steps; step++)
                    {
                        Thread.Sleep(250);
                        float t = step / (float)steps;
                        MoveDreadlochFighter(inside, captain.id, new Vector3(start.X + 1.5f + t * (pos[0] - start.X),
                            start.Y + t * (pos[1] - start.Y), start.Z + t * (pos[2] - start.Z)));
                    }
                    Activate(raid, inside);
                    Fight(raid, inside);
                }
                catch (FixtureFailure error)
                {
                    Console.WriteLine("PB_RAID_FAILURE=" + error.Message);
                    raidFailure = error;
                }

                // Both clients have sent duplicate activation requests before either fight is resolved.
                using (var first = Connect(0))
                using (var second = Connect(1))
                {
                    Activate(0, first);
                    Activate(1, second);
                    Fight(0, first);
                    Fight(1, second);
                }
                for (int i = actors.Length - 2; i >= 2; i--)
                {
                    using var client = Connect(i);
                    Activate(i, client);
                    Fight(i, client);
                }

                void Activate(int i, ConnectedWireClient client)
                {
                    var (field, point) = points[i];
                    var (id, account) = actors[i];
                    var test = PocketCases[i];
                    var crystal = results[id];
                    Console.WriteLine($"PB_ACTIVATE owner={id} field={field} device={point.MinLevel} crystal={test.Crystal}");
                    CheckCraftWire(client, [crystal]);
                    VerifyDreadlochPlayfield(client, field);
                    bool Match(SimpleItemFullUpdateMessage item) => item.Stats.Any(s =>
                        s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 == 227466)
                        && AtDreadlochPoint(item.Coordinate, point.Position[0], point.Position[2], 1);
                    var device = client.Received.OfType<SimpleItemFullUpdateMessage>().FirstOrDefault(Match)
                        ?? client.Wait<SimpleItemFullUpdateMessage>(Match, trace: false);
                    PocketUse(client, id, crystal.Slot, device.Identity);
                    PocketUse(client, id, crystal.Slot, device.Identity);
                }

                void Fight(int i, ConnectedWireClient client)
                {
                    var (field, point) = points[i];
                    int id = actors[i].id;
                    var test = PocketCases[i];
                    var crystal = results[id];
                    var boss = FindDreadlochNpc(client, test.Name);
                    Require(boss.Level == crystal.Quality, "pb-boss-level");
                    Until(() => Held(id).Length == 0, "pb-consume");
                    Require(FixtureSql.Scalar(connection, $"SELECT COUNT(*) FROM item_instances WHERE InstanceId={crystal.Instance} AND ContainerType={(int)IdentityType.None}") == 1, "pb-retire");
                    // Maelstrom prevents a fight start. Synchronize on its actual NCU clear.
                    client.ReceiveWhileMoving();
                    bool Cleared(BuffMessage m) => m.Identity == ChestCharacter(id) && m.NanoProgram.Instance == 229953 && m.Action == 0;
                    if (!client.Received.OfType<BuffMessage>().Any(Cleared))
                        client.Wait<BuffMessage>(Cleared, TimeSpan.FromSeconds(90), trace: false);
                    Require(client.Received.OfType<CastNanoSpellMessage>().Count(m => m.NanoId == 229953) == 1, "pb-maelstrom");
                    Console.WriteLine($"PB_MAELSTROM=PASS owner={id}");
                    MoveDreadlochFighter(client, id, boss.Coordinates);
                    AttackDreadlochNpc(client, id, boss.Identity);
                    var corpse = client.Wait<ConnectedCorpseObservation>(c => c.DeadNpc == boss.Identity && c.PlayfieldId == field,
                        TimeSpan.FromSeconds(100), trace: false);
                    Require(client.Received.OfType<AttackInfoMessage>().Any(hit => hit.Identity == ChestCharacter(id)
                        && hit.Target == boss.Identity), "pb-damage");
                    MoveDreadlochFighter(client, id, corpse.Position);
                    SendChestUse(client, corpse.Identity, id);
                    var opened = client.Wait<InventoryUpdateMessage>(m => m.BagIdentity == corpse.Identity);
                    var symbs = opened.Entries.Where(e => templates.Require(e.LowId).Name.Contains(" Symbiant, ", StringComparison.Ordinal)).ToArray();
                    Require(symbs.Length > 0 && symbs.All(s => s.LowId == s.HighId && test.Rewards.Contains((s.LowId, s.Quality))), "pb-reward-" + test.Crystal);
                    var take = symbs.First();
                    var source = new Identity { Type = IdentityType.Backpack, Instance = opened.SlotnumberInMainInventory << 16 | take.Slotnumber };
                    client.Send(new ClientMoveItemToInventoryMessage { Identity = ChestCharacter(id), SourceContainer = source, TargetPlacement = 80 }, id);
                    Until(() => Held(id).Any(r => r.Slot == 80 && r.Low == take.LowId && r.Quality == take.Quality), "pb-transfer");
                    rewards.Add(id, Held(id).Single());
                    Require(client.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name == test.Name)
                        .Select(m => m.Identity).Distinct().Count() == 1, "pb-duplicate-boss");
                    // Open combat in Caina can legitimately refuse voluntary logout.
                    // Dispose the socket there and test durable recovery on the next login.
                    if (point.MinLevel != 270)
                        ChestLogout(client, connection, id);
                    Console.WriteLine($"PB_LOOT=PASS field={field} device={point.MinLevel} actor={test.Name} reward={take.LowId} ql={take.Quality}");
                }
            });

            Phase(() =>
            {
                foreach (var (id, account) in actors.Where(actor => rewards.ContainsKey(actor.id)))
                {
                    using var client = EnterChest(fixture, password, out _, account, id);
                    CheckCraftWire(client, [rewards[id]]);
                    Require(Held(id).Single() == rewards[id], "pb-restart");
                    Console.WriteLine($"PB_RESTART=PASS owner={id} reward={rewards[id].Low}");
                    if (id < actors[^2].id)
                        ChestLogout(client, connection, id);
                }
            });
            if (raidFailure != null) throw raidFailure;
            Require(rewards.Count == points.Length, "pb-reward-count");
            Console.WriteLine($"CONNECTED_POCKET_BOSS=PASS PLAYERS={actors.Length} CRAFTED={results.Count} REWARDS={rewards.Count}");
        }
        finally { Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", previous); }
    }

    static void PocketUse(ConnectedWireClient client, int id, int slot, Identity target)
    {
        client.Send(new LookAtMessage { Identity = ChestCharacter(id), Target = target, ReturnInfo = 1 }, id);
        SendChestUse(client, new Identity { Type = IdentityType.Inventory, Instance = slot }, id);
    }
}
#endif
