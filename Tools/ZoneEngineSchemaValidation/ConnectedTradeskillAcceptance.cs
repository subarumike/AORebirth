using System.Security.Cryptography;
using System.Xml.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

static partial class ConnectedAcceptanceSmoke
{
    const int CraftSource = 64;
    const int CraftTarget = 65;
    const int CraftHighQlSource = 66;
    const int CraftSmallStack = 67;
    const int CraftUnrelated = 68;
    const int CraftEmptySlot = 93;
    const int CraftFullOwner = 9903;
    const string CraftFullAccount = "craftfixturefull";
    const int FixtureRawPearlLow = 136646;
    const int FixtureRawPearlHigh = 136647;
    const int FixtureCutPearlLow = 151423;
    const int FixtureCutPearlHigh = 151424;
    const int FixtureAmmo = 21605;
    const int FixtureTool = 151366;

    static readonly string CraftFixtureRecipes = $$"""
        { "Recipes": [
          { "Key": "fixture-lower-priority", "Source": [{{FixtureRawPearlLow}}], "Target": [{{FixtureAmmo}}],
            "Priority": 10, "AnyOrder": false, "SourceQuantity": 1, "TargetQuantity": 2,
            "Result": { "LowId": {{FixtureTool}}, "HighId": {{FixtureTool}} }, "ResultQl": "Fixed", "FixedQl": 1, "ClampFixedQl": true,
            "ConsumeSource": true, "ConsumeTarget": true,
            "RelativeQl": [{ "Input": "Target", "Percent": 5, "Rounding": "Ceiling" }],
            "Skills": [{ "Stat": {{(int)CharacterStat.MechanicalEngineering}}, "Percent": 1000, "QlBasis": "Source", "Rounding": "Ceiling" }] },
          { "Key": "fixture-ordered-quantity", "Source": [{{FixtureRawPearlLow}}], "Target": [{{FixtureAmmo}}],
            "Priority": 100, "AnyOrder": false, "SourceQuantity": 1, "TargetQuantity": 2, "ResultQuantity": 1,
            "Result": { "LowId": {{FixtureCutPearlLow}}, "HighId": {{FixtureCutPearlHigh}} }, "ResultQl": "Source",
            "ConsumeSource": true, "ConsumeTarget": true,
            "RelativeQl": [{ "Input": "Target", "Percent": 5, "Rounding": "Ceiling" }],
            "Skills": [{ "Stat": {{(int)CharacterStat.MechanicalEngineering}}, "Percent": 1000, "QlBasis": "Source", "Rounding": "Ceiling" }] },
          { "Key": "fixture-full-inventory", "Source": [{{FixtureTool}}], "Target": [{{FixtureAmmo}}],
            "AnyOrder": false, "Result": { "LowId": {{FixtureAmmo}}, "HighId": {{FixtureAmmo}} }, "ResultQl": "Fixed", "FixedQl": 1, "ClampFixedQl": false,
            "ConsumeSource": false, "ConsumeTarget": false }
        ] }
        """;

