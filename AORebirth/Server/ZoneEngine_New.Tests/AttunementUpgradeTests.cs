namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Inventory;

[TestClass]
[DoNotParallelize]
public sealed class AttunementUpgradeTests
{
    [TestMethod]
    [DataRow(269401, 269402, 150, 3213)]
    [DataRow(269402, 269403, 200, 3214)]
    [DataRow(269406, 269404, 150, 3216)]
    [DataRow(269404, 269405, 200, 3217)]
    [DataRow(269407, 269408, 150, 3210)]
    [DataRow(269408, 269409, 200, 3211)]
    [DataRow(269412, 269410, 150, 3207)]
    [DataRow(269410, 269411, 200, 3208)]
    [DataRow(269415, 269413, 150, 3204)]
    [DataRow(269413, 269414, 200, 3205)]
    [DataRow(269418, 269416, 150, 3201)]
    [DataRow(269416, 269417, 200, 3202)]
    [DataRow(293693, 293699, 150, 0)]
    [DataRow(293699, 293701, 200, 0)]
    public void UpgradePreservesNativeGatesAndCommitsOneReplacement(int id, int next, int level, int perk)
    {
        using var s = new ChristmasInteractionTests.Scene();
        var source = s.Items.CreateWithNewInstance(id, id, 100, ItemSource.Other);
        source.IsPersisted = true;
        Assert.IsTrue(s.Main.Add(64, source));
        s.Player.Stats.Set(CharacterStat.Level, level);
        if (perk != 0)
        {
            // The native grant still requires this specific rank. An ordinary player meets it
            // through the global policy without training or persisting a character perk.
            Assert.IsFalse(s.Player.TrainedPerks.Contains(perk));
            Assert.IsFalse(source.Definition.MeetsActionRequirements(stat => s.Player.Stats.Get(stat),
                ActionType.ToUse, row => row.Operator == (int)Operator.HasPerk && row.Value == perk
                    ? false : s.Player.ResolveRequirement(row)));
            Assert.IsTrue(source.Definition.MeetsActionRequirements(stat => s.Player.Stats.Get(stat),
                ActionType.ToUse, s.Player.ResolveRequirement));
        }
        s.Player.Stats.Set(CharacterStat.Level, level - 1);
        s.Use(source);
        Assert.AreEqual(0, s.Fixture.Persistence.MutationCalls);
        Assert.AreSame(source, s.Main.Content[64]);
        s.Player.Stats.Set(CharacterStat.Level, level);
        while (s.Main.Content.Count < s.Main.Capacity)
            Assert.IsTrue(s.Main.Add(s.Main.FindFreeSlot(), TestWorld.CreateItem()));
        s.Fixture.Persistence.BeforeMutation = _ => throw new InvalidOperationException("Rejected before commit");
        s.Use(source);
        Assert.AreEqual(1, s.Fixture.Persistence.MutationCalls);
        Assert.AreSame(source, s.Main.Content[64]);
        Assert.AreEqual(1, source.StackCount);
        s.Fixture.Persistence.BeforeMutation = batch =>
        {
            Assert.AreSame(source, s.Main.Content[64]);
            Assert.AreEqual(source.InstanceId, batch.Locations.Single().InstanceId);
            var row = batch.Inserts.Single();
            Assert.AreEqual((next, next, 100, 64), (row.LowId, row.HighId, row.Quality, row.ContainerPlacement));
            Assert.IsTrue(s.Items.TryFromInstanceRecord(row, out var restored));
            Assert.AreEqual((next, 100, row.InstanceId), (restored.LowId, restored.Quality, restored.InstanceId));
        };
        s.Use(source);
        Assert.AreEqual(2, s.Fixture.Persistence.MutationCalls);
        Assert.AreEqual(0, source.StackCount);
        Assert.AreEqual((next, 100), (s.Main.Content[64].LowId, s.Main.Content[64].Quality));
        Assert.AreNotEqual(source.InstanceId, s.Main.Content[64].InstanceId);
    }

    [TestMethod]
    public void RecorderIsStillTheAlexGibbsQuestReward()
    {
        using var s = new ChristmasInteractionTests.Scene();
        var minter = new HashItemMinter(RequirementMaskTests.Data, QuestDungeonDestinationTests.RuntimeItems.Value, s.Items);
        var items = new System.Collections.Generic.List<Item>();
        minter.MintHighestUpToSpawns("RCAD", 1, ItemSource.Other, items);
        Assert.AreEqual((295801, 1), (items.Single().LowId, items.Single().Quality));
    }
}
