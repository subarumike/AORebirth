namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Threading;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;

[TestClass]
public sealed class CorpseLootOwnershipTests
{
    [TestMethod]
    public void ReopeningAndRetryingTheSameSlotCannotRepublishOrReinsertTheArmor()
    {
        using var fixture = new Fixture();
        var world = fixture.World;
        Item armor = fixture.Place(0);
        InventoryEntry entry = fixture.Open().Entries.Single();
        Assert.AreEqual(268886, entry.LowId);
        Assert.AreEqual(268887, entry.HighId);
        Assert.AreEqual(87, entry.Quality);
        var take = fixture.Take(0);
        fixture.Handler.Handle(take, world.Session);
        for (int i = 0; i < 3; ++i)
        {
            fixture.Corpse.Close();
            Assert.AreEqual(0, fixture.Open().Entries.Length);
            fixture.Handler.Handle(take, world.Session);
        }

        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreSame(armor, world.Player.Inventory.Inventory.Content.Single().Value);
        var ack = world.Session.Messages.OfType<ContainerAddItemMessage>().Single();
        Assert.AreEqual(take.SourceContainer, ack.SourceContainer);
        Assert.AreEqual(world.Player.Identity, ack.Target);
        Assert.AreEqual(64, ack.TargetPlacement);
        fixture.AssertReloaded(armor);
    }

