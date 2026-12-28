namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class LabDirectorLootTests
{
    [TestMethod]
    public void GuaranteedDirectorRollMintsOneSealedOrderFromAllThreePaperworkFamilies()
    {
        var data = RequirementMaskTests.Data;
        var templates = RequirementMaskTests.Catalog;
        var minter = new HashItemMinter(data, templates, new StubItemBuilder());
        Assert.IsTrue(data.TryResolveMobTemplate("LADI", 80, out var director));
        var row = director.ItemTable.Single(entry => entry.Hash == "ARMIFG");
        Assert.AreEqual(100d, (double)row.Chance);
        Assert.AreEqual(1, row.Repeats);
        var seen = new HashSet<int>();
        var drops = new List<(int LowId, int HighId, int Quality)>();
        var random = new Random(150);
        for (int attempt = 0; attempt < 128; attempt++)
        {
            drops.Clear();
            LootableDynel.RollItemTable([row], 80, minter, Corpse.LootCapacity, 25, drops, random);
            Assert.AreEqual(1, drops.Count);
            var order = drops.Single();
            Assert.IsTrue(order.LowId is 156327 or 156329 or 156331);
            Assert.AreEqual(order.LowId + 1, order.HighId);
            Assert.AreEqual(templates.Require(order.LowId).Name, templates.Require(order.HighId).Name);
            Assert.IsTrue(order.Quality is >= 60 and <= 80);
            seen.Add(order.LowId);
        }
        Assert.AreEqual(3, seen.Count);
    }
}
