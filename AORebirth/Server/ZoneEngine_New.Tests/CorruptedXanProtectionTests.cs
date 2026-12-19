namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class CorruptedXanProtectionTests
{
    const int NoAttack = 242892;
    const int Immortal = 242890;
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    TriggerTestWorld World(int playfield)
        => new(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog, playfieldId: playfield);

    SpawnService Spawns(TriggerTestWorld world)
    {
        // The NPC route does not use player login, trading or character saves.
        static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var field = world.Playfield;
        // This fixture has no terrain geometry. Keep the authored placement height.
        field.GetRequiredService<WorldSimulationAccess>().Instance = null;
        return new SpawnService(field.GetRequiredService<IServiceProvider>(), world.Registry, new StubLogger(),
            field, Unused<PlayfieldManager>(), RequirementMaskTests.Data, items, field.GetRequiredService<HashItemMinter>(),
            field.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(), Unused<CharacterSnapshotService>());
    }

    static NpcCharacter Spawn(SpawnService spawns, int playfield, string hash, int level)
    {
        var data = RequirementMaskTests.Data;
        var point = data.GetPlayfieldSpawns(playfield).Spawns.First(p =>
            p.HashText == hash && p.MinLevel <= level && level <= p.MaxLevel);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
        return spawns.SpawnMob(template, new(point.Position[0], point.Position[1], point.Position[2]),
            level: level, spawnHash: hash, attachDefaultBrain: false);
    }

    [TestMethod]
    [DataRow(4328, 220)]
    [DataRow(4328, 230)]
    [DataRow(4329, 235)]
    [DataRow(4330, 240)]
    [DataRow(4389, 239)]
    public void XanLenCanFightAndTakeDamageOnTheFirstTick(int playfield, int level)
    {
        using var world = World(playfield);
        var npc = Spawn(Spawns(world), playfield, "LDOT", level);
        Assert.AreEqual("Corrupted Xan-Len", npc.Name);
        Assert.AreEqual(level, npc.Stats.Get(CharacterStat.Level));
        var attacker = TestWorld.CreatePlayer(7100);
        int initialHealth = npc.Stats.Get(CharacterStat.Health);
        Assert.IsFalse(npc.ApplyDamage(attacker, 25, HitType.Normal));
        Console.WriteLine($"Xan-Len PF{playfield} level {level}: immortal={npc.TryGetBuff(Immortal, out _)}, combat restricted={npc.CombatRestricted}, damage received={initialHealth - npc.Stats.Get(CharacterStat.Health)}");
        AssertNoGrace(npc);
        Assert.IsFalse(npc.Equipment.Content.Values.Any(item => item.LowId == NoAttack));
        Assert.IsTrue(CombatRules.CanAttack(npc, attacker));
        Assert.AreEqual(initialHealth - 25, npc.Stats.Get(CharacterStat.Health));
        Assert.IsTrue(npc.TryGetBuff(234377, out _));
    }

    static Buff AssertGrace(NpcCharacter npc)
    {
        Assert.IsTrue(npc.Equipment.Content.Values.Any(item => item.LowId == NoAttack));
        var active = npc.Buffs.Single(b => b.Id == Immortal);
        Assert.AreEqual(38000, active.DurationCentiseconds);
        Assert.AreEqual(npc.Identity, active.Source);
        Assert.IsTrue(npc.CombatRestricted);
        var entry = npc.BuildSpawnMessage().ActiveNanos.Single(row => row.NanoIdentity.Instance == Immortal);
        Assert.AreEqual(active.NanoInstance, entry.NanoInstance);
        Assert.IsTrue(entry.Time1 > 0 && entry.Time1 <= 38000);
        Assert.AreEqual(entry.Time1, entry.Time2);
        return active;
    }

    static void AssertNoGrace(NpcCharacter npc)
    {
        Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
        Assert.IsFalse(npc.BuildSpawnMessage().ActiveNanos.Any(row => row.NanoIdentity.Instance == Immortal));
        Assert.IsFalse(npc.CombatRestricted);
    }

    static void ExpireGrace(NpcCharacter npc)
    {
        var active = AssertGrace(npc);
        NanoRuntime.Tick(npc, active.ExpiresAtUtc);
        npc.RebaseStats();
        AssertNoGrace(npc);
    }

    [TestMethod]
    [DataRow(4605, "LYOD", 196, "Kuir-Aman")]
    [DataRow(4605, "LYOD", 197, "Kuir-Aman")]
    [DataRow(4605, "YJEM", 195, "Kuir-Moor")]
    [DataRow(4005, "YJEM", 195, "Kuir-Moor")]
    [DataRow(4605, "ELLF", 205, "Kuir-Afat, The Custodian")]
    public void CombatSpawnsHaveTheirNormalDefensesWithoutImmortal(int playfield, string hash, int level, string name)
    {
        using var world = World(playfield);
        var spawns = Spawns(world);
        var npc = Spawn(spawns, playfield, hash, level);
        Assert.AreEqual(name, npc.Name);
        Assert.AreEqual(level, npc.Stats.Get(CharacterStat.Level));
        Assert.IsTrue(npc.Attackable);
        AssertNoGrace(npc);
        Assert.IsFalse(npc.Equipment.Content.Values.Any(item => item.LowId == NoAttack));
        Assert.IsTrue(npc.Equipment.Content.Values.Any(item => item.LowId == 234416), "Keep the Redeemed defense equipper.");
        Assert.IsTrue(npc.Equipment.Content.Values.Any(item => item.LowId == 239876), "Keep the wait-for-attack equipper.");
        Assert.IsTrue(npc.TryGetBuff(234377, out _), "Keep the Redeemed defense controller.");

        // An unregistered attacker exercises damage and death without awarding player XP in this fixture.
        var attacker = TestWorld.CreatePlayer(7100);
        Assert.IsTrue(CombatRules.CanAttack(npc, attacker));
        Assert.IsTrue(CombatRules.CanAttack(attacker, npc));
        int health = npc.Stats.Get(CharacterStat.Health);
        Assert.IsTrue(health > 25);
        Assert.IsFalse(npc.ApplyDamage(attacker, 25, HitType.Normal));
        Assert.AreEqual(health - 25, npc.Stats.Get(CharacterStat.Health));
        Assert.IsTrue(npc.ApplyDamage(attacker, health, HitType.Normal));
        Assert.IsTrue(npc.IsDead);
        Assert.AreEqual(npc.Identity, spawns.SpawnCorpse(npc).Owner);
        var next = Spawn(spawns, playfield, hash, level);
        Assert.AreNotEqual(npc.Identity, next.Identity);
        Assert.IsFalse(next.TryGetBuff(Immortal, out _));
    }

    static void TickPoint(HashSpawnSystem system, HashSpawnPoint point)
    {
        // Run the normal budget, eligibility and chance checks on just this authored point.
        var evaluate = typeof(HashSpawnSystem).GetMethod("EvaluateCell", BindingFlags.Instance | BindingFlags.NonPublic)!;
        evaluate.Invoke(system, [new List<HashSpawnPoint> { point }]);
    }

    [TestMethod]
    [DataRow("active")]
    [DataRow("removed")]
    [DataRow("overdue")]
    public void SleepingTalkTargetNeverRestartsGrace(string state)
    {
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false, 4313,
            RequirementMaskTests.Catalog, items);
        var point = world.Points.First(p => p.HashText == "CTTC");
        TickPoint(world.System, point);
        var first = (NpcCharacter)point.MembersSnapshot().Single();
        var active = AssertGrace(first);
        if (state == "removed")
            ExpireGrace(first);
        else
            // Advance the deadline into the past without ticking, or leave a partial duration.
            active.Shorten(TimeSpan.FromSeconds(state == "overdue" ? 381 : 100));
        DateTime deadline = active.ExpiresAtUtc;
        typeof(HashSpawnSystem).GetMethod("DespawnForSleep", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world.System, [point]);
        Assert.AreEqual(0, point.MemberCount);
        Assert.AreEqual(HashSpawnState.Alive, point.State);
        TickPoint(world.System, point);
        var awake = (NpcCharacter)point.MembersSnapshot().Single();
        Assert.AreNotEqual(first.Identity, awake.Identity);
        Assert.AreEqual(first.Stats.Get(CharacterStat.Level), awake.Stats.Get(CharacterStat.Level));
        if (state == "active")
        {
            Assert.AreEqual(deadline, AssertGrace(awake).ExpiresAtUtc);
            ExpireGrace(awake);
        }
        else
            AssertNoGrace(awake);
    }

    [TestMethod]
    [DataRow(4328, "LDOT", 240)]
    [DataRow(4389, "LDOT", 600)]
    [DataRow(4605, "YJEM", 1200)]
    public void TimedCorpseSwapAndRespawnNeedNoProtectionDelay(int playfield, string hash, int respawnSeconds)
    {
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false, playfield,
            RequirementMaskTests.Catalog, items);
        var point = world.Points.First(p => p.HashText == hash && p.RespawnTimeSeconds == respawnSeconds);
        Assert.AreEqual(100, point.RespawnChance);
        TickPoint(world.System, point);
        var first = (NpcCharacter)point.MembersSnapshot().Single();
        Assert.IsNotNull(first.Brain);
        AssertNoGrace(first);
        DateTime originalDeadline = point.NextSpawnTime;
        Assert.IsTrue(first.ApplyDamage(TestWorld.CreatePlayer(7101), first.Stats.Get(CharacterStat.Health), HitType.Normal));
        Assert.IsTrue(first.IsDead);
        Assert.AreEqual(HashSpawnState.Alive, point.State);
        Assert.AreEqual(originalDeadline, point.NextSpawnTime);
        Assert.AreEqual(1, point.MemberCount);
        Assert.IsFalse(world.Registry.Dynels().OfType<Corpse>().Any());
        DateTime beforeSwap = DateTime.UtcNow;
        first.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
        Assert.AreEqual(first.Identity, world.Registry.Dynels().OfType<Corpse>().Single().Owner);
        Assert.IsNull(first.Playfield);
        Assert.AreEqual(HashSpawnState.Dead, point.State);
        Assert.IsTrue(point.NextSpawnTime >= beforeSwap.AddSeconds(respawnSeconds));
        Assert.IsTrue(point.NextSpawnTime <= DateTime.UtcNow.AddSeconds(respawnSeconds));
        TickPoint(world.System, point);
        Assert.AreEqual(0, point.MemberCount);

        point.NextSpawnTime = DateTime.UtcNow.AddMilliseconds(-1);
        TickPoint(world.System, point);
        var next = (NpcCharacter)point.MembersSnapshot().Single();
        Assert.AreNotEqual(first.Identity, next.Identity);
        Assert.AreEqual(HashSpawnState.Alive, point.State);
        AssertNoGrace(next);
        int health = next.Stats.Get(CharacterStat.Health);
        Assert.IsFalse(next.ApplyDamage(TestWorld.CreatePlayer(7102), 25, HitType.Normal));
        Assert.AreEqual(health - 25, next.Stats.Get(CharacterStat.Health));
    }

    [TestMethod]
    public void LivingXanLenReturnsFromCellSleepWithoutImmortal()
    {
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false, 4389,
            RequirementMaskTests.Catalog, items);
        var point = world.Points.First(p => p.HashText == "LDOT");
        TickPoint(world.System, point);
        var first = (NpcCharacter)point.MembersSnapshot().Single();
        AssertNoGrace(first);
        typeof(HashSpawnSystem).GetMethod("DespawnForSleep", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(world.System, [point]);
        TickPoint(world.System, point);
        var awake = (NpcCharacter)point.MembersSnapshot().Single();
        Assert.AreNotEqual(first.Identity, awake.Identity);
        Assert.AreEqual(first.Stats.Get(CharacterStat.Level), awake.Stats.Get(CharacterStat.Level));
        AssertNoGrace(awake);
        Assert.IsTrue(awake.TryGetBuff(234377, out _));
    }

    [TestMethod]
    public void TalkTargetKeepsItsTimedNoAttackEquipment()
    {
        using var world = World(4313);
        var guardian = Spawn(Spawns(world), 4313, "CTTC", 10);
        ExpireGrace(guardian);
    }

    [TestMethod]
    [DataRow(4328, "RGGU", 220)]
    [DataRow(4605, "IVOK", 196)]
    public void SimilarlyNamedOpposingSideStillSpawnsWithoutTheEquipper(int playfield, string hash, int level)
    {
        using var world = World(playfield);
        var npc = Spawn(Spawns(world), playfield, hash, level);
        Assert.IsFalse(npc.Equipment.Content.Values.Any(item => item.LowId == NoAttack));
        Assert.IsFalse(npc.TryGetBuff(Immortal, out _));
        Assert.IsTrue(npc.Attackable);
    }
}
