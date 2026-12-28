namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Network;
using World = ZoneEngine_New.Tests.InventoryActionTests.World;

[TestClass]
public sealed class BankStorageConformanceTests
{
    static Identity Slot(int n) => new() { Type = IdentityType.BankByRef, Instance = n };
    static readonly Identity Carried = new() { Type = IdentityType.Inventory, Instance = 64 };

    static ItemInstanceRecord Row(int slot, int owner = 111, int id = 0, bool bag = false,
        int low = 1000, int high = 1000, int count = 7, IdentityType page = IdentityType.BankByRef) => new()
    {
        InstanceId = id == 0 ? 1000 + slot : id,
        ContainerType = (int)page, ContainerInstance = owner, ContainerPlacement = slot,
        LowId = low, HighId = high, Quality = 1, StackCount = bag ? 1 : count,
        ItemType = bag ? (int)IdentityType.Backpack : 0
    };

    static bool Open(Player owner, Rows source)
    {
        var template = RequirementMaskTests.Catalog.Require(116807);
        var spell = template.SpellList[EventType.OnUse].Single();
        return ItemUseFunctions.TryExecute(template.Id, owner, owner, spell, source,
            new ItemBuilder(new StubCatalog().Add(1000, 1), new StubLogger()), sourceTemplate: template);
    }

    static void Deposit(World w, int owner = 111)
    {
        var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
        new ClientContainerAddItemMessageHandler(moves).Handle(new ClientContainerAddItemMessage
        {
            Source = Carried, Target = new Identity { Type = IdentityType.Bank, Instance = owner }
        }, w.Session);
    }

    static void Withdraw(World w, int slot)
    {
        var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
        new ClientMoveItemToInventoryMessageHandler(moves).Handle(new ClientMoveItemToInventoryMessage
        {
            SourceContainer = Slot(slot), TargetPlacement = Carried.Instance
        }, w.Session);
    }

    static Item Put(World w, int slot)
    {
        var bank = w.Player.Inventory.Bank;
        bank.IsHydrated = true;
        var item = TestWorld.CreateItem(instanceId: slot + 1000, can: CanFlags.Stackable, stackCount: 7);
        Assert.IsTrue(bank.Add(slot, item));
        w.Persistence.Rows[item.InstanceId] = item.ToRecord(bank.Identity, slot, item.StackCount);
        return item;
    }

    [TestMethod]
    public void RetainedRowsStayOwnedAcrossOpenReopenAndFreshSession()
    {
        var records = new[] { Row(103, bag: true), Row(0), Row(102), Row(101) };
        var source = new Rows(records);
        for (int login = 1; login <= 2; login++)
        {
            using var w = new World();
            var inv = w.Player.Inventory;
            Assert.IsTrue(Open(w.Player, source));
            Assert.IsTrue(Open(w.Player, source));
            Assert.AreEqual(login, source.Reads);
            Assert.AreEqual(2, w.Session.Messages.OfType<BankMessage>().Count());
            foreach (var packet in w.Session.Messages.OfType<BankMessage>())
                CollectionAssert.AreEqual(new[] { 0, 101 }, packet.BankSlots.Select(s => s.Placement).ToArray());
            Assert.IsTrue(w.Session.Messages.OfType<FormatFeedbackMessage>().Any());
            Assert.AreEqual(4, inv.Bank.Content.Count);
            Assert.AreEqual(102, inv.Bank.Capacity);
            Assert.AreEqual(1, inv.Bank.FindFreeSlot());
            Assert.IsFalse(inv.HasDirtyEntries);
            Assert.AreEqual(0, inv.Overflow.Content.Count);
            Assert.AreEqual(0, w.Persistence.Calls);
            foreach (var record in records)
            {
                var item = inv.Bank.Content[record.ContainerPlacement];
                Assert.AreEqual((record.InstanceId, record.StackCount), (item.InstanceId, item.StackCount));
                Assert.AreEqual(record.ContainerPlacement < 102,
                    inv.TryGetItem(IdentityType.BankByRef, record.ContainerPlacement, out _));
            }
            Assert.AreEqual(IdentityType.Container, inv.Bank.Content[103].Identity.Type);
            Assert.IsFalse(w.Player.BuildFullCharacterMessage().InventorySlots.Any(s => s.Placement >= 102));
            w.Session.Close();
        }
    }

