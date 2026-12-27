using AORebirth.Database.Domain.Characters;
using AORebirth.Enums;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

static partial class ConnectedAcceptanceSmoke
{
    // Explicit expectations independent of runtime lookup. Reuse each output as the
    // next input, including the cooker, cutter, screwdriver and reversible patterns.
    sealed record WinterInventoryGuest(int Owner, string Account, int[] Stock,
        (int Source, int Target, int Result)[] Steps);

    static readonly (int Seal, int Reward)[] WinterSeals =
    [
        (301782, 301749), (301783, 294472), (301784, 301750), (301785, 301751),
        (301786, 289442), (301787, 301758), (301788, 301759), (301789, 301760),
        (301790, 301767), (301791, 301766), (301792, 301764), (301793, 289521),
        (301794, 289527), (301795, 301761), (301796, 301762), (301797, 301763),
        (301798, 301779), (301799, 301765), (301800, 289420), (301801, 294431),
        (301802, 301770), (301803, 301771), (301804, 300851), (301805, 300847),
        (301806, 284980), (301823, 301673)
    ];

    static readonly WinterInventoryGuest[] WinterInventoryGuests =
    [
        new(23201, "winterbaker",
            [245649, 245609, 274122, 274121, 274130, 274126, 294130, 294126,
             296604, 296603, 296605, 296606, 296608, 296607, 296610, 301824],
            [
                (245649, 245609, 245611),
                (274122, 274121, 274137), (274137, 274130, 274140), (274126, 274140, 274116),
                (294130, 294126, 294127),
                (296604, 296603, 296666), (296605, 296666, 296658), (296606, 296658, 296659),
                (296608, 296659, 296660), (296607, 296660, 296661), (296610, 296661, 296611)
            ]),
        new(23202, "winteretcher",
            [274123, 274121, 274130, 274126, 296609, 296661, 284972, 284636, 284720,
             284721, 284722, 284739, 284742, 284776, 284780, 150922],
            [
                (274123, 274121, 274138), (274138, 274130, 274141), (274126, 274141, 274118),
                (296609, 296661, 296612),
                (284972, 284636, 284973), (284973, 284720, 284974), (284974, 284721, 284975),
                (284975, 284722, 284976), (284976, 284739, 284977), (284977, 284742, 284978),
                (284978, 284776, 284979), (284979, 284780, 284980),
                (150922, 284980, 284981), (150922, 284981, 284982), (150922, 284982, 284983),
                (150922, 284983, 284999), (150922, 284999, 285000), (150922, 285000, 284985),
                (150922, 284985, 284986), (150922, 284986, 284980)
            ]),
        new(23203, "wintertools",
            [274124, 274121, 274130, 274126, 150922, 294048, 294520, 284642, 294039,
             289596, 290969, 294040, 294438],
            [
                (274124, 274121, 274139), (274139, 274130, 274142), (274126, 274142, 274120),
                (150922, 294048, 294413), (150922, 294413, 294048),
                (150922, 294520, 294519), (150922, 294519, 294520),
                (150922, 284642, 290968), (150922, 290968, 284642),
                (150922, 294039, 294038), (150922, 294038, 294039),
                (150922, 289596, 290970), (150922, 290970, 289596),
                (150922, 290969, 289234), (150922, 289234, 290969),
                (150922, 294040, 294041), (150922, 294041, 294040),
                (150922, 294438, 294192), (150922, 294192, 294669),
                (150922, 294669, 294521), (150922, 294521, 294669)
            ]),
        new(23204, "winterseals", WinterSeals.Select(pair => pair.Seal).ToArray(), [])
    ];

