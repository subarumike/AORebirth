namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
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
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using World = AretePhaseOneTests.World;

[TestClass]
public sealed class AretePhaseTwoTests
{
    sealed class Market : IDisposable
    {
        public readonly AuthoredQuestTests.World Quests = new();
        public readonly List<TradePersistenceBatch> Writes = [];
        public readonly World World;
        public readonly TradeService Trade;
        public readonly IItemTemplateCatalog Catalog;

        public Market()
        {
            var sink = new AcceptedSubwayShopRuntimeTests.Persistence { BeforeCommit = Writes.Add };
            World = new World((services, minter) => services.AddSingleton(s => new TradeService(Quests.Logger,
                s.GetRequiredService<IGameData>(), s.GetRequiredService<IItemTemplateCatalog>(), minter,
                s.GetRequiredService<RkDynaPrivateLootIntegrationTests.CountingIds>(), Quests.Flush, sink))
                .AddSingleton(s => new QuestPropService(s.GetRequiredService<ZoneEngine_New.Core.Playfield.Playfield>(),
                    s.GetRequiredService<ZoneEngine_New.Core.Playfield.DynelRegistry>(), s.GetRequiredService<PlayfieldLocality>(),
                    s.GetRequiredService<IItemTemplateCatalog>(), Authored()))
                .AddSingleton<ItemUseService>()
                .AddSingleton(s => StaticObjectStateMachineCatalog.Load(s.GetRequiredService<IGameData>().RootPath))
                .AddSingleton<AreaTriggerService>(), native: true);
            var triggers = World.Service<AreaTriggerService>();
            foreach (var placement in World.Registry.Dynels().OfType<StaticDynel>())
                triggers.Register(placement);
            triggers.Initialize();
            Trade = World.Service<TradeService>();
            Catalog = World.Service<IItemTemplateCatalog>();
        }

        public AuthoredQuestService Authored() => new(Quests.Dao, Quests.Flush, World.Service<IItemBuilder>(),
            Catalog, World.Service<RkDynaPrivateLootIntegrationTests.CountingIds>(), Quests.Catalog, Quests.Logger, () => Quests.Now);

        public StaticDynel Terminal(int id) => World.Registry.Dynels().OfType<StaticDynel>().Single(x => x.Template.Id == id);

        public QuestPropService Props()
        {
            var props = World.Service<QuestPropService>();
            props.Activate();
            props.Activate();
            Assert.AreEqual(0, props.Unavailable.Count, string.Join(", ", props.Unavailable.Values));
            foreach (var definition in props.Definitions)
            {
                var old = new Identity { Type = IdentityType.Terminal, Instance = definition.Instance };
                Assert.IsFalse(World.Registry.TryGet(old, out _));
                Assert.IsFalse(props.ClaimsTarget(old));
                Assert.IsTrue(props.ClaimsTarget(Terminal(definition.TemplateId).Identity));
            }
            return props;
        }

        public VendingMachine Machine(string key, int id)
        {
            if (key.StartsWith("C00", StringComparison.Ordinal))
                return World.Registry.Dynels().OfType<VendingMachine>()
                    .Single(x => x.PlacementIdentity.Instance == Convert.ToInt32(key, 16));
            var point = World.Points.Single(x => x.HashText == key);
            var actor = World.Spawn(point).Single();
            var machine = actor is NpcCharacter npc ? npc.Shop : actor as VendingMachine;
            Assert.IsNotNull(machine, key + " " + string.Join(", ", World.Service<NpcContentActivationService>().UnavailableVendorEndpoints.Values));
            Assert.AreEqual(id, machine.Template.Id);
            return machine;
        }

        public static void Open(Player buyer, VendingMachine machine)
        {
            buyer.Position = machine.OwnerNpc?.Position ?? machine.Position;
            if (machine.OwnerNpc is { } owner)
            {
                Assert.IsFalse(machine.TryUse(buyer));
                Assert.IsTrue(owner.TryUse(buyer), owner.Name);
            }
            else Assert.IsTrue(machine.TryUse(buyer), machine.Template.Name);
        }

