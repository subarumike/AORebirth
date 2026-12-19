namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
[DoNotParallelize]
public sealed class AdonisSlitherLootTests
{
    const int SampleSize = 250_000;
    const int Seed = 154873;
    static readonly int[] ShiverAndShake = [242761, 232198, 232199, 232200, 242762, 232207, 232208, 232209];

    [TestMethod]
    [DataRow(4873, "SLIT", 190, true)]
    [DataRow(4873, "NPSL", 195, true)]
    [DataRow(4873, "IDSL", 195, true)]
    [DataRow(4873, "BMSL", 195, true)]
    [DataRow(4873, "CYST", 195, true)]
    [DataRow(4873, "UNXE", 195, true)]
    [DataRow(4873, "MXJJ", 195, true)]
    [DataRow(4873, "NPSL", 192, false)]
    [DataRow(4873, "UNXE", 190, false)]
    [DataRow(4872, "MSOD", 210, true)]
    public void UnderwaterSlithersExcludeForeignRewardsAndKeepTheirPatternRolls(int playfield, string hash, int level, bool placed)
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false, playfield, catalog, items);
        var point = world.Points.First(p => p.HashText == hash);
        if (placed)
        {
            Assert.AreEqual(level, point.Source.MinLevel);
            Assert.AreEqual(level, point.Source.MaxLevel);
        }
        Assert.IsTrue(world.Data.TryResolveMobTemplate(hash, level, out var template));
        var pos = point.Source.Position;
        var npc = world.Spawns.SpawnMob(template, new(pos[0], pos[1], pos[2]),
            level: level, spawnHash: hash, attachDefaultBrain: false);
        var minter = new HashItemMinter(world.Data, catalog, items);
        var equipment = npc.Equipment.Content.Values.ToArray();
        var prior = world.Data.LoadedHashItems;
        var rng = new Random(Seed);
        var drops = new List<LootableDynel.RolledLoot>(Corpse.LootCapacity);
        var counts = new Dictionary<int, (int Kills, int Copies, int Max, int MinQl, int MaxQl)>();
        var onCorpse = new Dictionary<int, (int Copies, int MinQl, int MaxQl)>();
        var sizes = new int[Corpse.LootCapacity + 1];
        var prohibited = new int[3];
        int stilettoKills = 0;
        try
        {
            world.Data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(world.Data.HashItemsPath), new Random(Seed + 1)));
            for (int kill = 0; kill < SampleSize; kill++)
            {
                drops.Clear();
                onCorpse.Clear();
                LootableDynel.RollLoot(template.ItemTable, npc.CarriedLoot, equipment, npc.SharesEquipmentLootQuality,
                    level, minter, Corpse.LootCapacity, 25, drops, rng);
                sizes[drops.Count]++;

                int found = 0;
                bool stiletto = false;
                foreach (var item in drops)
                {
                    if (onCorpse.TryGetValue(item.LowId, out var existing))
                        onCorpse[item.LowId] = (existing.Copies + 1, Math.Min(existing.MinQl, item.Quality), Math.Max(existing.MaxQl, item.Quality));
                    else
                        onCorpse[item.LowId] = (1, item.Quality, item.Quality);

                    int bit = Prohibited(catalog.Require(item.LowId).Name);
                    if (bit != 0)
                        found |= bit;
                    if (item.LowId is 245605 or 245606 or 245607)
                        stiletto = true;
                }
                for (int i = 0; i < prohibited.Length; i++)
                    if ((found & (1 << i)) != 0)
                        prohibited[i]++;
                if (stiletto)
                    stilettoKills++;

                foreach (var (id, result) in onCorpse)
                {
                    if (counts.TryGetValue(id, out var total))
                        counts[id] = (total.Kills + 1, total.Copies + result.Copies, Math.Max(total.Max, result.Copies),
                            Math.Min(total.MinQl, result.MinQl), Math.Max(total.MaxQl, result.MaxQl));
                    else
                        counts[id] = (1, result.Copies, result.Copies, result.MinQl, result.MaxQl);
                }
            }
        }
        finally
        {
            world.Data.InstallHashItems(prior);
        }

        Console.WriteLine($"ADONIS015_ROLL {playfield}/{hash}/{level} kills={SampleSize} " +
            $"sheet={prohibited[0]} bolts={prohibited[1]} boon={prohibited[2]} stiletto={stilettoKills} sizes={string.Join(",", sizes)}");
        foreach (var (id, result) in counts.OrderBy(pair => pair.Key))
            Console.WriteLine($"ADONIS015_ITEM {hash}/{level} id={id} kills={result.Kills} copies={result.Copies} " +
                $"max={result.Max} ql={result.MinQl}-{result.MaxQl} name={catalog.Require(id).Name}");

        if (playfield == 4872)
        {
            Assert.IsTrue(prohibited.All(hits => hits > 0), "The Adonis Heckler retains the shared reward sources.");
            return;
        }
        CollectionAssert.AreEqual(new[] { 0, 0, 0 }, prohibited);
        CollectionAssert.IsSubsetOf(ShiverAndShake, counts.Keys.ToArray());
        if (hash == "NPSL")
        {
            Assert.IsTrue(stilettoKills is >= 1_035 and <= 1_465, "Nippy's effective Stiletto chance remains 0.5%.");
            Assert.IsTrue(counts.Where(pair => pair.Key is 245605 or 245606 or 245607).All(pair => pair.Value.Max == 1));
        }
    }

    static int Prohibited(string name)
    {
        if (name == "Sheet of Perennium")
            return 1;
        if (name == "Perennium Bolts")
            return 2;
        return name.Contains("Boon of Ergo", StringComparison.Ordinal) ? 4 : 0;
    }
}
