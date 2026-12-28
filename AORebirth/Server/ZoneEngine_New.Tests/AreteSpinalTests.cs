namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class AreteSpinalTests
{
    [TestMethod]
    [DataRow("YODE", 10)]
    [DataRow("YODE", 11)]
    [DataRow("YODE", 12)]
    [DataRow("YODE", 13)]
    [DataRow("FDQO", 1)]
    public void LeetCanDropTheSpinalSectionForAntoniosBoneCrossGuard(string hash, int level)
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        Assert.AreEqual("Spinal Section", catalog.Require(248323).Name);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var leet));
        // Compatibility rate: the Shuttleport Leet rolls BLLL at 80% with two children.
        // Only the Spinal Section is documented for Arete. Do not add the other child.
        if (hash == "YODE")
        {
            var row = leet.ItemTable.Single(entry => entry.Hash == "SISC");
            Assert.AreEqual(40, row.Chance);
            Assert.AreEqual(1, row.Repeats);
            Assert.AreEqual(1, row.FixedQuality);
        }
        var minter = new HashItemMinter(data, catalog, new StubItemBuilder());
        var drops = new List<(int LowId, int HighId, int Quality)>();
        var random = new Random(218);
        for (int i = 0; i < 128; i++)
        {
            drops.Clear();
            LootableDynel.RollItemTable(leet.ItemTable, level, minter, 30, 25, drops, random);
            if (drops.Contains((248323, 248323, 1)))
                return;
        }
        Assert.Fail($"{hash} at level {level} never produced a QL 1 Spinal Section.");
    }
}
