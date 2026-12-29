namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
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
    [DataRow(80, 1980, true)]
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
    public void RecoveredResearchCompletionPublishesTheFinishedTierAndNewGoal()
    {
        using var world = new XpWorld();
        var player = world.CreatePlayer(1, withResearch: true);
        Assert.IsTrue(player.TrySelectPersonalResearch(ResearchTier));
        player.Research.Set(ResearchTier, 80);

        var mutation = new WorldKillXpMutation
        {
            Stats = [new CharacterStatData { StatId = (int)CharacterStat.PersonalResearchGoal, StatValue = NextResearchTier }],
            Research = [],
            TrainedPerks = [ResearchTier]
        };
        WorldKillXpPlan restored = player.RestoreWorldKillXpPlan(mutation, world.Data);
        CollectionAssert.AreEqual(
            new[] { new WorldKillResearchUpdate(ResearchTier, 0, NextResearchTier, 0),
                new WorldKillResearchUpdate(NextResearchTier, 0, NextResearchTier, 2000) },
            restored.ResearchUpdates.ToArray());
        player.PublishWorldKillXp(restored);
        Assert.IsTrue(player.TrainedPerks.Contains(ResearchTier));
        Assert.AreEqual(0, player.Research.Snapshot().Length);
        Assert.AreEqual(NextResearchTier, player.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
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
        Assert.AreEqual(1830, second.Mutation.Research!.Single().RemainingXp);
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

    [TestMethod]
    public void StaleArmorPlanLeavesHeadAndLaterAwardsUntouched()
    {
        var dao = DispatchProxy.Create<ICharacterPersistenceDao, QueueDao>();
        var queue = (QueueDao)dao;
        using var snapshots = CreateSnapshots();
        var delivery = new WorldKillXpDelivery(dao, snapshots, new StubLogger());
        using var world = ArmoredWorld(delivery);
        Player player = Login(world, queue);
        Guid[] operations = EnqueueAwards(dao, world, player, 2);
        var change = queue.Pending[0].Progression!.Qualities.Single();
        change.ExpectedQuality = 3; // The stored projection disagrees with the equipped instance.

        delivery.Request(player);
        bool released = false;
        Assert.IsTrue(player.SaveState.DeferExperience(() => released = true));
        world.Drain(player);

        Assert.IsFalse(released);
        Assert.IsTrue(player.IsPersistenceQuarantined);
        Assert.AreEqual(0, queue.Attempts);
        CollectionAssert.AreEqual(operations, queue.Pending.Select(row => row.OperationId).ToArray());
        AssertUnchanged(player);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public void FailedQueueReadCannotReleaseLaterProgressionAheadOfTheHead(int failures)
    {
        var dao = DispatchProxy.Create<ICharacterPersistenceDao, QueueDao>();
        var queue = (QueueDao)dao;
        using var snapshots = CreateSnapshots();
        var delivery = new WorldKillXpDelivery(dao, snapshots, new StubLogger());
        using var world = ArmoredWorld(delivery);
        Player player = Login(world, queue);
        var operations = EnqueueAwards(dao, world, player, 2);
        queue.ReadFailuresRemaining = failures;
        delivery.Request(player);
        int? appliedWhenReleased = null;
        Assert.IsTrue(player.SaveState.DeferExperience(() => appliedWhenReleased = queue.Applied.Count));
        world.Drain(player);

        if (failures == 1)
        {
            Assert.AreEqual(2, appliedWhenReleased);
            AssertApplied(player, queue, operations, 1);
            return;
        }
        Assert.IsNull(appliedWhenReleased);
        Assert.AreEqual(2, queue.Reads);
        Assert.IsTrue(player.IsPersistenceQuarantined);
        Assert.AreEqual(0, queue.Attempts);
        CollectionAssert.AreEqual(operations, queue.Pending.Select(row => row.OperationId).ToArray());
        AssertUnchanged(player);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FreshLoginResumesOnlyUncommittedRowsAfterRollbackOrLostAcknowledgement(bool committedWithoutAck)
    {
        var dao = DispatchProxy.Create<ICharacterPersistenceDao, QueueDao>();
        var queue = (QueueDao)dao;
        Guid[] operations;
        using (var snapshots = CreateSnapshots())
        {
            var delivery = new WorldKillXpDelivery(dao, snapshots, new StubLogger());
            using var world = ArmoredWorld(delivery);
            Player player = Login(world, queue);
            operations = EnqueueAwards(dao, world, player, 2);
            queue.FailuresRemaining = committedWithoutAck ? 0 : 2;
            queue.LoseAcknowledgement = committedWithoutAck;

            delivery.Request(player);
            world.Drain(player);

            Assert.IsTrue(player.IsPersistenceQuarantined);
            Assert.IsTrue(((RecordingZoneSession)player.Session!).IsClosed);
            Assert.AreEqual(committedWithoutAck ? 1 : 2, queue.Attempts);
            Assert.AreEqual(committedWithoutAck ? 2 : 1, queue.Quality);
            Assert.AreEqual(committedWithoutAck ? 1 : 0, queue.Committed.Count);
            Assert.AreEqual(operations[committedWithoutAck ? 1 : 0], queue.Pending[0].OperationId);
            AssertUnchanged(player);
        }

        // No retained Player, request generation or in-memory award plan survives this restart.
        using var freshSnapshots = CreateSnapshots();
        var restarted = new WorldKillXpDelivery(dao, freshSnapshots, new StubLogger());
        using var fresh = ArmoredWorld(restarted);
        restarted.SynchronizeBeforeHydration(421);
        var restored = Login(fresh, queue);
        restarted.Request(restored);
        fresh.Drain(restored);
        AssertApplied(restored, queue, operations, committedWithoutAck ? 0 : 1);
    }

    [TestMethod]
    public void ZoningReconnectRetiresOldReadAndDrainsMixedQueueExactlyOnce()
    {
        var dao = DispatchProxy.Create<ICharacterPersistenceDao, QueueDao>();
        var queue = (QueueDao)dao;
        using var snapshots = CreateSnapshots();
        var delivery = new WorldKillXpDelivery(dao, snapshots, new StubLogger());
        using var source = ArmoredWorld(delivery);
        using var destination = ArmoredWorld(delivery);
        Player player = Login(source, queue);
        Guid[] operations = EnqueueAwards(dao, source, player, 51);
        queue.FailuresRemaining = 1; // Only the first head commit rolls back.
        delivery.Request(player);
        source.WaitForProjection();
        var oldSession = (RecordingZoneSession)player.Session!;
        oldSession.UnbindPlayer();
        destination.Attach(player);
        delivery.Request(player, reconnect: true);
        delivery.Request(player);
        source.Tick(); // Forward the original read onto the new owner after reconnect.
        destination.Drain(player);
        delivery.Request(player);
        destination.Drain(player);

        Assert.AreEqual(0, oldSession.Sent.OfType<NewLevelMessage>().Count());
        Assert.AreEqual(operations.Length + 1, queue.Attempts);
        AssertApplied(player, queue, operations, 1);
    }

    static XpWorld ArmoredWorld(WorldKillXpDelivery delivery)
    {
        var catalog = new StubCatalog().Add(811, 1).Add(812, 10);
        catalog.Require(811).Stats[CharacterStat.MoreFlags] = 0x800;
        catalog.Require(812).Stats[CharacterStat.MoreFlags] = 0x800;
        return new XpWorld(new ItemBuilder(catalog, new StubLogger()), delivery);
    }

    static Player Login(XpWorld world, QueueDao queue)
    {
        Player player = world.CreatePlayer(421, withResearch: true);
        var stats = CharacterHydrationValidator.RequiredSpawnStats.ToDictionary(stat => stat, _ => 1);
        stats[CharacterStat.Flags] = 0;
        stats[CharacterStat.XP] = 950;
        stats[CharacterStat.PersonalResearchLevel] = 50;
        stats[CharacterStat.PersonalResearchGoal] = ResearchTier;
        foreach (var row in queue.Committed.SelectMany(write => write.Stats))
        {
            stats[(CharacterStat)row.StatId] = row.StatValue;
        }
        var research = queue.Committed.LastOrDefault(write => write.Research != null)?.Research;
        var perks = queue.Committed.LastOrDefault(write => write.TrainedPerks != null)?.TrainedPerks;
        new PlayerHydrator(player.Playfield!.GetRequiredService<IItemBuilder>(), world.Data).Apply(player, new CharacterHydrationResult
        {
            Character = new CharacterRecord { Id = 421, Name = "QueueTest", Playfield = 1, HeadingW = 1 },
            Stats = stats.Select(pair => new StatRecord { StatId = (int)pair.Key, StatValue = pair.Value }).ToArray(),
            TrainedPerkIds = perks?.ToArray() ?? [],
            Research = research?.Select(row => new ResearchProgressRecord(row.ResearchId, row.RemainingXp)).ToArray()
                ?? [new ResearchProgressRecord(ResearchTier, 80)],
            Items = [new ItemInstanceRecord
            {
                InstanceId = 49001, ContainerInstance = 421, ContainerType = (int)IdentityType.ArmorPage,
                ContainerPlacement = 17, LowId = 811, HighId = 812, Quality = queue.Quality, StackCount = 1
            }]
        });
        player.Rebase();
        world.Attach(player);
        return player;
    }

    static Guid[] EnqueueAwards(ICharacterPersistenceDao dao, XpWorld world, Player player, int count)
    {
        var operations = new Guid[count];
        WorldKillXpPlan? previous = null;
        for (int index = 0; index < count; index++)
        {
            operations[index] = Guid.NewGuid();
            WorldKillXpGrant[] grants = [index == 0
                ? new(false, Earned, WithSideBonus, 10, false, true)
                : new(false, 40, 40, 10, false, true)];
            previous = player.PlanWorldKillXp(grants, world.Data, world.Gameplay, previous);
            // Alternate frozen projections with grants requiring calculation at delivery.
            dao.EnqueueWorldKillXp(operations[index],
                [new WorldKillXpAward(player.Identity.Instance, grants, index % 2 == 0 ? previous.Mutation : null)]);
        }
        return operations;
    }

    static void AssertUnchanged(Player player)
    {
        Assert.AreEqual(950, player.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(1, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(1, player.Inventory.Armor.Content[17].Quality);
        Assert.AreEqual(80, player.Research.Snapshot().Single().Value);
        Assert.IsFalse(player.TrainedPerks.Contains(ResearchTier));
        Assert.AreEqual(0, ((RecordingZoneSession)player.Session!).Sent.OfType<NewLevelMessage>().Count());
    }

    static void AssertApplied(Player player, QueueDao queue, Guid[] operations, int publishedLevels)
    {
        Assert.IsFalse(player.IsPersistenceQuarantined);
        Assert.AreEqual(0, queue.Pending.Count);
        CollectionAssert.AreEqual(operations, queue.Applied.ToArray());
        var change = queue.Committed.SelectMany(write => write.Qualities).Single();
        Assert.AreEqual((49001, 1, 2), (change.InstanceId, change.ExpectedQuality, change.FinalQuality));
        Assert.AreEqual(2, queue.Quality);
        Assert.AreEqual(2, player.Inventory.Armor.Content[17].Quality);
        Assert.AreEqual(2, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(publishedLevels, ((RecordingZoneSession)player.Session!).Sent.OfType<NewLevelMessage>().Count());
        // The first grant finishes tier one and awards the capped 100 XP. Every other
        // grant splits evenly between XP and the new tier, with no second completion.
        int laterShare = (operations.Length - 1) * 20;
        Assert.AreEqual(1050 + laterShare, player.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(NextResearchTier, player.Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
        Assert.IsTrue(player.Research.TryGetRemaining(NextResearchTier, out int remaining));
        Assert.AreEqual(1980 - laterShare, remaining);
        CollectionAssert.AreEqual(new[] { ResearchTier }, player.TrainedPerks.Snapshot());
        Assert.AreEqual(1, queue.Committed.Count(write => write.TrainedPerks != null));
    }

    internal static CharacterSnapshotService CreateSnapshots()
        => new(DispatchProxy.Create<ICharacterRepository, QueueDao>(),
            DispatchProxy.Create<IStatRepository, QueueDao>(), new StubLogger());

    // Only the persistence boundary is simulated. Queue order, lease checks, dispatch,
    // retries, planning and publication run through the actual delivery service.
    public class QueueDao : DispatchProxy
    {
        readonly Lock _gate = new();
        long _nextId;
        internal List<WorldKillXpPending> Pending { get; } = [];
        internal List<WorldKillXpMutation> Committed { get; } = [];
        internal List<Guid> Applied { get; } = [];
        internal Dictionary<int, int> Qualities { get; } = [];
        internal int Quality = 1;
        internal int FailuresRemaining;
        internal int ReadFailuresRemaining;
        internal int Attempts;
        internal int Reads;
        internal bool LoseAcknowledgement;
        internal bool LoseEnqueueAcknowledgement;
        internal int RejectCharacter;
        internal Action<WorldKillXpPending>? BeforeApply;

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            object?[] args = arguments!;
            lock (_gate)
            {
                switch (method!.Name)
                {
                    case nameof(ICharacterPersistenceDao.EnqueueArmorProgression):
                        if (!((Func<bool>)args[3]!)())
                            throw new InvalidOperationException("Character ownership expired.");
                        if (Pending.Any(row => row.CharacterId == (int)args[1]!))
                            throw new InvalidOperationException("An older award must be processed first.");
                        var head = new WorldKillXpPending(++_nextId, (Guid)args[0]!, (int)args[1]!,
                            [], (WorldKillXpMutation)args[2]!);
                        Pending.Add(head);
                        if (LoseEnqueueAcknowledgement)
                            throw new CharacterPersistenceCommitOutcomeUnknownException(new IOException("Lost enqueue response."));
                        return head;
                    case nameof(ICharacterPersistenceDao.EnqueueWorldKillXp):
                        foreach (var award in (IReadOnlyList<WorldKillXpAward>)args[1]!)
                        {
                            Pending.Add(new WorldKillXpPending(++_nextId, (Guid)args[0]!, award.CharacterId,
                                award.Grants, award.Progression));
                        }
                        return null;
                    case nameof(ICharacterPersistenceDao.SynchronizeWorldKillXp):
                        return null;
                    case nameof(ICharacterPersistenceDao.LoadPendingWorldKillXp):
                        Reads++;
                        if (ReadFailuresRemaining > 0)
                        {
                            ReadFailuresRemaining--;
                            throw new IOException("Injected queue read failure.");
                        }
                        return Pending.Where(row => row.CharacterId == (int)args[0]!).Take(64).ToArray();
                    case nameof(ICharacterPersistenceDao.TryApplyWorldKillXp):
                        return Apply((WorldKillXpPending)args[0]!, (WorldKillXpMutation)args[1]!, (Func<bool>)args[2]!);
                    default:
                        throw new NotSupportedException(method.Name);
                }
            }
        }

        bool Apply(WorldKillXpPending row, WorldKillXpMutation mutation, Func<bool> ownsCharacter)
        {
            Attempts++;
            BeforeApply?.Invoke(row);
            // The durable head is per character even when a team shares an operation.
            var head = Pending.FirstOrDefault(candidate => candidate.CharacterId == row.CharacterId);
            if (!ownsCharacter() || row.CharacterId == RejectCharacter || head == null
                || row.QueueId != head.QueueId || row.OperationId != head.OperationId)
                return false;

            if (mutation.Qualities.Any(armor => armor.ExpectedQuality != Qualities.GetValueOrDefault(armor.InstanceId, Quality)))
                throw new InvalidOperationException("Stale persisted armor quality.");
            if (FailuresRemaining > 0)
            {
                FailuresRemaining--;
                throw new InvalidOperationException("Injected transaction rollback.");
            }

            foreach (var armor in mutation.Qualities)
            {
                Qualities[armor.InstanceId] = armor.FinalQuality;
            }
            Quality = mutation.Qualities.FirstOrDefault()?.FinalQuality ?? Quality;
            Pending.Remove(head);
            Applied.Add(row.OperationId);
            Committed.Add(mutation);
            if (LoseAcknowledgement)
            {
                LoseAcknowledgement = false;
                throw new CharacterPersistenceCommitOutcomeUnknownException(new IOException("Lost commit response."));
            }
            return true;
        }
    }

    internal sealed class XpWorld : IDisposable
    {
        readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("aorebirth-world-kill-xp-plan-");
        readonly ServiceProvider _services;
        readonly Playfield _playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
        readonly PlayfieldManager _manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
        readonly PlayfieldInboundQueue _inbound = new();
        readonly Lock _tick = new();
        readonly IItemBuilder? _items;
        readonly ResearchCatalog _research;
        internal IGameData Data { get; }
        internal GameplaySettings Gameplay { get; } = new()
        {
            Xp = new GameplayXp { GlobalModifier = 1.25, SideBonusPercent = 20 }
        };

        internal XpWorld(IItemBuilder? items = null, WorldKillXpDelivery? delivery = null)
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
            _items = items;
            var services = new ServiceCollection().AddSingleton(Data).AddSingleton(Gameplay)
                .AddSingleton(new PlayfieldLocality(1, null));
            if (items != null)
            {
                services.AddSingleton(items);
            }
            if (delivery != null)
            {
                Set(_manager, "<WorldKillXp>k__BackingField", delivery);
                // As in production, the playfield exposes the manager, not the root service provider.
            }
            Set(_manager, "_sync", new Lock());
            Set(_manager, "_playersByCharacterId", new Dictionary<int, Player>());
            _services = services.AddSingleton(_manager).BuildServiceProvider();
            Set(_playfield, "_serviceProvider", _services);
            Set(_playfield, "_lifecycleSync", new Lock());
            Set(_playfield, "_pendingStatRebases", new ConcurrentDictionary<Character, byte>());
            Set(_playfield, "_playfieldManager", _manager);
            Set(_playfield, "_tickSync", _tick);
            Set(_playfield, "_inbound", _inbound);

            static void Set(object target, string field, object value)
                => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
        }

        internal RecordingZoneSession Attach(Player player)
        {
            player.Playfield = _playfield;
            var session = new RecordingZoneSession { State = SessionState.InPlay };
            player.EnterOnline(session);
            Assert.AreSame(player, session.Player);
            _manager.RegisterPlayer(player);
            return session;
        }

        internal void Tick()
        {
            lock (_tick)
            {
                _inbound.Drain(null!, null!, _playfield);
            }
        }

        internal void WaitForProjection()
            => Assert.IsTrue(SpinWait.SpinUntil(() => _inbound.HasPendingItems, TimeSpan.FromSeconds(5)),
                "The queue read did not post its projection.");

        internal void Drain(Player player)
        {
            Assert.IsTrue(SpinWait.SpinUntil(() =>
            {
                Tick();
                return !player.SaveState.WorldKillXpDraining && !player.SaveState.ProgressionPending;
            }, TimeSpan.FromSeconds(10)), "The XP delivery did not settle.");
        }

        internal Player CreatePlayer(int instance, bool withResearch = false)
        {
            Player player;
            if (withResearch || _items != null)
            {
                IItemBuilder items = _items ?? new StubItemBuilder();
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