    [TestMethod]
    public void EveryValidOccupancyPublishesOnlyTheLegalPositionsEvenWithBothRetainedRows()
    {
        using var w = new World();
        Assert.IsTrue(Open(w.Player, new Rows([Row(102), Row(103)])));
        var inventory = w.Player.Inventory;
        var bank = inventory.Bank;
        var codec = new ZoneMessageCodec();
        for (int occupied = 0; occupied <= 102; occupied++)
        {
            var message = inventory.BuildBankMessage(w.Player.Identity);
            CollectionAssert.AreEqual(Enumerable.Range(0, occupied).ToArray(),
                message.BankSlots.Select(s => s.Placement).ToArray());
            Assert.AreEqual(33 + 32 * occupied, codec.Serialize(message, 0, 111).Length);
            Assert.AreEqual(occupied == 102 ? -1 : occupied, bank.FindFreeSlot());
            Assert.AreEqual(occupied + 2, bank.Content.Count);
            if (occupied < 102)
                Put(w, occupied);
        }
        Assert.AreEqual(1102, bank.Content[102].InstanceId);
        Assert.AreEqual(1103, bank.Content[103].InstanceId);
        Assert.AreEqual(0, w.Persistence.Calls);
        Assert.ThrowsExactly<ArgumentException>(() => inventory.BuildBankMessage(TestWorld.CreatePlayer(112).Identity));
    }

