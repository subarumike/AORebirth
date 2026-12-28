namespace ZoneEngine_New.Tests;

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.GameData;

[TestClass]
[DoNotParallelize]
public sealed class IpsNanoStockTests
{
    [TestMethod]
    [DataRow(4575, "Bureaucrat of IPS", "BULV")]
    [DataRow(4575, "Doctor of IPS", "DOLE")]
    [DataRow(4575, "Engineer of IPS", "ENLV")]
    [DataRow(4575, "Martial Artist of IPS", "MAAI")]
    [DataRow(4575, "Meta-Physicist of IPS", "MELV")]
    [DataRow(4575, "Nano-Technician of IPS", "NALV")]
    [DataRow(4575, "Trader of IPS", "TRLV")]
    [DataRow(4576, "Agent of IPS", "ANLV")]
    [DataRow(4577, "Agent of IPS", "AELL")]
    public void AuthoredFixedQualityCrystalsAppearExactlyOnce(int field, string name, string hash)
    {
        using var world = new ShadowlandsVendorAmmoTests.MerchantWorld(field, 0);
        var npc = world.Vendor(name);
        var line = npc.Shop!.Template.ShopInventory.Single(row => row.Hash == hash);
        var leaves = new List<HashInstance>();
        RequirementMaskTests.Data.CollectHashLeafInstances(hash, leaves);
        Assert.IsTrue(leaves.Count > 0);
        world.Open(npc);
        foreach (var leaf in leaves)
        {
            int id = leaf.TemplateIds.Single();
            var template = world.Templates.Require(id);
            Assert.IsTrue(template.Quality >= line.MinQl && template.Quality <= line.MaxQl);
            var slot = world.Slots.Single(row => row.ItemLowId == id);
            Assert.AreEqual(id, slot.ItemHighId);
            Assert.AreEqual(template.Quality, slot.Quality);
        }
    }
}
