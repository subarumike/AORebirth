using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AORebirth.Core.GameData;
using AORebirth.Database.Domain.Characters;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.GameData;

static partial class ConnectedAcceptanceSmoke
{
    static readonly int[] WinterFields = [710, 540, 655, 790, 9041, 800, 545, 730];
    static int WinterOwner(int field) => 20000 + field;
    static string WinterAccount(int field) => "winter" + field;
    static PlayfieldSpawnEntry[] WinterRows(GameDataStore data, int field) =>
        data.GetPlayfieldSpawns(field).Spawns.Where(row => row.Extensions?.Events?.Any(e => e.Name == "christmas_all") == true)
            .OrderByDescending(row => row.HashText == "GTBX").ThenByDescending(row => row.Extensions.SeasonalMaster != null).ToArray();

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
        string path = Path.Combine(Path.GetDirectoryName(binary)!, "Config", "Gameplay.json");
        byte[] packaged = File.ReadAllBytes(path);
        var config = JsonNode.Parse(packaged)!;
        var events = config["events"]!;
        events["halloween"]!["enabled"] = true;
        var master = events["seasonal"]!["christmas_all"]!;
        var rows = WinterFields.SelectMany(id => WinterRows(data, id)).ToArray();
        Require(rows.Length == 810 && rows.Select(r => r.HashText).Distinct().Count() == 29 &&
            rows.Count(r => r.Extensions.SeasonalMaster == null && r.Extensions.Events.All(t => !t.Active)) == 798 &&
            rows.Single(r => r.HashText == "GFLE").Extensions.SeasonalMaster == "christmas_all", "christmas-gates");

        void Configure(string mode, bool decor = false, bool quests = false, bool shop = false, bool leets = false)
        {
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
            var live = new Dictionary<Identity, (string Kind, float X, float Z)>();
            foreach (var body in client.Received)
            {
                if (body is SimpleItemFullUpdateMessage item && Item(item, 259914, 259914))
                    live[item.Identity] = ("Gift Box", item.Coordinate.X, item.Coordinate.Z);
                if (body is SimpleCharFullUpdateMessage npc && npc.Identity != ChestCharacter(WinterOwner(field)))
                    live[npc.Identity] = (npc.Name.TrimEnd('\0'), npc.Coordinates.X, npc.Coordinates.Z);
                if (body is DespawnMessage gone) live.Remove(gone.Identity);
            }
            Console.WriteLine($"CHRISTMAS_NEARBY={live.Count} ITEMS={client.Received.OfType<SimpleItemFullUpdateMessage>().Count()} NAMES={string.Join(",", live.Values.Select(n => n.Kind).Distinct().Take(12))}");
            var found = new Dictionary<string, Identity>();
            foreach (var row in WinterRows(data, field))
            {
                string? name = row.HashText switch
                {
                    "SALE" => "Santa Leet",
                    "GERL" => "Gingerleet",
                    "PNCM" => "Phasefront Chimera - Mistletoe Master",
                    "GTBX" or "GBBO" => "Gift Box",
                    "GFLE" => "Gift-Wrapped Leet",
                    _ => null
                };
                if (name == null) continue;
                var matches = live.Where(p => Math.Abs(p.Value.X - row.Position[0]) < .1 &&
                    Math.Abs(p.Value.Z - row.Position[2]) < .1 && p.Value.Kind == name).ToArray();
                Require(matches.Length == (expected.Contains(row.HashText) ? 1 : 0),
                    $"christmas-{field}-{row.HashText}-members-{matches.Length}");
                if (matches.Length == 1) found.Add(row.HashText, matches[0].Key);
            }
            Require(found.Count == expected.Length && found.Values.Distinct().Count() == found.Count, "christmas-members");
            Console.WriteLine($"CHRISTMAS_FIELD={field} LIVE={string.Join(",", found.Keys)}");
            return found;
        }

