namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

[TestClass]
public sealed class TradeskillBumpTests
{
    const string Rules = """
        {
          "BumpProfiles": {"bands":{"Basis":"Source","Tiers":[{"MinQl":1,"MaxBump":0},{"MinQl":20,"MaxBump":7}]}},
          "Recipes":[
            {"Key":"combine","Source":[1],"Target":[2],"Result":{"LowId":3,"HighId":4},
             "ResultQl":"Target","AnyOrder":false,"ConsumeSource":false,"ConsumeTarget":false,
             "BumpProfile":"bands","MaxBump":5,"BumpAggregation":"Minimum",
             "Skills":[
               {"Stat":125,"Percent":50,"PerBump":5,"QlBasis":"Source","Rounding":"Ceiling"},
               {"Stat":126,"Value":20,"PerBump":10,"QlBasis":"Target","Rounding":"Ceiling"},
               {"Stat":157,"Percent":100,"QlBasis":"Target","Rounding":"Ceiling"}
             ]}
          ]
        }
        """;

    static Identity Slot(int placement) => new() { Type = IdentityType.Inventory, Instance = placement };

    [TestMethod]
    [DataRow("Minimum", 20, 75, 77)]
    [DataRow("Maximum", 20, 75, 79)]
    [DataRow("Sum", 20, 75, 80)]
    [DataRow("Sum", 19, 75, 75)]
    [DataRow("Sum", 20, 74, 0)]
    public void Bump_contributors_eligibility_bases_aggregation_and_limits_are_independent(
        string aggregation, int sourceQl, int gateSkill, int resultQl)
    {
        TradeskillCatalog catalog = TradeskillCatalog.Parse(Rules.Replace("Minimum", aggregation, StringComparison.Ordinal));
        using var world = new InventoryActionTests.World();
        Add(TestWorld.CreateItem(lowId: 1, highId: 1, quality: sourceQl, instanceId: 11), 64);
        Add(TestWorld.CreateItem(lowId: 2, highId: 2, quality: 75, instanceId: 12), 65);
        world.Player.Stats.Set(CharacterStat.MechanicalEngineering, 30);
        world.Player.Stats.Set(CharacterStat.ElectricalEngineering, 40);
        world.Player.Stats.Set(CharacterStat.QuantumFT, gateSkill);
        var templates = new StubCatalog().Add(3, 1).Add(4, 200);
        var logger = new StubLogger();
        var service = new TradeskillService(catalog, world.Actions, new ItemBuilder(templates, world.Ids, logger), templates, logger);

        TradeskillService.CombineOutcome result = service.TryCombineDrag(world.Player, Slot(64), Slot(65));
        if (resultQl == 0)
        {
            Assert.AreEqual(TradeskillService.CombineOutcome.Refused, result);
            Assert.AreEqual(0, world.Persistence.Calls);
            return;
        }

        Assert.AreEqual(TradeskillService.CombineOutcome.Combined, result);
        Assert.AreEqual(resultQl, world.Player.Inventory.Inventory.Content[66].Quality);

        void Add(Item item, int placement)
        {
            Container inventory = world.Player.Inventory.Inventory;
            Assert.IsTrue(inventory.Add(placement, item));
            world.Persistence.Rows[item.InstanceId] = item.ToRecord(inventory.Identity, placement, item.StackCount);
        }
    }

    [TestMethod]
    public void Migrated_legacy_profile_preserves_every_tier_boundary()
    {
        string? root = Environment.GetEnvironmentVariable("AO_REBIRTH_TRADESKILL_CANDIDATE_ROOT");
        if (string.IsNullOrWhiteSpace(root))
            Assert.Inconclusive("Select the migrated candidate catalog.");

        TradeskillRecipe recipe = TradeskillCatalog.Load(root!).Recipes.First(r => r.BumpProfile != null);
        foreach ((int ql, int cap) in new[] { (1, 0), (49, 0), (50, 1), (99, 1), (100, 2), (149, 2), (150, 3),
            (200, 3), (201, 4), (249, 4), (250, 5), (500, 5) })
            Assert.AreEqual(cap, recipe.LimitBumps(100, 500, ql), $"Target QL {ql}");
    }

    [TestMethod]
    public void Loader_rejects_unknown_profiles_unsorted_tiers_and_obsolete_rules()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(
            Rules.Replace("\"BumpProfile\":\"bands\"", "\"BumpProfile\":\"unknown\"", StringComparison.Ordinal)));
        Assert.ThrowsExactly<InvalidDataException>(() => TradeskillCatalog.Parse(
            Rules.Replace("\"MinQl\":20", "\"MinQl\":1", StringComparison.Ordinal)));
        Assert.ThrowsExactly<JsonException>(() => TradeskillCatalog.Parse(
            Rules.Replace("\"MaxBump\":5", "\"QlRangePercent\":1", StringComparison.Ordinal)));
    }
}