    [TestMethod]
    public void IdenticalTemplatesInDifferentCorpseSlotsRemainIndependentDrops()
    {
        using var fixture = new Fixture();
        Item first = fixture.Place(0);
        Item second = fixture.Place(1);
        Assert.AreNotEqual(first.InstanceId, second.InstanceId);
        Assert.AreEqual(2, fixture.Open().Entries.Length);
        var take = fixture.Take(0);
        fixture.Handler.Handle(take, fixture.World.Session);
        fixture.Corpse.Close();
        Assert.AreEqual(1, fixture.Open().Entries.Single().Slotnumber);
        fixture.Handler.Handle(take, fixture.World.Session);
        Assert.AreSame(second, fixture.Corpse.Loot.Content[1]);
        fixture.Handler.Handle(fixture.Take(1), fixture.World.Session);
        Assert.AreEqual(2, fixture.World.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        Assert.AreEqual(0, fixture.Corpse.Loot.Content.Count);
        fixture.AssertReloaded(first, second);
    }

    [TestMethod]
    public void TwoRequestsForOneSlotContendingAtThePersistenceGateHaveOneWinner()
    {
        using var fixture = new Fixture();
        Item armor = fixture.Place(0);
        fixture.Open();
        var world = fixture.World;
        var first = fixture.Take(0, 64);
        var second = fixture.Take(0, 65);
        Exception?[] errors = new Exception?[2];
        Thread Request(ClientMoveItemToInventoryMessage message, int index) => new(() =>
        {
            try { fixture.Handler.Handle(message, world.Session); }
            catch (Exception error) { errors[index] = error; }
        }) { IsBackground = true };

        Thread a = Request(first, 0);
        Thread b = Request(second, 1);
        bool bothWaiting;
        lock (world.Player.PersistenceGate)
        {
            a.Start();
            b.Start();
            bothWaiting = SpinWait.SpinUntil(() =>
                (a.ThreadState & ThreadState.WaitSleepJoin) != 0 &&
                (b.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(5));
        }
        bool finishedA = a.Join(TimeSpan.FromSeconds(5));
        bool finishedB = b.Join(TimeSpan.FromSeconds(5));
        Assert.IsTrue(bothWaiting && finishedA && finishedB);
        Assert.IsNull(errors[0]);
        Assert.IsNull(errors[1]);
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(1, world.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        Assert.AreSame(armor, world.Player.Inventory.Inventory.Content.Single().Value);
        Assert.AreEqual(0, fixture.Corpse.Loot.Content.Count);
        fixture.AssertReloaded(armor);
    }

    [TestMethod]
    public void OldOpenerCannotClaimLootUnderAnotherPlayersHandle()
    {
        using var fixture = new Fixture();
        Item armor = fixture.Place(0);
        fixture.Open();
        var stale = fixture.Take(0);
        var other = TestWorld.CreatePlayer(222);
        var otherSession = new InventoryActionTests.Session();
        other.Session = otherSession;
        otherSession.BindPlayer(other);
        other.Playfield = fixture.World.Player.Playfield;
        other.Position = fixture.World.Player.Position;
        other.Inventory.SeedClientContainerHandle(fixture.Corpse.InventoryHandle);
        other.Playfield!.GetRequiredService<DynelRegistry>().Register(other);
        Assert.IsFalse(fixture.Corpse.TryUse(other));
        fixture.Corpse.Close();
        Assert.IsTrue(fixture.Corpse.TryUse(other));
        fixture.Handler.Handle(stale, fixture.World.Session);
        Assert.AreEqual(0, fixture.World.Persistence.Calls);
        fixture.Handler.Handle(fixture.Take(0), otherSession);
        Assert.AreSame(armor, other.Inventory.Inventory.Content.Single().Value);
        Assert.AreEqual(other.Identity.Instance, fixture.World.Persistence.Rows.Single().Value.ContainerInstance);
        Assert.AreEqual(0, fixture.World.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        Assert.AreEqual(1, otherSession.Messages.OfType<ContainerAddItemMessage>().Count());
    }

    [TestMethod]
    public void RejectedWriteLeavesTheSameInstanceAvailableForRetryWithoutAnAcknowledgement()
    {
        using var fixture = new Fixture();
        Item armor = fixture.Place(0);
        fixture.Open();
        var world = fixture.World;
        var take = fixture.Take(0);
        world.Persistence.Failure = new InvalidOperationException("Rejected before commit");
        fixture.Handler.Handle(take, world.Session);
        Assert.AreSame(armor, fixture.Corpse.Loot.Content[0]);
        Assert.IsFalse(armor.IsPersisted);
        Assert.AreEqual(0, world.Persistence.Rows.Count);
        Assert.AreEqual(0, world.Player.Inventory.Inventory.Content.Count);
        Assert.AreEqual(0, world.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        world.Persistence.Failure = null;
        fixture.Handler.Handle(take, world.Session);
        Assert.AreEqual(1, world.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        fixture.AssertReloaded(armor);
    }

    [TestMethod]
    public void LostCommitReplyQuarantinesConnectionAndHydrationRecoversOnePersistedDrop()
    {
        using var fixture = new Fixture();
        Item armor = fixture.Place(0);
        fixture.Open();
        var world = fixture.World;
        var take = fixture.Take(0);
        world.Persistence.AfterCommitFailure = new DatabaseCommitOutcomeUnknownException(new Exception("Lost reply"));
        fixture.Handler.Handle(take, world.Session);
        Assert.AreEqual(SessionState.Closed, world.Session.State);
        Assert.IsTrue(world.Player.IsPersistenceQuarantined);
        fixture.Handler.Handle(take, world.Session);
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(0, world.Session.Messages.OfType<ContainerAddItemMessage>().Count());
        fixture.AssertReloaded(armor);
    }

    sealed class Fixture : IDisposable
    {
        public readonly InventoryActionTests.World World = new();
        public readonly Corpse Corpse;
        public readonly ClientMoveItemToInventoryMessageHandler Handler;
        readonly StubItemBuilder _items = new();

        public Fixture()
        {
            Player player = World.Player;
            var dead = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 333 }, _items)
                { Playfield = player.Playfield, Position = player.Position };
            Corpse = new Corpse(new Identity { Type = IdentityType.Corpse, Instance = 900 }, dead,
                new StubGameData(new HashItemCatalog(new(), new())));
            var registry = player.Playfield!.GetRequiredService<DynelRegistry>();
            registry.Register(player);
            registry.Register(Corpse);
            player.Inventory.SeedClientContainerHandle(117);
            Handler = new ClientMoveItemToInventoryMessageHandler(
                new InventoryMoveService(new StubLogger(), World.Flush, World.Actions));
        }

        public Item Place(int slot)
        {
            // MIPP is the QL 1-300 template pair for Miy's Scary Body Armor.
            Item item = _items.CreateWithNewInstance(268886, 268887, 87, ItemSource.Loot);
            Assert.IsTrue(Corpse.Loot.Add(slot, item));
            return item;
        }

        public InventoryUpdateMessage Open()
        {
            Assert.IsTrue(Corpse.TryUse(World.Player));
            var update = World.Session.Messages.OfType<InventoryUpdateMessage>().Last();
            Assert.AreEqual(Corpse.Identity, update.BagIdentity);
            Assert.AreEqual(Corpse.InventoryHandle, update.SlotnumberInMainInventory);
            return update;
        }

        public ClientMoveItemToInventoryMessage Take(int slot, int target = 0x6F) => new()
        {
            SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (Corpse.InventoryHandle << 16) | slot },
            TargetPlacement = target
        };

        // Rehydrate a fresh aggregate exclusively from the persistence double's committed rows.
        public void AssertReloaded(params Item[] expected)
        {
            Player fresh = TestWorld.CreatePlayer(World.Player.Identity.Instance);
            ItemInstanceRecord[] rows = World.Persistence.Rows.Values.ToArray();
            Assert.AreEqual(expected.Length, rows.Length);
            Assert.IsTrue(rows.All(row => row.ContainerType == (int)IdentityType.Inventory
                && row.ContainerInstance == fresh.Identity.Instance && row.Quality == 87
                && row.LowId == 268886 && row.HighId == 268887));
            fresh.Inventory.Apply(new CharacterHydrationResult { Items = rows }, fresh.Identity.Instance, new StubItemBuilder());
            CollectionAssert.AreEquivalent(expected.Select(item => item.InstanceId).ToArray(),
                fresh.Inventory.Inventory.Content.Values.Select(item => item.InstanceId).ToArray());
        }

        public void Dispose() => World.Dispose();
    }
}
