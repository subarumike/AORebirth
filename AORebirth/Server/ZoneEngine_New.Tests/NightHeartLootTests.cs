namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;

[TestClass]
[DoNotParallelize]
public sealed partial class NightHeartLootTests
{
    const int SampleSize = 250_000;
    static GameDataStore Data => RequirementMaskTests.Data;

    [TestMethod]
    public void ProductionLootRollGivesTenDifferentSymbiantsAndRetainsTheRewardRoll()
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(Data.RootPath, false, 4389, catalog, items);
        var point = world.Points.Single(p => p.HashText == "THNI");
        Assert.IsTrue(world.Data.TryResolveMobTemplate("THNI", point.Source.MinLevel, out var template));
        var position = point.Source.Position;
        var npc = world.Spawns.SpawnMob(template, new(position[0], position[1], position[2]),
            level: point.Source.MinLevel, spawnHash: "THNI", attachDefaultBrain: false);
        var minter = new HashItemMinter(world.Data, catalog, items);
        var equipment = npc.Equipment.Content.Values.ToArray();
        var prior = world.Data.LoadedHashItems;
        var rng = new Random(1304389);
        var drops = new List<LootableDynel.RolledLoot>(Corpse.LootCapacity);
        var expected = catalog.Templates.Where(item => item.Quality is >= 210 and <= 300
            && Regex.IsMatch(item.Name, @"^\w+ .+ Symbiant, (Artillery|Control|Extermination|Infantry|Support) Unit Aban$"))
            .ToDictionary(item => item.Id, item => item.Quality);
        var symbiants = new Dictionary<int, int>();
        var rewards = new Dictionary<int, int>();
        var distinct = new HashSet<int>();
        var histogram = new int[Corpse.LootCapacity + 1];
        int duplicates = 0, rewardErrors = 0, maximumSlots = 0;
        try
        {
            world.Data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(world.Data.HashItemsPath), new Random(1304329)));
            Assert.IsTrue(npc.CarriedLoot is not { Count: > 0 });
            for (int i = 0; i < SampleSize; i++)
            {
                drops.Clear();
                distinct.Clear();
                LootableDynel.RollLoot(template.ItemTable, npc.CarriedLoot, equipment, npc.SharesEquipmentLootQuality,
                    point.Source.MinLevel, minter, Corpse.LootCapacity, 25, drops, rng);

                int count = 0, primary = 0;
                foreach (var item in drops)
                {
                    string name = catalog.Require(item.LowId).Name;
                    if (name.Contains(" Symbiant,", StringComparison.Ordinal))
                    {
                        count++;
                        if (item.LowId != item.HighId || !expected.TryGetValue(item.LowId, out int ql) || ql != item.Quality)
                            Assert.Fail($"Unexpected symbiant {item.LowId}/{item.HighId} at QL {item.Quality}.");
                        if (!distinct.Add(item.LowId))
                            duplicates++;
                        symbiants[item.LowId] = symbiants.GetValueOrDefault(item.LowId) + 1;
                    }
                    else
                    {
                        if (name.StartsWith("Maar's ", StringComparison.Ordinal)
                            || name is "Notum Seed" or "Novictum Seed")
                            primary++;
                        rewards[item.LowId] = rewards.GetValueOrDefault(item.LowId) + 1;
                    }
                }
                if (primary != 1)
                    rewardErrors++;
                maximumSlots = Math.Max(maximumSlots, drops.Count);
                histogram[count]++;
            }
        }
        finally
        {
            world.Data.InstallHashItems(prior);
        }

        Console.WriteLine($"NIGHT_HEART_ROLL {SampleSize} duplicates={duplicates} rewardErrors={rewardErrors} max={maximumSlots} "
            + $"symbiants={string.Join(",", histogram)}");
        foreach (var (id, count) in symbiants.OrderBy(row => row.Key))
            Console.WriteLine($"NIGHT_HEART_SYMB {id} {count}");
        foreach (var (id, count) in rewards.OrderBy(row => row.Key))
            Console.WriteLine($"NIGHT_HEART_OTHER {id} {count}");
        Assert.AreEqual(SampleSize, histogram[10]);
        Assert.AreEqual(0, duplicates);
        Assert.AreEqual(0, rewardErrors);
        Assert.HasCount(323, expected);
        CollectionAssert.AreEquivalent(expected.Keys.ToArray(), symbiants.Keys.ToArray());
        double probability = 10d / expected.Count;
        double tolerance = 7 * Math.Sqrt(probability * (1 - probability) / SampleSize);
        foreach (var (id, count) in symbiants)
            Assert.IsTrue(Math.Abs((double)count / SampleSize - probability) <= tolerance, $"Unequal draw probability for {id}: {count}.");
        foreach (int id in new[] { 244988, 244989, 244990, 246817, 246818 })
            Assert.IsTrue(Math.Abs(rewards[id] - SampleSize * 0.2) < 1_500, $"Changed primary reward roll for {id}.");
    }

    [TestMethod]
    [DataRow("""{"Chance":100,"Repeats":2,"DistinctItems":[{"TemplateId":235663,"Weight":1}]}""")]
    [DataRow("""{"Chance":100,"Repeats":1,"DistinctItems":[]}""")]
    [DataRow("""{"Chance":50,"Repeats":1,"DistinctItems":[{"TemplateId":235663,"Weight":1}]}""")]
    [DataRow("""{"Chance":100,"Repeats":1,"DistinctItems":[{"TemplateId":235663,"Weight":0}]}""")]
    [DataRow("""{"Chance":100,"Repeats":1,"DistinctItems":[{"TemplateId":235663,"Weight":1},{"TemplateId":235663,"Weight":2}]}""")]
    [DataRow("""{"Chance":100,"Repeats":1,"DistinctItems":[{"TemplateId":235663,"Weight":1}]},{"Chance":100,"Repeats":1,"DistinctItems":[{"TemplateId":235663,"Weight":2}]}""")]
    [DataRow("""{"Chance":100,"Repeats":1,"Hash":"ULLT","DistinctItems":[{"TemplateId":235663,"Weight":1}]}""")]
    public void CatalogRejectsInvalidDistinctLootPolicies(string rows)
        => Assert.ThrowsExactly<System.Text.Json.JsonException>(() => ParseLoot(rows));

    [TestMethod]
    public void CatalogRejectsUnknownDistinctLootItemTemplates()
    {
        var catalog = ParseLoot("""{"Chance":100,"Repeats":1,"DistinctItems":[{"TemplateId":2147483647,"Weight":1}]}""");
        Assert.ThrowsExactly<InvalidDataException>(() => catalog.ValidateDistinctLootReferences(RequirementMaskTests.Catalog));
        Data.LoadedNpcTemplates.ValidateDistinctLootReferences(RequirementMaskTests.Catalog);
    }

    static NpcTemplateCatalog ParseLoot(string rows)
        => NpcTemplateCatalog.Parse("{\"LOOT\":{\"Templates\":[{\"Level\":1,\"LootTable\":[" + rows + "]}]}}");

    [TestMethod]
    public void FixedAllocationHonorsWeightsAndReservesSpaceAndExactIdentities()
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        var minter = new HashItemMinter(Data, catalog, items);
        const int weighted = 235507, other = 236200, carriedId = 246817;
        var table = new List<MobItemTableEntry>
        {
            new() { Hash = "ULLT", Chance = 100, Repeats = 1 },
            new() { Hash = "ARFQAQ", Chance = 100, Repeats = 1 },
            new() { Chance = 100, Repeats = 1, DistinctItems = [new(weighted, 3), new(other, 1)] }
        };
        Item duplicate = items.CreateWithNewInstance(weighted, weighted, 250, ItemSource.Loot);
        Item[] carried = [duplicate, .. Enumerable.Range(0, 20).Select(_ =>
            items.CreateWithNewInstance(carriedId, carriedId, 1, ItemSource.Loot))];
        var rolls = new List<LootableDynel.RolledLoot>();
        LootableDynel.RollLoot(table, carried, null, false, 285, minter, Corpse.LootCapacity, 25, rolls, new WeightedTicket(2));
        Assert.HasCount(Corpse.LootCapacity, rolls);
        Assert.HasCount(1, rolls.Where(item => item.LowId == weighted && item.HighId == weighted));
        Assert.IsNull(rolls[0].Carried);
        Assert.IsNull(rolls[1].Carried, "The independent legacy reward must retain its slot.");

        var shortContainer = new List<(int, int, int)>();
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            LootableDynel.RollItemTable(table, 285, minter, 0, 25, shortContainer, new WeightedTicket(3)));
        Assert.IsEmpty(shortContainer);
        LootableDynel.RollItemTable(table, 285, minter, 1, 25, shortContainer, new WeightedTicket(3));
        Assert.AreEqual((other, other, 300), shortContainer.Single());
    }

    sealed class WeightedTicket(long ticket) : Random
    {
        public override long NextInt64(long maxValue)
        {
            Assert.AreEqual(4L, maxValue);
            return ticket;
        }
    }
}
