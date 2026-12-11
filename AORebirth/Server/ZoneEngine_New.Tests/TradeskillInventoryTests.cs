namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillInventoryTests
{
    const int ToolId = 71001;
    const int MaterialId = 71002;
    const int ResultId = 71003;

    static Identity SourceSlot => Slot(64);

    static Identity TargetSlot => Slot(65);

    [TestMethod]
    public void StackCraftPersistsRemainderRetainsCatalystAndPublishesOutputInOneBatch()
    {
        using var world = new InventoryActionTests.World();
        Item tool = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item material = world.Add(2, 5, TargetSlot.Instance, MaterialId);
        TradeskillService service = CreateService(world, stackResult: true);
        InventoryMutationBatch? batch = null;
        world.Persistence.BeforeCommit = mutation =>
        {
            Assert.AreEqual(5, material.StackCount);
            Assert.AreEqual(2, world.Player.Inventory.Inventory.Content.Count);
            Assert.AreEqual(0, world.Session.Messages.OfType<InventoryUpdateMessage>().Count());
            batch = mutation;
        };

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));

        Assert.IsNotNull(batch);
        Container inventory = world.Player.Inventory.Inventory;
        Item result = inventory.Content[66];
        Assert.AreSame(tool, inventory.Content[SourceSlot.Instance]);
        Assert.AreSame(material, inventory.Content[TargetSlot.Instance]);
        Assert.AreEqual(2, tool.StackCount);
        Assert.AreEqual(3, material.StackCount);
        Assert.AreEqual((ResultId, 4), (result.LowId, result.StackCount));
        Assert.IsTrue(result.IsPersisted);
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(2, world.Persistence.Rows[tool.InstanceId].StackCount);
        Assert.AreEqual(3, world.Persistence.Rows[material.InstanceId].StackCount);
        Assert.AreEqual(66, world.Persistence.Rows[result.InstanceId].ContainerPlacement);
        Assert.AreEqual(4, world.Persistence.Rows[result.InstanceId].StackCount);
        Assert.AreEqual(new ItemStackUpdate(material.InstanceId, 5, 3), batch.Stacks.Single());
        Assert.AreEqual(0, batch.ExpectedSources.Count);
        Assert.AreEqual(result.InstanceId, batch.Inserts.Single().InstanceId);

        InventoryUpdateMessage update = world.Session.Messages.OfType<InventoryUpdateMessage>().Single();
        Assert.AreEqual((short)3, update.Entries.Single(entry => entry.Slotnumber == TargetSlot.Instance).Unknown1);
        Assert.AreEqual((short)4, update.Entries.Single(entry => entry.Slotnumber == 66).Unknown1);
        Assert.AreEqual(0, world.Session.Messages.OfType<TemplateActionMessage>().Count());
    }

    [TestMethod]
    public void CarriedBackpackPreservesAnUnsignedStackRemainderInTheCommittedUpdate()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item bag = world.Add(3, 1, 67);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        Container backpack = world.Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, Slot(67));
        backpack.IsHydrated = true;
        backpack.IsOpen = true;
        backpack.InventoryHandle = 37;
        world.Player.Inventory.RegisterBackpackHandle(backpack.InventoryHandle, backpack.Identity);
        Item material = TestWorld.CreateItem(lowId: MaterialId, highId: MaterialId, instanceId: 2, can: CanFlags.Stackable, stackCount: 40000);
        Assert.IsTrue(backpack.Add(backpack.Offset, material));
        world.Persistence.Rows.Add(material.InstanceId, material.ToRecord(backpack.Identity, backpack.Offset, material.StackCount));
        var bagSlot = new Identity { Type = IdentityType.Backpack, Instance = (backpack.InventoryHandle << 16) | backpack.Offset };
        TradeskillService service = CreateService(world, stackResult: true);

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, SourceSlot, bagSlot));

        Assert.AreEqual(39998, material.StackCount);
        Assert.AreEqual(39998, world.Persistence.Rows[material.InstanceId].StackCount);
        Assert.AreEqual(bag.InstanceId, world.Persistence.Rows[material.InstanceId].ContainerInstance);
        InventoryUpdateMessage update = world.Session.Messages.OfType<InventoryUpdateMessage>()
            .Single(packet => packet.BagIdentity == backpack.Identity);
        Assert.AreEqual(backpack.InventoryHandle, update.SlotnumberInMainInventory);
        Assert.AreEqual(39998, (int)unchecked((ushort)update.Entries.Single().Unknown1));
    }

    [TestMethod]
    public void StackCraftWithFailedCommitKeepsIngredientsAndSendsNoResult()
    {
        using var world = new InventoryActionTests.World();
        Item tool = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item material = world.Add(2, 5, TargetSlot.Instance, MaterialId);
        TradeskillService service = CreateService(world, stackResult: true);
        world.Persistence.Failure = new InvalidOperationException("Injected transaction failure.");

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));

        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(2, world.Player.Inventory.Inventory.Content.Count);
        Assert.AreEqual(2, world.Persistence.Rows.Count);
        Assert.AreEqual(2, tool.StackCount);
        Assert.AreEqual(5, material.StackCount);
        Assert.AreEqual(5, world.Persistence.Rows[material.InstanceId].StackCount);
        Assert.AreEqual(0, world.Session.Messages.OfType<InventoryUpdateMessage>().Count());
        Assert.AreEqual(0, world.Session.Messages.OfType<TemplateActionMessage>().Count());
    }

    [TestMethod]
    public void PartialStackGivesNoFreeSlotButWholeConsumedStackCanBeReplaced()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item material = world.Add(2, 4, TargetSlot.Instance, MaterialId);
        FillRemainingSlots(world);
        TradeskillService service = CreateService(world, stackResult: true);

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreEqual(0, world.Ids.Calls);
        Assert.AreEqual(4, material.StackCount);

        // This fixture sets the remaining stack count after an independently persisted inventory action.
        material.StackCount = 2;
        world.Persistence.Rows[material.InstanceId] = material.ToRecord(world.Player.Inventory.Inventory.Identity, TargetSlot.Instance, 2);
        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Item result = world.Player.Inventory.Inventory.Content[TargetSlot.Instance];
        Assert.AreEqual((ResultId, 4), (result.LowId, result.StackCount));
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[material.InstanceId].ContainerType);
    }

    [TestMethod]
    public void MultipleNonstackableOutputsUseDistinctFreedSlotsAndIds()
    {
        using var world = new InventoryActionTests.World();
        Item source = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item target = world.Add(2, 2, TargetSlot.Instance, MaterialId);
        FillRemainingSlots(world);
        TradeskillService service = CreateService(world, stackResult: false, consumeSource: true, output: 2);

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));

        Container inventory = world.Player.Inventory.Inventory;
        Item first = inventory.Content[SourceSlot.Instance];
        Item second = inventory.Content[TargetSlot.Instance];
        Assert.AreNotEqual(first.InstanceId, second.InstanceId);
        Assert.AreEqual((ResultId, 1), (first.LowId, first.StackCount));
        Assert.AreEqual((ResultId, 1), (second.LowId, second.StackCount));
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[source.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[target.InstanceId].ContainerType);
        Assert.AreEqual(SourceSlot.Instance, world.Persistence.Rows[first.InstanceId].ContainerPlacement);
        Assert.AreEqual(TargetSlot.Instance, world.Persistence.Rows[second.InstanceId].ContainerPlacement);
        Assert.AreEqual(1, world.Persistence.Calls);
    }

    [TestMethod]
    public void InsufficientCatalystQuantityRefusesBeforeAllocatingResult()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 1, SourceSlot.Instance, ToolId);
        Item material = world.Add(2, 5, TargetSlot.Instance, MaterialId);
        TradeskillService service = CreateService(world, stackResult: true);

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreEqual(0, world.Ids.Calls);
        Assert.AreEqual(5, material.StackCount);
    }

    [TestMethod]
    public void LegacyConsumedStackStillRequiresSplitting()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 1, SourceSlot.Instance, ToolId);
        Item material = world.Add(2, 2, TargetSlot.Instance, MaterialId);
        TradeskillService service = CreateService(world, stackResult: true, explicitQuantities: false);

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreEqual(0, world.Ids.Calls);
        Assert.AreEqual(2, material.StackCount);
    }

    [TestMethod]
    public async Task ConcurrentAndRepeatedRequestsDoNotCraftTwiceFromOneAvailableStack()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 2, SourceSlot.Instance, ToolId);
        _ = world.Add(2, 2, TargetSlot.Instance, MaterialId);
        TradeskillService service = CreateService(world, stackResult: true);
        using var enteredCommit = new ManualResetEventSlim();
        using var secondQueued = new ManualResetEventSlim();
        using var allowCommit = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(5);
        world.Persistence.BeforeCommit = _ =>
        {
            enteredCommit.Set();
            Assert.IsTrue(allowCommit.Wait(timeout));
        };

        Task<TradeskillService.CombineOutcome> first = Task.Run(() => service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Task<TradeskillService.CombineOutcome> second;
        try
        {
            Assert.IsTrue(enteredCommit.Wait(timeout));
            second = Task.Run(() =>
            {
                secondQueued.Set();
                return service.TryCombineDrag(world.Player, SourceSlot, TargetSlot);
            });
            Assert.IsTrue(secondQueued.Wait(timeout));
        }
        finally
        {
            allowCommit.Set();
        }

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, await first.WaitAsync(timeout));
        Assert.AreNotEqual(TradeskillService.CombineOutcome.Combined, await second.WaitAsync(timeout));
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(1, world.Persistence.Rows.Values.Count(row => row.LowId == ResultId));
    }

    [TestMethod]
    public void ExplicitUnitCountsTreatChargedNonstackableItemsAsIndividualItems()
    {
        using var world = new InventoryActionTests.World();
        _ = world.Add(1, 2, SourceSlot.Instance, ToolId);
        Item charged = world.Add(2, 9, TargetSlot.Instance, MaterialId);
        charged.Definition.Stats[CharacterStat.Can] = 0;
        TradeskillService service = CreateService(world, stackResult: false, output: 2, targetUnits: 1, resultCharges: 7);

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, SourceSlot, TargetSlot));
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[charged.InstanceId].ContainerType);
        Item[] results = world.Player.Inventory.Inventory.Content.Values.Where(item => item.LowId == ResultId).ToArray();
        Assert.AreEqual(2, results.Length);
        Assert.IsTrue(results.All(item => item.StackCount == 7));
        Assert.IsTrue(results.All(item => world.Persistence.Rows[item.InstanceId].StackCount == 7));
    }

    static TradeskillService CreateService(InventoryActionTests.World world, bool stackResult, bool consumeSource = false,
        int output = 4, bool explicitQuantities = true, int targetUnits = 2, int resultCharges = 0)
    {
        var templates = new StubCatalog().Add(ResultId, 1);
        if (stackResult)
            templates.Require(ResultId).Stats[CharacterStat.Can] = (int)CanFlags.Stackable;
        if (resultCharges > 0)
            templates.Require(ResultId).Stats[CharacterStat.MaxEnergy] = resultCharges;
        var recipe = new TradeskillRecipe
        {
            Key = "stack-contract-fixture",
            Source = [ToolId],
            Target = [MaterialId],
            Result = new() { LowId = ResultId, HighId = ResultId },
            ConsumeSource = consumeSource,
            ConsumeTarget = true,
            SourceQuantity = explicitQuantities ? 2 : null,
            TargetQuantity = explicitQuantities ? targetUnits : null,
            ResultQuantity = explicitQuantities ? output : null
        };
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, world.Ids, logger);
        var gameData = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: AppContext.BaseDirectory);
        return new TradeskillService(new TradeskillCatalog([recipe]), world.Actions, items, templates, logger, gameData);
    }

    static Identity Slot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };

    static void FillRemainingSlots(InventoryActionTests.World world)
    {
        Container inventory = world.Player.Inventory.Inventory;
        foreach (int slot in Enumerable.Range(inventory.Offset, inventory.Capacity))
        {
            if (!inventory.Content.ContainsKey(slot))
                _ = world.Add(1000 + slot, 1, slot);
        }
    }
}