    static void ValidateWinterInventory(string binary, DisposableSchemaDatabase fixture, MySqlConnection connection,
        string root, GameDataStore data, string password, MySqlInventoryRepository repository)
    {
        var templates = new ItemTemplateCatalog(data, new SilentLogger());
        var items = new ItemBuilder(templates, new SilentLogger());
        int next = repository.LeaseInstanceIdBlock(WinterInventoryGuests.Sum(guest => guest.Stock.Length));
        foreach (var guest in WinterInventoryGuests)
        {
            Require(FixtureSql.Scalar(connection,
                $"SELECT COUNT(*) FROM characters c JOIN login l ON c.Id=l.Id WHERE c.Id={guest.Owner} AND c.Online=0 AND l.GM=0") == 1
                && ReadCraftRows(connection, guest.Owner).Length == 0, "winter-inventory-clean-ordinary-owner");
            int slot = 64;
            foreach (int id in guest.Stock)
            {
                // Seed the same resolved dynel type that a real grant persists. A raw template
                // ItemType can be zero and would fail the exchange's expected-source check.
                var item = items.Create(id, id, Math.Max(1, templates.Require(id).Quality), ItemSource.Loot, instanceId: next++);
                repository.Insert(item.ToRecord(new Identity { Type = IdentityType.Inventory, Instance = guest.Owner }, slot++, 1));
            }
        }

        var completed = new HashSet<(int, int)>();
        var opened = new HashSet<int>();
        var persisted = new Dictionary<int, CraftRow[]>();
        int printed = 0;
        string artifacts = Path.Combine(ArtifactRoot(), "winter-inventory-" + fixture.FixtureId);
        using (var zone = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts))
        {
            Console.WriteLine($"WINTER_INVENTORY_ZONE={zone.Id} BINARY_SHA256={zone.BinarySha256}");
            foreach (var guest in WinterInventoryGuests)
            {
                int owner = guest.Owner;
                var actor = ChestCharacter(owner);
                using var client = EnterChest(fixture, password, out _, guest.Account, owner);
                var rows = ReadCraftRows(connection, owner);
                CheckCraftWire(client, rows);
                client.ReceiveWhileMoving();

                CraftRow Held(int id) => rows.Single(item => item.Page == (int)IdentityType.Inventory && item.Low == id);

                // A completed action must add exactly one new identity, retire only
                // the spent inputs, and preserve every other row including retained tools.
                void Verify(int result, params CraftRow[] spent)
                {
                    CraftRow[] after = [];
                    Until(() =>
                    {
                        after = ReadCraftRows(connection, owner);
                        return after.Length == rows.Length + 1 && spent.All(cost => after.Any(row =>
                            row.Instance == cost.Instance && row.Page == (int)IdentityType.None && row.Slot == cost.Instance));
                    }, $"winter-inventory-commit-{owner}-{result}");
                    var received = after.Single(row => rows.All(original => original.Instance != row.Instance));
                    Require(received.Owner == owner && received.Page == (int)IdentityType.Inventory
                        && received.Slot is >= 64 and <= 93 && received.Low == result && received.High == result
                        && received.Quality == 1 && received.Count == 1 && received.Source == (int)ItemSource.Other
                        && rows.Except(spent).All(after.Contains), $"winter-inventory-delta-{owner}-{result}");
                    rows = after;
                }

                foreach (var (source, target, result) in guest.Steps)
                {
                    var first = Held(source);
                    var second = Held(target);
                    Console.WriteLine($"WINTER_RECIPE={source},{target},{result} OWNER={owner}");
                    DragCraftPair(client, owner, first.Slot, second.Slot);
                    // Original rows use the template action. Explicit quantities
                    // publish a complete committed snapshot instead.
                    var wire = client.ObserveFor(TimeSpan.FromSeconds(15)).FirstOrDefault(message => message switch
                    {
                        TemplateActionMessage add => add.Identity == actor && add.ItemLowId == result
                            && add.ItemHighId == result && add.Quality == 1 && add.Count == 1,
                        InventoryUpdateMessage update => update.BagIdentity == actor
                            && update.Entries.Any(entry => entry.LowId == result && entry.HighId == result),
                        _ => false
                    });
                    Require(wire != null, $"winter-craft-publication-{source}-{target}");
                    var consumed = new List<CraftRow>();
                    if (source is not (150922 or 274122 or 274123 or 274124))
                    {
                        consumed.Add(first);
                    }
                    if (target != 274130)
                    {
                        consumed.Add(second);
                    }
                    Verify(result, consumed.ToArray());
                    if (wire is InventoryUpdateMessage snapshot)
                    {
                        CheckCraftSnapshot(snapshot, rows);
                    }
                    Require(completed.Add((source, target)), "winter-craft-duplicate-case");
                }

                int Use(int id, int? expected)
                {
                    var input = Held(id);
                    Console.WriteLine($"WINTER_USE={id} OWNER={owner}");
                    SendChestUse(client, new Identity { Type = IdentityType.Inventory, Instance = input.Slot }, owner);
                    var grant = client.Wait<AddTemplateMessage>(message => message.Identity == actor,
                        TimeSpan.FromSeconds(20), trace: false);
                    Require(grant.LowId == grant.HighId && grant.Quality == 1 && grant.Count == 1
                        && (expected.HasValue ? grant.LowId == expected.Value : WinterSeals.Any(pair => pair.Seal == grant.LowId)),
                        $"winter-grant-{id}-{grant.LowId}");
                    Verify(grant.LowId, input);
                    return grant.LowId;
                }

                void Open(int seal, int reward)
                {
                    Use(seal, reward);
                    Require((templates.Require(reward).Flags & (int)ItemFlags.NoDrop) != 0, "winter-reward-nodrop-" + reward);
                }

                if (guest.Stock.Contains(301824))
                {
                    printed = Use(301824, null);
                    Open(printed, WinterSeals.Single(pair => pair.Seal == printed).Reward);
                }
                foreach (var (seal, reward) in WinterSeals.Where(pair => guest.Stock.Contains(pair.Seal)))
                {
                    Open(seal, reward);
                    Require(opened.Add(seal), "winter-seal-duplicate-case");
                }
                ChestLogout(client, connection, owner);
                Require(rows.SequenceEqual(ReadCraftRows(connection, owner)), "winter-inventory-logout-" + owner);
                persisted.Add(owner, rows);
            }
            Require(completed.Count == 52 && opened.Count == 26 && printed != 0, "winter-inventory-coverage");
            zone.Stop();
        }

        using var restart = new ConnectedEngineProcess(binary, false, fixture, root, artifactDirectory: artifacts);
        Console.WriteLine($"WINTER_INVENTORY_RESTART={restart.Id} BINARY_SHA256={restart.BinarySha256}");
        foreach (var guest in WinterInventoryGuests)
        {
            using var client = EnterChest(fixture, password, out _, guest.Account, guest.Owner);
            CheckCraftWire(client, persisted[guest.Owner]);
            ChestLogout(client, connection, guest.Owner);
            Require(persisted[guest.Owner].SequenceEqual(ReadCraftRows(connection, guest.Owner)),
                "winter-inventory-restart-" + guest.Owner);
        }
        restart.Stop();
        Console.WriteLine($"WINTER_INVENTORY=PASS PAIRS={completed.Count} SEEDED_SEALS={opened.Count} PRINTED_SEAL={printed} RESTART=PASS");
    }
}
