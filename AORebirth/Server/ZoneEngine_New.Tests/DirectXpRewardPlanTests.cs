namespace ZoneEngine_New.Tests;

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;

[TestClass]
public sealed class DirectXpRewardPlanTests
{
    [TestMethod]
    public void UncappedAdapterAndCappedQuestUseTheSameAuthoritativeRows()
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(199);
        var direct = DirectXpRewardPlan.Create(player, 1500);
        var quest = DirectXpRewardPlan.CreateQuestReward(player, 1500);
        Assert.AreEqual(200, direct.LevelAfter);
        Assert.AreEqual(2500, direct.ExperienceAfter);
        Assert.AreEqual(199, quest.LevelAfter);
        Assert.AreEqual(1200, quest.ExperienceAfter);
        Assert.AreEqual(1000, player.Stats.GetOrZero(CharacterStat.XP));
    }

    [TestMethod]
    public void PublicationIsOneShotAndDoesNotRecaptureTheReward()
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(200);
        var plan = DirectXpRewardPlan.CreateQuestReward(player, 100, ProgressionRewardUnit.ShadowKnowledge, true);
        plan.PublishAfterCommit(player);
        player.Stats.Set(CharacterStat.SK, 200);
        plan.PublishAfterCommit(player);
        Assert.AreEqual(200, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    public void ShadowRewardUsesCumulativeSkAndNativeThresholdSlots()
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(200);
        player.Stats.Set(CharacterStat.SK, 79999);
        int xp = player.Stats.GetOrZero(CharacterStat.XP);
        var plan = DirectXpRewardPlan.Create(player, 1000);
        Assert.AreEqual(201, plan.LevelAfter);
        Assert.AreEqual(80000, plan.Stats[CharacterStat.SK]);
        Assert.AreEqual(80000, plan.Stats[CharacterStat.LastXP]);
        Assert.AreEqual(176000, plan.Stats[CharacterStat.NextXP]);
        Assert.AreEqual(xp, plan.ExperienceAfter);
        Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.XP));
    }

    [TestMethod]
    public void DailyXpOffPersistsPoolInsteadOfDiscardingTheReward()
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(199);
        player.SetXpGainOptions(0x10);
        player.Stats.Set(CharacterStat.DeathXpPool, 50);
        var plan = DirectXpRewardPlan.CreatePersistedReward(player, 1000);
        Assert.AreEqual(1000, plan.PooledXp);
        Assert.AreEqual(1050, plan.Stats[CharacterStat.DeathXpPool]);
        Assert.AreEqual(199, plan.LevelAfter);
    }

    [TestMethod]
    public void ZeroRewardNegativeInputAndForeignOwnerAreHandledBeforePublication()
    {
        using var world = new ShadowKnowledgeProgressionTests.ProgressionWorld();
        var player = world.Player(200);
        var plan = DirectXpRewardPlan.Create(player, 0);
        Assert.AreEqual(0, plan.Stats.Count);
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => DirectXpRewardPlan.Create(player, -1));
        Assert.ThrowsException<InvalidOperationException>(() => plan.PublishAfterCommit(world.Player(200, instance: 124)));
    }
}
