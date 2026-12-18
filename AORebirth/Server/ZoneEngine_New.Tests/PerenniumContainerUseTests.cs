namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

[TestClass]
public sealed class PerenniumContainerUseTests
{
    const int ShadesContainer = 245594;
    const int PillPackContainer = 245596;
    const int BlackpackContainer = 245658;
    const int Shades = 245593;
    const int PillPack = 245595;
    const int Blackpack = 245657;
    const int SourceInstance = 10001;
    const int Quality = 150;

    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));
    static readonly Lazy<ItemTemplateCatalog> Templates = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));

    [TestMethod]
    [DataRow(ShadesContainer, Shades, 1200)]
    [DataRow(PillPackContainer, PillPack, 1000)]
    [DataRow(BlackpackContainer, Blackpack, 1000)]
    public void ActualContainerRequiresSkillAndExpansionThenAwardsAndConsumesExactlyOnce(int containerId, int rewardId, int skill)
    {
        using var h = new Harness();
        Item source = h.Place(containerId);

        h.Player.Stats.Set(CharacterStat.BreakingEntry, skill - 1);
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        h.Player.Stats.Set(CharacterStat.BreakingEntry, skill);
        h.Player.Stats.Set(CharacterStat.Expansion, 1);
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        Assert.AreSame(source, h.Main.Content[h.Slot.Instance]);
        Assert.AreEqual(1, source.StackCount);
        Assert.AreEqual(0, h.Persistence.Calls);
        Assert.AreEqual(0, h.Packets.OfType<AddTemplateMessage>().Count());

        h.Player.Stats.Set(CharacterStat.Expansion, 2);
        h.Persistence.BeforeCommit = _ =>
        {
            Assert.AreSame(source, h.Main.Content[h.Slot.Instance]);
            Assert.AreEqual(0, h.Packets.OfType<AddTemplateMessage>().Count());
            Assert.AreEqual(0, h.Packets.OfType<TemplateActionMessage>().Count());
        };
        Assert.AreEqual(ItemUseStart.Executed, h.Use(source));
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        h.AssertGranted(rewardId);
    }

    [TestMethod]
    public void BoxWithSwimWearUsesTheSameGuardedInventoryExchange()
    {
        using var h = new Harness();
        Item source = h.Place(245456, expectedName: "Box with Swim Wear");
        h.Player.Stats.Set(CharacterStat.BreakingEntry, 449);
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        Assert.AreSame(source, h.Main.Content[h.Slot.Instance]);
        h.AssertNoGrant();

        h.Player.Stats.Set(CharacterStat.BreakingEntry, 450);
        Assert.AreEqual(ItemUseStart.Executed, h.Use(source));
        h.AssertGranted(245450);
    }

    [TestMethod]
    public void FullInventoryReusesTheSlotVacatedByItsContainer()
    {
        using var h = new Harness();
        Item source = h.Place(PillPackContainer);
        h.Fill(h.Main);

        Assert.AreEqual(ItemUseStart.Executed, h.Use(source));

        Assert.AreEqual(PillPack, h.Main.Content[h.Slot.Instance].LowId);
        Assert.AreEqual(h.Main.Capacity, h.Main.Content.Count);
        Assert.AreEqual(0, h.Player.Inventory.Overflow.Content.Count);
        h.AssertGranted(PillPack);
    }

    [TestMethod]
    public void NoRewardCapacityKeepsContainerAndSendsNoSuccessfulUseOrGrant()
    {
        using var h = new Harness();
        Container backpack = h.CarriedBackpack();
        Item source = h.Place(PillPackContainer, backpack);
        h.Fill(h.Main);
        h.Fill(h.Player.Inventory.Overflow);

        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));

        Assert.AreSame(source, backpack.Content[0]);
        Assert.AreEqual(1, source.StackCount);
        Assert.AreEqual(0, h.Persistence.Calls);
        h.AssertNoGrant();
    }

    [TestMethod]
    public void FullMainInventoryWithBackpackSourceUsesAvailableOverflowWithoutEvictingItems()
    {
        using var h = new Harness();
        Container backpack = h.CarriedBackpack();
        Item source = h.Place(PillPackContainer, backpack);
        h.Fill(h.Main);
        Container overflow = h.Player.Inventory.Overflow;
        Item previous = TestWorld.CreateItem(instanceId: 21001);
        Assert.IsTrue(overflow.Add(overflow.Offset, previous));

        Assert.AreEqual(ItemUseStart.Executed, h.Use(source));

        Assert.IsFalse(backpack.Content.ContainsKey(backpack.Offset));
        Assert.AreSame(previous, overflow.Content[overflow.Offset]);
        Item award = overflow.Content[overflow.Offset + 1];
        Assert.AreEqual((PillPack, Quality), (award.LowId, award.Quality));
        Assert.AreEqual((int)IdentityType.OverflowWindow, h.Persistence.Rows[award.InstanceId].ContainerType);
        Assert.AreEqual(1, h.Persistence.Calls);
        Assert.AreEqual(1, h.Packets.OfType<TemplateActionMessage>().Count(message =>
            message.Action == TemplateActionType.Overflow && message.ItemLowId == PillPack));
        Assert.AreEqual(1, h.Packets.OfType<InventoryUpdateMessage>().Count());
    }

    [TestMethod]
    public void ClientUseRequestAcknowledgesOnlyOnceAndPublishesTheExactReward()
    {
        using var h = new Harness();
        Container backpack = h.CarriedBackpack();
        h.Place(ShadesContainer, backpack);

        h.RequestUse();
        h.RequestUse();

        CollectionAssert.AreEqual(new[] { 1, 2 }, h.Packets.OfType<GenericCmdMessage>()
            .Select(message => (int)message.Temp1).ToArray());
        h.AssertGranted(Shades);
    }

    [TestMethod]
    public void FailedPersistenceKeepsContainerAndRetryAwardsExactlyOnce()
    {
        using var h = new Harness();
        Item source = h.Place(BlackpackContainer);
        h.Persistence.Failure = new InvalidOperationException("Expected test commit rejection.");

        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));

        Assert.AreSame(source, h.Main.Content[h.Slot.Instance]);
        Assert.AreEqual(1, source.StackCount);
        Assert.AreEqual((int)IdentityType.Inventory, h.Persistence.Rows[SourceInstance].ContainerType);
        Assert.AreEqual(1, h.Persistence.Rows.Count);
        h.AssertNoGrant();

        h.Persistence.Failure = null;
        Assert.AreEqual(ItemUseStart.Executed, h.Use(source));
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        h.AssertGranted(Blackpack, writes: 2);
    }

    [TestMethod]
    public void UnknownCommitOutcomeQuarantinesTheSessionAndCannotAwardAgain()
    {
        using var h = new Harness();
        Item source = h.Place(BlackpackContainer);
        h.Persistence.AfterCommitFailure = new DatabaseCommitOutcomeUnknownException(new Exception("Expected test lost commit reply."));

        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));
        Assert.IsTrue(h.Player.IsPersistenceQuarantined);
        Assert.AreEqual(SessionState.Closed, h.Player.Session!.State);
        Assert.AreEqual(ItemUseStart.Rejected, h.Use(source));

        Assert.AreEqual(1, h.Persistence.Calls);
        Assert.AreEqual((int)IdentityType.None, h.Persistence.Rows[SourceInstance].ContainerType);
        Assert.AreEqual(1, h.Persistence.Rows.Values.Count(row => row.LowId == Blackpack));
        h.AssertNoGrant();
    }

    sealed class Harness : IDisposable
    {
        readonly InventoryActionTests.World _world = new();
        readonly ItemBuilder _items = new(Templates.Value, new StubInstanceIdAllocator(), new StubLogger());
        readonly ServiceProvider _services;
        readonly ItemUseService _uses;
        readonly GenericCmdMessageHandler _handler;
        Identity _slot;

        public Harness()
        {
            var logger = new StubLogger();
            var inventory = new StubInventoryRepository();
            var moves = new InventoryMoveService(logger, _world.Flush, _world.Actions);
            _uses = new ItemUseService(Player.Playfield!, logger, moves, inventory, _items);
            var quests = new AuthoredQuestService(null!, _world.Flush, _items, Templates.Value, _world.Ids,
                new AuthoredQuestCatalog(new InteractionContent()), logger);
            _handler = new GenericCmdMessageHandler(inventory, _items, quests);
            _services = new ServiceCollection()
                .AddSingleton(new PlayfieldLocality(4873, null))
                .AddSingleton<IGameData>(Data.Value)
                .AddSingleton<IItemTemplateCatalog>(Templates.Value)
                .AddSingleton(new HashItemMinter(Data.Value, Templates.Value, _items))
                .AddSingleton(_world.Flush)
                .AddSingleton(_world.Actions)
                .AddSingleton(moves)
                .AddSingleton(_uses)
                .BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(Player.Playfield, _services);

            _slot = new Identity { Type = IdentityType.Inventory, Instance = Main.Offset };
            Player.Stats.Set(CharacterStat.Expansion, 2);
            Player.Stats.Set(CharacterStat.BreakingEntry, 1200);
        }

        public Player Player => _world.Player;
        public Container Main => Player.Inventory.Inventory;
        public Identity Slot => _slot;
        public InventoryActionTests.Persistence Persistence => _world.Persistence;
        public System.Collections.Generic.List<SmokeLounge.AOtomation.Messaging.Messages.MessageBody> Packets => _world.Session.Messages;

        public Item Place(int templateId, Container? backpack = null, string expectedName = "Light Perennium Container")
        {
            Item item = _items.Create(templateId, templateId, Quality, ItemSource.Loot, instanceId: SourceInstance);
            item.IsPersisted = true;
            Assert.AreEqual(expectedName, item.Name);
            Assert.IsFalse(item.IsBackpackUse);
            Container page = backpack ?? Main;
            int placement = page.Offset;
            if (backpack != null)
                _slot = new Identity { Type = IdentityType.Backpack, Instance = (backpack.InventoryHandle << 16) | placement };
            Assert.IsTrue(page.Add(placement, item));
            Persistence.Rows.Add(item.InstanceId, item.ToRecord(page.Identity, placement, item.StackCount));
            return item;
        }

        public Container CarriedBackpack()
        {
            Item bag = _world.Add(10002, count: 1);
            bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
            Container page = Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, _slot);
            page.IsHydrated = true;
            page.InventoryHandle = 99;
            return page;
        }

        public void Fill(Container page)
        {
            for (int slot = page.Offset; slot < page.Offset + page.Capacity; slot++)
                if (!page.Content.ContainsKey(slot))
                    Assert.IsTrue(page.Add(slot, TestWorld.CreateItem(instanceId: 20000 + slot)));
        }

        public ItemUseStart Use(Item item) => _uses.TryBegin(Player, _slot, item);

        public void RequestUse() => _handler.Handle(new GenericCmdMessage
        {
            Identity = Player.Identity,
            User = Player.Identity,
            Action = GenericCmdAction.Use,
            Target = [_slot],
        }, _world.Session);

        public void AssertNoGrant()
        {
            Assert.AreEqual(0, Packets.OfType<AddTemplateMessage>().Count());
            Assert.AreEqual(0, Packets.OfType<TemplateActionMessage>().Count());
            Assert.AreEqual(0, Packets.OfType<CharacterActionMessage>()
                .Count(message => message.Action == CharacterActionType.DeleteItem));
        }

        public void AssertGranted(int rewardId, int writes = 1)
        {
            var result = Main.EnumerateSlots().Single(row => row.Value.LowId == rewardId);
            Assert.AreEqual(rewardId, result.Value.HighId);
            Assert.AreEqual(Quality, result.Value.Quality);
            Assert.AreEqual(writes, Persistence.Calls);
            Assert.AreEqual((int)IdentityType.None, Persistence.Rows[SourceInstance].ContainerType);
            Assert.AreEqual(result.Key, Persistence.Rows[result.Value.InstanceId].ContainerPlacement);
            var deletion = Packets.OfType<CharacterActionMessage>()
                .Single(message => message.Action == CharacterActionType.DeleteItem);
            Assert.AreEqual(_slot, deletion.Target);
            var grant = Packets.OfType<AddTemplateMessage>().Single();
            Assert.AreEqual((rewardId, rewardId, Quality, 1),
                (grant.LowId, grant.HighId, grant.Quality, grant.Count));
            Assert.AreEqual(TemplateActionType.Use, Packets.OfType<TemplateActionMessage>().Single().Action);
            Assert.IsTrue(Packets.IndexOf(deletion) < Packets.IndexOf(grant));
        }

        public void Dispose()
        {
            _services.Dispose();
            _world.Dispose();
        }
    }
}
