namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class AnvianLootTests
{
    [TestMethod]
    public void AnvianBandsMintArmorAndAccessoriesThroughTheCorpseRoller()
    {
        string root = Environment.GetEnvironmentVariable("AO_REBIRTH_RUNTIME_CATALOG_VALIDATION_ROOT")
            ?? AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot();
        var data = new GameDataStore(new StubLogger(), null, root);
        var catalog = new ItemTemplateCatalog(data, new StubLogger());
        var minter = new HashItemMinter(data, catalog, new StubItemBuilder());
        var bands = new (string Hash, int[] Levels)[]
        {
            ("AV01", [91, 93, 95]), ("AV02", [124, 125, 127]),
            ("AV03", [128, 130, 132]), ("AV04", [151, 153, 154, 155, 156]),
            ("AV05", [161, 163, 166]), ("AV06", [171, 173, 176]),
            ("AV07", [180, 182, 185]), ("AV08", [199, 200]),
            ("ANVI", [140, 150, 151, 153, 156, 160])
        };
        foreach (var (hash, levels) in bands)
        foreach (int level in levels)
        {
            string label = $"{hash} level {level}";
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template), label);
            var table = template.ItemTable;
            foreach (var (key, chance) in new[] { ("MOPA", 11), ("YAQK", 10), ("GFD1", level >= 199 ? 15 : 10) })
            {
                var row = table.SingleOrDefault(entry => entry.Hash == key);
                Assert.IsNotNull(row, $"{label} missing {key} in {root}");
                Assert.AreEqual(chance, row.Chance, label);
                Assert.AreEqual(100, row.ChanceOutOf);
                Assert.AreEqual(1, row.Repeats);
                Assert.AreEqual(25, row.LevelMod);
            }

            var seen = new HashSet<int>();
            var drops = new List<(int LowId, int HighId, int Quality)>();
            var rng = new Random(207);
            for (int attempt = 0; attempt < 1500; attempt++)
            {
                drops.Clear();
                LootableDynel.RollItemTable(table, level, minter, 30, 25, drops, rng);
                foreach (var drop in drops)
                    seen.Add(drop.LowId);
            }
            foreach (int id in new[] { 268884, 268886, 268888, 268890, 268892, 268894, 269184, 269188, 269190 })
                Assert.IsTrue(seen.Contains(id), $"{label} never produced {id}");
        }
    }
}
