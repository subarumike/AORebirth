namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;

using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillCatalogTests
{
    const string Json = """
        { "Recipes": [
          { "Key": "150922>42620", "Source": [150922], "Target": [42620, 42619], "AnyOrder": true,
            "Result": { "LowId": 150923, "HighId": 150924 }, "ResultQl":"Target", "ConsumeSource":false, "ConsumeTarget": true },
          { "Key": "1>2", "Source": [1], "Target": [2], "Result": { "LowId": 3, "HighId": 3 },
            "ResultQl": "Fixed", "FixedQl": 1, "ClampFixedQl":false, "AnyOrder":false, "ConsumeSource":false, "ConsumeTarget":false },
          { "Key": "1>2b", "Source": [1], "Target": [2], "Result": { "LowId": 4, "HighId": 4 },
            "ResultQl":"Target", "AnyOrder":false, "ConsumeSource":false, "ConsumeTarget":false }
        ] }
        """;

    const int CutterId = 151366;
    const int RawPearlLowId = 136646;
    const int RawPearlHighId = 136647;
    const int CutPearlLowId = 151423;
    const int CutPearlHighId = 151424;

    const string CompetingRecipes = """
        {"Recipes":[
          {"Key":"legacy","Source":[1],"Target":[2],"Result":{"LowId":5},
            "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false},
          {"Key":"reverse","Source":[2],"Target":[1],"Priority":20,"Result":{"LowId":6},
            "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false},
          {"Key":"eligible","Source":[1],"Target":[2],"Priority":9,"MinSourceQl":40,"MaxSourceQl":60,
            "MinTargetQl":40,"MaxTargetQl":80,"RelativeQl":[{"Input":"Target","Percent":125,"Rounding":"Ceiling"}],
            "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false,
            "Result":{"LowId":3,"HighId":4},
            "QualityFormula":{"Basis":"Source","Percent":125,"Rounding":"Floor","MaxQl":52}},
          {"Key":"skill failure","Source":[1],"Target":[2],"Priority":10,"Result":{"LowId":6},
            "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false,
            "Skills":[{"Stat":125,"Value":99,"QlBasis":"Target","Rounding":"Ceiling"}]}
        ]}
        """;

    static Identity ToolSlot => new() { Type = IdentityType.Inventory, Instance = 64 };

    static Identity InputSlot => new() { Type = IdentityType.Inventory, Instance = 65 };

    static Identity NextInputSlot => new() { Type = IdentityType.Inventory, Instance = 66 };

    [TestMethod]
    public void Recipe_matches_by_low_or_high_id_in_its_own_order()
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse(Json);
        Assert.IsTrue(catalog.TryMatch(150922, 150922, 42620, 42620, out TradeskillRecipe recipe, out bool swapped));
        Assert.AreEqual("150922>42620", recipe.Key);
        Assert.IsFalse(swapped);
        Assert.IsTrue(catalog.TryMatch(150922, 150922, 42619, 42619, out _, out _), "the target's high id matches too");
    }

    [TestMethod]
    public void Any_order_recipe_matches_reversed_and_others_do_not()
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse(Json);
        Assert.IsTrue(catalog.TryMatch(42620, 42619, 150922, 150922, out TradeskillRecipe recipe, out bool swapped));
        Assert.AreEqual("150922>42620", recipe.Key);
        Assert.IsTrue(swapped);
        Assert.IsFalse(catalog.TryMatch(2, 2, 1, 1, out _, out _), "1>2 is one-way");
    }

    [TestMethod]
    public void Earlier_recipe_wins_and_result_ql_parses()
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse(Json);
        Assert.IsTrue(catalog.TryMatch(1, 1, 2, 2, out TradeskillRecipe recipe, out _));
        Assert.AreEqual(3, recipe.Result.LowId);
        Assert.AreEqual(TradeskillResultQl.Fixed, recipe.ResultQl);
        Assert.IsTrue(catalog.CanBeSource(1, 1));
        Assert.IsTrue(catalog.CanBeTarget(150922, 150922), "an any-order source can be a target");
    }

    [TestMethod]
    [DataRow(RawPearlLowId)]
    [DataRow(RawPearlHighId)]
    public void CanonicalJensenRecipeLoadsAndMatchesEachRubiKaPearlEndpoint(int pearlId)
    {
        TradeskillCatalog catalog = LoadAuthoritativeCatalog();
        Assert.IsTrue(catalog.TryMatch(CutterId, CutterId, pearlId, pearlId, out TradeskillRecipe recipe, out bool swapped),
            "The authoritative catalog must let Jensen Gem Cutter cut this Pearl of Rubi-Ka endpoint.");
        Assert.IsFalse(swapped);
        Assert.IsFalse(catalog.TryMatch(pearlId, pearlId, CutterId, CutterId, out _, out _));
        Assert.AreEqual((CutPearlLowId, CutPearlHighId), (recipe.Result.LowId, recipe.Result.HighId));
        Assert.AreEqual(TradeskillResultQl.Target, recipe.ResultQl);
        Assert.IsFalse(recipe.ConsumeSource);
        Assert.IsTrue(recipe.ConsumeTarget);
        Assert.HasCount(0, recipe.RelativeQl);
        Assert.AreEqual(0, recipe.MinTargetQl);
        Assert.IsNull(recipe.MaxBump);
        Assert.IsNull(recipe.BumpProfile);
        CollectionAssert.AreEquivalent(
            new[] { (CharacterStat.MechanicalEngineering, 500m, 0), (CharacterStat.Agility, 190m, 0) },
            recipe.Skills.Select(skill => ((CharacterStat)skill.Stat, skill.Percent, skill.PerBump)).ToArray());
    }

    [TestMethod]
    [DataRow(RawPearlLowId, 1, CutPearlLowId, 5, 2)]
    [DataRow(RawPearlLowId, 17, CutPearlLowId, 85, 33)]
    [DataRow(RawPearlHighId, 200, CutPearlHighId, 1000, 380)]
    public void CutterKeepsPearlQualityAndCanSafelyCutAnotherPearl(
        int inputId, int quality, int resultTemplate, int engineering, int agility)
    {
        using var world = new InventoryActionTests.World();
        (TradeskillService service, Item tool, Item input) = Prepare(world, inputId, quality, engineering, agility);
        InventoryMutationBatch? batch = null;
        world.Persistence.BeforeCommit = mutation => batch = mutation;

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Container inventory = world.Player.Inventory.Inventory;
        Assert.AreSame(tool, inventory.Content[ToolSlot.Instance]);
        Item result = inventory.Content[InputSlot.Instance];
        Assert.AreEqual((CutPearlLowId, CutPearlHighId, quality, resultTemplate),
            (result.LowId, result.HighId, result.Quality, result.Definition.Id));
        Assert.IsTrue(result.IsPersisted);
        Assert.AreEqual(ToolSlot.Instance, world.Persistence.Rows[tool.InstanceId].ContainerPlacement);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[input.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.Inventory, world.Persistence.Rows[result.InstanceId].ContainerType);
        Assert.AreEqual(quality, world.Persistence.Rows[result.InstanceId].Quality);

        Assert.IsNotNull(batch);
        Assert.AreEqual(input.InstanceId, batch.Locations.Single().InstanceId);
        Assert.AreEqual(result.InstanceId, batch.Inserts.Single().InstanceId);
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Assert.AreSame(result, inventory.Content[InputSlot.Instance]);
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual(1, world.Session.Messages.OfType<TemplateActionMessage>().Count());

        Item nextPearl = TestWorld.CreateItem(lowId: inputId, highId: inputId, quality: quality, instanceId: 3);
        AddIngredient(world, nextPearl, NextInputSlot);
        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, ToolSlot, NextInputSlot));
        Assert.AreSame(tool, inventory.Content[ToolSlot.Instance]);
        Assert.AreSame(result, inventory.Content[InputSlot.Instance]);
        Item nextResult = inventory.Content[NextInputSlot.Instance];
        Assert.AreNotEqual(result.InstanceId, nextResult.InstanceId);
        Assert.AreEqual((CutPearlLowId, CutPearlHighId, quality, resultTemplate),
            (nextResult.LowId, nextResult.HighId, nextResult.Quality, nextResult.Definition.Id));
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[nextPearl.InstanceId].ContainerType);
        Assert.AreEqual(NextInputSlot.Instance, world.Persistence.Rows[nextResult.InstanceId].ContainerPlacement);
        Assert.AreEqual(2, world.Persistence.Calls);
        Assert.AreEqual(2, world.Session.Messages.OfType<TemplateActionMessage>().Count());
    }

    [TestMethod]
    [DataRow(new int[] { 136646, 136647 }, 151423, 151424, 200)]
    [DataRow(new int[] { 232822, 232823, 232825, 232826, 232827 }, 244512, 244513, 400)]
    [DataRow(new int[] { 232816, 232817, 232819, 232820, 232821 }, 244498, 244499, 400)]
    [DataRow(new int[] { 136652, 136653 }, 151457, 151455, 200)]
    [DataRow(new int[] { 25830 }, 151525, 151525, 1)]
    public void JensenCutsOriginalPearlEndpointsAndInterpolatedPairsThroughDragAndWindow(
        int[] rawIds, int cutLow, int cutHigh, int maxQl)
    {
        var catalog = LoadAuthoritativeCatalog();
        int[] qualities = rawIds.Length == 5 ? [1, 150, 200, 250, 400] : rawIds.Length == 2 ? [1, 200] : [1];
        for (int i = 0; i < rawIds.Length; i++)
        {
            Check(rawIds[i], rawIds[i], qualities[i]);
            if (i > 0)
                Check(rawIds[i - 1], rawIds[i], qualities[i] - 1);
        }

        void Check(int rawLow, int rawHigh, int quality)
        {
            foreach (bool window in new[] { false, true })
            {
                using var world = new InventoryActionTests.World();
                var player = world.Player;
                var templates = new StubCatalog().Add(cutLow, 1).Add(cutHigh, maxQl);
                var logger = new StubLogger();
                var builder = new ItemBuilder(templates, world.Ids, logger);
                var service = new TradeskillService(catalog, world.Actions, builder, templates, logger);
                Item cutter = TestWorld.CreateItem(lowId: CutterId, highId: CutterId, quality: 10, instanceId: 1);
                Item pearl = TestWorld.CreateItem(lowId: rawLow, highId: rawHigh, quality: quality, instanceId: 2);
                AddIngredient(world, cutter, ToolSlot);
                AddIngredient(world, pearl, InputSlot);
                int agility = (19 * quality + 9) / 10;
                player.Stats.Set(CharacterStat.MechanicalEngineering, 5 * quality);
                player.Stats.Set(CharacterStat.Agility, agility - 1);
                Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(player, ToolSlot, InputSlot));
                AssertInputsUnchanged(world, cutter, pearl);
                player.Stats.Set(CharacterStat.Agility, agility);
                Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(player, InputSlot, ToolSlot));
                Assert.AreEqual(0, world.Persistence.Calls);
                if (window)
                {
                    service.SourceChanged(player, (int)IdentityType.Inventory, ToolSlot.Instance);
                    service.TargetChanged(player, (int)IdentityType.Inventory, InputSlot.Instance);
                    var preview = world.Session.Messages.OfType<CharacterActionMessage>()
                        .Single(message => message.Action == CharacterActionType.TradeskillResult);
                    Assert.AreEqual((quality, quality, cutLow, cutHigh),
                        (preview.Parameter1, (int)preview.Target.Type, preview.Parameter2, preview.Target.Instance));
                    service.BuildPressed(player, quality);
                }
                else
                {
                    Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(player, ToolSlot, InputSlot));
                }

                Assert.AreEqual(1, world.Persistence.Calls);
                Assert.AreSame(cutter, player.Inventory.Inventory.Content[ToolSlot.Instance]);
                Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[pearl.InstanceId].ContainerType);
                Item result = player.Inventory.Inventory.Content[InputSlot.Instance];
                Assert.AreEqual((cutLow, cutHigh, quality), (result.LowId, result.HighId, result.Quality));
                Assert.AreEqual(quality, world.Persistence.Rows[result.InstanceId].Quality);
            }
        }
    }

    [TestMethod]
    [DataRow(84, 33)]
    [DataRow(85, 32)]
    public void CombineRequiresBothSkillsAndRoundsFractionalRequirementUp(int engineering, int agility)
    {
        using var world = new InventoryActionTests.World();
        (TradeskillService service, Item tool, Item input) = Prepare(world, RawPearlLowId, 17, engineering, agility);

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreEqual(0, world.Ids.Calls);
        AssertInputsUnchanged(world, tool, input);
    }

    [TestMethod]
    public void CombinePersistenceFailureLeavesBothIngredientsAndSendsNoResult()
    {
        using var world = new InventoryActionTests.World();
        (TradeskillService service, Item tool, Item input) = Prepare(world, RawPearlLowId, 17, 85, 33);
        world.Persistence.Failure = new InvalidOperationException("Injected inventory persistence failure.");

        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Assert.AreEqual(1, world.Persistence.Calls);
        AssertInputsUnchanged(world, tool, input);
    }

    [TestMethod]
    [DataRow(40, 81, 5)]
    [DataRow(40, 80, 3)]
    [DataRow(40, 79, 3)]
    [DataRow(60, 80, 3)]
    [DataRow(62, 80, 5)]
    [DataRow(60, 74, 5)]
    public void Explicit_candidates_select_the_first_eligible_recipe(int sourceQl, int targetQl, int expectedResult)
    {
        using var world = new InventoryActionTests.World();
        AddIngredient(world, TestWorld.CreateItem(lowId: 1, highId: 1, quality: sourceQl, instanceId: 11), ToolSlot);
        AddIngredient(world, TestWorld.CreateItem(lowId: 2, highId: 2, quality: targetQl, instanceId: 12), InputSlot);
        var templates = new StubCatalog().Add(3, 1).Add(4, 200).Add(5, 1).Add(6, 1);
        var logger = new StubLogger();
        TradeskillCatalog catalog = TradeskillCatalog.Parse(CompetingRecipes);
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger),
            templates, logger);
        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Item result = world.Player.Inventory.Inventory.Content[NextInputSlot.Instance];
        Assert.AreEqual(expectedResult, result.LowId);
        Assert.AreEqual(expectedResult == 3 ? Math.Min(52, sourceQl * 5 / 4) : 1, result.Quality);
    }

    [TestMethod]
    public void Extended_recipes_reject_invalid_intervals_and_unresolved_templates()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(CompetingRecipes, id => id != 3));
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(CompetingRecipes.Replace(
            "\"MaxSourceQl\":60", "\"MaxSourceQl\":39", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(80, false)]
    [DataRow(80, true)]
    [DataRow(121, false)]
    [DataRow(121, true)]
    public void ReanimatorCloakChecksToolQualityAndBothSkillsBeforeConsumingEachPair(int toolQl, bool reverse)
    {
        using var world = new InventoryActionTests.World();
        var (service, items) = LoadRecipeService(world);
        Item tool = items.CreateWithNewInstance(154331, 154332, toolQl, ItemSource.Other);
        Item heart = items.CreateWithNewInstance(245171, 245171, 100, ItemSource.Other);
        Item lowTool = items.CreateWithNewInstance(154331, 154332, 79, ItemSource.Other);
        AddIngredient(world, tool, ToolSlot);
        AddIngredient(world, heart, InputSlot);
        AddIngredient(world, lowTool, NextInputSlot);
        Container bag = world.Player.Inventory.Inventory;

        // Both steps allow either drag order. The minimum QL always applies to the tool.
        TradeskillService.CombineOutcome Combine(Identity toolSlot) => reverse
            ? service.TryCombineDrag(world.Player, InputSlot, toolSlot)
            : service.TryCombineDrag(world.Player, toolSlot, InputSlot);

        world.Player.Stats.Set(CharacterStat.Chemistry, 524);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, Combine(ToolSlot));
        world.Player.Stats.Set(CharacterStat.Chemistry, 525);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, Combine(NextInputSlot));
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, ToolSlot, NextInputSlot));
        Assert.AreEqual(0, world.Persistence.Calls);
        Assert.AreSame(heart, bag.Content[InputSlot.Instance]);
        Assert.AreSame(tool, bag.Content[ToolSlot.Instance]);
        Assert.AreSame(lowTool, bag.Content[NextInputSlot.Instance]);

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, Combine(ToolSlot));
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[heart.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[tool.InstanceId].ContainerType);
        Item dye = bag.Content[ToolSlot.Instance];
        Assert.AreEqual((245270, 245270, 100), (dye.LowId, dye.HighId, dye.Quality));

        Item cloak = items.CreateWithNewInstance(245170, 245170, 100, ItemSource.Other);
        AddIngredient(world, cloak, InputSlot);
        world.Player.Stats.Set(CharacterStat.ComputerLiteracy, 449);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, Combine(ToolSlot));
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreSame(dye, bag.Content[ToolSlot.Instance]);
        Assert.AreSame(cloak, bag.Content[InputSlot.Instance]);
        world.Player.Stats.Set(CharacterStat.ComputerLiteracy, 450);
        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, Combine(ToolSlot));
        Assert.AreEqual(2, world.Persistence.Calls);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[dye.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[cloak.InstanceId].ContainerType);
        Item result = bag.Content[ToolSlot.Instance];
        Assert.AreEqual((258472, 258473, 100), (result.LowId, result.HighId, result.Quality));
        Assert.AreEqual(100, world.Persistence.Rows[result.InstanceId].Quality);
        Assert.AreSame(lowTool, bag.Content[NextInputSlot.Instance]);
        Assert.HasCount(2, bag.Content);
    }

    [TestMethod]
    [DataRow(246209, 246210, false)]
    [DataRow(246211, 246212, false)]
    [DataRow(246209, 246210, true)]
    [DataRow(246211, 246212, true)]
    public void FocusFunnelingChecksTutoringAndConsumesOnlyTheChosenPair(int program, int result, bool programFirst)
    {
        using var world = new InventoryActionTests.World();
        var (service, items) = LoadRecipeService(world);
        Container bag = world.Player.Inventory.Inventory;
        Item Add(int id, Identity slot)
        {
            var item = items.CreateWithNewInstance(id, id, 100, ItemSource.Other);
            AddIngredient(world, item, slot);
            return item;
        }
        Item Combine(Item source, Item target, int required, int expected, bool reverse = false)
        {
            var from = reverse ? InputSlot : ToolSlot;
            var to = reverse ? ToolSlot : InputSlot;
            int calls = world.Persistence.Calls;
            world.Player.Stats.Set(CharacterStat.Tutoring, required - 1);
            Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, from, to));
            Assert.AreEqual(calls, world.Persistence.Calls);
            Assert.AreSame(source, bag.Content[from.Instance]);
            Assert.AreSame(target, bag.Content[to.Instance]);
            world.Player.Stats.Set(CharacterStat.Tutoring, required);
            Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, from, to));
            Assert.AreEqual(calls + 1, world.Persistence.Calls);
            Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[source.InstanceId].ContainerType);
            Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[target.InstanceId].ContainerType);
            Item output = bag.Content.Values.Single();
            Assert.AreEqual((expected, expected, 100), (output.LowId, output.HighId, output.Quality));
            Assert.AreEqual(100, world.Persistence.Rows[output.InstanceId].Quality);
            return output;
        }

        Item primitive = Combine(Add(246206, ToolSlot), Add(246207, InputSlot), 250, 246208);
        Item training = Add(program, InputSlot);
        if (programFirst)
            Combine(training, primitive, 300, result, reverse: true);
        else
            Combine(primitive, training, 300, result);
    }

    [TestMethod]
    public void CrumblingFuneralUrnConsumesLiensEnergyAndMintsOneUrnWithTenCharges()
    {
        using var world = new InventoryActionTests.World();
        var (service, items) = LoadRecipeService(world);
        Item energy = items.CreateWithNewInstance(204766, 204766, 1, ItemSource.Other);
        Item urn = items.CreateWithNewInstance(204708, 204708, 1, ItemSource.Other);
        Item concentrated = items.CreateWithNewInstance(206751, 206751, 1, ItemSource.Other);
        AddIngredient(world, energy, ToolSlot);
        AddIngredient(world, urn, InputSlot);
        AddIngredient(world, concentrated, NextInputSlot);
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, NextInputSlot, InputSlot));
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, InputSlot, ToolSlot));
        Assert.AreEqual(0, world.Persistence.Calls);

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
        Assert.AreEqual(1, world.Persistence.Calls);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[energy.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[urn.InstanceId].ContainerType);
        Container bag = world.Player.Inventory.Inventory;
        Assert.HasCount(2, bag.Content);
        Assert.AreSame(concentrated, bag.Content[NextInputSlot.Instance]);
        Item result = bag.Content[ToolSlot.Instance];
        Assert.AreEqual((204709, 204709, 1, 10), (result.LowId, result.HighId, result.Quality, result.StackCount));
        Assert.AreEqual(10, world.Persistence.Rows[result.InstanceId].StackCount);
        TemplateActionMessage announced = world.Session.Messages.OfType<TemplateActionMessage>().Single();
        Assert.AreEqual((204709, 204709, 10), (announced.ItemLowId, announced.ItemHighId, announced.Count));
    }

    static (TradeskillService Service, ItemBuilder Items) LoadRecipeService(InventoryActionTests.World world)
    {
        string? candidate = Environment.GetEnvironmentVariable("AO_REBIRTH_TRADESKILL_CANDIDATE_ROOT");
        string? gameData = Environment.GetEnvironmentVariable("AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT");
        if (string.IsNullOrEmpty(gameData))
            Assert.Inconclusive("Select the canonical item root.");

        var logger = new StubLogger();
        var data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: gameData!);
        var templates = new ItemTemplateCatalog(data, logger);
        var items = new ItemBuilder(templates, world.Ids, logger);
        var catalog = TradeskillCatalog.Load(candidate ?? gameData!, templateExists: id => templates.TryGet(id, out _));
        return (new TradeskillService(catalog, world.Actions, items, templates, logger), items);
    }

    [TestMethod]
    public void Candidate_builds_a_nano_through_all_seven_preparation_and_coding_operations()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AO_REBIRTH_TRADESKILL_CANDIDATE_ROOT")))
            Assert.Inconclusive("Select the reviewed candidate catalog root.");
        using var world = new InventoryActionTests.World();
        var (service, items) = LoadRecipeService(world);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, 225);
        world.Player.Stats.Set(CharacterStat.ElectricalEngineering, 225);
        world.Player.Stats.Set(CharacterStat.QuantumFT, 225);
        world.Player.Stats.Set(CharacterStat.NanoProgramming, 235);
        world.Player.Stats.Set(CharacterStat.ComputerLiteracy, 200);

        Container inventory = world.Player.Inventory.Inventory;
        int nextSlot = ToolSlot.Instance;
        Item Seed(int low, int high, int ql)
        {
            Identity slot = new() { Type = IdentityType.Inventory, Instance = nextSlot++ };
            Item item = items.CreateWithNewInstance(low, high, ql, ItemSource.Other);
            AddIngredient(world, item, slot);
            return item;
        }

        Identity Slot(Item input) => new()
        {
            Type = IdentityType.Inventory,
            Instance = inventory.Content.Single(pair => pair.Value == input).Key
        };

        Item Apply(Item source, Item target, int output, bool keepSource, int expectedQl = 50, int? high = null)
        {
            int previous = world.Persistence.Calls;
            Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, Slot(source), Slot(target)),
                $"combine {source.LowId} + {target.LowId}");
            Assert.AreEqual(previous + 1, world.Persistence.Calls);
            Assert.AreEqual(keepSource, inventory.Content.Values.Contains(source));
            Assert.IsFalse(inventory.Content.Values.Contains(target));
            Item result = inventory.Content.Values.Single(item => item.LowId == output && item.HighId == (high ?? output));
            Assert.AreEqual(expectedQl, result.Quality);
            Assert.AreEqual(expectedQl, world.Persistence.Rows[result.InstanceId].Quality);
            return result;
        }

        Item rock = Seed(150274, 150273, 50);
        // At QL 50 the ore uses the 1–100 pair and the PSI crystal uses the 1–50 pair.
        Item ore = Apply(Seed(150276, 150276, 50), rock, 144770, keepSource: true, high: 144767);
        Item pure = Apply(Seed(149814, 149814, 50), ore, 144800, keepSource: true, high: 144799);
        Item program = Apply(Seed(149818, 149818, 50), pure, 144801, keepSource: true, high: 144802);
        Item crystal = Apply(Seed(149873, 149873, 50), program, 144806, keepSource: false, high: 149827);
        Item algorithm = Apply(Seed(144792, 144791, 13), Seed(144956, 144956, 50), 144829, keepSource: false);
        Item emitter = Apply(Seed(144788, 144812, 25), algorithm, 145083, keepSource: false);
        Assert.AreEqual(TradeskillService.CombineOutcome.NoRecipe, service.TryCombineDrag(world.Player, Slot(crystal), Slot(emitter)));
        _ = Apply(emitter, crystal, 29369, keepSource: false);
        Assert.AreEqual(7, world.Persistence.Calls);

        Item robotAlgorithm = Apply(Seed(149838, 149838, 25), Seed(155533, 155533, 30),
            155534, keepSource: false, expectedQl: 30);
        _ = Apply(Seed(149863, 149863, 25), robotAlgorithm, 155544, keepSource: false, expectedQl: 30);
        Assert.AreEqual(9, world.Persistence.Calls);
    }

    static (TradeskillService Service, Item Tool, Item Input) Prepare(
        InventoryActionTests.World world, int inputId, int quality, int engineering, int agility)
    {
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, engineering);
        world.Player.Stats.Set(CharacterStat.Agility, agility);
        Item tool = TestWorld.CreateItem(lowId: CutterId, highId: CutterId, quality: 10, instanceId: 1);
        Item input = TestWorld.CreateItem(lowId: inputId, highId: inputId, quality: quality, instanceId: 2);
        AddIngredient(world, tool, ToolSlot);
        AddIngredient(world, input, InputSlot);

        var templates = new StubCatalog().Add(CutPearlLowId, 1).Add(CutPearlHighId, 200);
        var logger = new StubLogger();
        var builder = new ItemBuilder(templates, world.Ids, logger);
        return (new TradeskillService(LoadAuthoritativeCatalog(), world.Actions, builder, templates, logger), tool, input);
    }

    static TradeskillCatalog LoadAuthoritativeCatalog()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_TRADESKILL_CANDIDATE_ROOT")
            ?? Environment.GetEnvironmentVariable("AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT");
        if (string.IsNullOrEmpty(root))
            Assert.Inconclusive("The authoritative catalog staging root was not selected.");
        Assert.IsTrue(Path.IsPathFullyQualified(root!));
        Assert.IsTrue(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataPaths.OverrideEnvironmentVariableName)));
        return TradeskillCatalog.Load(root!);
    }

    [TestMethod]
    public void ChristmasRecipePairsConsumeOnlyTheirDocumentedInputs()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_CHRISTMAS_GAMEDATA_PATH");
        if (string.IsNullOrWhiteSpace(root))
            Assert.Inconclusive("Select the canonical Christmas dataset.");
        var logger = new StubLogger();
        var templates = new ItemTemplateCatalog(new StubGameData(HashItemCatalog.Parse("{}"), rootPath: root!), logger);
        var catalog = TradeskillCatalog.Load(root!, templateExists: id => templates.TryGet(id, out _));
        (int Source, int Target, int Result)[] recipes =
        [
            (245649,245609,245611),
            (274122,274121,274137), (274137,274130,274140), (274126,274140,274116),
            (274123,274121,274138), (274138,274130,274141), (274126,274141,274118),
            (274124,274121,274139), (274139,274130,274142), (274126,274142,274120),
            (150922,294048,294413), (150922,294413,294048),
            (296604,296603,296666), (296605,296666,296658), (296606,296658,296659),
            (296608,296659,296660), (296607,296660,296661), (296610,296661,296611), (296609,296661,296612),
            (284972,284636,284973), (284973,284720,284974), (284974,284721,284975), (284975,284722,284976),
            (284976,284739,284977), (284977,284742,284978), (284978,284776,284979), (284979,284780,284980),
            (150922,294520,294519), (150922,294519,294520), (150922,284642,290968), (150922,290968,284642),
            (150922,294039,294038), (150922,294038,294039), (150922,289596,290970), (150922,290970,289596),
            (150922,290969,289234), (294130,294126,294127),
            (150922,294040,294041), (150922,294041,294040), (150922,289234,290969),
            (150922,294521,294669), (150922,294669,294521), (150922,294192,294669), (150922,294438,294192),
            (150922,284980,284981), (150922,284981,284982), (150922,284982,284983), (150922,284983,284999),
            (150922,284999,285000), (150922,285000,284985), (150922,284985,284986), (150922,284986,284980)
        ];
        Assert.AreEqual(52, recipes.Select(r => (r.Source, r.Target)).Distinct().Count());
        foreach (var (source, target, result) in recipes)
        {
            string pair = $"{source}>{target}";
            bool retainSource = source is 150922 or 274122 or 274123 or 274124;
            bool retainTarget = target == 274130;
            Assert.IsTrue(catalog.TryMatch(source, source, target, target, out var row, out bool swapped), pair);
            Assert.IsFalse(swapped, pair);
            Assert.AreEqual(0, row.Skills.Count, pair);
            Assert.AreEqual((!retainSource, !retainTarget), (row.ConsumeSource, row.ConsumeTarget), pair);
            Assert.AreEqual(TradeskillResultQl.Fixed, row.ResultQl, pair);
            Assert.AreEqual(1, row.FixedQl, pair);
            using var world = new InventoryActionTests.World();
            var items = new ItemBuilder(templates, world.Ids, logger);
            var service = new TradeskillService(catalog, world.Actions, items, templates, logger);
            var tool = items.CreateWithNewInstance(source, source, templates.Require(source).Quality, ItemSource.Other);
            var input = items.CreateWithNewInstance(target, target, 1, ItemSource.Other);
            AddIngredient(world, tool, ToolSlot);
            AddIngredient(world, input, InputSlot);
            if (target == 294040)
            {
                world.Persistence.Failure = new InvalidOperationException("Reject the holiday conversion before commit.");
                Assert.AreEqual(TradeskillService.CombineOutcome.Refused, service.TryCombineDrag(world.Player, ToolSlot, InputSlot));
                AssertInputsUnchanged(world, tool, input);
                world.Persistence.Failure = null;
            }
            int previousCalls = world.Persistence.Calls;
            Assert.AreEqual(TradeskillService.CombineOutcome.Combined, service.TryCombineDrag(world.Player, ToolSlot, InputSlot),
                pair);
            var content = world.Player.Inventory.Inventory.Content;
            var output = content.Values.Single(item => item.LowId == result);
            Assert.AreEqual((result, 1, 1), (output.HighId, output.Quality, output.StackCount), pair);
            Assert.AreEqual(retainSource, content.Values.Contains(tool), pair);
            Assert.AreEqual(retainTarget, content.Values.Contains(input), pair);
            Assert.AreEqual(retainSource || retainTarget ? 2 : 1, content.Count, pair);
            Assert.AreEqual(previousCalls + 1, world.Persistence.Calls, pair);
            Assert.AreEqual(1, world.Persistence.Rows[output.InstanceId].Quality, pair);
            foreach (var item in new[] { tool, input })
                Assert.AreEqual((int)(content.Values.Contains(item) ? IdentityType.Inventory : IdentityType.None),
                    world.Persistence.Rows[item.InstanceId].ContainerType, pair);
        }

        using var invalid = new InventoryActionTests.World();
        var combine = new TradeskillService(catalog, invalid.Actions, new ItemBuilder(templates, invalid.Ids, logger), templates, logger);
        var driver = TestWorld.CreateItem(150922, 150922, 10, instanceId: 1010);
        var malformed = TestWorld.CreateItem(294040, 294040, 2, instanceId: 1011);
        AddIngredient(invalid, driver, ToolSlot);
        AddIngredient(invalid, malformed, InputSlot);
        Assert.AreEqual(TradeskillService.CombineOutcome.Refused, combine.TryCombineDrag(invalid.Player, ToolSlot, InputSlot));
        Assert.AreEqual(0, invalid.Persistence.Calls);
        AssertInputsUnchanged(invalid, driver, malformed);
    }

    static void AddIngredient(InventoryActionTests.World world, Item item, Identity slot)
    {
        Container inventory = world.Player.Inventory.Inventory;
        Assert.IsTrue(inventory.Add(slot.Instance, item));
        world.Persistence.Rows.Add(item.InstanceId, item.ToRecord(inventory.Identity, slot.Instance, item.StackCount));
        item.IsPersisted = true;
    }

    static void AssertInputsUnchanged(InventoryActionTests.World world, Item tool, Item input)
    {
        Container inventory = world.Player.Inventory.Inventory;
        Assert.AreEqual(2, inventory.Content.Count);
        Assert.AreSame(tool, inventory.Content[ToolSlot.Instance]);
        Assert.AreSame(input, inventory.Content[InputSlot.Instance]);
        Assert.AreEqual(2, world.Persistence.Rows.Count);
        Assert.AreEqual((int)IdentityType.Inventory, world.Persistence.Rows[tool.InstanceId].ContainerType);
        Assert.AreEqual((int)IdentityType.Inventory, world.Persistence.Rows[input.InstanceId].ContainerType);
        Assert.AreEqual(0, world.Session.Messages.OfType<TemplateActionMessage>().Count());
    }
}
