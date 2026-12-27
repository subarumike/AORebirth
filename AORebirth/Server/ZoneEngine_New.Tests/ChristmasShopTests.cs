namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class ChristmasShopTests
{
    [TestMethod]
    [DataRow("N046", 790, 155530, 100, 274122)]
    [DataRow("N046", 790, 155530, 100, 274123)]
    [DataRow("N046", 790, 155530, 100, 274124)]
    [DataRow("STJE", 565, 156004, 135, 274126)]
    [DataRow("STJE", 565, 156004, 135, 274130)]
    public void OutdoorMerchantPurchaseUsesNativePriceAndCommitsOnce(string key, int field, int machine, int sell, int id)
    {
        using var shop = new Vendor(key, field);
        var vendor = shop.Npc.Shop!;
        Assert.AreEqual(machine, vendor.Template.Id);
        Assert.AreEqual(CharacterStat.Cash, vendor.CurrencyStat);
        Assert.AreEqual((4, sell, (int)CharacterStat.ComputerLiteracy), (vendor.BuyModifier, vendor.SellModifier, vendor.PricingSkill));
        var player = shop.Player;
        var main = player.Inventory.Inventory;
        int price = 2000 * sell / 100;
        player.Stats.Set(CharacterStat.Cash, price - 1);
        var trade = shop.Open();
        shop.Pick(id);
        shop.Pick(id);
        Assert.AreEqual(1, trade.ShopPicks.Count);
        shop.Accept();
        Assert.AreEqual(0, shop.Persistence.Calls);
        Assert.AreEqual(0, main.Content.Count);
        Assert.AreEqual(price - 1, shop.Credits);
        player.Stats.Set(CharacterStat.Cash, price);
        shop.Persistence.BeforeCommit = _ => throw new InvalidOperationException("Reject purchase before commit.");
        shop.Accept();
        Assert.AreEqual(1, shop.Persistence.Calls);
        Assert.AreEqual(0, main.Content.Count);
        Assert.AreEqual(price, shop.Credits);
        Assert.IsFalse(player.IsPersistenceQuarantined);
        shop.Persistence.BeforeCommit = batch =>
        {
            Assert.IsTrue(Monitor.IsEntered(player.PersistenceGate));
            Assert.AreEqual(price, shop.Credits);
            Assert.AreEqual(0, main.Content.Count);
            Assert.AreEqual(0, batch.Characters.Single().Cash);
            var row = batch.Inserts.Single();
            Assert.AreEqual((id, id, 1), (row.LowId, row.HighId, row.Quality));
        };
        shop.Accept();
        shop.Accept();
        Assert.AreEqual(2, shop.Persistence.Calls);
        Assert.AreEqual(0, shop.Credits);
        var tool = main.Content.Values.Single();
        Assert.AreEqual((id, id, 1), (tool.LowId, tool.HighId, tool.Quality));
        Assert.IsTrue(tool.IsPersisted && TradeRules.IsNoDrop(tool) && TradeRules.IsUnique(tool));
        player.Stats.Set(CharacterStat.Cash, price);
        trade = shop.Open();
        shop.Pick(id);
        Assert.AreEqual(0, trade.ShopPicks.Count);
        Assert.AreSame(tool, main.Content.Values.Single());
        Assert.AreEqual(price, shop.Credits);
    }

    [TestMethod]
    public void MixedToolBasketRespectsRemainingOverflowCapacityBeforeDebiting()
    {
        using var shop = new Vendor("STJE", 565);
        var player = shop.Player;
        player.Stats.Set(CharacterStat.Cash, 6000);
        player.Stats.Set(CharacterStat.ComputerLiteracy, 400);
        var main = player.Inventory.Inventory;
        var overflow = player.Inventory.Overflow;
        for (int i = 0; i < main.Capacity; i++)
            Assert.IsTrue(main.Add(main.Offset + i, TestWorld.CreateItem(instanceId: 5000 + i)));
        int cap = OverflowGrants.Capacity(player);
        for (int i = 0; i < cap - 1; i++)
            Assert.IsTrue(overflow.Add(overflow.Offset + i, TestWorld.CreateItem(instanceId: 6000 + i)));
        var prior = overflow.Content.Values.ToArray();
        shop.Open();
        shop.Pick(274126);
        shop.Pick(274130);
        shop.Accept();
        Assert.AreEqual(0, shop.Persistence.Calls);
        Assert.AreEqual(6000, shop.Credits);
        CollectionAssert.AreEquivalent(prior, overflow.Content.Values.ToArray());
        main.Remove(main.Offset);
        shop.Accept();
        Assert.AreEqual(1, shop.Persistence.Calls);
        Assert.AreEqual(6000 - 2 * 2430, shop.Credits);
        Assert.AreEqual(cap, overflow.Content.Count);
        Assert.IsTrue(prior.All(item => overflow.Content.Values.Contains(item)));
        Assert.AreEqual(2, main.Content.Values.Concat(overflow.Content.Values).Count(item => item.LowId is 274126 or 274130));
        Assert.IsTrue(RequirementMaskTests.Data.TryGetVendingMachine(223551, out var unrelated));
        Assert.IsFalse(unrelated.NativeStockSupplement!.ProtectOverflow);
        Assert.IsFalse(new ShopStockSlot(1, 1, 1).ProtectOverflow);
    }

    sealed class Vendor : IDisposable
    {
        readonly InventoryActionTests.World _world = new();
        readonly AcceptedSubwayShopRuntimeTests.Session _session = new();
        readonly ServiceProvider _services;
        readonly TradeService _trade;
        internal readonly AcceptedSubwayShopRuntimeTests.Persistence Persistence = new();
        internal readonly NpcCharacter Npc;
        internal Player Player => _world.Player;
        internal int Credits => Player.Stats.GetOrZero(CharacterStat.Cash);

        internal Vendor(string key, int resource)
        {
            var data = RequirementMaskTests.Data;
            var catalog = QuestDungeonDestinationTests.RuntimeItems.Value;
            var logger = new StubLogger();
            var items = new ItemBuilder(catalog, _world.Ids, logger);
            var minter = new HashItemMinter(data, catalog, items);
            _trade = new TradeService(logger, data, catalog, minter, _world.Ids, _world.Flush, Persistence);
            var field = Player.Playfield!;
            var registry = new DynelRegistry();
            _services = new ServiceCollection().AddSingleton(registry).AddSingleton(new PlayfieldLocality(resource, null))
                .AddSingleton(_trade).AddSingleton<IGameData>(data).AddSingleton<IItemTemplateCatalog>(catalog)
                .AddSingleton<IInventoryRepository>(new StubInventoryRepository()).AddSingleton<IItemBuilder>(items)
                .AddSingleton(new WorldSimulationAccess()).AddSingleton(minter).AddSingleton(_world.Flush)
                .BuildServiceProvider();
            void Set(string name, object value) => typeof(Playfield).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(field, value);
            Set("<ResourceId>k__BackingField", resource);
            Set("<Identity>k__BackingField", new Identity { Type = IdentityType.Playfield, Instance = resource });
            Set("_serviceProvider", _services);
            static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            var spawns = new SpawnService(_services, registry, logger, field, Unused<PlayfieldManager>(), data, items,
                minter, _world.Flush, _trade, Unused<CharacterSnapshotService>());
            var point = data.GetPlayfieldSpawns(resource).Spawns.Single(row => row.HashText == key);
            Assert.IsTrue(data.TryResolveMobTemplate(key, point.MinLevel, out var template));
            var position = point.Position;
            Npc = spawns.SpawnMob(template, new(position[0], position[1], position[2]),
                level: point.MinLevel, spawnHash: key, attachDefaultBrain: false);
            Assert.IsNotNull(Npc.Shop);
            Player.Session = _session;
            _session.BindPlayer(Player);
            Player.Position = Npc.Position;
            Player.Stats.Set(CharacterStat.GmLevel, 0);
            Player.Stats.Set(CharacterStat.Health, 100);
            Player.Stats.Set(CharacterStat.ComputerLiteracy, 0);
            registry.Register(Player);
        }

        internal TradeSession Open()
        {
            _session.Messages.Clear();
            Assert.IsTrue(Npc.TryUse(Player));
            Assert.IsTrue(_trade.TryGetSession(Player, out var trade));
            return trade;
        }

        internal void Pick(int id)
        {
            var shop = Npc.Shop!;
            var slots = shop.Stock.Slots;
            int index = Enumerable.Range(0, slots.Count).Single(i => slots[i].LowId == id);
            Assert.IsTrue(slots[index].ProtectOverflow);
            Assert.AreEqual(id, _session.Messages.OfType<ShopUpdateMessage>().Single().VendingMachineSlots[index].ItemLowId);
            _trade.Handle(Player, new TradeMessage { Identity = Player.Identity, Target = shop.Identity,
                Action = TradeAction.AddItem, Container = new() { Type = IdentityType.ShopInventory, Instance = index } });
        }

        internal void Accept() => _trade.Handle(Player, new TradeMessage { Identity = Player.Identity, Action = TradeAction.Accept });
        public void Dispose() { _services.Dispose(); _world.Dispose(); }
    }
}