    [TestMethod]
    [DataRow(102)]
    [DataRow(103)]
    public void InaccessiblePlacementCannotMoveSplitJoinOrRetire(int slot)
    {
        using var w = new World();
        Assert.IsTrue(Open(w.Player, new Rows([Row(slot), Row(0)])));
        var bank = w.Player.Inventory.Bank;
        var item = bank.Content[slot];
        foreach (var held in bank.Content.Values)
        {
            held.Definition.Stats[CharacterStat.Can] = (int)CanFlags.Stackable;
            w.Persistence.Rows[held.InstanceId] = held.ToRecord(bank.Identity, held == item ? slot : 0, 7);
        }
        Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(slot), item.InstanceId, 1));
        Assert.IsFalse(w.Actions.TryJoin(w.Player, Slot(0), Slot(slot)));
        Assert.IsFalse(w.Actions.TryJoin(w.Player, Slot(slot), Slot(0)));
        Assert.IsFalse(w.Actions.TryDelete(w.Player, Slot(slot), item.InstanceId));
        Withdraw(w, slot);
        Assert.AreEqual(0, w.Persistence.Calls);
        Assert.AreEqual(0, w.Ids.Calls);
        Assert.AreSame(item, bank.Content[slot]);
        Assert.AreEqual(7, item.StackCount);
        Assert.IsFalse(w.Session.Messages.OfType<ContainerAddItemMessage>().Any());
    }

    [TestMethod]
    public void AFullBankDoesNotCreateAnotherPositionBySplitting()
    {
        using var w = new World();
        for (int slot = 0; slot < 102; slot++) Put(w, slot);
        Assert.IsFalse(w.Actions.TrySplit(w.Player, Slot(0), 1000, 2));
        Assert.AreEqual(0, w.Ids.Calls);
        Assert.AreEqual(0, w.Persistence.Calls);
        Assert.AreEqual(7, w.Player.Inventory.Bank.Content[0].StackCount);
    }

    [TestMethod]
    public void LastLegalPositionCanSplitJoinDepositAndWithdraw()
    {
        using var w = new World();
        for (int slot = 0; slot < 101; slot++) Put(w, slot);
        var bank = w.Player.Inventory.Bank;
        Assert.IsTrue(w.Actions.TrySplit(w.Player, Slot(0), 1000, 2));
        Assert.AreEqual(2, bank.Content[101].StackCount);
        Assert.IsTrue(w.Actions.TryJoin(w.Player, Slot(0), Slot(101)));
        Assert.AreEqual(7, bank.Content[0].StackCount);
        var carried = w.Add(77, 4);
        Deposit(w, owner: 112);
        Assert.AreSame(carried, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(2, w.Persistence.Calls);
        Deposit(w);
        Assert.AreSame(carried, bank.Content[101]);
        Assert.AreEqual(101, w.Session.Messages.OfType<ContainerAddItemMessage>().Single().TargetPlacement);
        var saved = w.Persistence.Rows[77];
        Assert.AreEqual(((int)IdentityType.BankByRef, 111, 101, 4),
            (saved.ContainerType, saved.ContainerInstance, saved.ContainerPlacement, saved.StackCount));
        Assert.AreEqual(-1, bank.FindFreeSlot());
        Withdraw(w, 101);
        Assert.AreSame(carried, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(101, bank.FindFreeSlot());
        Assert.AreEqual(64, w.Persistence.Rows[77].ContainerPlacement);
        Assert.AreEqual(4, w.Persistence.Calls);
        Assert.AreEqual(2, w.Session.Messages.OfType<ContainerAddItemMessage>().Count());
    }

    [TestMethod]
    [DataRow(102, false)]
    [DataRow(0, true)]
    [DataRow(0, false)]
    public void OpenBagClosesOnlyWhenTheBankDepositCommits(int occupied, bool storageFailure)
    {
        using var w = new World();
        w.Player.Inventory.Bank.IsHydrated = true;
        for (int i = 0; i < occupied; i++) Put(w, i);
        var bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        var page = w.Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        page.IsOpen = true;
        page.InventoryHandle = 7;
        w.Player.Inventory.RegisterBackpackHandle(7, bag.Identity);
        if (storageFailure) w.Persistence.Failure = new InvalidOperationException("rejected deposit");
        Deposit(w);
        bool accepted = occupied < 102 && !storageFailure;
        Assert.AreEqual(!accepted, page.IsOpen);
        Assert.AreEqual(!accepted, w.Player.Inventory.TryGetBackpackPageByHandle(7, out _));
        Assert.AreEqual(accepted, w.Session.Messages.OfType<ActionMessage>().Any());
        Assert.AreEqual(accepted, w.Session.Messages.OfType<ContainerAddItemMessage>().Any());
        Assert.AreEqual(!accepted, w.Player.Inventory.Inventory.Content.ContainsValue(bag));
        Assert.AreEqual(accepted, w.Player.Inventory.Bank.Content.ContainsValue(bag));
        Assert.AreEqual(accepted ? 0 : 64, w.Persistence.Rows[70].ContainerPlacement);
        Assert.IsFalse(bag.Locked);
    }

    [TestMethod]
    public void WrongOwnerOrCollidingRowsNeverPublishAPartialBank()
    {
        foreach (var unexpected in new[] { Row(1, owner: 112), Row(0, id: 88), Row(1, id: 1000), Row(-1), Row(104),
            Row(1, low: 999), Row(1, high: 999), Row(1, count: 0), Row(1, page: IdentityType.Inventory) })
        {
            using var w = new World();
            Assert.IsFalse(Open(w.Player, new Rows([Row(0), unexpected])),
                $"Unexpected row {unexpected.InstanceId} at {unexpected.ContainerPlacement}, endpoints {unexpected.LowId}/{unexpected.HighId}");
            Assert.IsFalse(w.Player.Inventory.Bank.IsHydrated);
            Assert.IsFalse(w.Session.Messages.OfType<BankMessage>().Any());
            Assert.AreEqual(0, w.Persistence.Calls);
            Assert.IsTrue(Open(w.Player, new Rows([Row(0)])));
            Assert.AreEqual(1, w.Session.Messages.OfType<BankMessage>().Single().BankSlots.Length);
        }
    }

    [TestMethod]
    public void RetainedBackpackCannotExposeChildrenThroughAnOldHandle()
    {
        using var w = new World();
        Assert.IsTrue(Open(w.Player, new Rows([Row(103, bag: true)])));
        var inv = w.Player.Inventory;
        var bag = inv.Bank.Content[103];
        var page = inv.GetOrCreateBackpackPage(bag, bag.Identity, Slot(103));
        page.IsHydrated = true;
        page.InventoryHandle = 7;
        inv.RegisterBackpackHandle(page.InventoryHandle, bag.Identity);
        var child = TestWorld.CreateItem(instanceId: 72);
        Assert.IsTrue(page.Add(3, child));
        w.Persistence.Rows[72] = child.ToRecord(bag.Identity, 3, 1);
        Assert.IsFalse(w.Actions.TryDelete(w.Player,
            new Identity { Type = IdentityType.Backpack, Instance = (7 << 16) | 3 }, 72));
        Assert.AreSame(child, page.Content[3]);
        Assert.AreEqual(0, w.Persistence.Calls);
    }

    [TestMethod]
    public void ADetachedOrClosedSessionCannotFetchSomeoneElsesBank()
    {
        using var w = new World();
        var rows = new Rows([Row(0)]);
        w.Session.BindPlayer(TestWorld.CreatePlayer(112));
        Assert.IsFalse(Open(w.Player, rows));
        w.Session.BindPlayer(w.Player);
        w.Session.Close();
        Assert.IsFalse(Open(w.Player, rows));
        Assert.AreEqual(0, rows.Reads);
        Assert.IsFalse(w.Session.Messages.OfType<BankMessage>().Any());
    }

    [TestMethod]
    public void BackpackRoundTripRevokesBothOldHandlesBeforeTheBagCanBeUsedAgain()
    {
        using var w = new World();
        var inventory = w.Player.Inventory;
        inventory.Bank.IsHydrated = true;
        Item bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        Container page = inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        page.IsHydrated = page.IsOpen = true;
        inventory.RegisterBackpackHandle(9, bag.Identity);
        inventory.RegisterBackpackHandle(10, bag.Identity);
        page.InventoryHandle = 10;
        Item child = TestWorld.CreateItem(instanceId: 71);
        Assert.IsTrue(page.Add(3, child));
        w.Persistence.Rows[71] = child.ToRecord(page.Identity, 3, child.StackCount);

        Deposit(w);
        Withdraw(w, 0);
        Assert.AreSame(bag, inventory.Inventory.Content[64]);
        var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
        foreach (int old in new[] { 9, 10 })
        {
            moves.Handle(w.Player, new ClientMoveItemToInventoryMessage
            {
                SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (old << 16) | 3 },
                TargetPlacement = 65
            });
            Assert.AreEqual(70, w.Persistence.Rows[71].ContainerInstance);
            Assert.IsFalse(inventory.TryGetBackpackPageByHandle(old, out _));
        }
        Assert.AreEqual(2, w.Persistence.Calls);
        Assert.AreEqual(0, page.InventoryHandle);
        Assert.AreSame(child, page.Content[3]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AlreadyResolvedMoveCannotMutateABackpackAfterTransfer(bool bankRoundTrip)
    {
        using var w = new World();
        Item bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        var inventory = w.Player.Inventory;
        Container page = inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        page.IsHydrated = page.IsOpen = true;
        inventory.RegisterBackpackHandle(9, bag.Identity);
        page.InventoryHandle = 9;
        Item child = TestWorld.CreateItem(instanceId: 71);
        Assert.IsTrue(page.Add(3, child));
        w.Persistence.Rows[71] = child.ToRecord(page.Identity, 3, child.StackCount);
        var moves = new InventoryMoveService(new StubLogger(), w.Flush, w.Actions);
        // Freeze the resolved request before committing, then change the bag's ownership or location.
        if (bankRoundTrip)
        {
            inventory.Bank.IsHydrated = true;
            Deposit(w);
            Withdraw(w, 0);
            Assert.AreSame(bag, inventory.Inventory.Content[64]);
        }
        else
        {
            inventory.Inventory.Content.Remove(64);
            inventory.ForgetBackpackPage(bag.Identity);
        }
        var apply = typeof(InventoryMoveService).GetMethod("ApplyMove",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.IsFalse((bool)apply.Invoke(moves, [w.Player, page, 3, inventory.Inventory, 65, child, null])!);
        Assert.AreEqual(bankRoundTrip ? 2 : 0, w.Persistence.Calls);
        Assert.AreEqual(70, w.Persistence.Rows[71].ContainerInstance);
        Assert.AreSame(child, page.Content[3]);
        Assert.IsFalse(page.IsOpen);
        Assert.AreEqual(0, page.InventoryHandle);
    }

    [TestMethod]
    public void ZoningClearsOpenBagAndLootBindingsWithoutMovingChildren()
    {
        using var w = new World();
        Item bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        var inventory = w.Player.Inventory;
        var page = inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        page.IsOpen = page.IsHydrated = true;
        int handle = page.InventoryHandle = inventory.AllocateClientContainerHandle();
        inventory.RegisterBackpackHandle(handle, bag.Identity);
        Item child = TestWorld.CreateItem(instanceId: 71);
        Assert.IsTrue(page.Add(3, child));
        var corpse = new Identity { Type = IdentityType.Corpse, Instance = bag.InstanceId };
        int loot = inventory.GetOrAllocateLootHandle(corpse);
        Assert.AreNotEqual(handle, loot);
        inventory.ResetBackpackClientState();
        Assert.IsFalse(inventory.TryGetBackpackPageByHandle(handle, out _));
        Assert.IsFalse(inventory.TryGetLootByHandle(loot, out _));
        Assert.IsFalse(page.IsOpen);
        Assert.AreEqual(0, page.InventoryHandle);
        Assert.AreSame(child, page.Content[3]);
        Assert.AreEqual(0, w.Persistence.Calls);
    }

    [TestMethod]
    public void BankDepositDuringSplitCannotChangeBankedStack()
    {
        using var w = new World();
        var inventory = w.Player.Inventory;
        inventory.Bank.IsHydrated = true;
        Item bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        var page = inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        page.IsOpen = page.IsHydrated = true;
        page.InventoryHandle = 7;
        inventory.RegisterBackpackHandle(7, bag.Identity);
        Item child = TestWorld.CreateItem(instanceId: 71, can: CanFlags.Stackable, stackCount: 7);
        Assert.IsTrue(page.Add(3, child));
        w.Persistence.Rows[71] = child.ToRecord(page.Identity, 3, child.StackCount);
        var packed = new Identity { Type = IdentityType.Backpack, Instance = (7 << 16) | 3 };
        // Allocation occurs after slot resolution and before the mutation acquires the gate.
        var actions = new InventoryActionService(w.Persistence, w.Flush,
            new DuringSplit(() => System.Threading.Tasks.Task.Run(() => Deposit(w)).GetAwaiter().GetResult()), new StubLogger());
        Assert.IsFalse(actions.TrySplit(w.Player, packed, 71, 2));
        Assert.AreSame(bag, inventory.Bank.Content[0]);
        Assert.AreEqual(1, w.Persistence.Calls);
        Assert.AreEqual(7, child.StackCount);
        Assert.AreEqual(7, w.Persistence.Rows[71].StackCount);
        Assert.AreEqual(1, page.Content.Count);
        Assert.IsFalse(w.Persistence.Rows.ContainsKey(72));
    }

    sealed class DuringSplit(Action action) : IItemInstanceIdAllocator
    {
        public int Allocate() { action(); return 72; }
    }

    [TestMethod]
    public void BackpackSnapshotRejectsConflictingRowsAndCanRetryWithoutMigratingContents()
    {
        using var w = new World();
        Item bag = w.Add(70, 1);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        var inventory = w.Player.Inventory;
        var page = inventory.GetOrCreateBackpackPage(bag, bag.Identity, Carried);
        var builder = new ItemBuilder(new StubCatalog().Add(1000, 1), new StubLogger());
        ItemInstanceRecord Child(int slot, int id, int owner = 70, int count = 1)
            => Row(slot, owner, id, count: count, page: IdentityType.Container);
        var valid = Child(3, 71);
        foreach (var invalid in new[] { Child(4, 72, 73), Child(3, 72), Child(4, 71),
                                        Child(4, 70), Child(21, 72), Child(4, 72, count: 0), Row(4) })
        {
            inventory.HydrateBackpack(page, new Rows([valid, invalid]), builder);
            Assert.IsFalse(page.IsHydrated);
            Assert.AreEqual(0, page.Content.Count);
        }
        inventory.HydrateBackpack(page, new Rows([valid]), builder);
        Assert.IsTrue(page.IsHydrated);
        Assert.AreEqual(71, page.Content[3].InstanceId);
        Assert.AreEqual(0, w.Persistence.Calls);
    }

    sealed class Rows(ItemInstanceRecord[] data) : IInventoryRepository
    {
        public int Reads { get; private set; }
        public IReadOnlyList<ItemInstanceRecord> GetBankItems(int characterId)
        {
            Assert.AreEqual(111, characterId);
            Reads++;
            return data;
        }
        public IReadOnlyList<ItemInstanceRecord> GetCarriedItems(int id) => throw new NotSupportedException();
        public IReadOnlyList<ItemInstanceRecord> GetContainerItems(int id) => data;
        public int LeaseInstanceIdBlock(int count) => throw new NotSupportedException();
        public ItemInstanceRecord Insert(ItemInstanceRecord item) => throw new NotSupportedException();
        public void UpdateLocation(int id, int type, int owner, int placement) => throw new NotSupportedException();
        public void UpdateLocations(IReadOnlyList<ItemLocationUpdate> updates) => throw new NotSupportedException();
        public void PersistNewAndUpdateLocations(IReadOnlyList<ItemInstanceRecord> inserts,
            IReadOnlyList<ItemLocationUpdate> updates) => throw new NotSupportedException();
    }
}
