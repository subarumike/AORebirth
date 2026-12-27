using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    static readonly int[] WinterFields = [710, 540, 655, 790, 9041, 800, 545, 730, 615];
    static int WinterOwner(int field) => 20000 + field;
    static string WinterAccount(int field) => "winter" + field;
    static PlayfieldSpawnEntry[] WinterRows(GameDataStore data, int field) =>
        data.GetPlayfieldSpawns(field).Spawns.Where(row => row.Extensions?.Events?.Any(e => e.Name == "christmas_all") == true)
            .OrderByDescending(row => row.HashText == "GTBX").ThenByDescending(row => row.HashText is "GERL" or "GFLE" or "PNCM").ToArray();

    // Use a separate application directory so config changes cannot reach the developer's engines.
    static string WinterZone(string source, DisposableSchemaDatabase fixture, string root)
    {
        Require(!File.Exists(Path.Combine(root, "..", "Config", "Gameplay.json")), "christmas-shadow-config");
        string directory = Path.GetDirectoryName(Path.GetFullPath(source))!;
        string target = Path.Combine(fixture.DirectoryPath, "winter");
        foreach (string file in Directory.EnumerateFiles(directory, "*", new EnumerationOptions
            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
        {
            string relative = Path.GetRelativePath(directory, file);
            if (relative.Split(Path.DirectorySeparatorChar)[0] is not ("Content" or "Config" or "runtimes" or "XML Data")
                && (Path.GetDirectoryName(relative) != "" || Path.GetExtension(file) is not (".dll" or ".json")))
                continue;
            string destination = Path.Combine(target, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        string assembly = Path.Combine(target, Path.GetFileName(source));
        Require(SHA256.HashData(File.ReadAllBytes(assembly)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(source))),
            "christmas-zone-binary");
        return assembly;
    }

    static void ValidateChristmas(string source, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlCharacterPersistenceDao inventory)
    {
        string binary = WinterZone(source, fixture, root);
        // Use the same bounded initial and recent engine logs as the dungeon journeys.
        string artifacts = Path.Combine(ArtifactRoot(), "connected-christmas-" + fixture.FixtureId);
        string path = Path.Combine(Path.GetDirectoryName(binary)!, "Config", "Gameplay.json");
        byte[] packaged = File.ReadAllBytes(path);
        var config = JsonNode.Parse(packaged)!;
        var events = config["events"]!;
        events["halloween"]!["enabled"] = true;
        var master = events["seasonal"]!["christmas_all"]!;
        var rows = WinterFields.SelectMany(id => WinterRows(data, id)).ToArray();
        Require(rows.Length == 811 && rows.Select(r => r.HashText).Distinct().Count() == 30 &&
            rows.Single(r => r.HashText == "FATM").Extensions.Events.Length == 1 &&
            rows.All(r => r.Extensions.SeasonalMaster == "christmas_all" && r.Extensions.Events.All(t => t.Active)) &&
            rows.Single(r => r.HashText == "GFLE").Extensions.SeasonalMaster == "christmas_all", "christmas-gates");

        bool showDecor = false, showWild = false;
        void Configure(string mode, bool decor = false, bool quests = false, bool shop = false, bool leets = false)
        {
            showDecor = mode != "off" && decor;
            showWild = mode != "off" && leets;
            master["mode"] = mode;
            bool winter = DateTime.UtcNow.Month is 12 or 1;
            master["startUtc"] = winter ? "12-01 00:00" : "02-01 00:00";
            master["endUtc"] = winter ? "02-01 00:00" : "12-01 00:00";
            var categories = master["categories"]!;
            categories["christmas_decor"] = decor;
            categories["christmas_quests"] = quests;
            categories["christmas_fc_shop"] = shop;
            categories["christmas_leets"] = leets;
            File.WriteAllText(path + ".tmp", config.ToJsonString());
            File.Move(path + ".tmp", path, true);
            Console.WriteLine($"CHRISTMAS_MODE={mode} decor={decor} quests={quests} shop={shop} leets={leets} start={master["startUtc"]} end={master["endUtc"]}");
        }

        ConnectedWireClient Visit(int field)
        {
            Console.WriteLine($"CHRISTMAS_VISIT={field}");
            long saved = FixtureSql.Scalar(connection, $"SELECT Playfield FROM characters WHERE Id={WinterOwner(field)}");
            Require(saved == field, $"christmas-saved-field-{field}-found-{saved}");
            var client = EnterChest(fixture, password, out _, WinterAccount(field), WinterOwner(field));
            client.ObserveDespawns = true;
            client.ReceiveWhileMoving();
            return client;
        }

        static void Drain(ConnectedWireClient client, double seconds)
        {
            foreach (var _ in client.ObserveFor(TimeSpan.FromSeconds(seconds))) { }
        }

        static bool Item(SimpleItemFullUpdateMessage m, int low, int high) =>
            m.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 >= low && s.Value2 <= high);

        Dictionary<string, Identity> Snapshot(ConnectedWireClient client, int field, params string[] expected)
        {
            static string? ActorName(string hash) => hash switch
            {
                "SALE" => "Santa Leet",
                "GERL" => "Gingerleet",
                "PNCM" => "Phasefront Chimera - Mistletoe Master",
                "PFPO" => "Phasefront Phantom - Candy Cane Flyer",
                "PSSW" => "Phasefront Snow Speeder",
                "PFSL" => "Phasefront Sleigh",
                "GFLE" => "Gift-Wrapped Leet",
                "FATM" => "Father Time",
                _ => null
            };

            var sites = WinterRows(data, field);
            var anchor = sites[0].Position;
            bool NearDecoration(PlayfieldSpawnEntry row) => row.StaticTemplateId != null && row.UseQuestHash == null &&
                Math.Abs(row.Position[0] - anchor[0]) < 9 && Math.Abs(row.Position[2] - anchor[2]) < 9;
            bool Matches(SimpleItemFullUpdateMessage item, PlayfieldSpawnEntry row) =>
                row.StaticTemplateId is int template && Item(item, template, template)
                && Math.Abs(item.Coordinate.X - row.Position[0]) < .1
                && Math.Abs(item.Coordinate.Z - row.Position[2]) < .1;
            var live = new Dictionary<Identity, (string Kind, float X, float Z)>();
            var objects = new Dictionary<Identity, SimpleItemFullUpdateMessage>();
            void Track(object body)
            {
                Require(body is not SimpleItemFullUpdateMessage item || !Item(item, 259914, 259914),
                    $"christmas-held-box-visible-{field}");
                if (body is SimpleCharFullUpdateMessage npc && npc.Identity != ChestCharacter(WinterOwner(field)))
                    live[npc.Identity] = (npc.Name.TrimEnd('\0'), npc.Coordinates.X, npc.Coordinates.Z);
                if (body is SimpleItemFullUpdateMessage obj && obj.Instance == 0)
                    objects[obj.Identity] = obj;
                if (body is DespawnMessage gone)
                {
                    live.Remove(gone.Identity);
                    objects.Remove(gone.Identity);
                }
            }
            // New actors and static items arrive in separate packets, sometimes on
            // separate ticks. Keep the same deadline and all exact-count checks.
            foreach (var body in client.Received) Track(body);
            var decorations = sites.Where(NearDecoration).ToArray();
            bool Missing(PlayfieldSpawnEntry row) => !objects.Values.Any(item => Matches(item, row));
            bool Pending() => expected.Any(hash => !live.Values.Any(npc => npc.Kind == ActorName(hash)))
                || showDecor && decorations.Any(Missing);
            if (Pending())
            {
                Console.WriteLine($"CHRISTMAS_PENDING={field} ACTORS={string.Join(",", expected)} ITEMS={string.Join(",", decorations.Where(Missing).Select(row => row.HashText))}");
                foreach (var body in client.ObserveFor(TimeSpan.FromSeconds(15)))
                {
                    Track(body);
                    if (!Pending()) break;
                }
            }
            var arrival = client.Received.OfType<PlayfieldAnarchyFMessage>().Last().PlayfieldId2.Instance;
            Require(arrival == field, $"christmas-arrival-{field}-found-{arrival}");
            Console.WriteLine($"CHRISTMAS_NEARBY={live.Count} ITEMS={client.Received.OfType<SimpleItemFullUpdateMessage>().Count()} NAMES={string.Join(",", live.Values.Select(n => n.Kind).Distinct().Take(12))}");
            var found = new Dictionary<string, Identity>();
            int near = 0;
            foreach (var row in sites)
            {
                if (NearDecoration(row))
                {
                    int visible = objects.Values.Count(item => Matches(item, row));
                    Require(visible == (showDecor ? 1 : 0), $"christmas-objects-{field}-{row.HashText}-{visible}");
                    near += visible;
                }
                string? name = ActorName(row.HashText);
                if (name == null) continue;
                // A resident world encounter is already alive before a visitor enters. Count
                // every visible copy, including ones outside its original random spawn circle.
                // The canonical activation test checks the actual initial roll at creation.
                var matches = live.Where(p => p.Value.Kind == name && (row.HashText == "FATM" ||
                    Math.Abs(p.Value.X - row.Position[0]) <= row.Radius + .1 &&
                    Math.Abs(p.Value.Z - row.Position[2]) <= row.Radius + .1)).ToArray();
                if (row.HashText == "FATM" && matches.Length == 1)
                {
                    var seen = matches[0];
                    float dx = seen.Value.X - row.Position[0], dz = seen.Value.Z - row.Position[2];
                    Console.WriteLine($"CHRISTMAS_RESIDENT={field} AT={seen.Value.X:F3},{seen.Value.Z:F3} OFFSET={dx:F3},{dz:F3}");
                    var update = client.Received.OfType<SimpleCharFullUpdateMessage>().Last(m => m.Identity == seen.Key);
                    Require(update.MonsterData == 296486 && data.GetPlayfieldMetaData(field)!.TryGetOutdoorGrid(out _, out _, out var size)
                        && Math.Floor(row.Position[0] / size) == Math.Floor(seen.Value.X / size)
                        && Math.Floor(row.Position[2] / size) == Math.Floor(seen.Value.Z / size), "christmas-resident-site");
                }
                Require(matches.Length == (expected.Contains(row.HashText) ? 1 : 0),
                    $"christmas-{field}-{row.HashText}-members-{matches.Length}");
                if (matches.Length == 1)
                {
                    var actor = client.Received.OfType<SimpleCharFullUpdateMessage>().Last(m => m.Identity == matches[0].Key);
                    Require(actor.MonsterData > 0 && actor.MonsterScale > 0 && actor.CharacterInfo is SimpleNpcInfo
                        && actor.Level == row.MinLevel, $"christmas-appearance-{field}-{name}");
                    Console.WriteLine($"CHRISTMAS_ACTOR={field} {name} MD={actor.MonsterData} SCALE={actor.MonsterScale} LEVEL={actor.Level}");
                    found.Add(row.HashText, actor.Identity);
                }
            }
            Require(found.Count == expected.Length && found.Values.Distinct().Count() == found.Count, "christmas-members");
            int wild = live.Values.Count(v => v.Kind is "Antleet" or "Iceleet");
            if (field is 545 or 730)
                Require(showWild ? wild > 0 : wild == 0, $"christmas-wild-{field}-{wild}");
            Console.WriteLine($"CHRISTMAS_FIELD={field} LIVE={string.Join(",", found.Keys)} DECOR_NEAR={near} WILD={wild}");
            return found;
        }

        const int origin = 710;
        int owner = WinterOwner(origin);
        Configure("off", true, true, true, true);
        // A held world placement must not invalidate an item acquired before shutdown.
        var repository = new MySqlInventoryRepository(new SilentLogger());
        var outdoor = new WinterJourney(fixture, connection, data, password, inventory);
        outdoor.Seed(repository);
        int reward = repository.LeaseInstanceIdBlock(1);
        repository.Insert(new ItemInstanceRecord
        {
            InstanceId = reward, ContainerType = (int)IdentityType.Inventory, ContainerInstance = owner,
            ContainerPlacement = 64, ItemType = 0xC76D, LowId = 259914, HighId = 259914,
            Quality = 1, StackCount = 1, Source = AORebirth.Enums.ItemSource.Loot
        });
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Console.WriteLine($"CHRISTMAS_ZONE={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            using (var client = Visit(origin))
            {
                Drain(client, 4);
                Snapshot(client, origin);
                var halloween = client.Received.OfType<SimpleItemFullUpdateMessage>().First(i => Item(i, 301382, 301387)).Identity;
                var ordinary = client.Received.OfType<SimpleCharFullUpdateMessage>()
                    .First(i => i.Identity != ChestCharacter(owner) && i.Name.TrimEnd('\0') is ("Unicorn Specialist" or "Paolo Turin" or "Unicorn Squadleader" or "Male Lieutenant")).Identity;
                Configure("manual", leets: true);
                Drain(client, 7);
                Snapshot(client, origin);
                Configure("manual", quests: true);
                Drain(client, 7);
                var santa = Snapshot(client, origin, "SALE")["SALE"];
                Configure("manual", decor: true, quests: true);
                Drain(client, 7);
                var active = Snapshot(client, origin, "SALE");
                Require(active["SALE"] == santa, "christmas-quest-continuity");
                Configure("manual", decor: true, quests: true);
                Drain(client, 7);
                var repeated = Snapshot(client, origin, "SALE");
                Require(active.All(p => repeated[p.Key] == p.Value), "christmas-duplicate-on-reload");
                Configure("manual", decor: true);
                Drain(client, 7);
                Snapshot(client, origin);
                Configure("off", true, true, true, true);
                Drain(client, 7);
                Snapshot(client, origin);
                Require(!client.Received.OfType<DespawnMessage>().Any(m => m.Identity == halloween || m.Identity == ordinary),
                    "christmas-unrelated-despawn");
                ChestLogout(client, connection, owner);
            }
            Require(inventory.LoadCarriedItems(owner).Single(i => i.LowId == 259914).InstanceId == reward, "christmas-held-item");
            Configure("automatic", true, true, true, true);
            outdoor.Begin();
            foreach (int field in WinterFields)
            {
                using var client = Visit(field);
                Drain(client, field == origin ? 8 : 4);
                if (field is 710 or 540 or 655) Snapshot(client, field, "SALE");
                else if (field == 800) Snapshot(client, field, "GFLE");
                else if (field == 615) Snapshot(client, field, "FATM");
                else if (field == 790)
                {
                    Snapshot(client, field, "GERL");
                    outdoor.FullInventory(client);
                }
                else if (field == 9041)
                {
                    Snapshot(client, field, "PNCM", "PFPO", "PSSW", "PFSL");
                    Configure("automatic", true, true, false, true);
                    Drain(client, 7);
                    Snapshot(client, field);
                    Configure("manual", shop: true);
                    Drain(client, 7);
                    Snapshot(client, field, "PNCM", "PFPO", "PSSW", "PFSL");
                    Configure("automatic", true, true, true, true);
                    Drain(client, 7);
                    Snapshot(client, field, "PNCM", "PFPO", "PSSW", "PFSL");
                }
                else Snapshot(client, field);
                ChestLogout(client, connection, WinterOwner(field));
            }
            zone.Stop();
        }
        // Reconnect using the unmodified packaged policy after exercising live changes.
        File.WriteAllBytes(path, packaged);
        showDecor = showWild = true;
        events["halloween"]!["enabled"] = false;
        using (var restarted = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Console.WriteLine($"CHRISTMAS_RESTART={restarted.Id} BINARY_SHA256={restarted.BinarySha256}");
            outdoor.Finish();
            int count = 0;
            foreach (int field in WinterFields)
            {
                using var client = Visit(field);
                Drain(client, 4);
                string[] expected = field switch
                {
                    710 or 540 or 655 => ["SALE"],
                    790 => ["GERL"],
                    800 => ["GFLE"],
                    615 => ["FATM"],
                    9041 => ["PNCM", "PFPO", "PSSW", "PFSL"],
                    _ => []
                };
                count += Snapshot(client, field, expected).Count;
                Require(!client.Received.OfType<SimpleItemFullUpdateMessage>().Any(i => Item(i, 301382, 301387)),
                    $"halloween-decoration-after-restart-{field}");
                if (field == origin)
                    Require(client.Received.OfType<SimpleCharFullUpdateMessage>().Any(i =>
                        i.Identity != ChestCharacter(owner) && i.Name.TrimEnd('\0') is
                            ("Unicorn Specialist" or "Paolo Turin" or "Unicorn Squadleader" or "Male Lieutenant")),
                        "ordinary-population-after-restart");
                ChestLogout(client, connection, WinterOwner(field));
            }
            Require(count == 10, "christmas-packaged-count");
            Console.WriteLine($"CHRISTMAS_PACKAGED={count} HALLOWEEN_DECOR=ABSENT ORDINARY=PASS");
            using (var client = Visit(origin))
            {
                Drain(client, 4);
                Snapshot(client, origin, "SALE");
                Configure("off");
                Drain(client, 7);
                Snapshot(client, origin);
                ChestLogout(client, connection, owner);
            }
            restarted.Stop();
        }
        Require(inventory.LoadCarriedItems(owner).Single(i => i.LowId == 259914).InstanceId == reward, "christmas-lost-reward");
        Console.WriteLine("CONNECTED_CHRISTMAS=PASS ANCHOR_NPCS=10 FIELDS=9 GM=0 RESTART=PASS OWNED_ITEM_RETAINED=PASS");
    }
}
