namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Characters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using static WorldKillXpPlanTests;

[TestClass]
public sealed class DirectArmorProgressionTests
{
    [TestMethod]
    [DataRow(1, 0)]
    [DataRow(3, 1)]
    public void DirectLevelGainWaitsForEveryArmorWriteAndPublishesOnce(int count, int rollbacks)
    {
        using var fixture = new Fixture();
        var player = fixture.Equip(count);
        var queue = fixture.Queue;
        queue.FailuresRemaining = rollbacks;
        Guid operation = Guid.Empty;
        queue.BeforeApply = intent =>
        {
            Assert.AreEqual(950, player.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(1, player.Stats.GetOrZero(CharacterStat.Level));
            Assert.IsTrue(player.Inventory.Armor.Content.Values.All(i => i.Quality == 1));
            Assert.AreSame(intent, queue.Pending.Single());
            Assert.AreEqual(count, intent.Progression!.Qualities.Count);
            Assert.AreEqual(0, intent.Grants.Length);
            operation = intent.OperationId;
        };
        player.AwardXp(160, XpSource.Kill);
        Assert.IsFalse(player.IsPersistenceQuarantined);
        Assert.AreEqual(1 + rollbacks, queue.Attempts);
        Assert.AreEqual(operation, queue.Applied.Single());
        Assert.AreEqual(1050, player.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(2, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(count, player.Inventory.Armor.Content.Count);
        foreach (var (slot, item) in player.Inventory.Armor.Content)
        {
            Assert.AreEqual(1000 + slot, item.InstanceId);
            Assert.AreEqual(2, item.Quality);
            Assert.AreEqual(item.Quality, queue.Qualities[item.InstanceId]);
        }
        fixture.Delivery.Request(player, reconnect: true);
        fixture.World.Drain(player);
        Assert.AreEqual(1, queue.Applied.Count);
        Assert.AreEqual(1050, player.Stats.GetOrZero(CharacterStat.XP));
    }

    [TestMethod]
    public void MultiLevelRewardUsesTemplateLimitAndDoesNotRescaleCappedPiece()
    {
        using var fixture = new Fixture();
        var player = fixture.Equip(1, maximum: 2);
        player.AwardLevelPercentXp(300);
        fixture.World.Drain(player);
        Assert.AreEqual(3, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(2, fixture.Queue.Committed.Single().Qualities.Single().FinalQuality);
        Assert.AreEqual(2, player.Inventory.Armor.Content[24].Quality);
        Assert.AreEqual(0, InventoryMoveService.PlanLevelingArmor(player, 4, fixture.Builder).Length);
    }

    [TestMethod]
    public void ConflictingSecondItemLeavesAllProgressAndFirstItemUnpublished()
    {
        using var fixture = new Fixture();
        var player = fixture.Equip(2);
        fixture.Queue.Qualities[1025] = 3;
        player.AwardXp(160, XpSource.Kill);
        fixture.World.Drain(player);

        Assert.IsTrue(player.IsPersistenceQuarantined);
        Assert.AreEqual(1, fixture.Queue.Pending.Count);
        Assert.AreEqual(0, fixture.Queue.Applied.Count);
        Assert.AreEqual(950, player.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(1, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(1, fixture.Queue.Qualities[1024]);
        Assert.AreEqual(3, fixture.Queue.Qualities[1025]);
        Assert.IsTrue(player.Inventory.Armor.Content.Values.All(item => item.Quality == 1));
    }

    [TestMethod]
    public void LostEnqueueResponseLeavesOneRecoverableIntentWithoutPublishing()
    {
        using var fixture = new Fixture();
        var player = fixture.Equip(1);
        fixture.Queue.LoseEnqueueAcknowledgement = true;
        player.AwardXp(160, XpSource.Kill);
        Assert.IsTrue(player.IsPersistenceQuarantined);
        Assert.AreEqual(950, player.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(1, player.Inventory.Armor.Content[24].Quality);
        Assert.AreEqual(0, fixture.Queue.Attempts);
        Assert.AreEqual(1, fixture.Queue.Pending.Count);
        Assert.AreEqual(2, fixture.Queue.Pending.Single().Progression!.Qualities.Single().FinalQuality);
    }

    [TestMethod]
    public void NoArmorChangeDoesNotEnqueueOrQueryPersistence()
    {
        using var fixture = new Fixture();
        var player = fixture.Equip(1, maximum: 1);
        player.AwardXp(160, XpSource.Kill);
        Assert.AreEqual(2, player.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(1, player.Inventory.Armor.Content[24].Quality);
        Assert.AreEqual(0, fixture.Queue.Pending.Count);
        Assert.AreEqual(0, fixture.Queue.Reads);
    }

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(false, false, true)]
    public void OrdinaryTeamKillContinuesPastArmorLevelUp(bool staleQuality, bool lostResponse, bool unpersisted)
    {
        using var fixture = new Fixture();
        var wearer = fixture.Equip(3);
        var first = fixture.World.CreatePlayer(18);
        var last = fixture.World.CreatePlayer(19);
        fixture.World.Attach(first);
        fixture.World.Attach(last);
        var queue = fixture.Queue;
        if (unpersisted)
            wearer.Inventory.Armor.Content[25].IsPersisted = false;
        if (staleQuality)
            queue.Qualities[1025] = 3;
        queue.LoseEnqueueAcknowledgement = lostResponse;
        var kill = new Character.KillXpAttribution(1, [new(1000, [first, wearer, last])], [], [], null,
            fixture.World.Data, fixture.World.Gameplay, fixture.World.Gameplay.Xp, shadowlands: false, freezeProgression: false);

        kill.AwardOrdinary();

        Assert.AreEqual(100, first.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(100, last.Stats.GetOrZero(CharacterStat.XP));
        bool failed = staleQuality || lostResponse || unpersisted;
        if (unpersisted)
            Assert.AreEqual(0, queue.Attempts);
        Assert.AreEqual(failed, wearer.IsPersistenceQuarantined);
        Assert.AreEqual(failed ? 950 : 1050, wearer.Stats.GetOrZero(CharacterStat.XP));
        Assert.AreEqual(failed ? 1 : 0, queue.Pending.Count);
        Assert.AreEqual(failed ? 0 : 1, queue.Applied.Count);
        if (failed)
        {
            var head = queue.Pending.Single();
            Assert.AreEqual(wearer.Identity.Instance, head.CharacterId);
            Assert.AreNotEqual(Guid.Empty, head.OperationId);
            Assert.AreEqual(3, head.Progression!.Qualities.Count);

            // Another kill while the quarantined owner is offline must not consume or replace the head.
            var next = new Character.KillXpAttribution(1, [new(1000, [first, last])], [], [], null,
                fixture.World.Data, fixture.World.Gameplay, fixture.World.Gameplay.Xp, shadowlands: false, freezeProgression: false);
            next.AwardOrdinary();
            Assert.AreEqual(200, first.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(200, last.Stats.GetOrZero(CharacterStat.XP));
            Assert.AreEqual(head.OperationId, queue.Pending.Single().OperationId);
            Assert.AreEqual(0, queue.Applied.Count);
        }
    }

    [TestMethod]
    public void FrozenKillKeepsAllThreeProjectionsButUnpersistedPieceCannotCommit()
    {
        using var fixture = new Fixture();
        var wearer = fixture.Equip(2);
        var first = fixture.World.CreatePlayer(18);
        var last = fixture.World.CreatePlayer(19);
        wearer.Inventory.Armor.Content[25].IsPersisted = false;
        var kill = new Character.KillXpAttribution(1, [new(1000, [first, wearer, last])], [], [], null,
            fixture.World.Data, fixture.World.Gameplay, fixture.World.Gameplay.Xp, shadowlands: false, freezeProgression: true);
        var batch = new WorldKillXpBatch(kill, new Dictionary<Player, WorldKillXpBatch>(),
            new Dictionary<Player, WorldKillXpPlan>());
        batch.Refresh();
        Guid operation = batch.Operation;
        batch.Refresh();
        Assert.AreEqual(operation, batch.Operation);
        CollectionAssert.AreEquivalent(new[] { 17, 18, 19 }, batch.Awards.Select(a => a.CharacterId).ToArray());
        var armorPlan = batch.AwardPlan(wearer)!;
        Assert.AreEqual(2, armorPlan.Mutation.Qualities.Count);
        Assert.ThrowsExactly<InvalidOperationException>(() => armorPlan.RequirePersistedArmor());
        foreach (var peer in new[] { first, last })
        {
            var plan = batch.AwardPlan(peer)!;
            plan.RequirePersistedArmor();
            Assert.AreEqual(100, plan.Stats[CharacterStat.XP]);
        }
        Assert.AreEqual(950, wearer.Stats.GetOrZero(CharacterStat.XP));
    }

    sealed class Fixture : IDisposable
    {
        readonly CharacterSnapshotService _snapshots = CreateSnapshots();
        readonly StubCatalog _catalog = new();
        internal readonly ItemBuilder Builder;
        internal readonly QueueDao Queue;
        internal readonly WorldKillXpDelivery Delivery;
        internal readonly XpWorld World;

        internal Fixture()
        {
            var dao = DispatchProxy.Create<ICharacterPersistenceDao, QueueDao>();
            Queue = (QueueDao)dao;
            Delivery = new WorldKillXpDelivery(dao, _snapshots, new StubLogger());
            Builder = new ItemBuilder(_catalog, new StubLogger());
            World = new XpWorld(Builder, Delivery);
        }

        internal Player Equip(int pieces, int maximum = 200)
        {
            var player = World.CreatePlayer(17);
            player.Stats.Set(CharacterStat.XP, 950);
            int[] lows = [163426, 163430, 163422];
            for (int i = 0; i < pieces; i++)
            {
                int low = lows[i], slot = 24 + i;
                _catalog.Add(low, 1).Add(low + 1, maximum);
                _catalog.Require(low).Stats[CharacterStat.MoreFlags] = 0x800;
                _catalog.Require(low + 1).Stats[CharacterStat.MoreFlags] = 0x800;
                var item = Builder.Create(low, low + 1, 1, ItemSource.Command, 1, 1000 + slot);
                item.IsPersisted = true;
                Assert.IsTrue(player.Inventory.Armor.Add(slot, item));
                Queue.Qualities[item.InstanceId] = 1;
            }
            World.Attach(player);
            return player;
        }

        public void Dispose()
        {
            World.Dispose();
            _snapshots.Dispose();
        }
    }
}
