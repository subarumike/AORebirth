namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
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
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed class ShadowlandsVendorAmmoTests
{
    static readonly IReadOnlyDictionary<int, int> AmmunitionPrices = new Dictionary<int, int>
    {
        [21605] = 25, [21609] = 50, [21613] = 80, [125219] = 100, [126757] = 120, [21601] = 80
    };

    [TestMethod]
    [DataRow(4676, 1)]
    [DataRow(4677, 2)]
    [DataRow(4678, 1)]
    [DataRow(4679, 1)]
    [DataRow(4680, 2)]
    [DataRow(4681, 2)]
    [DataRow(4682, 1)]
    [DataRow(4683, 2)]
    [DataRow(4684, 1)]
    [DataRow(4685, 1)]
    [DataRow(4686, 2)]
    [DataRow(4687, 2)]
    [DataRow(4688, 1)]
    [DataRow(4689, 1)]
    [DataRow(4690, 2)]
    [DataRow(4691, 2)]
    [DataRow(4692, 1)]
    [DataRow(4693, 1)]
    [DataRow(4694, 2)]
    [DataRow(4695, 2)]
    [DataRow(4696, 1)]
    [DataRow(4697, 2)]
    [DataRow(4698, 1)]
    [DataRow(4699, 2)]
    public void Shadowlands_merchant_publishes_and_sells_the_six_native_ammunition_types(int resource, int side)
    {
        using var world = new MerchantWorld(resource, side);
        var ranged = world.Vendor("Flaming Barrels");
        world.Open(ranged);
        Assert.IsTrue(world.Slots.Any(slot => world.Templates.Require(slot.ItemLowId).Stats.GetValueOrDefault(CharacterStat.ItemClass) == (int)AORebirth.Enums.ItemClass.Weapon),
            "Existing ranged weapons must remain available.");
        VerifySix(world.Slots);
        int ammoId = AmmunitionPrices.Keys.ElementAt((resource - 4676) % AmmunitionPrices.Count);
        world.Purchase(ranged, ammoId);
        int firstCost = world.ExpectedPrice(ranged, ammoId);
        Assert.AreEqual(2_000_000 - firstCost, world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Item ammunition = world.Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == ammoId);
        Assert.AreEqual(100, ammunition.StackCount);
        Assert.AreEqual(1, ammunition.Quality);
        Assert.IsTrue(ammunition.IsPersisted);
        Assert.HasCount(1, world.Receipts);
        Assert.AreEqual(ammunition.InstanceId, world.Receipts[0].Inserts.Single().InstanceId);

        var gear = world.Vendor("Gear & Ammo");
        world.Open(gear);
        VerifySix(world.Slots);
        world.Purchase(gear, ammoId);
        Assert.AreEqual(2_000_000 - firstCost - world.ExpectedPrice(gear, ammoId),
            world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreSame(ammunition, world.Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == ammoId));
        Assert.AreEqual(200, ammunition.StackCount);
        Assert.HasCount(2, world.Receipts);

        if (resource is 4688 or 4689 or 4692 or 4693)
        {
            var otherAmmoEndpoint = world.Vendor("Protection");
            Assert.AreEqual(gear.Shop!.Template.Id, otherAmmoEndpoint.Shop!.Template.Id);
            world.Open(otherAmmoEndpoint);
            VerifySix(world.Slots);
        }

        world.Open(ranged);
        VerifySix(world.Slots);
        world.Player.Stats.Set(CharacterStat.Cash, 0);
        world.Purchase(ranged, ammoId);
        Assert.AreEqual(0, world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual(200, ammunition.StackCount);
        Assert.HasCount(2, world.Receipts);
    }

    [TestMethod]
    [DataRow(4676, 1, 21605, 121798)]
    [DataRow(4680, 2, 21609, 121817)]
    [DataRow(4682, 1, 21613, 123019)]
    [DataRow(4687, 2, 125219, 122710)]
    [DataRow(4689, 1, 126757, 152045)]
    [DataRow(4697, 2, 21601, 121912)]
    public void Purchased_ammunition_reloads_and_fires_compatible_weapons(int resource, int side, int ammoId, int weaponId)
    {
        using var world = new MerchantWorld(resource, side);
        var merchant = world.Vendor("Flaming Barrels");
        world.Open(merchant);
        world.Purchase(merchant, ammoId);
        world.ReloadAndFire(ammoId, weaponId);
    }

    [TestMethod]
    public void Shadowlands_ammunition_purchase_rejects_full_inventory_and_overflow()
    {
        using var world = new MerchantWorld(4694, 2);
        var merchant = world.Vendor("Flaming Barrels");
        world.Open(merchant);
        TestWorld.FillInventory(world.Player);
        Container overflow = world.Player.Inventory.Overflow;
        for (int slot = overflow.Offset; slot < overflow.Offset + overflow.Capacity; slot++)
            Assert.IsTrue(overflow.Add(slot, TestWorld.CreateItem(instanceId: 60_000 + slot)));
        int credits = world.Player.Stats.GetOrZero(CharacterStat.Cash);
        world.Purchase(merchant, 21605);
        Assert.AreEqual(credits, world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.IsEmpty(world.Receipts);

        overflow.Remove(overflow.Offset);
        world.Open(merchant);
        world.Purchase(merchant, 21605);
        Assert.HasCount(1, world.Receipts);
        Assert.AreEqual(credits - world.ExpectedPrice(merchant, 21605), world.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual((21605, 100), (overflow.Content[overflow.Offset].LowId, overflow.Content[overflow.Offset].StackCount));
        Assert.IsTrue(overflow.Content[overflow.Offset].IsPersisted);
    }

    [TestMethod]
    public void Outlying_village_ranged_shop_keeps_its_existing_native_inventory()
    {
        using var world = new MerchantWorld(4312, 1);
        world.Open(world.Vendor("Flaming Barrels"));
        Assert.IsTrue(world.Slots.Length > 0);
        Assert.IsFalse(world.Slots.Any(row => AmmunitionPrices.ContainsKey(row.ItemLowId)));
    }

    [TestMethod]
    [DataRow(223551)]
    [DataRow(223552)]
    [DataRow(223553)]
    [DataRow(223562)]
    [DataRow(223563)]
    [DataRow(223564)]
    public void Native_ammunition_supplement_preserves_every_other_stock_roll(int templateId)
    {
        GameDataStore data = RequirementMaskTests.Data;
        ItemTemplateCatalog templates = RequirementMaskTests.Catalog;
        ItemTemplate machine = templates.Require(templateId);
        Assert.IsTrue(data.TryGetVendingMachine(templateId, out var definition));
        var supplement = definition.NativeStockSupplement!.Items
            .Select(item => new ShopStockSlot(item.TemplateId, item.TemplateId, item.Quality)).ToArray();
        var minter = new HashItemMinter(data, templates, new StubItemBuilder());
        for (int seed = 0; seed < 96; seed++)
        {
            var before = new ShopStock();
            var after = new ShopStock();
            before.EnsureFreshFromShopInventory(machine.ShopInventory, minter, new Random(seed), Present);
            after.EnsureFreshFromShopInventory(machine.ShopInventory, minter, new Random(seed), Present, supplement);
            var baseRows = before.Slots.Select(Row).ToArray();
            var finalRows = after.Slots.Select(Row).ToArray();
            CollectionAssert.AreEqual(baseRows, finalRows.Take(baseRows.Length).ToArray());
            CollectionAssert.AreEqual(baseRows.Where(row => !AmmunitionPrices.ContainsKey(row.LowId)).ToArray(),
                finalRows.Where(row => !AmmunitionPrices.ContainsKey(row.LowId)).ToArray());
            CollectionAssert.AreEquivalent(AmmunitionPrices.Keys.Select(id => (id, id, 1)).ToArray(),
                finalRows.Where(row => AmmunitionPrices.ContainsKey(row.LowId)).ToArray());
        }

        static (int LowId, int HighId, int Quality) Row(ShopStockSlot slot) => (slot.LowId, slot.HighId, slot.Quality);
        bool Present(int low, int high) => templates.TryGet(low, out _) && templates.TryGet(high, out _);
    }

    static void VerifySix(VendingMachineSlot[] slots)
    {
        var stock = slots.Where(slot => AmmunitionPrices.ContainsKey(slot.ItemLowId))
            .Select(slot => (slot.ItemLowId, slot.ItemHighId, slot.Quality)).ToArray();
        CollectionAssert.AreEquivalent(AmmunitionPrices.Keys.Select(id => (id, id, 1)).ToArray(), stock);
    }

    internal sealed class MerchantWorld : IDisposable, ITradePersistence, IItemInstanceIdAllocator
    {
        readonly PlayfieldTransferTests.Fixture _fixture = new();
        readonly GameDataStore _data = RequirementMaskTests.Data;
        readonly Playfield _world;
        readonly RecordingZoneSession _session = new() { State = SessionState.InPlay };
        readonly TradeService _trades;
        readonly int _resource;
        int _next = 59_000;
        internal readonly List<TradePersistenceBatch> Receipts = [];
        internal readonly Player Player;
        internal readonly ItemTemplateCatalog Templates = RequirementMaskTests.Catalog;
        internal readonly ItemBuilder Items;
        internal VendingMachineSlot[] Slots => _session.Sent.OfType<ShopUpdateMessage>().Single().VendingMachineSlots;

        internal MerchantWorld(int resource, int side)
        {
            _resource = resource;
            var logger = new StubLogger();
            Items = new ItemBuilder(Templates, this, logger);
            var minter = new HashItemMinter(_data, Templates, Items);
            _trades = new TradeService(logger, _data, Templates, minter, this, _fixture.Flush, this);
            _world = _fixture.World(resource, Templates, Items, authoredData: _data,
                configure: services => services.AddSingleton(_trades).AddSingleton(minter).AddSingleton<ItemUseService>().AddSingleton<IInventoryRepository>(new StubInventoryRepository())
                    .AddSingleton<IItemTemplateCatalog>(Templates).AddSingleton<IItemBuilder>(Items).AddSingleton(_fixture.Flush));
            Player = _fixture.Player(_world, 101);
            Player.EnterOnline(_session);
            Player.Stats.Set(CharacterStat.Side, side);
            Player.Stats.Set(CharacterStat.ComputerLiteracy, 0);
            Player.Stats.Set(CharacterStat.Cash, 2_000_000);
        }

        internal NpcCharacter Vendor(string suffix)
        {
            var registry = _world.GetRequiredService<DynelRegistry>();
            NpcCharacter? existing = registry.Dynels().OfType<NpcCharacter>()
                .SingleOrDefault(npc => npc.Name.EndsWith(suffix, StringComparison.Ordinal));
            if (existing != null)
                return existing;

            var placement = _data.GetPlayfieldSpawns(_resource).Spawns!.Single(row =>
                _data.TryResolveMobTemplate(row.HashText, row.MinLevel, out var template)
                && template.Name.EndsWith(suffix, StringComparison.Ordinal));
            NpcCharacter? result = null;
            _fixture.Owner(_world, () => result = _world.GetRequiredService<SpawnService>().Spawn(placement.HashText,
                new Vector3(placement.Position[0], placement.Position[1], placement.Position[2]), level: placement.MinLevel));
            Assert.IsNotNull(result?.Shop, suffix);
            return result!;
        }

        internal int ExpectedPrice(NpcCharacter vendor, int item)
        {
            Assert.AreEqual(AmmunitionPrices[item], TradeRules.ItemValue(Templates, item, item, 1));
            return TradeRules.BuyPrice(AmmunitionPrices[item], vendor.Shop!.SellModifier, 0);
        }

        internal void Open(NpcCharacter npc)
        {
            _fixture.Owner(_world, () =>
            {
                _trades.Cancel(Player, "fixture changes shop");
                Player.Position = npc.Position;
                _session.Sent.Clear();
                Assert.IsTrue(npc.TryUse(Player), npc.Name);
            });
        }

        internal void Purchase(NpcCharacter npc, int item)
        {
            int slot = Array.FindIndex(Slots, row => row.ItemLowId == item);
            Assert.IsTrue(slot >= 0, npc.Name + " " + item);
            var handler = new TradeMessageHandler();
            _fixture.Owner(_world, () =>
            {
                handler.Handle(new TradeMessage
                {
                    Identity = Player.Identity, Target = npc.Shop!.ShopIdentity, Action = TradeAction.AddItem,
                    Container = new Identity { Type = IdentityType.ShopInventory, Instance = slot }
                }, _session);
                handler.Handle(new TradeMessage { Identity = Player.Identity, Action = TradeAction.Accept }, _session);
            });
        }

        internal void ReloadAndFire(int ammoId, int weaponId)
        {
            _fixture.Owner(_world, () =>
            {
                Item ammunition = Player.Inventory.Inventory.Content.Values.Single(item => item.LowId == ammoId);
                Item item = Items.CreateWithNewInstance(weaponId, weaponId, 1, AORebirth.Enums.ItemSource.Loot);
                Assert.IsTrue(Player.Inventory.Equipment.Add((int)AORebirth.Enums.WeaponSlots.Righthand, item));
                Player.RebaseWeapons();
                CharacterWeapon weapon = Player.Weapons[WeaponSlot.MainHand];
                Assert.AreSame(item, weapon.Item);
                int capacity = WeaponAmmo.ClipSize(item);
                Assert.IsTrue(capacity > 1);
                item.ClipRounds = 0;

                _session.Sent.Clear();
                WeaponAmmo.ReloadAll(Player);
                ReloadMessage reload = _session.Sent.OfType<ReloadMessage>().Single();
                Assert.AreEqual(capacity, reload.ClipCount);
                Assert.AreEqual(100 - capacity, reload.AmmoStackCount);
                Assert.AreEqual(100 - capacity, ammunition.StackCount);
                Assert.AreEqual(capacity, WeaponAmmo.Rounds(item));
                Assert.IsTrue(weapon.IsReloading);
                Assert.IsFalse(WeaponAmmo.CanFire(Player, weapon));

                var registry = _world.GetRequiredService<DynelRegistry>();
                var target = new NpcCharacter(registry.AllocateNpcIdentity(), Items)
                { Playfield = _world, Position = Player.Position, Name = "Test firing target" };
                target.Stats.Set(CharacterStat.MaxHealth, 100_000);
                target.Stats.Set(CharacterStat.Health, 100_000);
                registry.Register(target);
                weapon.ReloadingUntilUtc = DateTime.MinValue;
                Player.StartFighting(target.Identity, 0);
                Assert.IsTrue(weapon.Tick(weapon.AttackSpeed + 0.1));
                Assert.AreEqual(capacity - 1, WeaponAmmo.Rounds(item));
                Assert.AreEqual(100 - capacity, ammunition.StackCount);
            });
        }

        public int Allocate() => _next++;
        public void Persist(TradePersistenceBatch batch) => Receipts.Add(batch);
        public void Dispose()
        {
            _trades.Cancel(Player, "fixture complete");
            _fixture.Dispose();
        }
    }
}
