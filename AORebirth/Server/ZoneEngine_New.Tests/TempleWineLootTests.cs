namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class TempleWineLootTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger(), null,
        AORebirth.Core.GameData.GameDataPaths.ResolveRuntimeRoot()));
    static readonly Lazy<ItemTemplateCatalog> Items = new(() => new ItemTemplateCatalog(Data.Value, new StubLogger()));

    [TestMethod]
    public void RedBerryWineUsesItsOwnQualityOnEveryConfiguredTempleCorpse()
    {
        var data = Data.Value;
        var minter = new HashItemMinter(data, Items.Value, new StubItemBuilder());
        var random = new Random(117);
        var drops = new List<(int LowId, int HighId, int Quality)>();
        foreach (var (hash, first, last) in new[]
        {
            ("CSTE", 26, 28), ("TRRN", 58, 60), ("WIDO", 48, 50), ("WIRE", 35, 36),
            ("WITI", 48, 50), ("WIYA", 55, 57), ("WIYE", 35, 36)
        })
        for (int level = first; level <= last; level++)
        {
            string source = $"{hash} level {level}";
            Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template), source);
            var wine = template.ItemTable.Single(row => row.Hash == "445T");
            Assert.AreEqual(100, wine.Chance, source);
            Assert.AreEqual(1, wine.Repeats, source);
            drops.Clear();
            LootableDynel.RollItemTable(template.ItemTable, level, minter, 30, 25, drops, random);
            Assert.AreEqual(1, drops.Count(drop => drop == (275083, 275083, 1)), source);
        }

        // The corpse-only override must not broaden ordinary item rolls.
        drops.Clear();
        minter.RollSpawnIds("445T", 35, drops);
        Assert.AreEqual(0, drops.Count);
    }
}
