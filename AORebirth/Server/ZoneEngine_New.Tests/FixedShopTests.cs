namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using ZoneEngine_New.Core.Logging;
using System.IO;
using System.Text.Json;

[TestClass]
public sealed class FixedShopTests
{
    [TestMethod]
    public void RejectMissingOrConflictingEquipmentAndKeyMetadata()
    {
        const string json = """
            {"TEST":{"Templates":[{"Equipment":[[10,10]],"Level":1,"Name":"Test",
             "FixedShop":{"TemplateId":10,"AllowedSides":[1],"StockHash":"LIST","RequireKey":true,"KeyHash":"PASS"}}]}}
            """;
        Assert.IsTrue(NpcTemplateCatalog.Parse(json).TryResolve("TEST", 1, out _));
        foreach (var invalid in new[] { json.Replace("[10,10]", "[20,20]"),
            json.Replace("\"PASS\"", "null"), json.Replace("\"RequireKey\":true,", "") })
            Assert.ThrowsExactly<JsonException>(() => NpcTemplateCatalog.Parse(invalid));
    }

    [TestMethod]
    public void FixedStockRequiresCompleteUniqueLeavesAndExcludesAccessItem()
    {
        var catalog = new StubCatalog().Add(1, 17).Add(2, 42);
        var stock = new ShopStock();
        foreach (var child in new[] { "MISSING", "DUP", "KEY", "RANGE", "UNKNOWN" })
        {
            var data = new StubGameData(HashItemCatalog.Parse("""
                {"ROWS":{"Children":["GOOD","OTHER"]},"GOOD":{"Templates":[1]},"DUP":{"Templates":[1]},
                 "KEY":{"Templates":[2]},"RANGE":{"Templates":[1,2]},"UNKNOWN":{"Templates":[3]}}
                """.Replace("OTHER", child)));
            Assert.IsFalse(stock.TryLoadFixedStock(data, catalog, "ROWS", 2), child);
            Assert.AreEqual(0, stock.Slots.Count);
        }
    }

