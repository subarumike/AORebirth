namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillResultQlTierTests
{
    const int ToolId = 1;
    const int InputId = 2;

    const string AcceleratedNcuRecipe = """
        {"Recipes":[
          {"Key":"accelerated-ncu","Source":[1],"Target":[2],
           "Result":{"LowId":164603,"HighId":164604},"ResultQl":"Target",
           "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true,
           "RelativeQl":[{"Input":"Source","Percent":90,"Rounding":"Floor"}],
           "Skills":[
             {"Stat":125,"Percent":250,"QlBasis":"Target","Rounding":"Floor"},
             {"Stat":126,"Percent":350,"QlBasis":"Target","Rounding":"Floor"}],
           "ResultQlTiers":[
             {"MinQl":1,"LowId":164603,"HighId":164603},
             {"MinQl":2,"LowId":164603,"HighId":164604},
             {"MinQl":20,"LowId":164604,"HighId":164604},
             {"MinQl":21,"LowId":164604,"HighId":164605},
             {"MinQl":40,"LowId":164605,"HighId":164605},
             {"MinQl":41,"LowId":164605,"HighId":164606},
             {"MinQl":50,"LowId":164606,"HighId":164606},
             {"MinQl":51,"LowId":164606,"HighId":164607},
             {"MinQl":120,"LowId":164607,"HighId":164607},
             {"MinQl":121,"LowId":164607,"HighId":164608},
             {"MinQl":200,"LowId":164608,"HighId":164608}]}
        ]}
        """;

    static Identity Slot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };

    [DataTestMethod]
    [DataRow(1, 164603, 164603)]
    [DataRow(2, 164603, 164604)]
    [DataRow(3, 164603, 164604)]
    [DataRow(15, 164603, 164604)]
    [DataRow(19, 164603, 164604)]
    [DataRow(20, 164604, 164604)]
    [DataRow(21, 164604, 164605)]
    [DataRow(39, 164604, 164605)]
    [DataRow(40, 164605, 164605)]
    [DataRow(41, 164605, 164606)]
    [DataRow(49, 164605, 164606)]
    [DataRow(50, 164606, 164606)]
    [DataRow(51, 164606, 164607)]
    [DataRow(98, 164606, 164607)]
    [DataRow(119, 164606, 164607)]
    [DataRow(120, 164607, 164607)]
    [DataRow(121, 164607, 164608)]
    [DataRow(199, 164607, 164608)]
    [DataRow(200, 164608, 164608)]
    public void NcuPreviewAndBuildUseTheResultTierForTheChosenQuality(int quality, int expectedLow, int expectedHigh)
    {
        using var world = new InventoryActionTests.World();
        StubCatalog templates = NcuTemplates();
        TradeskillCatalog catalog = TradeskillCatalog.Parse(AcceleratedNcuRecipe, id => templates.TryGet(id, out _));
        TradeskillRecipe recipe = catalog.Recipes.Single();
        Assert.IsFalse(recipe.Skills.Any(skill => skill.Stat == 165), "The final NCU operation must not require Break & Entry.");
        Assert.AreEqual(297, TradeskillService.SkillNeeded(recipe.Skills[0], 119));
        Assert.AreEqual(416, TradeskillService.SkillNeeded(recipe.Skills[1], 119));

        int sourceQl = Math.Max(1, (int)Math.Floor(quality * 0.9m));
        Item tool = Add(world, ToolId, sourceQl, 11, 64);
        Item finalInput = Add(world, InputId, quality, 12, 65);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, TradeskillService.SkillNeeded(recipe.Skills[0], quality));
        world.Player.Stats.Set(CharacterStat.ElectricalEngineering, TradeskillService.SkillNeeded(recipe.Skills[1], quality));
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage preview = world.Session.Messages.OfType<CharacterActionMessage>()
            .Last(message => message.Action == CharacterActionType.TradeskillResult);
        Assert.AreEqual(quality, preview.Parameter1);
        Assert.AreEqual(expectedLow, preview.Parameter2);
        Assert.AreEqual(expectedHigh, preview.Target.Instance);
        Assert.AreEqual(quality, (int)preview.Target.Type);

        service.BuildPressed(world.Player, quality);

        Container inventory = world.Player.Inventory.Inventory;
        Assert.AreSame(tool, inventory.Content[64]);
        Assert.IsFalse(inventory.Content.Values.Contains(finalInput));
        Item result = inventory.Content[65];
        Assert.AreEqual((expectedLow, expectedHigh, quality), (result.LowId, result.HighId, result.Quality));
        Assert.AreEqual((int)IdentityType.Inventory, world.Persistence.Rows[tool.InstanceId].ContainerType);
        Assert.AreEqual(64, world.Persistence.Rows[tool.InstanceId].ContainerPlacement);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[finalInput.InstanceId].ContainerType);
        Assert.AreEqual((expectedLow, expectedHigh, quality),
            (world.Persistence.Rows[result.InstanceId].LowId, world.Persistence.Rows[result.InstanceId].HighId,
                world.Persistence.Rows[result.InstanceId].Quality));
        Assert.AreEqual(1, world.Persistence.Calls);
    }

    [TestMethod]
    public void NcuPreviewDisplaysFlooredSkillThresholdsAndSourceQlFloorIs107()
    {
        using var world = new InventoryActionTests.World();
        StubCatalog templates = NcuTemplates();
        TradeskillCatalog catalog = TradeskillCatalog.Parse(AcceleratedNcuRecipe, id => templates.TryGet(id, out _));
        Item tool = Add(world, ToolId, 106, 11, 64);
        Item finalInput = Add(world, InputId, 119, 12, 65);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, 296);
        world.Player.Stats.Set(CharacterStat.ElectricalEngineering, 415);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage outOfRange = world.Session.Messages.OfType<CharacterActionMessage>()
            .Single(message => message.Action == CharacterActionType.TradeskillOutOfRange);
        Assert.AreEqual(107, outOfRange.Parameter2);
        Assert.IsFalse(world.Session.Messages.OfType<CharacterActionMessage>().Any(message => message.Action == CharacterActionType.TradeskillResult));
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, Slot(64), Slot(65)));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreSame(tool, world.Player.Inventory.Inventory.Content[64]);
        Assert.AreSame(finalInput, world.Player.Inventory.Inventory.Content[65]);

        using var acceptedWorld = new InventoryActionTests.World();
        Item acceptedTool = Add(acceptedWorld, ToolId, 107, 13, 64);
        Item acceptedInput = Add(acceptedWorld, InputId, 119, 14, 65);
        acceptedWorld.Player.Stats.Set(CharacterStat.MechanicalEngineering, 296);
        acceptedWorld.Player.Stats.Set(CharacterStat.ElectricalEngineering, 415);
        var acceptedService = new TradeskillService(catalog, acceptedWorld.Actions,
            new ItemBuilder(templates, acceptedWorld.Ids, logger), templates, logger);
        acceptedService.SourceChanged(acceptedWorld.Player, (int)IdentityType.Inventory, 64);
        acceptedService.TargetChanged(acceptedWorld.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage requirement125 = acceptedWorld.Session.Messages.OfType<CharacterActionMessage>()
            .Last(message => message.Action == CharacterActionType.TradeskillRequirement && message.Parameter1 == 125);
        CharacterActionMessage requirement126 = acceptedWorld.Session.Messages.OfType<CharacterActionMessage>()
            .Last(message => message.Action == CharacterActionType.TradeskillRequirement && message.Parameter1 == 126);
        Assert.AreEqual(297, requirement125.Parameter2);
        Assert.AreEqual(416, requirement126.Parameter2);
        Assert.AreEqual(119, acceptedWorld.Session.Messages.OfType<CharacterActionMessage>()
            .Last(message => message.Action == CharacterActionType.TradeskillResult).Parameter1);

        acceptedService.BuildPressed(acceptedWorld.Player, 119);
        Assert.AreEqual(0, acceptedWorld.Persistence.Calls);
        Assert.AreSame(acceptedTool, acceptedWorld.Player.Inventory.Inventory.Content[64]);
        Assert.AreSame(acceptedInput, acceptedWorld.Player.Inventory.Inventory.Content[65]);
        acceptedWorld.Player.Stats.Set(CharacterStat.MechanicalEngineering, 297);
        acceptedWorld.Player.Stats.Set(CharacterStat.ElectricalEngineering, 416);
        acceptedService.SourceChanged(acceptedWorld.Player, (int)IdentityType.Inventory, 64);
        acceptedService.TargetChanged(acceptedWorld.Player, (int)IdentityType.Inventory, 65);
        acceptedService.BuildPressed(acceptedWorld.Player, 119);
        Assert.AreSame(acceptedTool, acceptedWorld.Player.Inventory.Inventory.Content[64]);
        Assert.IsFalse(acceptedWorld.Player.Inventory.Inventory.Content.Values.Contains(acceptedInput));
        Item result = acceptedWorld.Player.Inventory.Inventory.Content[65];
        Assert.AreEqual((164606, 164607, 119), (result.LowId, result.HighId, result.Quality));
        Assert.AreEqual(1, acceptedWorld.Persistence.Calls);
    }

    [TestMethod]
    public void RecompilerAtQl200BuildsTheSameExactTemplateAtBothEndpoints()
    {
        const string json = """
            {"Recipes":[{"Key":"recompiler","Source":[1],"Target":[2],
             "Result":{"LowId":164600,"HighId":164600},"ResultQl":"Target",
             "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true,
             "ResultQlTiers":[{"MinQl":200,"LowId":164600,"HighId":164600}]}]}
            """;
        using var world = new InventoryActionTests.World();
        StubCatalog templates = NcuTemplates().Add(164600, 200);
        TradeskillCatalog catalog = TradeskillCatalog.Parse(json, id => templates.TryGet(id, out _));
        Item tool = Add(world, ToolId, 180, 21, 64);
        Item finalInput = Add(world, InputId, 200, 22, 65);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage preview = world.Session.Messages.OfType<CharacterActionMessage>()
            .Single(message => message.Action == CharacterActionType.TradeskillResult);
        Assert.AreEqual((200, 164600, 164600), (preview.Parameter1, preview.Parameter2, preview.Target.Instance));
        service.BuildPressed(world.Player, 200);

        Assert.AreSame(tool, world.Player.Inventory.Inventory.Content[64]);
        Assert.IsFalse(world.Player.Inventory.Inventory.Content.Values.Contains(finalInput));
        Assert.AreEqual((164600, 164600, 200),
            (world.Player.Inventory.Inventory.Content[65].LowId, world.Player.Inventory.Inventory.Content[65].HighId,
                world.Player.Inventory.Inventory.Content[65].Quality));
    }

    [TestMethod]
    public void UncoveredHighPriorityResultTierDoesNotBlockALowerPriorityRecipe()
    {
        const string json = """
            {"Recipes":[
              {"Key":"tiered","Source":[1],"Target":[2],"Priority":20,
               "Result":{"LowId":5,"HighId":6},"ResultQl":"Target",
               "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true,
               "ResultQlTiers":[{"MinQl":120,"LowId":5,"HighId":6}]},
              {"Key":"legacy","Source":[1],"Target":[2],
               "Result":{"LowId":3,"HighId":4},"ResultQl":"Target",
               "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true}
            ]}
            """;
        using var world = new InventoryActionTests.World();
        var templates = new StubCatalog().Add(ToolId, 1).Add(InputId, 1)
            .Add(3, 1).Add(4, 200).Add(5, 1).Add(6, 200);
        TradeskillCatalog catalog = TradeskillCatalog.Parse(json, id => templates.TryGet(id, out _));
        _ = Add(world, ToolId, 100, 31, 64);
        _ = Add(world, InputId, 119, 32, 65);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage preview = world.Session.Messages.OfType<CharacterActionMessage>()
            .Single(message => message.Action == CharacterActionType.TradeskillResult);
        Assert.AreEqual((3, 4), (preview.Parameter2, preview.Target.Instance));
        service.BuildPressed(world.Player, 119);
        Assert.AreEqual((3, 4, 119),
            (world.Player.Inventory.Inventory.Content[65].LowId, world.Player.Inventory.Inventory.Content[65].HighId,
                world.Player.Inventory.Inventory.Content[65].Quality));
    }

    [TestMethod]
    public void CoveredHigherPriorityTierStillWins()
    {
        const string json = """
            {"Recipes":[
              {"Key":"tiered","Source":[1],"Target":[2],"Priority":20,
               "Result":{"LowId":5,"HighId":6},"ResultQl":"Target",
               "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true,
               "ResultQlTiers":[{"MinQl":120,"LowId":5,"HighId":6}]},
              {"Key":"legacy","Source":[1],"Target":[2],
               "Result":{"LowId":3,"HighId":4},"ResultQl":"Target",
               "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true}
            ]}
            """;
        using var world = new InventoryActionTests.World();
        var templates = new StubCatalog().Add(ToolId, 1).Add(InputId, 1)
            .Add(3, 1).Add(4, 200).Add(5, 1).Add(6, 200);
        TradeskillCatalog catalog = TradeskillCatalog.Parse(json, id => templates.TryGet(id, out _));
        _ = Add(world, ToolId, 108, 41, 64);
        _ = Add(world, InputId, 120, 42, 65);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        CharacterActionMessage preview = world.Session.Messages.OfType<CharacterActionMessage>()
            .Single(message => message.Action == CharacterActionType.TradeskillResult);
        Assert.AreEqual((5, 6), (preview.Parameter2, preview.Target.Instance));
        service.BuildPressed(world.Player, 120);
        Assert.AreEqual((5, 6, 120),
            (world.Player.Inventory.Inventory.Content[65].LowId, world.Player.Inventory.Inventory.Content[65].HighId,
                world.Player.Inventory.Inventory.Content[65].Quality));
    }

    [TestMethod]
    public void ResultTierCannotSilentlyClampQualityOutsideItsTemplatePair()
    {
        string invalidPair = AcceleratedNcuRecipe.Replace(
            "\"MinQl\":2,\"LowId\":164603,\"HighId\":164604",
            "\"MinQl\":2,\"LowId\":164603,\"HighId\":164603", StringComparison.Ordinal);
        using var world = new InventoryActionTests.World();
        StubCatalog templates = NcuTemplates();
        TradeskillCatalog catalog = TradeskillCatalog.Parse(invalidPair, id => templates.TryGet(id, out _));
        _ = Add(world, ToolId, 14, 51, 64);
        _ = Add(world, InputId, 15, 52, 65);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, 37);
        world.Player.Stats.Set(CharacterStat.ElectricalEngineering, 52);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        Assert.IsTrue(world.Session.Messages.OfType<CharacterActionMessage>()
            .Any(message => message.Action == CharacterActionType.TradeskillNotValid));
        Assert.IsFalse(world.Session.Messages.OfType<CharacterActionMessage>()
            .Any(message => message.Action == CharacterActionType.TradeskillResult));
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, Slot(64), Slot(65)));
        Assert.AreEqual(0, world.Persistence.Calls);
    }

    [TestMethod]
    [DataRow(19, 19, 19, true)]  // A bad tier above the range is irrelevant.
    [DataRow(19, 20, 20, true)]  // The next tier owns its exact minimum.
    [DataRow(19, 21, 20, true)]  // Adjacent ranges, including a single-QL tier.
    [DataRow(20, 21, 20, true)]  // Overlapping template endpoints are allowed.
    [DataRow(19, 20, 19, false)] // The requested maximum is uncovered.
    [DataRow(19, 21, 19, false)] // Both endpoints work, but the middle tier ends too early.
    [DataRow(19, 21, 21, false)] // Both endpoints work, but the middle tier starts too late.
    public void SelectableRangeRequiresCoverageOfEveryResultTier(int firstEnd, int maximum, int middle, bool valid)
    {
        const string json = """
            {"Recipes":[{"Key":"tier-coverage","Source":[1],"Target":[2],
             "Result":{"LowId":3,"HighId":7},"ResultQl":"Target",
             "AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":true,
             "MaxBump":2,"BumpAggregation":"Minimum",
             "Skills":[{"Stat":125,"Value":1,"PerBump":1,"QlBasis":"Target","Rounding":"Floor"}],
             "ResultQlTiers":[{"MinQl":1,"LowId":4,"HighId":3},
                              {"MinQl":20,"LowId":5,"HighId":5},
                              {"MinQl":21,"LowId":6,"HighId":7}]}]}
            """;
        using var world = new InventoryActionTests.World();
        var templates = new StubCatalog().Add(ToolId, 1).Add(InputId, 1)
            .Add(3, 1).Add(4, firstEnd).Add(5, middle).Add(6, 21).Add(7, 40);
        var catalog = TradeskillCatalog.Parse(json, id => templates.TryGet(id, out _));
        var tool = Add(world, ToolId, 19, 11, 64);
        var input = Add(world, InputId, 19, 12, 65);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, 1 + maximum - 19);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);
        service.SourceChanged(world.Player, (int)IdentityType.Inventory, 64);
        service.TargetChanged(world.Player, (int)IdentityType.Inventory, 65);
        var preview = world.Session.Messages.OfType<CharacterActionMessage>()
            .SingleOrDefault(message => message.Action == CharacterActionType.TradeskillResult);
        if (!valid)
        {
            Assert.IsNull(preview);
            Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, Slot(64), Slot(65)));
            Assert.AreEqual(0, world.Persistence.Calls);
            Assert.AreSame(tool, world.Player.Inventory.Inventory.Content[64]);
            Assert.AreSame(input, world.Player.Inventory.Inventory.Content[65]);
            return;
        }

        Assert.IsNotNull(preview);
        Assert.AreEqual((19, maximum), (preview.Parameter1, (int)preview.Target.Type));
        service.BuildPressed(world.Player, maximum);
        var result = world.Player.Inventory.Inventory.Content[65];
        Assert.AreEqual(maximum, world.Persistence.Rows[result.InstanceId].Quality);
        Assert.AreEqual(1, world.Persistence.Calls);
    }

    [TestMethod]
    public void LoaderRejectsMalformedResultQlTiersAndUnresolvedTemplates()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(
            AcceleratedNcuRecipe.Replace("\"MinQl\":21", "\"MinQl\":20", StringComparison.Ordinal), _ => true));
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(
            AcceleratedNcuRecipe.Replace("\"HighId\":164605", "\"HighId\":0", StringComparison.Ordinal), _ => true));
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(AcceleratedNcuRecipe,
            id => id != 164605));
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse("""
            {"Recipes":[{"Key":"null-tiers","Source":[1],"Target":[2],
             "Result":{"LowId":3},"ResultQl":"Target","AnyOrder":false,
             "ConsumeSource":false,"ConsumeTarget":false,"ResultQlTiers":null}]}
            """, _ => true));
    }

    static StubCatalog NcuTemplates() => new StubCatalog()
        .Add(ToolId, 1).Add(InputId, 1)
        .Add(164603, 1).Add(164604, 20).Add(164605, 40)
        .Add(164606, 50).Add(164607, 120).Add(164608, 200);

    static Item Add(InventoryActionTests.World world, int template, int quality, int instanceId, int placement)
    {
        Item item = TestWorld.CreateItem(lowId: template, highId: template, quality: quality, instanceId: instanceId);
        Container inventory = world.Player.Inventory.Inventory;
        Assert.IsTrue(inventory.Add(placement, item));
        world.Persistence.Rows.Add(instanceId, item.ToRecord(inventory.Identity, placement, item.StackCount));
        item.IsPersisted = true;
        return item;
    }
}