    public static void ValidateTradeskills(string zoneBinary, string loginBinary, string worldBinary,
        DisposableSchemaDatabase fixture, MySqlConnection connection)
    {
        string? previousGameData = Environment.GetEnvironmentVariable(GameDataPaths.EnvironmentVariableName);
        Require(!string.IsNullOrWhiteSpace(previousGameData) && Path.IsPathFullyQualified(previousGameData),
            "tradeskills-explicit-gamedata-root-required");
        string gameDataRoot = Path.GetFullPath(previousGameData!);
        Require(File.Exists(Path.Combine(gameDataRoot, GameDataPaths.ItemsFileName)), "tradeskills-items-missing");
        string overlay = Path.Combine(fixture.DirectoryPath, "tradeskill-fixture");
        Directory.CreateDirectory(overlay);
        string fixtureCatalog = Path.Combine(overlay, TradeskillCatalog.FileName);
        File.WriteAllText(fixtureCatalog, CraftFixtureRecipes);
        string catalogSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(fixtureCatalog)));
        string password = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        string? previousConnection = Environment.GetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION");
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
            SeedBackpackPlayers(connection, password, (Owner, Account), (ChestPeerOwner, ChestPeerAccount),
                (CraftFullOwner, CraftFullAccount));
            SeedCraftSkill(connection, Owner, 1000);
            SeedCraftSkill(connection, ChestPeerOwner, 0);

            var inventory = new MySqlInventoryRepository(new SilentLogger());
            var templates = new ItemTemplateCatalog(new GameDataStore(new SilentLogger()), new SilentLogger());
            int firstId = inventory.LeaseInstanceIdBlock(37);
            int nextId = firstId;
            SeedCraftItem(Owner, CraftSource, FixtureRawPearlLow, FixtureRawPearlHigh, 17, 1);
            SeedCraftItem(Owner, CraftTarget, FixtureAmmo, FixtureAmmo, 1, 3);
            SeedCraftItem(Owner, CraftHighQlSource, FixtureRawPearlLow, FixtureRawPearlHigh, 21, 1);
            SeedCraftItem(Owner, CraftSmallStack, FixtureAmmo, FixtureAmmo, 1, 1);
            SeedCraftItem(Owner, CraftUnrelated, FixtureTool, FixtureTool, 1, 1);
            SeedCraftItem(ChestPeerOwner, CraftSource, FixtureRawPearlLow, FixtureRawPearlHigh, 17, 1);
            SeedCraftItem(ChestPeerOwner, CraftTarget, FixtureAmmo, FixtureAmmo, 1, 3);
            SeedCraftItem(CraftFullOwner, CraftSource, FixtureTool, FixtureTool, 1, 1);
            for (int slot = CraftTarget; slot <= CraftEmptySlot; slot++)
                SeedCraftItem(CraftFullOwner, slot, FixtureAmmo, FixtureAmmo, 1, 1);

            CraftRow[] before = ReadCraftRows(connection, Owner);
            CraftRow[] lowSkillBefore = ReadCraftRows(connection, ChestPeerOwner);
            CraftRow[] fullBefore = ReadCraftRows(connection, CraftFullOwner);
            Require(before.Length == 5 && lowSkillBefore.Length == 2 && fullBefore.Length == 30, "tradeskills-exact-seed-count");
            Console.WriteLine($"CONNECTED_TRADESKILL_FIXTURE={fixture.FixtureId} SYNTHETIC_CATALOG_SHA256={catalogSha256}");
            PrintCraftSnapshot("BEFORE", before);

            using var world = new ConnectedEngineProcess(worldBinary, false, fixture, gameDataRoot, world: true);
            using var login = new ConnectedEngineProcess(loginBinary, true, fixture, gameDataRoot);
            CraftRow[] after;
            int initialZonePid;
            using (var zone = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, gameDataOverride: overlay))
            {
                initialZonePid = zone.Id;
                using (var lowSkill = EnterChest(fixture, password, out _, ChestPeerAccount, ChestPeerOwner))
                {
                    CheckCraftWire(lowSkill, lowSkillBefore);
                    PickCraftPair(lowSkill, ChestPeerOwner, CraftSource, CraftTarget);
                    lowSkill.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillRequirement
                        && message.Parameter1 == (int)CharacterStat.MechanicalEngineering && message.Parameter2 == 170);
                    PressCraftBuild(lowSkill, ChestPeerOwner);
                    lowSkill.Wait<FeedbackMessage>(message => message.MessageId == ClientFeedback.CombineFailed);
                    Require(lowSkillBefore.SequenceEqual(ReadCraftRows(connection, ChestPeerOwner)), "tradeskills-skill-refusal-mutated-inventory");
                    ChestLogout(lowSkill, connection, ChestPeerOwner);
                }

                using (var full = EnterChest(fixture, password, out _, CraftFullAccount, CraftFullOwner))
                {
                    CheckCraftWire(full, fullBefore);
                    DragCraftPair(full, CraftFullOwner, CraftSource, CraftTarget);
                    full.Wait<FormatFeedbackMessage>(message => message.FormattedMessage.Contains("Your inventory is full", StringComparison.Ordinal));
                    Require(fullBefore.SequenceEqual(ReadCraftRows(connection, CraftFullOwner)), "tradeskills-full-inventory-mutated-inventory");
                    ChestLogout(full, connection, CraftFullOwner);
                }

                using (var player = EnterChest(fixture, password, out _))
                {
                    CheckCraftWire(player, before);
                    DragCraftPair(player, Owner, CraftTarget, CraftSource);
                    WaitCraftNoCombination(player);
                    DragCraftPair(player, Owner, CraftSource, CraftUnrelated);
                    WaitCraftNoCombination(player);
                    DragCraftPair(player, Owner, CraftSource, CraftEmptySlot);
                    WaitCraftNoCombination(player);

                    PickCraftPair(player, Owner, CraftHighQlSource, CraftTarget);
                    player.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillNotValid);
                    PressCraftBuild(player, Owner);
                    player.Wait<FeedbackMessage>(message => message.MessageId == ClientFeedback.CombineNotPossible);
                    PickCraftPair(player, Owner, CraftSource, CraftSmallStack);
                    player.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillNotValid);
                    PressCraftBuild(player, Owner);
                    player.Wait<FeedbackMessage>(message => message.MessageId == ClientFeedback.CombineNotPossible);
                    Require(before.SequenceEqual(ReadCraftRows(connection, Owner)), "tradeskills-refusal-mutated-inventory");

                    PickCraftPair(player, Owner, CraftSource, CraftTarget);
                    player.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillResult
                        && message.Target.Instance == FixtureCutPearlHigh && (int)message.Target.Type == 17
                        && message.Parameter1 == 17 && message.Parameter2 == FixtureCutPearlLow);
                    PressCraftBuild(player, Owner);
                    PressCraftBuild(player, Owner);
                    InventoryUpdateMessage crafted = player.Wait<InventoryUpdateMessage>(message => message.BagIdentity == ChestCharacter(Owner)
                        && message.Entries.Any(entry => entry.LowId == FixtureCutPearlLow && entry.HighId == FixtureCutPearlHigh));
                    player.Wait<FeedbackMessage>(message => message.MessageId == ClientFeedback.CombineNotPossible);
                    Require(player.Received.OfType<InventoryUpdateMessage>().Count(message => message.BagIdentity == ChestCharacter(Owner)
                        && message.Entries.Any(entry => entry.LowId == FixtureCutPearlLow)) == 1,
                        "tradeskills-duplicate-wire-grant");
                    after = ReadCraftRows(connection, Owner);
                    CheckCraftMutation(before, after);
                    CheckCraftSnapshot(crafted, after);
                    PrintCraftSnapshot("AFTER", after);
                    ChestLogout(player, connection);
                }

                using (var reconnected = EnterChest(fixture, password, out _))
                {
                    CheckCraftWire(reconnected, after);
                    Require(after.SequenceEqual(ReadCraftRows(connection, Owner)), "tradeskills-reconnect-changed-rows");
                    ChestLogout(reconnected, connection);
                }
                zone.Stop();
            }

            using (var restarted = new ConnectedEngineProcess(zoneBinary, false, fixture, gameDataRoot, gameDataOverride: overlay))
            {
                Require(restarted.Id != initialZonePid, "tradeskills-restart-reused-zone-process");
                using var player = EnterChest(fixture, password, out _);
                CheckCraftWire(player, after);
                Require(after.SequenceEqual(ReadCraftRows(connection, Owner)), "tradeskills-cold-restart-changed-rows");
                ChestLogout(player, connection);
                restarted.Stop();
            }
            login.Stop();
            world.Stop();
            Require(catalogSha256 == Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(fixtureCatalog))),
                "tradeskills-fixture-catalog-changed");
            Require(lowSkillBefore.SequenceEqual(ReadCraftRows(connection, ChestPeerOwner))
                && fullBefore.SequenceEqual(ReadCraftRows(connection, CraftFullOwner)), "tradeskills-other-character-rows-changed");
            Console.WriteLine("CONNECTED_TRADESKILL_ACCEPTANCE=PASS SYNTHETIC_RECIPES=YES ORIGINAL_CLIENT_UI=NOT_EXERCISED PRODUCTION_CONTACT=NO");

            void SeedCraftItem(int owner, int slot, int low, int high, int quality, int count)
            {
                ItemTemplate template = templates.Require(low);
                templates.Require(high);
                inventory.Insert(new ItemInstanceRecord
                {
                    InstanceId = nextId++, ContainerType = (int)IdentityType.Inventory, ContainerInstance = owner,
                    ContainerPlacement = slot, ItemType = template.ItemType, LowId = low, HighId = high,
                    Quality = low == high ? Math.Max(1, template.Quality) : quality, StackCount = count, Source = ItemSource.Loot
                });
            }
        }
        finally { Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", previousConnection); }
    }

    static void SeedCraftSkill(MySqlConnection connection, int owner, int value)
        => FixtureSql.Execute(connection, $"INSERT INTO stats (Type,Instance,StatId,StatValue) VALUES (50000,{owner},{(int)CharacterStat.MechanicalEngineering},{value}) ON DUPLICATE KEY UPDATE StatValue={value}");

    static void PickCraftPair(ConnectedWireClient client, int owner, int source, int target)
    {
        SendCraftAction(client, owner, CharacterActionType.TradeskillTargetChanged);
        SendCraftAction(client, owner, CharacterActionType.TradeskillSourceChanged, parameter1: (int)IdentityType.Inventory, parameter2: source);
        client.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillSource && message.Parameter2 == 1);
        SendCraftAction(client, owner, CharacterActionType.TradeskillTargetChanged, parameter1: (int)IdentityType.Inventory, parameter2: target);
        client.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.TradeskillTarget && message.Parameter2 == 1);
    }

    static void PressCraftBuild(ConnectedWireClient client, int owner)
        => SendCraftAction(client, owner, CharacterActionType.TradeskillBuildPressed);

    static void DragCraftPair(ConnectedWireClient client, int owner, int source, int target)
        => SendCraftAction(client, owner, CharacterActionType.UseItemOnItem,
            new Identity { Type = IdentityType.Inventory, Instance = source }, (int)IdentityType.Inventory, target);

    static void SendCraftAction(ConnectedWireClient client, int owner, CharacterActionType action,
        Identity target = default, int parameter1 = 0, int parameter2 = 0)
        => client.Send(new CharacterActionMessage
        {
            Identity = ChestCharacter(owner), Action = action, Target = target, Parameter1 = parameter1, Parameter2 = parameter2
        }, owner);

    static void WaitCraftNoCombination(ConnectedWireClient client)
        => client.Wait<CharacterActionMessage>(message => message.Action == CharacterActionType.UseItemOnItemNoCombination);

    static void CheckCraftWire(ConnectedWireClient client, CraftRow[] rows)
    {
        var actual = client.Received.OfType<FullCharacterMessage>().Single().InventorySlots
            .Where(slot => slot.Placement is >= CraftSource and <= CraftEmptySlot).OrderBy(slot => slot.Placement)
            .Select(slot => (slot.Identity.Instance, slot.Placement, slot.ItemLowId, slot.ItemHighId, slot.Quality, (int)slot.Count));
        RequireCraftRows(rows, actual, "tradeskills-wire-and-durable-inventory-mismatch");
    }

    static void CheckCraftSnapshot(InventoryUpdateMessage snapshot, CraftRow[] rows)
    {
        var actual = snapshot.Entries.Where(entry => entry.Slotnumber is >= CraftSource and <= CraftEmptySlot)
            .OrderBy(entry => entry.Slotnumber)
            .Select(entry => (entry.Identity.Instance, entry.Slotnumber, entry.LowId, entry.HighId, entry.Quality, (int)entry.Unknown1));
        RequireCraftRows(rows, actual, "tradeskills-post-commit-snapshot-does-not-match-durable-rows");
    }

    static void RequireCraftRows(CraftRow[] rows, IEnumerable<(int, int, int, int, int, int)> actual, string failure)
    {
        var expected = rows.Where(row => row.Page == (int)IdentityType.Inventory).OrderBy(row => row.Slot)
            .Select(row => (row.Instance, row.Slot, row.Low, row.High, row.Quality, row.Count));
        if (expected.SequenceEqual(actual))
            return;

        Console.WriteLine($"CONNECTED_TRADESKILL_WIRE_MISMATCH FIELDS=INSTANCE,SLOT,LOW,HIGH,QL,COUNT EXPECTED={string.Join(",", expected.Except(actual))} ACTUAL={string.Join(",", actual.Except(expected))}");
        throw new FixtureFailure(failure);
    }

    static CraftRow[] ReadCraftRows(MySqlConnection connection, int owner)
    {
        using var command = new MySqlCommand("SELECT InstanceId,ContainerType,ContainerInstance,ContainerPlacement,LowId,HighId,Quality,StackCount,ItemType,Source FROM item_instances WHERE ContainerInstance=@owner ORDER BY InstanceId", connection);
        command.Parameters.AddWithValue("@owner", owner);
        using var rows = command.ExecuteReader();
        var result = new List<CraftRow>();
        while (rows.Read())
            result.Add(new CraftRow(rows.GetInt32(0), rows.GetInt32(1), rows.GetInt32(2), rows.GetInt32(3), rows.GetInt32(4),
                rows.GetInt32(5), rows.GetInt32(6), rows.GetInt32(7), rows.GetInt32(8), rows.GetInt32(9)));
        return [.. result];
    }

    static void CheckCraftMutation(CraftRow[] before, CraftRow[] after)
    {
        CraftRow source = before.Single(row => row.Slot == CraftSource);
        CraftRow target = before.Single(row => row.Slot == CraftTarget);
        CraftRow[] inserted = after.Where(row => before.All(original => original.Instance != row.Instance)).ToArray();
        Require(inserted.Length == 1 && after.Length == before.Length + 1, "tradeskills-exact-one-new-identity");
        CraftRow result = inserted[0];
        Require(result.Page == (int)IdentityType.Inventory && result.Owner == Owner && result.Slot == CraftSource
            && result.Low == FixtureCutPearlLow && result.High == FixtureCutPearlHigh && result.Quality == 17 && result.Count == 1
            && result.Source == (int)ItemSource.Other, "tradeskills-result-row-mismatch");
        Require(after.Contains(source with { Page = (int)IdentityType.None, Slot = source.Instance })
            && after.Contains(target with { Count = 1 }), "tradeskills-retirement-or-stack-decrement-mismatch");
        Require(before.Where(row => row.Instance != source.Instance && row.Instance != target.Instance).All(after.Contains),
            "tradeskills-unrelated-items-changed");
    }

    static void PrintCraftSnapshot(string phase, CraftRow[] rows)
    {
        foreach (CraftRow row in rows)
            Console.WriteLine($"CONNECTED_TRADESKILL_{phase} INSTANCE={row.Instance} PAGE={row.Page} OWNER={row.Owner} SLOT={row.Slot} LOW={row.Low} HIGH={row.High} QL={row.Quality} COUNT={row.Count} ITEM_TYPE={row.ItemType} SOURCE={row.Source}");
    }

    readonly record struct CraftRow(int Instance, int Page, int Owner, int Slot, int Low, int High, int Quality, int Count,
        int ItemType, int Source);
}