        public void Request(Player buyer, VendingMachine machine, TradeAction action, int slot = 0, bool sell = false)
            => Trade.Handle(buyer, new TradeMessage
            {
                Identity = buyer.Identity, Target = sell ? buyer.Identity : machine.ShopIdentity, Action = action,
                Container = new() { Type = sell ? IdentityType.Inventory : IdentityType.ShopInventory, Instance = slot }
            });

        public void Dispose() { World.Dispose(); Quests.Dispose(); }
    }

    // Original template modifiers, and slot counts where a complete pane is known.
    [TestMethod]
    [DataRow("SAGE", 295748, 4, 50, 23)]
    [DataRow("LRTH", 297371, 3, 100, 38)]
    [DataRow("RMGL", 295764, 4, 50, 40)]
    [DataRow("VOEQ", 248368, 4, 105, 16)]
    [DataRow("VJTN", 121036, 4, 105, 10)]
    [DataRow("CNTD", 248370, 4, 105, 0)]
    [DataRow("OITA", 248369, 5, 105, 0)]
    [DataRow("FMXT", 120512, 4, 105, 0)]
    [DataRow("ONRP", 248371, 4, 90, 14)]
    [DataRow("FPBY", 121035, 4, 105, 0)]
    [DataRow("CGSA", 275373, 4, 75, 0)]
    [DataRow("TAIL", 99637, 4, 105, 24)]
    [DataRow("SOPD", 209286, 4, 105, 3)]
    [DataRow("CBUT", 121033, 4, 105, 0)]
    [DataRow("JUSO", 297281, 4, 105, 10)]
    [DataRow("ICTE", 300946, 2, 105, 4)]
    [DataRow("C0001999", 297325, 4, 105, 36)]
    [DataRow("C0011999", 297323, 4, 105, 166)]
    [DataRow("C0021999", 297322, 4, 105, 166)]
    [DataRow("C0031999", 297321, 4, 105, 166)]
    [DataRow("C0041999", 297320, 4, 80, 39)]
    [DataRow("C0061999", 297459, 4, 105, 13)]
    [DataRow("C0071999", 297459, 4, 105, 13)]
    [DataRow("C0081999", 297466, 4, 2005, 84)]
    public void BuyCancelSellAndReloadThroughLiveHandlers(string key, int id, int buys, int sells, int count)
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var machine = m.Machine(key, id);
            var buyer = m.World.AddPlayer(111, machine);
            buyer.Stats.Set(CharacterStat.Cash, 0);
            buyer.Stats.Set(CharacterStat.ComputerLiteracy, 0);
            Assert.AreEqual(id, machine.Template.Id);
            Assert.AreEqual(CharacterStat.Cash, machine.CurrencyStat);
            Assert.AreEqual(buys, machine.BuyModifier);
            Assert.AreEqual(sells, machine.SellModifier);
            Market.Open(buyer, machine);
            var slots = machine.Stock.Slots;
            Assert.IsTrue(slots.Count > 0, key + " empty");
            if (count > 0)
            {
                Assert.AreEqual(count, slots.Count);
                Assert.IsTrue(m.World.Service<NpcContentActivationService>().TryGetShopBinding(machine, out _));
            }
            int index = -1, cost = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                int low = m.Catalog.Require(s.LowId).Quality;
                int high = m.Catalog.Require(s.HighId).Quality;
                Assert.IsTrue(s.Quality >= Math.Min(low, high) && s.Quality <= Math.Max(low, high),
                    $"{s.LowId}/{s.HighId} QL{s.Quality} outside {low}-{high}");
                var value = TradeRules.ItemValue(m.Catalog, s.LowId, s.HighId, s.Quality);
                int price = (int)((long)TradeRules.BuyPrice(value, sells, 0) * s.PricePercent / 100);
                if (count > 0) Assert.IsTrue(price > 0, $"Unpriced {s.LowId}");
                if (price > 0 && price < 100000000 && (index < 0 || s.LowId == 295999))
                    (index, cost) = (i, price);
            }
            Assert.IsTrue(index >= 0, key);
            var selected = slots[index];
            m.Request(buyer, machine, TradeAction.AddItem, index);
            m.Request(buyer, machine, TradeAction.Confirm);
            Assert.AreEqual(0, m.Writes.Count);
            Assert.AreEqual(0, buyer.Inventory.Inventory.Content.Count);
            m.Request(buyer, machine, TradeAction.Decline);

            buyer.Stats.Set(CharacterStat.Cash, cost + 123);
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, index);
            m.Request(buyer, machine, TradeAction.Decline);
            m.Request(buyer, machine, TradeAction.Accept);
            Assert.AreEqual(0, m.Writes.Count);
            Assert.AreEqual(cost + 123, buyer.Stats.GetOrZero(CharacterStat.Cash));

            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, index);
            m.Request(buyer, machine, TradeAction.Accept);
            m.Request(buyer, machine, TradeAction.Accept);
            Assert.AreEqual(1, m.Writes.Count, key + " buy");
            Assert.AreEqual(123, buyer.Stats.GetOrZero(CharacterStat.Cash));
            var saved = m.Writes.Single();
            Assert.AreEqual(123, saved.Characters.Single().Cash);
            var row = saved.Inserts.Single();
            Assert.AreEqual((selected.LowId, selected.HighId, selected.Quality), (row.LowId, row.HighId, row.Quality));
            Assert.AreEqual(buyer.Identity.Instance, row.ContainerInstance);
            var reconnect = TestWorld.CreatePlayer(111);
            var builder = m.World.Service<IItemBuilder>();
            reconnect.Inventory.Apply(new CharacterHydrationResult { Items = saved.Inserts.ToArray() }, 111, builder);
            Assert.AreEqual(row.InstanceId, reconnect.Inventory.Inventory.Content.Single().Value.InstanceId);
            Assert.AreEqual(row.InstanceId, buyer.Inventory.Inventory.Content.Single().Value.InstanceId);

            // Use the same ordinary, tradable item for every sale, even where all purchases are NoDrop.
            var pick = m.World.Minter.CreateWithNewInstance(95577, 95577, 1, ItemSource.Loot);
            pick.IsPersisted = true;
            buyer.Inventory.Inventory.Add(65, pick);
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, 65, sell: true);
            m.Request(buyer, machine, TradeAction.Confirm);
            m.Request(buyer, machine, TradeAction.Confirm);
            Assert.AreEqual(2, m.Writes.Count, key + " sell");
            Assert.AreEqual(123 + 230 * buys / 100, buyer.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(pick.InstanceId, m.Writes.Last().Updates.Single().InstanceId);
            Assert.IsFalse(buyer.Inventory.Inventory.Content.ContainsKey(65));
        }
    }

    [TestMethod]
    public void PeddlerRejectsOutOfRangeStockAndStillBuys()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var machine = m.Machine("SOPD", 209286);
            var buyer = m.World.AddPlayer(111, machine);
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, int.MaxValue);
            Assert.IsTrue(m.Trade.TryGetSession(buyer, out var session));
            Assert.AreEqual(0, session.ShopPicks.Count);
            m.Request(buyer, machine, TradeAction.Decline);
            var sold = m.World.Minter.CreateWithNewInstance(95577, 95577, 1, ItemSource.Loot);
            sold.IsPersisted = true;
            buyer.Inventory.Inventory.Add(64, sold);
            buyer.Stats.Set(CharacterStat.Cash, 0);
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, 64, sell: true);
            m.Request(buyer, machine, TradeAction.Accept);
            Assert.AreEqual(9, buyer.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(sold.InstanceId, m.Writes.Single().Updates.Single().InstanceId);
        }
    }

    [TestMethod]
    public void EveryConfiguredSlotDeliversTheExactItemAndChargesOnlyOnce()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var data = m.World.Service<IGameData>().GetPlayfieldNpcs(6553);
            var activation = m.World.Service<NpcContentActivationService>();
            activation.Activate();
            Assert.AreEqual(0, activation.UnavailableVendorEndpoints.Count);
            Assert.AreEqual(10, m.World.Registry.Dynels().OfType<VendingMachine>().Count());
            Assert.AreEqual(2, m.World.Registry.Dynels().OfType<VendingMachine>().Count(x => x.Template.Id == 297459));
            var machines = new List<VendingMachine>();
            foreach (var shop in data.StandaloneShops)
            {
                Assert.IsTrue(activation.TryGetStandaloneShop(shop.Key, out var machine));
                if (shop.NativeInstance.HasValue) Assert.AreEqual(shop.NativeInstance.Value, machine.PlacementIdentity.Instance);
                machines.Add(machine);
            }
            foreach (var npc in data.Npcs.Where(x => x.VendorSpawnPoint != null))
                machines.Add(m.Machine(npc.VendorSpawnPoint!.Split('@')[0], npc.Vendor!.TemplateId));
            Assert.AreEqual(18, machines.Distinct().Count());
            int unique = 0;
            foreach (var machine in machines)
            {
                for (int i = 0; i < machine.Stock.Slots.Count; i++)
                {
                    var buyer = m.World.AddPlayer(10000 + m.Writes.Count, machine);
                    buyer.Stats.Set(CharacterStat.Cash, 100000000);
                    buyer.Stats.Set(CharacterStat.ComputerLiteracy, 0);
                    Market.Open(buyer, machine);
                    var s = machine.Stock.Slots[i];
                    int price = TradeRules.BuyPrice(TradeRules.ItemValue(m.Catalog, s.LowId, s.HighId, s.Quality),
                        machine.SellModifier, 0);
                    int before = m.Writes.Count;
                    m.Request(buyer, machine, TradeAction.AddItem, i);
                    bool restricted = (m.Catalog.Require(s.LowId).Flags & (int)ItemFlags.Unique) != 0;
                    if (restricted) m.Request(buyer, machine, TradeAction.AddItem, i);
                    m.Request(buyer, machine, TradeAction.Accept);
                    m.Request(buyer, machine, TradeAction.Accept);
                    Assert.AreEqual(before + 1, m.Writes.Count, $"{machine.Template.Id}/{i} item {s.LowId} at {price}");
                    var item = buyer.Inventory.Inventory.Content.Values.Single();
                    Assert.AreEqual((s.LowId, s.HighId, s.Quality), (item.LowId, item.HighId, item.Quality));
                    Assert.AreEqual(100000000 - price, buyer.Stats.GetOrZero(CharacterStat.Cash));
                    Assert.AreEqual(item.InstanceId, m.Writes.Last().Inserts.Single().InstanceId);
                    if (restricted)
                    {
                        unique++;
                        Market.Open(buyer, machine);
                        m.Request(buyer, machine, TradeAction.AddItem, i);
                        Assert.IsTrue(m.Trade.TryGetSession(buyer, out var pane));
                        Assert.AreEqual(0, pane.ShopPicks.Count);
                        m.Request(buyer, machine, TradeAction.Decline);
                    }
                    m.World.Service<PlayfieldLocality>().UnregisterDynel(buyer);
                    m.World.Registry.UnregisterExact(buyer);
                }
            }
            Assert.AreEqual(865, m.Writes.Count);
            Assert.AreEqual(5, unique);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FullPackRoutesToOverflowOrDeclinesWithoutPayment(bool fullOverflow)
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var machine = m.Machine("ICTE", 300946);
            var buyer = m.World.AddPlayer(111, machine);
            buyer.Stats.Set(CharacterStat.Cash, 500);
            TestWorld.FillInventory(buyer);
            if (fullOverflow)
                for (int i = 0; i < buyer.Inventory.Overflow.Capacity; i++)
                    Assert.IsTrue(buyer.Inventory.Overflow.Add(i, TestWorld.CreateItem(instanceId: 9000 + i)));
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem, 3);
            m.Request(buyer, machine, TradeAction.Confirm);
            Assert.AreEqual(fullOverflow ? 0 : 1, m.Writes.Count);
            if (fullOverflow) Assert.AreEqual(500, buyer.Stats.GetOrZero(CharacterStat.Cash));
            else
            {
                var row = m.Writes.Single().Inserts.Single();
                Assert.AreEqual((int)IdentityType.OverflowWindow, row.ContainerType);
                Assert.AreEqual(295999, row.LowId);
                Assert.AreEqual(row.InstanceId, buyer.Inventory.Overflow.Content.Single().Value.InstanceId);
            }
        }
    }

    [TestMethod]
    [DataRow("ICTE", 300946, 295999, 0, 95577)]
    [DataRow("ONRP", 248371, 248258, 10, 43384)]
    [DataRow("ONRP", 248371, 248259, 9, 43379)]
    public void PurchaseThenOpenTheActualOwnedContainer(string key, int vendor, int id, int profession, int reward)
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var machine = m.Machine(key, vendor);
            var buyer = m.World.AddPlayer(111, machine);
            buyer.Stats.Set(CharacterStat.Cash, 3000);
            Market.Open(buyer, machine);
            int i = machine.Stock.Slots.ToList().FindIndex(s => s.LowId == id);
            m.Request(buyer, machine, TradeAction.AddItem, i);
            m.Request(buyer, machine, TradeAction.Accept);
            var saved = m.Writes.Single().Inserts.Single();
            var slot = new Identity { Type = IdentityType.Inventory, Instance = saved.ContainerPlacement };
            var item = buyer.Inventory.Inventory.Content[slot.Instance];
            m.Quests.Dao.Items.Add(saved.InstanceId, new()
            {
                InstanceId = saved.InstanceId, ContainerType = saved.ContainerType,
                ContainerInstance = saved.ContainerInstance, ContainerPlacement = saved.ContainerPlacement,
                ItemType = saved.ItemType, LowId = saved.LowId, HighId = saved.HighId, Quality = saved.Quality,
                StackCount = saved.StackCount, Source = (byte)saved.Source
            });
            var service = m.Authored();
            m.Quests.Activate(profession == 0 ? AuthoredQuestFixture.BuyLockpick : AuthoredQuestFixture.BuyNano);
            if (profession != 0)
            {
                buyer.Stats.Set(CharacterStat.Profession, 1);
                buyer.Stats.Set(CharacterStat.VisualProfession, 1);
                Assert.IsFalse(service.TryUseItem(buyer, slot, item));
                Assert.AreSame(item, buyer.Inventory.Inventory.Content[slot.Instance]);
                buyer.Stats.Set(CharacterStat.Profession, profession);
                buyer.Stats.Set(CharacterStat.VisualProfession, profession);
            }
            Assert.IsTrue(service.TryUseItem(buyer, slot, item), m.Quests.Logger.LastError);
            Assert.IsFalse(service.TryUseItem(buyer, slot, item));
            Assert.AreEqual(0, m.Quests.Dao.Items[saved.InstanceId].ContainerType);
            Assert.AreEqual(1, buyer.Inventory.Inventory.Content.Values.Count(x => x.LowId == reward));
            if (profession != 0) return;

            var props = m.Props();
            var box = m.Terminal(295604);
            buyer.Position = box.Position;
            var held = buyer.Inventory.Inventory.Content.Single(x => x.Value.LowId == reward);
            slot.Instance = held.Key;
            var session = buyer.Session!;
            int ack = 0;
            Assert.IsFalse(box.TryUse(buyer));
            Assert.IsFalse(props.TryUseProp(session, box.Identity, () => ack++));
            Assert.IsTrue(props.TryUseItemOnProp(session, slot, box.Identity, () => ack++), m.Quests.Logger.LastError);
            Assert.AreEqual(1, ack);
            props.TryUseItemOnProp(session, slot, box.Identity, () => ack++);
            Assert.AreSame(held.Value, buyer.Inventory.Inventory.Content[held.Key]);
            Assert.AreEqual(1, buyer.Inventory.Inventory.Content.Values.Count(x => x.LowId == 248306));
        }
    }

    [TestMethod]
    public void OnlyCurrentNativeTerminalsOwnQuestActionsAndRepeatedUseDoesNotDuplicateArmor()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var props = m.Props();
            var thief = m.Terminal(295620);
            var box = m.Terminal(295604);
            var buyer = m.World.AddPlayer(111, box);
            var session = buyer.Session!;
            int ack = 0;
            Assert.IsFalse(props.TryUseProp(session, thief.Identity, () => ack++));
            buyer.Position = thief.Position;
            Assert.IsFalse(thief.TryUse(buyer));
            Assert.IsFalse(props.TryUseProp(session, thief.Identity, () => ack++));
            m.Quests.Activate(AuthoredQuestFixture.FindThief);
            Assert.IsTrue(props.TryUseProp(session, thief.Identity, () => ack++), m.Quests.Logger.LastError);
            Assert.AreEqual(1, ack);
            props.TryUseProp(session, thief.Identity, () => ack++);
            Assert.AreEqual(200, buyer.Inventory.Inventory.Content.Values.Single(x => x.LowId == 295618).Quality);
            m.World.Registry.UnregisterExact(thief);
            Assert.IsFalse(props.TryUseProp(session, thief.Identity, () => Assert.Fail()));
        }
    }

    [TestMethod]
    [DataRow("SPAU", 297046)]
    [DataRow("SLPW", 297047)]
    public void GiftUseRespectsReachAndGrantsTheUniqueCarriedFormOnce(string key, int id)
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var gift = (WorldItem)m.World.Spawn(m.World.Points.Single(x => x.HashText == key)).Single();
            var player = m.World.AddPlayer(111, gift);
            player.Position = new(0, 0, 0);
            Assert.IsFalse(gift.TryUse(player));
            player.Position = gift.Position;
            Assert.IsTrue(gift.TryUse(player), m.Quests.Logger.LastError);
            m.World.Service<ItemUseService>().Tick(30);
            Assert.AreEqual(id, player.Inventory.Inventory.Content.Single().Value.LowId);
            Assert.IsFalse(gift.TryUse(player));
            Assert.AreEqual(1, player.Inventory.Inventory.Content.Count);
        }
    }

    [TestMethod]
    public void NativeInformationTerminalsAcceptNearbyUseOnly()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var player = m.World.AddPlayer(111, m.Terminal(295849));
            foreach (int id in new[] { 295858, 295855, 295867, 295856, 295862, 295852, 295853, 295849, 295865, 295851 })
            {
                var terminal = m.Terminal(id);
                player.Position = new(0, 0, 0);
                Assert.IsFalse(terminal.TryUse(player));
                player.Position = terminal.Position;
                Assert.IsTrue(terminal.TryUse(player), terminal.Template.Name);
                m.World.Service<ItemUseService>().Tick(30);
            }
            Assert.AreEqual(0, player.Inventory.Inventory.Content.Count);
        }
    }

    [TestMethod]
    public void ScannerCannotChargeForAnUnboundOrUnaffordableSave()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var scanner = m.Terminal(300813);
            var player = m.World.AddPlayer(111, scanner);
            var uses = m.World.Service<ItemUseService>();
            player.Stats.Set(CharacterStat.XP, 25);
            player.Stats.Set(CharacterStat.Cash, 99);
            scanner.TryUse(player);
            uses.Tick(30);
            Assert.AreEqual(99, player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SavedXP));
            player.Stats.Set(CharacterStat.Cash, 123);
            // The conditional SolveQuest row needs a quest owner. While that binding is absent,
            // the engine rejects the whole action, including the unconditional insurance fee.
            bool bound = scanner.Template.CanBindUseRequirements(player, player);
            bool used = scanner.TryUse(player);
            uses.Tick(30);
            if (!bound)
            {
                Assert.IsFalse(used);
                Assert.AreEqual(123, player.Stats.GetOrZero(CharacterStat.Cash));
                Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SavedXP));
                return;
            }
            Assert.IsTrue(used);
            Assert.AreEqual(23, player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(6553, player.Stats.GetOrZero(CharacterStat.ResurrectDest));
            Assert.AreEqual(25, player.Stats.GetOrZero(CharacterStat.SavedXP));
        }
    }

    [TestMethod]
    public void SurgeryRequiresFiveCreditsAndHealsTheUser()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var clinic = m.Terminal(295742);
            var player = m.World.AddPlayer(111, clinic);
            player.Stats.Set(CharacterStat.Health, 100);
            player.Stats.Set(CharacterStat.Cash, 4);
            Assert.IsFalse(clinic.TryUse(player));
            Assert.AreEqual(100, player.Stats.GetOrZero(CharacterStat.Health));
            player.Stats.Set(CharacterStat.Cash, 5);
            Assert.IsTrue(clinic.TryUse(player));
            m.World.Service<ItemUseService>().Tick(30);
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.Cash));
            Assert.AreEqual(1100, player.Stats.GetOrZero(CharacterStat.Health));
            Assert.IsFalse(clinic.TryUse(player));
        }
    }

    [TestMethod]
    public void MarcoSellsAllProfessionsButEveryContainerHasItsOwnUseRequirement()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var machine = m.Machine("ONRP", 248371);
            var player = m.World.AddPlayer(111, machine);
            int[] expected = [6, 5, 8, 10, 9, 3, 4, 14, 2, 12, 11, 15, 1, 7];
            Assert.AreEqual(expected.Length, machine.Stock.Slots.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                var template = m.Catalog.Require(machine.Stock.Slots[i].LowId);
                for (int profession = 1; profession <= 15; profession++)
                {
                    player.Stats.Set(CharacterStat.Profession, profession);
                    player.Stats.Set(CharacterStat.VisualProfession, profession);
                    Assert.AreEqual(expected[i] == profession,
                        template.MeetsActionRequirements(stat => player.Stats.Get(stat), ActionType.ToUse),
                        $"{template.Name} profession {profession}");
                }
            }
        }
    }

    [TestMethod]
    public void DoorActionsStayOnTheirOwnNativePlacements()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var geometry = m.World.Service<IGameData>().GetPlayfieldGeometry(6553);
            foreach (var (id, line, destination) in new[] { (302452, 72637, 7101), (253517, 73545, 8009) })
            {
                var door = m.Terminal(id);
                var placement = geometry.Dynels!.Dynels.Single(x => x.TemplateId == id);
                Assert.AreEqual(placement.IdentityInstance, door.Identity.Instance);
                Assert.AreEqual(placement.IdentityType, (int)door.Identity.Type);
                var actions = DynelEventSpells.ReadWalkIn(placement) ?? door.Template.SpellList.GetValueOrDefault(EventType.OnUse);
                Assert.IsNotNull(actions, door.Template.Name);
                var warp = actions.Single(x => x.Is(FunctionType.LineTeleport));
                Assert.IsTrue(PortalDoorLandingResolver.TryParseLineDestination(warp.Arguments, out var landing));
                Assert.AreEqual(line, landing.DestinationKey);
                Assert.AreEqual(destination, landing.PlayfieldId);
                var player = m.World.AddPlayer(id, door);
                player.Position = new(0, 0, 0);
                Assert.IsFalse(door.TryUse(player));
            }
        }
    }

    [TestMethod]
    public void WrongNativePlacementCannotAcquireTheStockOrPropCapability()
    {
        using var m = new Market();
        lock (m.World.Tick)
        {
            var box = m.Terminal(295604);
            box.Position = new(0, 0, 0);
            var props = new QuestPropService(m.World.Field, m.World.Registry, m.World.Service<PlayfieldLocality>(),
                m.Catalog, m.Authored());
            props.Activate();
            Assert.IsTrue(props.Unavailable.ContainsKey(box.Identity.Instance));
            Assert.AreEqual(1, m.World.Registry.Dynels().OfType<StaticDynel>().Count(x => x.Template.Id == 295604));
            var machine = m.Machine("C0061999", 297459);
            var buyer = m.World.AddPlayer(111, machine);
            buyer.Stats.Set(CharacterStat.Cash, 500);
            Market.Open(buyer, machine);
            m.Request(buyer, machine, TradeAction.AddItem);
            m.World.Registry.UnregisterExact(machine);
            m.Request(buyer, machine, TradeAction.Accept);
            Assert.AreEqual(0, m.Writes.Count);
            Assert.AreEqual(500, buyer.Stats.GetOrZero(CharacterStat.Cash));
        }
    }
}
