namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

using AORebirth.Core.GameData;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;

[TestClass]
public sealed class WorldKillXpPlanTests
{
    // Raw 160 + 25% XP modifier, then 1.25 game rate, then 20% side bonus.
    const int RawKillXp = 160;
    const int Earned = 250;
    const int WithSideBonus = 300;
    const int ResearchTier = 91001;
    const int NextResearchTier = 91002;

    [TestMethod]
    [DataRow(0, false, 0, 100, 0)]
    [DataRow(0, true, 40, 0, 140)]
    [DataRow(0, false, 200, 250, 50)]
    [DataRow(950, false, 0, 1050, 0)]
    public void OrdinaryAndDurableAwardsMatchCapPoolAndHeldAlienXp(
        int initialXp, bool suppressXp, int initialPool, int resultingXp, int resultingPool)
    {
        using var world = new XpWorld();
        bool crossesLevel = resultingXp >= 1000;
        var ordinary = world.CreatePlayer(1);
        var durable = world.CreatePlayer(2);
        foreach (Player player in new[] { ordinary, durable })
        {
            player.Stats.Set(CharacterStat.XP, initialXp);
            player.Stats.Set(CharacterStat.DeathXpPool, initialPool);
            player.Stats.Set(CharacterStat.UnsavedXP, initialPool);
            player.Stats.Set(CharacterStat.RegainXPPercentage, 10);
            player.SetXpGainOptions(suppressXp ? 0x10 : 0);
            if (crossesLevel)
            {
                player.Stats.Set(CharacterStat.AlienXP, 50);
                player.Stats.Set(CharacterStat.AlienNextXP, 50);
            }
        }

        WorldKillXpPlan plan = CompareWithOrdinaryAward(world, ordinary, durable);

        Assert.AreEqual(resultingXp, durable.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(resultingPool, durable.Stats.GetOrZero(CharacterStat.DeathXpPool));
        Assert.AreEqual(resultingPool, durable.Stats.GetOrZero(CharacterStat.UnsavedXP));
        Assert.AreEqual(crossesLevel ? 2 : 1, plan.LevelAfter);
        if (crossesLevel)
        {
            Assert.AreEqual(1, durable.Stats.GetOrZero(CharacterStat.AlienLevel));
            Assert.AreEqual(0, durable.Stats.GetOrZero(CharacterStat.AlienXP));
            Assert.AreEqual(200, durable.Stats.GetOrZero(CharacterStat.AlienNextXP));
            Assert.AreEqual(ordinary.AvailableIp, durable.AvailableIp);
            Assert.AreEqual(durable.AvailableIp, ((SmokeLounge.AOtomation.Messaging.Messages.N3Messages.NewLevelMessage)plan.Levels.Single()).Ip);
        }
    }

    [TestMethod]
    [DataRow(130, 30, false)]
    [DataRow(80, 0, true)]
    public void OrdinaryAndDurableAwardsMatchResearchAllocationAndCompletion(
        int initialRemaining, int resultingRemaining, bool completed)
    {
        using var world = new XpWorld();
        var ordinary = world.CreatePlayer(1, withResearch: true);
        var durable = world.CreatePlayer(2, withResearch: true);
        foreach (Player player in new[] { ordinary, durable })
        {
            Assert.IsTrue(player.TrySelectPersonalResearch(ResearchTier));
            player.SetPersonalResearchShare(50);
            player.Research.Set(ResearchTier, initialRemaining);
        }

        WorldKillXpPlan plan = CompareWithOrdinaryAward(world, ordinary, durable);

        CollectionAssert.AreEqual(ordinary.Research.Snapshot(), durable.Research.Snapshot());
        CollectionAssert.AreEqual(ordinary.TrainedPerks.Snapshot(), durable.TrainedPerks.Snapshot());
        Assert.AreEqual(completed, durable.TrainedPerks.Contains(ResearchTier));
        Assert.AreEqual(completed ? NextResearchTier : ResearchTier, durable.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
        Assert.IsNotNull(plan.Mutation.Research);
        Assert.AreEqual(resultingRemaining, plan.Mutation.Research.SingleOrDefault()?.RemainingXp ?? 0);
        Assert.AreEqual(completed, plan.Mutation.TrainedPerks != null);
    }

    [TestMethod]
    [DataRow(false, 1330, 0)]
    [DataRow(true, 1130, 200)]
    public void OverlappingPlansMatchSequentialRegularAndAlienAwards(bool suppressSecondXp, int xp, int pool)
    {
        using var world = new XpWorld();
        var sequential = world.CreatePlayer(1, withResearch: true);
        var overlapping = world.CreatePlayer(2, withResearch: true);
        foreach (Player player in new[] { sequential, overlapping })
        {
            player.Stats.Set(CharacterStat.XP, 880);
            player.Stats.Set(CharacterStat.AlienXP, 50);
            player.Stats.Set(CharacterStat.AlienNextXP, 50);
            player.Stats.Set(CharacterStat.DeathXpPool, 200);
            player.Stats.Set(CharacterStat.UnsavedXP, 200);
            player.Stats.Set(CharacterStat.RegainXPPercentage, 10);
            Assert.IsTrue(player.TrySelectPersonalResearch(ResearchTier));
            player.SetPersonalResearchShare(50);
            player.Research.Set(ResearchTier, 80);
        }

        double cap = world.Gameplay.Xp.Caps.KillXp;
        WorldKillXpGrant[] grants = [new(false, Earned, WithSideBonus, cap, false), new(true, 0, 50, cap, false)];
        WorldKillXpPlan first = overlapping.PlanWorldKillXp(grants, world.Data, world.Gameplay);
        overlapping.SetXpGainOptions(suppressSecondXp ? 0x10 : 0);
        WorldKillXpPlan second = overlapping.PlanWorldKillXp(grants, world.Data, world.Gameplay, first);

        Assert.AreEqual(1, overlapping.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(880, overlapping.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(2, first.LevelAfter);
        Assert.AreEqual(2, second.LevelAfter);
        Assert.AreEqual(ResearchTier, first.Mutation.TrainedPerks!.Single());
        Assert.IsNull(second.Mutation.TrainedPerks);
        Assert.AreEqual(0, second.Levels.Count);
        Assert.IsFalse(second.Stats.ContainsKey(CharacterStat.PersonalResearchGoal));

        sequential.AwardXp(RawKillXp, XpSource.Kill);
        sequential.AwardAlienXp(40);
        sequential.SetXpGainOptions(suppressSecondXp ? 0x10 : 0);
        sequential.AwardXp(RawKillXp, XpSource.Kill);
        sequential.AwardAlienXp(40);

        overlapping.PublishWorldKillXp(first);
        overlapping.PublishWorldKillXp(second);
        foreach (CharacterStat stat in first.Stats.Keys.Concat(second.Stats.Keys).Distinct())
            Assert.AreEqual(sequential.Stats.GetOrZero(stat, StatDetail.Base),
                overlapping.Stats.GetOrZero(stat, StatDetail.Base), stat.ToString());
        Assert.AreEqual(xp, overlapping.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(pool, overlapping.Stats.GetOrZero(CharacterStat.DeathXpPool));
        Assert.AreEqual(1, overlapping.Stats.GetOrZero(CharacterStat.AlienLevel));
        Assert.AreEqual(40, overlapping.Stats.GetOrZero(CharacterStat.AlienXP));
        Assert.AreEqual(sequential.AvailableIp, overlapping.AvailableIp);
        CollectionAssert.AreEqual(sequential.Research.Snapshot(), overlapping.Research.Snapshot());
        CollectionAssert.AreEqual(sequential.TrainedPerks.Snapshot(), overlapping.TrainedPerks.Snapshot());
        Assert.AreEqual(1850, second.Mutation.Research!.Single().RemainingXp);
    }

    [TestMethod]
    public void RejectedPredecessorReplaysTheKillWithItsCapturedXpState()
    {
        using var world = new XpWorld();
        Player player = world.CreatePlayer(1);
        player.Stats.Set(CharacterStat.XP, 950);
        player.AddTimedEffect(1, CharacterStat.XPModifier, 20, DateTime.UtcNow.AddMinutes(1));
        player.Rebase();
        WorldKillXpPlan predecessor = player.PlanWorldKillXp(
            [new(false, Earned, WithSideBonus, 10, false)], world.Data, world.Gameplay);
        var captured = new Character.KillXpAttribution(1, [new(40, [player])], [], [], null, world.Data, world.Gameplay,
            world.Gameplay.Xp, shadowlands: false, freezeProgression: true);

        player.Stats.Set(CharacterStat.XP, 0);
        player.AddTimedEffect(1, CharacterStat.XPModifier, -100, DateTime.UtcNow.AddMinutes(1));
        player.SetXpGainOptions(0x10);
        player.Rebase();
        var accepted = captured.Plan(_ => predecessor).Awards.Single();
        var rejected = captured.Plan(_ => null).Awards.Single();

        Assert.AreEqual(70, accepted.Grants.Single().Earned);
        Assert.AreEqual(84, accepted.Grants.Single().Amount);
        Assert.AreEqual(1134, accepted.Plan.Stats[CharacterStat.XP]);
        Assert.AreEqual(73, rejected.Grants.Single().Earned);
        Assert.AreEqual(87, rejected.Grants.Single().Amount);
        Assert.AreEqual(1037, rejected.Plan.Stats[CharacterStat.XP]);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.XP));
    }

    [TestMethod]
    public void RejectedLevelUpCanRestoreAnAlienAwardForAGreyCandidate()
    {
        using var world = new XpWorld();
        Player player = world.CreatePlayer(1);
        player.Stats.Set(CharacterStat.Level, 2);
        player.Stats.Set(CharacterStat.XP, 2950);
        WorldKillXpPlan predecessor = player.PlanWorldKillXp(
            [new(false, Earned, WithSideBonus, 10, false)], world.Data, world.Gameplay);
        var captured = new Character.KillXpAttribution(1, [], [new(10000, [player])], [], null, world.Data, world.Gameplay,
            world.Gameplay.Xp, shadowlands: false, freezeProgression: true);

        Assert.AreEqual(3, predecessor.LevelAfter);
        CollectionAssert.AreEqual(new[] { player }, captured.Players);
        Assert.AreEqual(0, captured.Plan(_ => predecessor).Awards.Length);
        var restored = captured.Plan(_ => null).Awards.Single();
        Assert.AreSame(player, restored.Player);
        Assert.IsTrue(restored.Grants.Single().Alien);
        Assert.AreEqual(5, restored.Plan.Stats[CharacterStat.AlienXP]);
    }

    static WorldKillXpPlan CompareWithOrdinaryAward(XpWorld world, Player ordinary, Player durable)
    {
        var before = durable.Stats.GetEntries().ToArray();
        var researchBefore = durable.Research.Snapshot();
        var perksBefore = durable.TrainedPerks.Snapshot();
        WorldKillXpPlan plan = durable.PlanWorldKillXp(
            [new WorldKillXpGrant(false, Earned, WithSideBonus, world.Gameplay.Xp.Caps.KillXp, false)], world.Data, world.Gameplay);
        CollectionAssert.AreEqual(before, durable.Stats.GetEntries().ToArray());
        CollectionAssert.AreEqual(researchBefore, durable.Research.Snapshot());
        CollectionAssert.AreEqual(perksBefore, durable.TrainedPerks.Snapshot());

        ordinary.AwardXp(RawKillXp, XpSource.Kill);
        foreach (CharacterStatData stat in plan.Mutation.Stats)
            Assert.AreEqual(ordinary.Stats.GetOrZero((CharacterStat)stat.StatId, StatDetail.Base), stat.StatValue,
                ((CharacterStat)stat.StatId).ToString());
        durable.PublishWorldKillXp(plan);
        return plan;
    }

    sealed class XpWorld : IDisposable
    {
        readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("aorebirth-world-kill-xp-plan-");
        readonly ServiceProvider _services;
        readonly Playfield _playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
        readonly ResearchCatalog _research;
        internal IGameData Data { get; }
        internal GameplaySettings Gameplay { get; } = new()
        {
            Xp = new GameplayXp { GlobalModifier = 1.25, SideBonusPercent = 20 }
        };

        internal XpWorld()
        {
            File.WriteAllText(FilePath(GameDataPaths.XpFileName),
                """{"1":{"NextLevelXp":1000},"2":{"NextLevelXp":2000,"XPKillRange":1},"3":{"NextLevelXp":3000,"XPKillRange":1}}""");
            File.WriteAllText(FilePath(GameDataPaths.AlienXpFileName),
                """{"1":{"NextLevelXp":50,"MinLevel":2},"2":{"NextLevelXp":200,"MinLevel":10}}""");
            File.WriteAllText(FilePath(GameDataPaths.ResearchFileName), """
                {"PersonalResearch":[{"Tiers":[
                    {"Id":91001,"Tier":1,"Xp":1000,"MinLevel":1},
                    {"Id":91002,"Tier":2,"Xp":2000,"MinLevel":1}
                ]}]}
                """);
            Data = new GameDataStore(new StubLogger(), null, _root.FullName);
            _research = ResearchCatalog.Load(_root.FullName);
            _services = new ServiceCollection().AddSingleton(Data).AddSingleton(Gameplay)
                .AddSingleton(new PlayfieldLocality(1, null)).BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_playfield, _services);
            typeof(Playfield).GetField("_lifecycleSync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_playfield, new Lock());
            typeof(Playfield).GetField("_pendingStatRebases", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(_playfield, new ConcurrentDictionary<Character, byte>());
        }

        internal Player CreatePlayer(int instance, bool withResearch = false)
        {
            Player player;
            if (withResearch)
            {
                var items = new StubItemBuilder();
                player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = instance },
                    new StubLogger(), items) { ResearchCatalog = _research };
                player.Inventory.Apply(new CharacterHydrationResult(), instance, items);
            }
            else
            {
                player = TestWorld.CreatePlayer(instance);
            }
            player.Playfield = _playfield;
            player.Stats.Set(CharacterStat.Level, 1);
            player.Stats.Set(CharacterStat.XPModifier, 25);
            // Hydrate the fixture with explicitly persisted full vitals.
            player.Stats.Set(CharacterStat.PercentRemainingHealth, 100);
            player.Stats.Set(CharacterStat.PercentRemainingNano, 100);
            player.Rebase();
            return player;
        }

        string FilePath(string name) => Path.Combine(_root.FullName, name);

        public void Dispose()
        {
            _services.Dispose();
            File.Delete(FilePath(GameDataPaths.XpFileName));
            File.Delete(FilePath(GameDataPaths.AlienXpFileName));
            File.Delete(FilePath(GameDataPaths.ResearchFileName));
            _root.Delete();
        }
    }
}
