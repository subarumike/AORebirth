namespace ZoneEngine_New.Tests;

using System;
using System.Linq;

using AORebirth.Enums;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class PocketBossAssemblyTests
{
    static readonly Lazy<TradeskillCatalog> Recipes = new(() =>
        TradeskillCatalog.Load(RequirementMaskTests.Data.RootPath, templateExists: id => RequirementMaskTests.Catalog.TryGet(id, out _)));

    [TestMethod]
    [DataRow(220, 242781, 234253, 234254, 234255, 234256, 234257, 234258)] // Aesma Daeva
    [DataRow(255, 242786, 234302, 234303, 234304, 234305, 234306, 234307)] // Arch Bigot Lohel
    [DataRow(255, 242787, 234311, 234312, 234313, 234314, 234315, 234316)] // Asase Ya
    [DataRow(192, 242761, 232198, 232199, 232200, 232201, 232202, 232203)] // Shiver
    [DataRow(192, 242762, 232207, 232208, 232209, 232210, 232211, 232212)] // Shake, Slither
    [DataRow(195, 242750, 232099, 232100, 232101, 232102, 232103, 232104)] // Shake, Golem
    public void SameFamilyFragmentsProduceTheirAuthoredBlueprint(
        int quality, int abhan, int bhotaar, int chi, int dom, int ab, int abc, int blueprint)
    {
        using var world = new InventoryActionTests.World();
        world.Player.Stats.Set(CharacterStat.Level, 220);
        var logger = new StubLogger();
        ItemTemplateCatalog templates = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(templates, world.Ids, logger);
        TradeskillCatalog recipes = Recipes.Value;
        var service = new TradeskillService(recipes, world.Actions, items, templates, logger);

        int targetSlot = 64;
        Item target = AddFragment(world, items, abhan, quality, targetSlot);
        foreach (var (fragment, expectedResult) in new[] { (bhotaar, ab), (chi, abc), (dom, blueprint) })
        {
            int sourceSlot = targetSlot == 65 ? 64 : 65;
            Item source = AddFragment(world, items, fragment, quality, sourceSlot);
            Assert.IsTrue(recipes.TryMatch(source.LowId, source.HighId, target.LowId, target.HighId, out TradeskillRecipe recipe, out bool swapped));
            Assert.IsFalse(swapped);
            Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, Slot(sourceSlot), Slot(targetSlot)));

            Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[source.InstanceId].ContainerType);
            Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[target.InstanceId].ContainerType);
            var placed = world.Player.Inventory.Inventory.Content.Single();
            targetSlot = placed.Key;
            target = placed.Value;
            Assert.AreEqual((expectedResult, expectedResult, quality), (target.LowId, target.HighId, target.Quality), recipe.Key);
            var saved = world.Persistence.Rows[target.InstanceId];
            Assert.AreEqual((expectedResult, expectedResult, quality), (saved.LowId, saved.HighId, saved.Quality));
        }

        Assert.AreEqual(3, world.Persistence.Calls);
    }

    [TestMethod]
    [DataRow(242762, 192, 232099, 195)] // Slither A with Golem B
    [DataRow(242750, 195, 232207, 192)] // Golem A with Slither B
    public void ShakeFragmentsFromDifferentVariantsCannotBeCombined(int abhan, int abhanQl, int bhotaar, int bhotaarQl)
    {
        using var world = new InventoryActionTests.World();
        world.Player.Stats.Set(CharacterStat.Level, 220);
        var logger = new StubLogger();
        ItemTemplateCatalog templates = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(templates, world.Ids, logger);
        var service = new TradeskillService(Recipes.Value, world.Actions, items, templates, logger);
        Item target = AddFragment(world, items, abhan, abhanQl, 64);
        Item source = AddFragment(world, items, bhotaar, bhotaarQl, 65);

        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, Slot(65), Slot(64)));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreSame(target, world.Player.Inventory.Inventory.Content[64]);
        Assert.AreSame(source, world.Player.Inventory.Inventory.Content[65]);
    }

    static Item AddFragment(InventoryActionTests.World world, ItemBuilder items, int id, int quality, int placement)
    {
        Item item = items.CreateWithNewInstance(id, id, quality, ItemSource.Loot);
        Assert.AreEqual((id, id, quality), (item.LowId, item.HighId, item.Quality));
        Container inventory = world.Player.Inventory.Inventory;
        Assert.IsTrue(inventory.Add(placement, item));
        world.Persistence.Rows.Add(item.InstanceId, item.ToRecord(inventory.Identity, placement, item.StackCount));
        item.IsPersisted = true;
        return item;
    }

    static Identity Slot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };
}