        const int origin = 710;
        int owner = WinterOwner(origin);
        Configure("off", true, true, true, true);
        int reward;
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root))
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
                var active = Snapshot(client, origin, "SALE", "GTBX", "GBBO");
                Require(active["SALE"] == santa, "christmas-quest-continuity");
                Configure("manual", decor: true, quests: true);
                Drain(client, 7);
                var repeated = Snapshot(client, origin, "SALE", "GTBX", "GBBO");
                Require(active.All(p => repeated[p.Key] == p.Value), "christmas-duplicate-on-reload");
                Configure("manual", decor: true);
                Drain(client, 7);
                var box = Snapshot(client, origin, "GTBX", "GBBO")["GTBX"];
                Require(box == active["GTBX"], "christmas-decor-continuity");
                var timer = Stopwatch.StartNew();
                client.Send(new ClientGetItemMessage { Identity = ChestCharacter(owner), Identity1 = box }, owner);
                client.Wait<AddTemplateMessage>(m => m.LowId == 259914 && m.HighId == 259914, trace: false);
                var replacement = client.Wait<SimpleItemFullUpdateMessage>(m => Item(m, 259914, 259914) &&
                    m.Identity != active["GBBO"], TimeSpan.FromSeconds(10), trace: false);
                Console.WriteLine($"CHRISTMAS_PICKUP_TO_RESPAWN_MS={timer.ElapsedMilliseconds}");
                Require(timer.ElapsedMilliseconds >= 1000 && client.Received.OfType<DespawnMessage>().Any(m => m.Identity == box),
                    "christmas-pickup-cooldown");
                Require(Snapshot(client, origin, "GTBX", "GBBO")["GTBX"] == replacement.Identity, "christmas-replacement");
                Configure("off", true, true, true, true);
                Drain(client, 7);
                Snapshot(client, origin);
                Require(!client.Received.OfType<DespawnMessage>().Any(m => m.Identity == halloween || m.Identity == ordinary),
                    "christmas-unrelated-despawn");
                ChestLogout(client, connection, owner);
            }
            reward = inventory.LoadCarriedItems(owner).Single(i => i.LowId == 259914).InstanceId;
            Configure("automatic", true, true, true, true);
            foreach (int field in WinterFields)
            {
                using var client = Visit(field);
                Drain(client, field == origin ? 8 : 4);
                if (field is 710 or 540 or 655) Snapshot(client, field, "SALE", "GTBX", "GBBO");
                else if (field == 790) Snapshot(client, field, "GERL");
                else if (field == 9041)
                {
                    Snapshot(client, field, "PNCM");
                    Configure("automatic", true, true, false, true);
                    Drain(client, 7);
                    Snapshot(client, field);
                    Configure("manual", shop: true);
                    Drain(client, 7);
                    Snapshot(client, field, "PNCM");
                    Configure("automatic", true, true, true, true);
                    Drain(client, 7);
                    Snapshot(client, field, "PNCM");
                }
                else Snapshot(client, field);
                ChestLogout(client, connection, WinterOwner(field));
            }
            zone.Stop();
        }
        // Reconnect using the unmodified packaged policy after exercising live changes.
        File.WriteAllBytes(path, packaged);
        events["halloween"]!["enabled"] = false;
        using (var restarted = new ConnectedEngineProcess(binary, false, fixture, root))
        {
            Console.WriteLine($"CHRISTMAS_RESTART={restarted.Id} BINARY_SHA256={restarted.BinarySha256}");
            int count = 0;
            foreach (int field in WinterFields)
            {
                using var client = Visit(field);
                Drain(client, 4);
                string[] expected = field switch
                {
                    710 or 540 or 655 => ["SALE", "GTBX", "GBBO"],
                    790 => ["GERL"],
                    9041 => ["PNCM"],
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
            Require(count == 11, "christmas-packaged-count");
            Console.WriteLine($"CHRISTMAS_PACKAGED={count} HALLOWEEN_DECOR=ABSENT ORDINARY=PASS");
            using (var client = Visit(origin))
            {
                Drain(client, 4);
                Snapshot(client, origin, "SALE", "GTBX", "GBBO");
                Configure("off");
                Drain(client, 7);
                Snapshot(client, origin);
                ChestLogout(client, connection, owner);
            }
            restarted.Stop();
        }
        Require(inventory.LoadCarriedItems(owner).Single(i => i.LowId == 259914).InstanceId == reward, "christmas-lost-reward");
        Console.WriteLine("CONNECTED_CHRISTMAS=PASS READY=11 HELD=799 FIELDS=8 RESTART=PASS PICKUP_RETAINED=PASS");
    }
}
