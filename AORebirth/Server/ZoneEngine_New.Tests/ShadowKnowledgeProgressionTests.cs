namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Inventory;
using AORebirth.Enums;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

[TestClass]
public sealed class ShadowKnowledgeProgressionTests
{
    [TestMethod]
    public void Crossing200KeepsXpOverflowAndSwitchesTheNativeBarWithoutConvertingOldBalances()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(199);
        player.Stats.Set(CharacterStat.XP, world.Data.Progression.Levels[199].FloorXp + 999);
        player.Stats.Set(CharacterStat.DeathXpPool, 111);
        player.Stats.Set(CharacterStat.DeathSkPool, 7);
        var plan = player.PlanProgressionReward(new(2000, XpSource.Quest, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        Assert.AreEqual(200, plan.LevelAfter);
        Assert.AreEqual(world.Data.Progression.Levels[200].FloorXp + 1999, plan.Stats[CharacterStat.XP]);
        Assert.AreEqual(0, plan.Stats[CharacterStat.SK]);
        Assert.AreEqual(0, plan.Stats[CharacterStat.LastXP]);
        Assert.AreEqual(80000, plan.Stats[CharacterStat.NextXP]);
        Assert.AreEqual(7, plan.Stats[CharacterStat.UnsavedXP]);
        Assert.IsInstanceOfType<NewLevelMessage>(plan.Levels.Single());
        player.PublishWorldKillXp(plan);
        var rk = player.PlanProgressionReward(new(91000, XpSource.Kill), world.Data, world.Rules);
        Assert.AreEqual(200, rk.LevelAfter);
        Assert.IsFalse(rk.Stats.ContainsKey(CharacterStat.XP));
        Assert.IsFalse(rk.Stats.ContainsKey(CharacterStat.SK));
    }

    [TestMethod]
    [DataRow(0, 50000, 100)] [DataRow(1, 25000, 50)] [DataRow(2, 10000, 20)]
    [DataRow(0, 0, 0)] [DataRow(1, -1000, 0)] [DataRow(2, 90000, 100)]
    public void AlignmentFactionAndNativeRoundingDetermineSk(int side, int faction, int expected)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200);
        player.Stats.Set(CharacterStat.Side, side);
        foreach (var stat in world.Data.Progression.ShadowKnowledge!.FactionStats.Values)
            player.Stats.Set(stat, 1);
        player.Stats.Set(world.Data.Progression.ShadowKnowledge.FactionStats[side], faction);
        var plan = player.PlanProgressionReward(new(100000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(expected, plan.Stats.GetValueOrDefault(CharacterStat.SK));
        Assert.AreEqual(200, plan.LevelAfter);
    }

    [TestMethod]
    public void GreyKillsAndMissingExpansionCannotAdvanceOrFeedResearch()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200, research: true);
        foreach (var request in new[] { new ProgressionReward(100000, XpSource.Kill, Shadowlands: true, Grey: true),
            new ProgressionReward(100000, XpSource.Kill, Shadowlands: false) })
        {
            var plan = player.PlanProgressionReward(request, world.Data, world.Rules);
            Assert.AreEqual(0, plan.Stats.Count);
            Assert.IsNull(plan.Mutation.Research);
        }
        player.Stats.Set(CharacterStat.Expansion, 0);
        var unentitled = player.PlanProgressionReward(new(100000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(0, unentitled.Stats.Count);
    }

    [TestMethod]
    public void QuestDenominationAndSourceEligibilityAreExplicit()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200);
        var xp = DirectXpRewardPlan.CreateQuestReward(player, 100000, shadowEligible: true);
        var sk = DirectXpRewardPlan.CreateQuestReward(player, 100, ProgressionRewardUnit.ShadowKnowledge, true);
        Assert.AreEqual(100, xp.Stats[CharacterStat.SK]);
        Assert.AreEqual(100, sk.Stats[CharacterStat.SK]);
        Assert.AreEqual(0, DirectXpRewardPlan.CreateQuestReward(player, 100000, shadowEligible: false).Stats.Count);
        player.Stats.Set(CharacterStat.ClanRedeemed, 25000);
        Assert.AreEqual(50, DirectXpRewardPlan.CreateQuestReward(player, 100000, shadowEligible: true).Stats[CharacterStat.SK]);
        Assert.AreEqual(100, DirectXpRewardPlan.CreateQuestReward(player, 100, ProgressionRewardUnit.ShadowKnowledge, true).Stats[CharacterStat.SK]);
    }

    [TestMethod]
    public void ExactThresholdUsesShadowLevelMessageAndRetainsOverflow()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200);
        var plan = player.PlanProgressionReward(new(80037, XpSource.Quest, ProgressionRewardUnit.ShadowKnowledge,
            ShadowEligible: true, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        Assert.AreEqual(201, plan.LevelAfter);
        Assert.AreEqual(80037, plan.Stats[CharacterStat.SK]);
        Assert.AreEqual(80000, plan.Stats[CharacterStat.LastXP]);
        Assert.AreEqual(176000, plan.Stats[CharacterStat.NextXP]);
        var level = (ShadowLevelMessage)plan.Levels.Single();
        Assert.AreEqual(80037, level.Sk);
        Assert.AreEqual(176000, level.NextLevelSk);
        Assert.AreEqual(201, level.Level);
        Assert.IsTrue(level.Ip > player.AvailableIp);
        var replay = player.RestoreWorldKillXpPlan(plan.Mutation, world.Data);
        Assert.AreEqual(level.Sk, ((ShadowLevelMessage)replay.Levels.Single()).Sk);
        player.PublishWorldKillXp(replay, recovering: true);
        Assert.AreEqual(201, player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(80037, player.Stats.GetOrZero(CharacterStat.SK));
        Assert.AreEqual(176000, player.Stats.GetOrZero(CharacterStat.NextXP));
    }

    [TestMethod]
    [DataRow(200, 201, 0)]
    [DataRow(204, 205, 7)]
    [DataRow(205, 206, 0)]
    public void ShadowLevelWireSeparatesEarnedSkFromTitleLevel(int before, int after, int title)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(before);
        player.Stats.Set(CharacterStat.SK, world.Data.Progression.ShadowFloor(after) - 1);
        var plan = player.PlanProgressionReward(new(37, XpSource.Quest, ProgressionRewardUnit.ShadowKnowledge,
            ShadowEligible: true, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        var message = (ShadowLevelMessage)plan.Levels.Single();
        Assert.AreEqual(after, message.Level);
        Assert.AreEqual(37, message.LastSk);
        Assert.AreEqual(title, message.TitleLevel);
        Assert.AreEqual(37, plan.Mutation.LastLevelGain);
        AssertNativeSlots(message);

        var recovered = player.RestoreWorldKillXpPlan(plan.Mutation, world.Data);
        AssertNativeSlots((ShadowLevelMessage)recovered.Levels.Single());

        void AssertNativeSlots(ShadowLevelMessage value)
        {
            using var stream = new MemoryStream();
            var serializer = new MessageSerializer();
            serializer.Serialize(stream, new Message { Header = new Header
            {
                PacketType = PacketType.N3Message, Sender = player.Identity.Instance, Receiver = player.Identity.Instance
            }, Body = value });
            byte[] bytes = stream.ToArray();
            const int payloadStart = 29;
            Assert.AreEqual(payloadStart + 8 * sizeof(int), bytes.Length);
            Assert.AreEqual(37, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(payloadStart + 6 * sizeof(int), sizeof(int))));
            Assert.AreEqual(title, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(payloadStart + 7 * sizeof(int), sizeof(int))));
            stream.Position = 0;
            var decoded = (ShadowLevelMessage)serializer.Deserialize(stream).Body;
            Assert.AreEqual(value.LastSk, decoded.LastSk);
            Assert.AreEqual(value.TitleLevel, decoded.TitleLevel);
        }
    }

    [TestMethod]
    public void DailyNominalSkAppliesFactionOnceAndResearchUsesXpUnits()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200, research: true);
        player.Stats.Set(CharacterStat.ClanRedeemed, 25000);
        var daily = DirectXpRewardPlan.CreatePersistedReward(player, 80000, ProgressionRewardUnit.ShadowKnowledge);
        // 40,000 SK after faction, 50% to research = 20 million XP, capped to 10% of its 100m XP tier.
        Assert.AreEqual(10_000_000L, daily.ResearchXp);
        Assert.AreEqual(30000, daily.Stats[CharacterStat.SK]);
        Assert.AreEqual(90_000_000, daily.Mutation.Research!.Single().RemainingXp);
        Assert.AreEqual(200, daily.LevelAfter);
        daily.PublishAfterCommit(player);
        daily.PublishAfterCommit(player);
        Assert.AreEqual(30000, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    [DataRow(199, 100000)] [DataRow(200, 100)] [DataRow(220, 0)]
    public void ResearchShareHasNoThousandFoldCurrencyDiscontinuity(int level, int progression)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(level, research: true);
        var unit = level >= 200 ? ProgressionRewardUnit.ShadowKnowledge : ProgressionRewardUnit.Experience;
        var award = player.PlanProgressionReward(new(level >= 200 ? 200 : 200000, XpSource.Quest, unit,
            ShadowEligible: true, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        Assert.AreEqual(100000, award.ResearchUpdates.Single().Applied);
        if (level == 199)
            Assert.AreEqual(world.Data.Progression.Levels[199].FloorXp + progression, award.Stats[CharacterStat.XP]);
        else if (level < 220)
            Assert.AreEqual(progression, award.Stats[CharacterStat.SK]);
        else
            Assert.IsFalse(award.Stats.ContainsKey(CharacterStat.DeathSkPool));
    }

    [TestMethod]
    public void SuppressedSkUsesDistinctPoolAndResearchStillProgresses()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200, research: true);
        player.SetXpGainOptions(0x10);
        player.Stats.Set(CharacterStat.DeathXpPool, 12345);
        var plan = player.PlanProgressionReward(new(200000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(100000, plan.ResearchUpdates.Single().Applied);
        Assert.AreEqual(100, plan.Stats[CharacterStat.DeathSkPool]);
        Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.DeathXpPool));
        Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.SK));
    }

    [TestMethod]
    public void SkPoolRecoveryCapsAnd220AreDenominatedInSk()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200);
        player.Stats.Set(CharacterStat.DeathSkPool, 10000);
        var kill = player.PlanProgressionReward(new(20_000_000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(18000, kill.Stats[CharacterStat.SK]); // 8k kill cap + 10k recovered.
        Assert.AreEqual(0, kill.Stats[CharacterStat.DeathSkPool]);
        player.Stats.Set(CharacterStat.Level, 219);
        player.Stats.Set(CharacterStat.SK, world.Data.Progression.ShadowFloor(219));
        var cap = player.PlanProgressionReward(new(2_555_877, XpSource.Quest, ProgressionRewardUnit.ShadowKnowledge,
            ShadowEligible: true, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        Assert.AreEqual(220, cap.LevelAfter);
        Assert.AreEqual(world.Data.Progression.ShadowFloor(220), cap.Stats[CharacterStat.SK]);
        Assert.AreEqual(0, cap.Stats[CharacterStat.NextXP]);
        Assert.IsFalse(cap.Stats.ContainsKey(CharacterStat.DeathSkPool));
        Assert.AreEqual(0, ((ShadowLevelMessage)cap.Levels.Single()).NextLevelSk);
    }

    [TestMethod]
    public void OrderedKillProjectionCrosses200BeforeChoosingCurrencyAndCanBeRecovered()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(199);
        player.Stats.Set(CharacterStat.XP, world.Data.Progression.Levels[200].FloorXp - 1);
        var first = player.PlanWorldKillXp([new(false, 1000, 1000, 10, false, true)], world.Data, world.Rules);
        var second = player.PlanWorldKillXp([new(false, 100000, 100000, 10, false, true)], world.Data, world.Rules, first);
        Assert.AreEqual(200, first.LevelAfter);
        Assert.AreEqual(100, second.Stats[CharacterStat.SK]);
        Assert.IsFalse(second.Stats.ContainsKey(CharacterStat.XP));
        player.PublishWorldKillXp(first, recovering: true);
        player.PublishWorldKillXp(player.RestoreWorldKillXpPlan(second.Mutation, world.Data), recovering: true);
        Assert.AreEqual(100, player.Stats.GetOrZero(CharacterStat.SK));
        Assert.AreEqual(200, player.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    public void LevelRequirementsRemainTheExistingTwentySteps()
    {
        using var world = new ProgressionWorld();
        Assert.AreEqual(80000, world.Data.Progression.Levels[200].NextLevelXp);
        Assert.AreEqual(165888, world.Data.Progression.Levels[204].NextLevelXp);
        Assert.AreEqual(2555840, world.Data.Progression.Levels[219].NextLevelXp);
        Assert.AreEqual(21, world.Data.Progression.Levels.Count(p => p.Key >= 200));
        Assert.ThrowsException<InvalidDataException>(() => ProgressionCatalog.Parse(Encoding.UTF8.GetBytes("{}"), Encoding.UTF8.GetBytes(ProgressionWorld.Policy)));
    }

    [TestMethod]
    [DataRow(999,50000,0)] [DataRow(1000,50000,1)] [DataRow(4999,10000,0)] [DataRow(5000,10000,1)]
    [DataRow(123456,22500,55)]
    public void NativeCoefficientUsesTruncationWithoutInventingAMinimum(int xp, int faction, int expected)
    {
        using var world = new ProgressionWorld();
        Assert.AreEqual(expected, world.Data.Progression.ShadowKnowledge!.ConvertXp(xp, faction));
    }

    [TestMethod]
    [DataRow(true,82)] [DataRow(false,0)]
    public void MixedTeamMembersKeepIndependentCurrenciesAndKillEligibility(bool sl, int expectedSk)
    {
        using var world = new ProgressionWorld();
        var ordinary = world.Player(199);
        var shadow = world.Player(200, instance: 124);
        var attribution = new Character.KillXpAttribution(200, [new(100000, [ordinary, shadow])], [], [], null,
            world.Data, world.Rules, world.Rules.Xp, sl, true);
        var result = attribution.Plan(_ => null);
        Assert.AreEqual(2, result.Awards.Length);
        var xp = result.Awards.Single(a => ReferenceEquals(a.Player, ordinary)).Plan;
        var sk = result.Awards.Single(a => ReferenceEquals(a.Player, shadow)).Plan;
        Assert.AreEqual(world.Data.Progression.Levels[199].FloorXp + 100, xp.Stats[CharacterStat.XP]);
        Assert.AreEqual(expectedSk, sk.Stats.GetValueOrDefault(CharacterStat.SK));
        Assert.IsFalse(sk.Stats.ContainsKey(CharacterStat.XP));
    }

    [TestMethod]
    public void VirtualDailyRewardJoinsTheQuestProjectionAndCannotRunAfterPublicationAgain()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200);
        var spell = new ItemSpell { FunctionType = (int)FunctionType.Hit, Target = (int)ItemTarget.Self,
            Arguments = [(int)CharacterStat.XP, 5, 0, 0] };
        var template = new ItemTemplate { SpellList = new() { [EventType.OnUse] = [spell] } };
        // Construct a virtual reward without minting an inventory instance.
        var item = new Item { LowId = 1, HighId = 1, Quality = 1, Definition = template };
        var plan = DirectXpRewardPlan.CreateQuestRewardWithVirtualItems(player, 0, ProgressionRewardUnit.Experience,
            false, null, [item], out var committed);
        Assert.AreEqual(4000, plan.Stats[CharacterStat.SK]);
        Assert.IsTrue(committed.Contains(spell));
        Assert.AreEqual(4000, plan.Mutation.Stats.Single(s => s.StatId == (int)CharacterStat.SK).StatValue);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    public void InsuranceAndDeathUseSkWhilePreservingTheSeparateXpWatermarkAndPool()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(201);
        player.Stats.Set(CharacterStat.SK, 80100);
        player.Stats.Set(CharacterStat.SavedXP, 123456);
        player.Stats.Set(CharacterStat.DeathXpPool, 500);
        Assert.IsTrue(player.SaveHere());
        player.Stats.Set(CharacterStat.SK, 80200);
        typeof(Player).GetMethod("ApplyDeathXpLoss", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(player, null);
        Assert.AreEqual(80100, player.Stats.GetOrZero(CharacterStat.SK));
        Assert.AreEqual(100, player.Stats.GetOrZero(CharacterStat.DeathSkPool));
        Assert.AreEqual(500, player.Stats.GetOrZero(CharacterStat.DeathXpPool));
        Assert.AreEqual(123456, player.Stats.GetOrZero(CharacterStat.SavedXP));
        Assert.AreEqual(80100, player.Stats.WireValue(CharacterStat.SavedXP));
        var full = player.BuildFullCharacterMessage();
        var stats = full.Stats1.Concat(full.Stats2).ToDictionary(s => (CharacterStat)s.Value1, s => s.Value2);
        Assert.AreEqual(80100U, stats[CharacterStat.SK]);
        Assert.AreEqual(80000U, stats[CharacterStat.LastXP]);
        Assert.AreEqual(176000U, stats[CharacterStat.NextXP]);
        Assert.AreEqual(100U, stats[CharacterStat.UnsavedXP]);
        Assert.IsFalse(stats.ContainsKey(CharacterStat.DeathSkPool));
        Assert.IsFalse(stats.ContainsKey(CharacterStat.SavedSk));
    }

    [TestMethod]
    public void AmbiguousHistoricalSkFailsWithoutMutatingTheActor()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(201);
        player.Stats.Set(CharacterStat.SK, 0);
        Assert.ThrowsException<InvalidOperationException>(() => player.PlanProgressionReward(
            new(100000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules));
        Assert.AreEqual(201, player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    public void RejectedPolicyReloadRetainsTheCompletePriorSnapshot()
    {
        using var world = new ProgressionWorld();
        var provider = new GameDataContentProvider(world.RootPath);
        var slot = ProgressionCatalog.Register(provider);
        var before = slot.Current;
        File.WriteAllText(Path.Combine(world.RootPath, ProgressionCatalog.FileName), ProgressionWorld.Policy.Replace("\"Version\":1", "\"Version\":2"));
        Assert.ThrowsException<InvalidDataException>(() => slot.Reload());
        Assert.AreSame(before, slot.Current);
        Assert.AreEqual(80000, slot.Current.Value.Levels[200].NextLevelXp);
    }

    [TestMethod]
    public void ResearchAt220DoesNotRewriteAnExistingSkBalance()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(220, research: true);
        player.Stats.Set(CharacterStat.SK, 123456); // Historical balance: audit separately, never normalize on a grant.
        var plan = player.PlanProgressionReward(new(200000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(100000, plan.ResearchUpdates.Single().Applied);
        Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.SK));
        Assert.AreEqual(220, plan.LevelAfter);
        Assert.AreEqual(123456, player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    public void ResearchCompletionReturnsUnspentXpEquivalentToSk()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(200, research: true);
        player.Research.Set(91001, 25000);
        var plan = player.PlanProgressionReward(new(200000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(25000, plan.ResearchUpdates.Single().Applied);
        Assert.AreEqual(175, plan.Stats[CharacterStat.SK]);
        Assert.AreEqual(0, plan.Mutation.Research!.Count);
        CollectionAssert.Contains(plan.Mutation.TrainedPerks!.ToArray(), 91001);
    }

    [TestMethod]
    public void ResearchProgressSurvivesARewardOrderThatCrosses200()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(199, research: true);
        player.Stats.Set(CharacterStat.XP, world.Data.Progression.Levels[200].FloorXp - 1);
        var before = player.Research.Snapshot();
        var plan = player.PlanProgressionRewards([new(200000, XpSource.Quest, SideBonus: false),
            new(200000, XpSource.Kill, Shadowlands: true)], world.Data, world.Rules);
        Assert.AreEqual(200, plan.LevelAfter);
        Assert.AreEqual(100, plan.Stats[CharacterStat.SK]);
        Assert.AreEqual(99_800_000, plan.Mutation.Research!.Single().RemainingXp);
        Assert.AreEqual(200000, plan.ResearchUpdates.Sum(update => update.Applied));
        CollectionAssert.AreEqual(before, player.Research.Snapshot());
    }

    [TestMethod]
    public void ShadowTitleMilestoneAwardsConfiguredResetPointsAndDerivedIp()
    {
        using var world = new ProgressionWorld();
        world.Rules.IpResetPoints.TitleLevels.Add(7, 2);
        var player = world.Player(204);
        player.Stats.Set(CharacterStat.RP, 5);
        int beforeIp = player.AvailableIp;
        var plan = player.PlanProgressionReward(new(world.Data.Progression.Levels[204].NextLevelXp,
            XpSource.Quest, ProgressionRewardUnit.ShadowKnowledge, ShadowEligible: true, Uncapped: true, SideBonus: false), world.Data, world.Rules);
        Assert.AreEqual(205, plan.LevelAfter);
        Assert.AreEqual(7, plan.Stats[CharacterStat.RP]);
        player.PublishWorldKillXp(plan);
        Assert.AreEqual(beforeIp + 600000, player.AvailableIp);
    }

    [TestMethod]
    public void ResearchMinimumLevelRemainsAnAuthoredEligibilityGate()
    {
        using var world = new ProgressionWorld(researchMinLevel: 205);
        var tooLow = world.Player(200);
        Assert.IsFalse(tooLow.TrySelectPersonalResearch(91001));
        var eligible = world.Player(205, instance: 124);
        Assert.IsTrue(eligible.TrySelectPersonalResearch(91001));
        eligible.SetPersonalResearchShare(50);
        var plan = eligible.PlanProgressionReward(new(200000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(100000, plan.ResearchUpdates.Single().Applied);
    }

    [TestMethod]
    public void MissingLevelDataCannotSilentlyCompleteAPositiveQuestReward()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(199);
        player.Stats.Set(CharacterStat.Level, 198); // This isolated table intentionally has no level 198.
        Assert.ThrowsException<InvalidOperationException>(() => DirectXpRewardPlan.CreateQuestReward(player, 1000));
        Assert.AreEqual(198, player.Stats.GetOrOne(CharacterStat.Level));
    }

    [TestMethod]
    public void MissingHistoricalSkInsuranceDoesNotExposeTheLevelFloorAsUnsaved()
    {
        using var world = new ProgressionWorld();
        var player = world.Player(201);
        player.Stats.Set(CharacterStat.SK, 80037);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SavedSk));
        Assert.AreEqual(80000, player.Stats.WireValue(CharacterStat.SavedXP));
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.SavedSk));
    }

    [TestMethod]
    [DataRow(200,40000)] [DataRow(201,128000)]
    public void NativeCumulativeSkBarUsesTheMeasuredPlayerOptionsBit(int level, int sk)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(level);
        player.Stats.Set(CharacterStat.SK, sk);
        player.Stats.Set(CharacterStat.PlayerOptions, 0x80);
        var full = player.BuildFullCharacterMessage();
        var stats = full.Stats1.Concat(full.Stats2).GroupBy(s => (CharacterStat)s.Value1)
            .ToDictionary(group => group.Key, group => group.Last().Value2);
        // GUI.dll 0x1007fdf0 reads SK and only subtracts LastXP when PlayerOptions bit 0 is set.
        uint floor = (stats[CharacterStat.PlayerOptions] & 1) == 0 ? 0 : stats[CharacterStat.LastXP];
        double fraction = (stats[CharacterStat.SK] - floor) / (double)(stats[CharacterStat.NextXP] - floor);
        Assert.AreEqual(0.5, fraction);
        Assert.AreEqual(0x81U, stats[CharacterStat.PlayerOptions]);
        Assert.AreEqual(0x80, player.Stats.GetOrZero(CharacterStat.PlayerOptions));
    }

    [TestMethod]
    [DataRow(199)] [DataRow(200)] [DataRow(205)] [DataRow(219)] [DataRow(220)]
    public void OneResearchBudgetPerRewardAcrossTiers(int level)
    {
        using var world = new ProgressionWorld(nextMinimum: 1);
        foreach (int percent in new[] { 0, 25, 50, 75, 100 })
        foreach (bool disabled in new[] { false, true })
        {
            var player = world.Player(level, research: true);
            player.SetPersonalResearchShare(percent);
            if (disabled) player.SetXpGainOptions(16);
            player.Research.Set(91001, 700000);
            player.Research.Set(91002, 600000);
            player.Stats.Set(CharacterStat.DeathSkPool, 321);
            var plan = player.PlanProgressionReward(new(800000, XpSource.Quest, ShadowEligible: true,
                Uncapped: true, SideBonus: false), world.Data, world.Rules);
            int budget = percent * 8000;
            Assert.AreEqual(budget, plan.ResearchUpdates.Sum(u => u.Applied));
            if (percent == 100)
            {
                CollectionAssert.AreEqual(new[] { 700000, 100000 }, plan.ResearchUpdates.Select(u => u.Applied).ToArray());
                Assert.AreEqual(91002, plan.Stats[CharacterStat.PersonalResearchGoal]);
                Assert.AreEqual(500000, plan.Mutation.Research!.Single().RemainingXp);
                CollectionAssert.Contains(plan.Mutation.TrainedPerks!.ToArray(), 91001);
            }
            else if (percent > 0)
                Assert.AreEqual(700000 - budget, plan.Mutation.Research!.Single(r => r.ResearchId == 91001).RemainingXp);
            if (level == 220 || percent == 100)
            {
                Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.SK));
                Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.DeathSkPool));
                Assert.IsFalse(plan.Stats.ContainsKey(CharacterStat.UnsavedXP));
            }
            else if (disabled)
            {
                if (level < 200) Assert.AreEqual(800000 - budget, plan.Stats[CharacterStat.DeathXpPool]);
                else Assert.AreEqual(321 + (800000 - budget) / 1000, plan.Stats[CharacterStat.DeathSkPool]);
            }
            else if (level >= 200)
                Assert.AreEqual(world.Data.Progression.ShadowFloor(level) + (800000 - budget) / 1000, plan.Stats[CharacterStat.SK]);
            else
                Assert.AreEqual(world.Data.Progression.Levels[level].FloorXp + 800000 - budget, plan.Stats[CharacterStat.XP]);
        }
    }

    [TestMethod]
    public void ResearchCapDoesNotRefreshAcrossCompletionsAndOverlappingKills()
    {
        using var world = new ProgressionWorld(nextMinimum: 1);
        var player = world.Player(220, research: true);
        player.Research.Set(91001, 700000);
        player.Research.Set(91002, 300000);
        player.Stats.Set(CharacterStat.DeathSkPool, 73);
        var first = player.PlanWorldKillXp([new(false, 30000000, 30000000, 10, false, true)], world.Data, world.Rules);
        CollectionAssert.AreEqual(new[] { 700000, 300000, 9000000 }, first.ResearchUpdates.Select(u => u.Applied).ToArray());
        Assert.AreEqual(91003, first.Stats[CharacterStat.PersonalResearchGoal]);
        var second = player.PlanWorldKillXp([new(false, 4000, 4000, 10, false, true)], world.Data, world.Rules, first);
        Assert.AreEqual(110998000, second.Mutation.Research!.Single().RemainingXp);
        player.PublishWorldKillXp(first);
        player.PublishWorldKillXp(second);
        Assert.IsTrue(player.Research.TryGetRemaining(91003, out int remaining));
        Assert.AreEqual(110998000, remaining);
        Assert.AreEqual(2, player.TrainedPerks.Snapshot().Count(p => p is 91001 or 91002));
        Assert.AreEqual(73, player.Stats.GetOrZero(CharacterStat.DeathSkPool));
    }

    [TestMethod]
    [DataRow(220, 0)] [DataRow(1, 91002)]
    public void ExactCompletionAndRestrictedNextTier(int minimum, int expected)
    {
        using var world = new ProgressionWorld(nextMinimum: minimum);
        var player = world.Player(205, research: true);
        player.Research.Set(91001, 1000);
        var plan = player.PlanProgressionReward(new(minimum == 1 ? 2000 : 4000, XpSource.Daily), world.Data, world.Rules);
        Assert.AreEqual(expected, plan.Stats[CharacterStat.PersonalResearchGoal]);
        Assert.AreEqual(1000, plan.ResearchUpdates.Single().Applied);
        Assert.AreEqual(0, plan.Mutation.Research!.Count);
        Assert.AreEqual(world.Data.Progression.ShadowFloor(205) + (minimum == 1 ? 1 : 3), plan.Stats[CharacterStat.SK]);
    }

    [TestMethod]
    public void FractionalShareRoundsOnceBeforeOverflow()
    {
        using var world = new ProgressionWorld(nextMinimum: 1);
        var player = world.Player(199, research: true);
        player.Research.Set(91001, 10);
        var plan = player.PlanProgressionReward(new(25, XpSource.Quest), world.Data, world.Rules);
        CollectionAssert.AreEqual(new[] { 10, 2 }, plan.ResearchUpdates.Select(u => u.Applied).ToArray());
        Assert.AreEqual(world.Data.Progression.Levels[199].FloorXp + 13, plan.Stats[CharacterStat.XP]);
    }

    [TestMethod]
    [DataRow(0)] [DataRow(16)]
    public void FinalTierAndNoGoalLeaveBothBalancesIntact(int options)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(220, research: true);
        player.SetXpGainOptions(options);
        player.Research.Set(91001, 1);
        player.Stats.Set(CharacterStat.DeathSkPool, 4567);
        var quest = DirectXpRewardPlan.Create(player, 800000);
        Assert.AreEqual(1L, quest.ResearchXp);
        Assert.AreEqual(0, quest.PooledXp);
        var plan = player.PlanProgressionReward(new(800000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        player.PublishWorldKillXp(plan);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
        Assert.IsFalse(player.TrySelectPersonalResearch(91001));
        var daily = DirectXpRewardPlan.CreatePersistedReward(player, 800000);
        Assert.AreEqual(0L, daily.ResearchXp);
        Assert.AreEqual(0, daily.PooledXp);
        player.PublishWorldKillXp(player.PlanProgressionReward(new(800000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules));
        Assert.AreEqual(4567, player.Stats.GetOrZero(CharacterStat.DeathSkPool));
        Assert.AreEqual(world.Data.Progression.ShadowFloor(220), player.Stats.GetOrZero(CharacterStat.SK));
    }

    [TestMethod]
    [DataRow(99, 1000)] [DataRow(101, 999)]
    public void FinalKillRecoversOnlySpendablePoolCredit(int room, int expectedPool)
    {
        using var world = new ProgressionWorld();
        var player = world.Player(219);
        player.Stats.Set(CharacterStat.SK, world.Data.Progression.ShadowFloor(220) - room);
        player.Stats.Set(CharacterStat.DeathSkPool, 1000);
        var plan = player.PlanProgressionReward(new(100000, XpSource.Kill, Shadowlands: true), world.Data, world.Rules);
        Assert.AreEqual(220, plan.LevelAfter);
        Assert.AreEqual(expectedPool, plan.Stats.GetValueOrDefault(CharacterStat.DeathSkPool, 1000));
        Assert.AreEqual(world.Data.Progression.ShadowFloor(220), plan.Stats[CharacterStat.SK]);
    }

    internal sealed class ProgressionWorld : IDisposable
    {
        internal const string Policy = """{"Version":1,"FirstLevel":200,"MaximumLevel":220,"XpPerSk":1000,"MaximumFaction":50000,"PoolAtMaximumLevel":false,"RubikaKillResearch":false,"QuestShadowKnowledge":false,"DailyShadowKnowledge":true,"QuestFactionScaling":true,"DailyFactionScaling":true,"FactionStats":{"0":"GOS","1":"ClanRedeemed","2":"OTUnredeemed"}}""";
        readonly DirectoryInfo root = Directory.CreateTempSubdirectory("aorebirth-sk-progression-");
        readonly ServiceProvider services;
        readonly Playfield playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
        readonly ResearchCatalog research;
        internal IGameData Data { get; }
        internal string RootPath => root.FullName;
        internal GameplaySettings Rules { get; } = new() { Xp = new() { GlobalModifier = 1, ShadowlandsModifier = 1, SideBonusPercent = 0 } };
        internal ProgressionWorld(int researchMinLevel = 1, int? nextMinimum = null)
        {
            int[] sk = [80000,96000,115200,138240,165888,199066,238879,286654,343985,412782,495339,594407,713288,855946,1027135,1232562,1479074,1774889,2129867,2555840,3067008];
            var levels = new Dictionary<int, object> { [1] = new { NextLevelXp = 1000 }, [199] = new { NextLevelXp = 1000 } };
            for (int i = 0; i < sk.Length; i++) levels.Add(200 + i, new { NextLevelXp = sk[i], XPKillRange = 220 });
            File.WriteAllText(Path.Combine(root.FullName, "Xp.json"), JsonSerializer.Serialize(levels));
            File.WriteAllText(Path.Combine(root.FullName, "Progression.json"), Policy);
            File.WriteAllText(Path.Combine(root.FullName, "Research.json"), JsonSerializer.Serialize(new {
                PersonalResearch = new[] { new { Tiers = new[] {
                    new { Id = 91001, Tier = 1, Xp = 100000000, MinLevel = researchMinLevel },
                    new { Id = 91002, Tier = 2, Xp = 110000000, MinLevel = nextMinimum ?? 1 },
                    new { Id = 91003, Tier = 3, Xp = 120000000, MinLevel = nextMinimum ?? 1 }
                }.Take(nextMinimum.HasValue ? 3 : 1) } }
            }));
            Data = new GameDataStore(new StubLogger(), null, root.FullName);
            research = ResearchCatalog.Load(root.FullName);
            services = new ServiceCollection().AddSingleton(Data).AddSingleton(Rules).AddSingleton(new PlayfieldLocality(1, null)).BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(playfield, services);
            typeof(Playfield).GetField("_lifecycleSync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(playfield, new Lock());
            typeof(Playfield).GetField("_pendingStatRebases", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(playfield, new ConcurrentDictionary<Character, byte>());
        }
        internal Player Player(int level, bool research = false, int instance = 123)
        {
            var items = new StubItemBuilder();
            var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = instance }, new StubLogger(), items) { ResearchCatalog = this.research };
            player.Inventory.Apply(new CharacterHydrationResult(), instance, items);
            player.Playfield = playfield;
            player.Stats.Set(CharacterStat.Level, level);
            player.Stats.Set(CharacterStat.Expansion, 2);
            player.Stats.Set(CharacterStat.Side, 1);
            player.Stats.Set(CharacterStat.ClanRedeemed, 50000);
            player.Stats.Set(CharacterStat.XP, Data.Progression.Levels[level].FloorXp);
            if (level >= 200) player.Stats.Set(CharacterStat.SK, Data.Progression.ShadowFloor(level));
            player.Stats.Set(CharacterStat.PercentRemainingHealth, 100);
            player.Stats.Set(CharacterStat.PercentRemainingNano, 100);
            player.Rebase();
            if (research) { Assert.IsTrue(player.TrySelectPersonalResearch(91001)); player.SetPersonalResearchShare(50); }
            return player;
        }
        public void Dispose() { services.Dispose(); root.Delete(true); }
    }
}