    [TestMethod]
    public void InstalledFixedShopCatalogsOpenPurchaseRehydrateAndRestore()
    {
        var candidate = Environment.GetEnvironmentVariable("SL_SHOP_CANDIDATE");
        var root = Environment.GetEnvironmentVariable("SL_SHOP_CATALOG");
        if (candidate == null || root == null)
            Assert.Inconclusive("Requires the private fixed shop candidate, expected stock and installed item catalog.");

        string Read(string name) => File.ReadAllText(Path.Combine(candidate!, name + ".json"));
        var expected = JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, int[]>>>(Read("expected"))!;
        var writes = new List<TradePersistenceBatch>();
        var npcJson = Read("NpcTemplates");
        var npcs = NpcTemplateCatalog.Parse(npcJson);
        var hashes = HashItemCatalog.Parse(Read("ItemTemplates"));
        var data = new StubGameData(hashes, rootPath: root);
        var catalog = new ItemTemplateCatalog(data, new StubLogger());
        using var vendors = JsonDocument.Parse(Read("vendors"));
        Assert.IsTrue(vendors.RootElement.GetArrayLength() > 0);
        foreach (var row in vendors.RootElement.EnumerateArray())
        {
            var hash = row[1].GetString()!;
            Assert.IsTrue(npcs.TryResolve(hash, row[2].GetInt32(), out var template), hash);
            Assert.AreEqual(row[3].GetString(), template.Name);
            var rule = template.FixedShop!;
            Assert.AreEqual(row[5].GetInt32(), rule.TemplateId, hash);
            Assert.AreEqual(row[6].GetString(), rule.StockHash, hash);
            Assert.AreEqual(row[8].GetString(), rule.KeyHash, hash);
            Assert.IsFalse(rule.RequireKey);
            var key = rule.KeyHash == null ? 0 : row[9].GetInt32();
            var side = template.Stats[(int)CharacterStat.Side];
            var position = row[4].EnumerateArray().Select(v => v.GetSingle()).ToArray();
            var point = new AORebirth.Core.Vector.Vector3(position[0], position[1], position[2]);
            var field = NewPlayfield(row[0].GetInt32());
            var registry = new DynelRegistry();
            var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
            typeof(PlayfieldManager).GetField("_sync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Lock());
            typeof(PlayfieldManager).GetField("_playersByCharacterId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(manager, new Dictionary<int, Player>());
            var logger = new ShopLogger();
            using var flush = new InventoryFlushService(new Lazy<PlayfieldManager>(() => manager), new Coalesce(), logger);
            var ids = new Ids(98000 + 1000 * writes.Count);
            var items = new ItemBuilder(catalog, ids, logger);
            var minter = new HashItemMinter(data, catalog, items);
            var persistence = new Persistence();
            var trade = new TradeService(logger, data, catalog, minter, ids, flush, persistence);
            using var services = new ServiceCollection().AddSingleton(registry).AddSingleton(trade).AddSingleton<IGameData>(data)
                .AddSingleton(new PlayfieldLocality(row[0].GetInt32(), null))
                .AddSingleton(new WorldSimulationAccess()).BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(field, services);
            var spawn = new SpawnService(services, registry, logger, field, manager, data, items, minter, flush, trade,
                (CharacterSnapshotService)RuntimeHelpers.GetUninitializedObject(typeof(CharacterSnapshotService)));
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 4001 }, items)
                { Playfield = field, Name = template.Name, MobTemplate = template, Position = point };
            npc.Stats.Set(CharacterStat.Health, 100);
            registry.Register(npc);
            typeof(SpawnService).GetMethod("TryAttachShop", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(spawn, new object[] { npc });
            var machine = npc.Shop!;
            Assert.IsNotNull(machine, hash);
            Assert.AreEqual(rule.TemplateId, machine.Template.Id, hash);
            Assert.AreEqual(500, machine.SellModifier);
            Assert.AreEqual(4, machine.BuyModifier);
            var player = TestWorld.CreatePlayer(4002 + writes.Count);
            var session = new RecordingZoneSession { State = SessionState.InPlay };
            player.Playfield = field;
            player.Position = point;
            player.Session = session;
            session.BindPlayer(player);
            player.Stats.Set(CharacterStat.Health, 100);
            player.Stats.Set(CharacterStat.ComputerLiteracy, 0);
            const int cash = 1000000000;
            player.Stats.Set(CharacterStat.Cash, cash);
            player.Stats.Set(CharacterStat.Side, side == 1 ? 2 : 1);
            registry.Register(player);
            Assert.IsFalse(npc.TryUse(player), hash + " opposing faction");
            player.Stats.Set(CharacterStat.Side, 0);
            Assert.IsTrue(npc.TryUse(player), hash + " neutral");
            trade.Cancel(player, "neutral control");
            session.Sent.Clear();
            player.Stats.Set(CharacterStat.Side, side);
            Assert.IsTrue(npc.TryUse(player), hash + " open");
            var slots = session.Sent.OfType<ShopUpdateMessage>().Single().VendingMachineSlots;
            var prices = expected[rule.StockHash];
            Assert.AreEqual(prices.Count, slots.Length, hash);
            Assert.AreEqual(slots.Length, slots.Select(s => s.ItemLowId).Distinct().Count());
            foreach (var slot in slots)
            {
                var reference = prices[slot.ItemLowId];
                Assert.AreEqual(slot.ItemLowId, slot.ItemHighId);
                Assert.AreEqual(reference[0], slot.Quality, hash);
                Assert.AreEqual(reference[1], TradeRules.ItemValue(catalog, slot.ItemLowId, slot.ItemHighId, slot.Quality));
            }

            void Purchase()
            {
                trade.Handle(player, new TradeMessage { Identity = player.Identity, Target = machine.Identity,
                    Action = TradeAction.AddItem, Container = new() { Type = IdentityType.ShopInventory, Instance = slots.Length - 1 } });
                trade.Handle(player, new TradeMessage { Identity = player.Identity, Action = TradeAction.Accept });
            }
            Purchase();
            Assert.IsTrue(session.Sent.OfType<TradeMessage>().Any(m => m.Action == TradeAction.Complete),
                $"{hash} writes={persistence.Writes.Count}, currency={machine.CurrencyStat}, " +
                string.Join(",", session.Sent.Select(m => m.GetType().Name)));
            var batch = persistence.Writes.Single();
            writes.Add(batch);
            var chosen = slots[^1];
            var bought = batch.Inserts.Single();
            Assert.AreEqual(chosen.ItemLowId, bought.LowId);
            Assert.AreEqual(cash - prices[bought.LowId][1] * 5, batch.Characters.Single().Cash);
            Assert.AreEqual(batch.Characters.Single().Cash, player.Stats.GetOrZero(CharacterStat.Cash));
            var next = TestWorld.CreatePlayer(player.Identity.Instance);
            next.Inventory.Apply(new CharacterHydrationResult { Items = batch.Inserts }, next.Identity.Instance, items);
            var loaded = next.Inventory.Inventory.Content.Values.Single();
            Assert.IsTrue(loaded.IsPersisted);
            Assert.AreEqual((bought.InstanceId, chosen.ItemLowId, chosen.ItemHighId, chosen.Quality),
                (loaded.InstanceId, loaded.LowId, loaded.HighId, loaded.Quality));

            if (key != 0)
            {
                template.FixedShop = new FixedShopDefinition { TemplateId = rule.TemplateId, StockHash = rule.StockHash,
                    AllowedSides = rule.AllowedSides, KeyHash = rule.KeyHash, RequireKey = true };
                Assert.IsFalse(npc.TryUse(player), hash + " missing key");
                player.Inventory.Inventory.Add(65, TestWorld.CreateItem(lowId: bought.LowId, highId: bought.HighId));
                Assert.IsFalse(npc.TryUse(player), hash + " unrelated item");
                player.Inventory.Inventory.Content.Remove(65);
                player.Inventory.Inventory.Add(65, TestWorld.CreateItem(lowId: key, highId: key));
                Assert.IsTrue(npc.TryUse(player), hash + " correct key");
                player.Inventory.Inventory.Content.Remove(65);
                Purchase();
                Assert.AreEqual(1, persistence.Writes.Count, hash + " key removed before commit");
            }
            Console.WriteLine($"{hash} PF {row[0]} stock {slots.Length} bought {bought.LowId} QL {bought.Quality} price {cash-batch.Characters.Single().Cash} key {key}");
        }
        if (Environment.GetEnvironmentVariable("SL_SHOP_WRITES") is { } output)
            File.WriteAllText(output, JsonSerializer.Serialize(writes));
    }

    sealed class ShopLogger : IZoneLogger
    {
        public void Info(string message) { }
        public void Debug(string message) { }
        public void Warn(string message) => Console.WriteLine(message);
        public void Error(string message) => Assert.Fail(message);
        public void Error(Exception exception, string message) => Assert.Fail($"{message} {exception}");
        public IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }

    sealed class Persistence : ITradePersistence
    {
        public List<TradePersistenceBatch> Writes { get; } = [];
        public void Persist(TradePersistenceBatch batch) => Writes.Add(batch);
    }

    static Playfield NewPlayfield(int playfieldId)
    {
        var playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
        typeof(Playfield).GetField("<Identity>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(playfield, new Identity { Type = IdentityType.Playfield2, Instance = playfieldId });
        return playfield;
    }

    sealed class Ids(int next) : IItemInstanceIdAllocator
    {
        public int Allocate() => next++;
    }
    sealed class Coalesce : ICharacterCoalesceCommit
    {
        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates, int characterId, IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks) { }
    }
}
