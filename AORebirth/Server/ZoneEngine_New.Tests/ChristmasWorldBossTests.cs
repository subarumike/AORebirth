namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ChristmasWorldBossTests
{
    [TestMethod]
    public void WorldEventNeedsOneFixedPlacementAndNativeProtectionNotices()
    {
        var data = RequirementMaskTests.Data;
        var items = QuestDungeonDestinationTests.RuntimeItems.Value;
        var policy = MonsterCombatRulesCatalog.For(data.RootPath);
        Assert.IsTrue(policy.TryGet("FATM", out var rules));
        Assert.IsNotNull(rules.WorldEvent);
        var schedule = rules.WorldEvent!;
        schedule.Validate("FATM", rules, items, data);
        Assert.AreEqual(615, schedule.Playfield);
        var point = data.GetPlayfieldSpawns(schedule.Playfield).Spawns.Single(p => p.HashText == "FATM");
        Assert.AreEqual((220, 220, 32400, 100), (point.MinLevel, point.MaxLevel, point.RespawnTime, point.RespawnChance));
        CollectionAssert.AreEqual(new[] { 2853.7139f, 13f, 283.8478f }, point.Position);
        Assert.IsTrue(items.TryGet(rules.SpawnProtection!.NanoId, out var shield));
        Assert.AreEqual(90000, NanoSpell.From(shield).DurationCentiseconds);
        StringAssert.Contains(MonsterWorldEvent.Notice(shield, EventType.OnUse), "2900");
        StringAssert.Contains(MonsterWorldEvent.Notice(shield, EventType.OnTerminate), "no longer immortal");
        Assert.ThrowsExactly<InvalidDataException>(() => (schedule with { ControlNano = shield.Id })
            .Validate("FATM", rules, items, data));
        Assert.ThrowsExactly<InvalidDataException>(() => schedule.Validate("missing-placement", rules, items, data));
    }

    sealed class BatchDraw(int costume, int reaper, int ordinary) : Random
    {
        public int BatchRolls { get; private set; }
        public override int Next(int maxValue) => maxValue == 100 ? BatchRolls++ == 0 ? costume : reaper : 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override long NextInt64(long maxValue) => ordinary % maxValue;
    }

    [TestMethod]
    public void WorldCorpseUsesTwoSeparateGroupRollsAndNineVerifiedOrdinaryCandidates()
    {
        var data = RequirementMaskTests.Data;
        var items = QuestDungeonDestinationTests.RuntimeItems.Value;
        var minter = new HashItemMinter(data, items, new ItemBuilder(items, new StubInstanceIdAllocator(), new StubLogger()));
        Assert.IsTrue(data.TryResolveMobTemplate("FATM", 220, out var mob));
        var observed = new HashSet<int>();
        foreach (int costume in new[] { 49, 50 })
        foreach (int reaper in new[] { 49, 50 })
        foreach (int ticket in Enumerable.Range(0, 9))
        {
            var rng = new BatchDraw(costume, reaper, ticket);
            var drops = new List<(int LowId, int HighId, int Quality)>();
            LootableDynel.RollItemTable(mob.ItemTable, 220, minter, Corpse.LootCapacity, 25, drops, rng);
            Assert.AreEqual(2, rng.BatchRolls);
            Assert.IsTrue(drops.All(row => row.LowId == row.HighId && row.Quality == 1));
            Assert.AreEqual(costume == 49 ? 6 : 0, drops.Count(row => row.LowId == 296475));
            Assert.AreEqual(reaper == 49 ? 2 : 0, drops.Count(row => row.LowId == 304223));
            var extras = drops.Select(row => row.LowId).Where(id => id is not (296475 or 304223)).ToArray();
            Assert.AreEqual(2, extras.Length);
            Assert.AreNotEqual(extras[0], extras[1]);
            observed.UnionWith(extras);
        }
        CollectionAssert.AreEquivalent(new[] { 259904, 304220, 289557, 294192, 259943, 294529, 289433, 274003, 274002 },
            observed.ToArray());
    }
}
