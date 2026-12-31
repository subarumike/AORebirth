namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;

public sealed partial class DeathTriggeredEncounterTests
{
    // These are control tables for the corresponding Fleet Admirals. Demonstrating a
    // multiset is attainable does not make an Admiral the General's loot source.
    [TestMethod]
    [DataRow("ARSVWE", 227)]
    [DataRow("ARRCCW", 227)]
    [DataRow("ARSYYZ", 224)]
    public void NerkoAlienBossFamiliesAllowRepeatedDrawsAndIndependentQualities(string hash, int level)
    {
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, level, out var template));
        var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), new StubLogger());
        var minter = new HashItemMinter(Data, Templates, items);
        LootTickets draws;
        (int Low, int High, int Quality)[] expected;
        switch (hash)
        {
            case "ARSVWE":
                // CSM7, RRBL twice, CBB1 including two Bracers at different QLs.
                draws = new([99, 0, 7, 0, 6, 0, 4, 0, 1, 0, 1, 1, 3, 4, 4],
                    [268, 194, 255, 276, 274, 180, 282, 225, 214]);
                expected = [(253244, 253245, 268), (253239, 253240, 194), (253166, 253167, 255),
                    (247138, 247139, 276), (247138, 247139, 274), (251243, 251254, 180),
                    (247113, 247114, 282), (251755, 251756, 225), (251755, 251756, 214)];
                break;
            case "ARRCCW":
                // Two CBMO draws, no RIMS draw, four CLB7 draws.
                draws = new([99, 0, 8, 0, 9, 99, 99, 99, 7, 0, 0, 5],
                    [280, 278, 247, 221, 250, 275]);
                expected = [(253247, 253248, 280), (253239, 253240, 278), (251224, 251225, 247),
                    (251807, 251808, 221), (251807, 251808, 250), (251218, 251219, 275)];
                break;
            case "ARSYYZ":
                // KOBC is Special and stays at QL 100 even when the roll is 224.
                draws = new([99, 0, 5, 0, 0, 0, 4, 99, 99, 4, 4, 0, 7],
                    [223, 224, 235, 183, 174, 202, 207]);
                expected = [(253154, 253155, 223), (247799, 247799, 100), (253152, 253153, 235),
                    (247113, 247114, 183), (247113, 247114, 174), (251807, 251808, 202), (251224, 251225, 207)];
                break;
            default:
                throw new ArgumentException(nameof(hash));
        }

        var drops = new List<(int Low, int High, int Quality)>();
        LootableDynel.RollItemTable(template.ItemTable, level, minter, Corpse.LootCapacity, 25, drops, draws);
        draws.AssertComplete();
        CollectionAssert.AreEquivalent(expected, drops);
        foreach (var drop in drops)
            Assert.AreEqual(1, items.CreateTemplate(drop.Low, drop.High, drop.Quality).MintStackCount);
    }

    [TestMethod]
    public void NerkoAlienWeaponEndpointsAndFixedToolQualityRemainScoped()
    {
        var minter = new HashItemMinter(Data, Templates,
            new ItemBuilder(Templates, new StubInstanceIdAllocator(), new StubLogger()));
        var drops = new List<(int Low, int High, int Quality)>();
        var draws = new LootTickets([]);
        minter.RollSpawnIds("KYCO", 165, 276, 200, drops, draws, useExactTemplateAtQuality: true);
        minter.RollSpawnIds("KYCO", 165, 276, 228, drops, draws, useExactTemplateAtQuality: true);
        minter.RollSpawnIds("KYCO", 165, 276, 200, drops, draws);
        // AMRS lacks the Special flag and requires a dedicated fixed-quality source.
        minter.RollSpawnIds("AMRS", 174, 290, 232, drops, draws);
        Assert.HasCount(3, drops);
        minter.RollSpawnIds("AMRS", 100, 100, 100, drops, draws);
        draws.AssertComplete();
        CollectionAssert.AreEqual(new[] { (254595, 254595, 200), (254595, 254596, 228),
            (254595, 254596, 200), (247099, 247099, 100) }, drops);
    }
}
