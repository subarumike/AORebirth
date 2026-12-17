namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class ModifierLifecycleOrderTests
{
    const int Shadow = 246290, Ring = 267676, Touch = 268271, Cornea = 154355;
    static readonly DateTime Start = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void BanesShadowAccumulatesTwentyEightContributionsAndExpiresOnce()
    {
        using var world = World();
        var buff = Land(world, Shadow);
        Assert.AreEqual(Start.AddMinutes(5), buff.ExpiresAtUtc);
        AssertTimedRow(buff, CharacterStat.MartialArts, 30, 28, 100);
        AssertShadow(world, 1);
        Tick(world, Start.AddMilliseconds(999));
        AssertShadow(world, 1);
        for (int second = 1; second <= 27; second++)
        {
            Tick(world, Start.AddSeconds(second));
            AssertShadow(world, second + 1);
        }
        Tick(world, Start.AddSeconds(28));
        AssertShadow(world, 28);
        Tick(world, buff.ExpiresAtUtc.AddTicks(-1));
        AssertShadow(world, 28);
        Tick(world, buff.ExpiresAtUtc);
        AssertShadow(world, 0);
        Tick(world, buff.ExpiresAtUtc.AddSeconds(1));
        AssertRemovedOnce(world, Shadow);
    }

    [TestMethod]
    public void ClockJumpAttemptsOneRowAndCancellationRetiresItsWholeContribution()
    {
        using var world = World();
        var buff = Land(world, Shadow);
        Tick(world, Start);
        AssertShadow(world, 1);
        Tick(world, Start.AddSeconds(10));
        AssertShadow(world, 2);
        Tick(world, Start.AddSeconds(10));
        Tick(world, Start.AddMilliseconds(10999));
        AssertShadow(world, 2);
        Tick(world, Start.AddSeconds(11));
        AssertShadow(world, 3);

        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(world.First, Shadow));
        world.PublishPendingStats(world.First);
        AssertShadow(world, 0);
        Assert.AreEqual(BuffRemovalOutcome.NotFound, NanoRuntime.TryCancelBuff(world.First, Shadow));
        Tick(world, buff.ExpiresAtUtc);
        AssertShadow(world, 0);
        AssertRemovedOnce(world, Shadow);
    }

    [TestMethod]
    [DataRow(9, 1)]
    [DataRow(10, 10)]
    public void ProfessionRingExpiresBeforeItsSecondAttempt(int level, int expected)
    {
        using var world = World(level);
        var buff = Land(world, Ring);
        AssertTimedRow(buff, CharacterStat.ProjectileDamageModifier, 1, 2, 1000);
        AssertTimedRow(buff, CharacterStat.MeleeDamageModifier, 1, 2, 1000);
        Assert.AreEqual(Start.AddSeconds(5), buff.ExpiresAtUtc);
        Damage(expected);
        Tick(world, Start.AddMilliseconds(4999));
        Damage(expected);
        Tick(world, buff.ExpiresAtUtc);
        Damage(0);
        Tick(world, Start.AddSeconds(10));
        Damage(0);
        AssertRemovedOnce(world, Ring);

        void Damage(int value)
        {
            Assert.AreEqual(value, Bonus(world.First, CharacterStat.ProjectileDamageModifier));
            Assert.AreEqual(value, Bonus(world.First, CharacterStat.MeleeDamageModifier));
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LethargicTouchTestsItsPrerequisiteOnlyWhenTheDelayedRowIsDue(bool activeAtDeadline)
    {
        using var world = World();
        var actor = world.First;
        var buff = Land(world, Touch);
        var row = AssertTimedRow(buff, CharacterStat.DodgeRanged, -2000, 1, 1);
        Assert.AreEqual((91, Cornea), (row.Requirements.Single().Operator, row.Requirements.Single().Value));
        Assert.AreEqual(5, actor.Stats.Get(CharacterStat.EvadeClsC));
        Assert.AreEqual(5, actor.Stats.Get(CharacterStat.DuckExp));
        Assert.AreEqual(2005, actor.Stats.Get(CharacterStat.DodgeRanged));
        if (activeAtDeadline)
            Land(world, Cornea, Start.AddMilliseconds(5));
        Tick(world, Start.AddMilliseconds(9));
        Assert.AreEqual(2005, actor.Stats.Get(CharacterStat.DodgeRanged));
        Tick(world, Start.AddMilliseconds(10));
        int expected = activeAtDeadline ? 5 : 2005;
        Assert.AreEqual(expected, actor.Stats.Get(CharacterStat.DodgeRanged));

        if (activeAtDeadline)
            Assert.IsTrue(NanoRuntime.StripBuff(actor, Cornea));
        else
            Land(world, Cornea, Start.AddMilliseconds(11));
        Tick(world, Start.AddSeconds(1));
        actor.RebaseStats();
        Assert.AreEqual(expected, actor.Stats.Get(CharacterStat.DodgeRanged));
        Assert.AreEqual(BuffRemovalOutcome.NotCancellable, NanoRuntime.TryCancelBuff(actor, Touch));
        Tick(world, buff.ExpiresAtUtc);
        AssertRemovedOnce(world, Touch);
        foreach (var stat in new[] { CharacterStat.DuckExp, CharacterStat.DodgeRanged, CharacterStat.EvadeClsC })
        {
            Assert.AreEqual(2000, actor.Stats.Get(stat, StatDetail.Base));
            Assert.AreEqual(2005, actor.Stats.Get(stat));
        }
    }

    [TestMethod]
    public void NegativeWearCountStaysSeparateFromRunningNanoModifiers()
    {
        using var world = World(150);
        var actor = world.First;
        var item = world.Playfield.GetRequiredService<IItemBuilder>().Create(206064, 206064, 1,
            ItemSource.Command, instanceId: 42);
        var hit = item.Definition.SpellList[EventType.OnWear].Single(r => r.FunctionType == 53002);
        Assert.AreEqual((-1, 1000u), (hit.TickCount, hit.TickInterval));
        var armor = actor.Inventory.Armor;
        int slot = armor.Offset + (int)ArmorSlots.LeftWrist - 1;
        Assert.IsTrue(armor.Add(slot, item));
        actor.RebaseStats();
        Assert.AreEqual(71, Bonus(actor, CharacterStat.MaxHealth));
        Tick(world, Start.AddSeconds(10));
        actor.RebaseStats();
        Assert.AreEqual(71, Bonus(actor, CharacterStat.MaxHealth));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.AreSame(item, armor.Remove(slot));
        actor.RebaseStats();
        Assert.AreEqual(0, Bonus(actor, CharacterStat.MaxHealth));
    }

    static TriggerTestWorld World(int level = 100)
    {
        var world = new TriggerTestWorld(items: new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()),
            data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        var actor = world.First;
        actor.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
        actor.Stats.Set(CharacterStat.Profession, (int)Profession.Soldier);
        actor.Stats.Set(CharacterStat.Level, level);
        actor.Stats.Set(CharacterStat.MaxNCU, 100);
        actor.Stats.Set(CharacterStat.Health, 100);
        actor.Stats.Set(CharacterStat.BodyDevelopment, 600);
        for (int id = 16; id <= 21; id++)
            actor.Stats.Set((CharacterStat)id, 20);
        foreach (var stat in new[] { CharacterStat.MartialArts, CharacterStat.DuckExp,
                     CharacterStat.DodgeRanged, CharacterStat.EvadeClsC })
            actor.Stats.Set(stat, 2000);
        actor.RebaseStats();
        return world;
    }

    static Buff Land(TriggerTestWorld world, int id, DateTime? time = null)
    {
        var actor = world.First;
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, id,
            world.Playfield.GetRequiredService<IItemBuilder>(), new StubInventoryRepository(), time ?? Start));
        world.PublishPendingStats(actor);
        return actor.Buffs.Single(b => b.Id == id);
    }

    static void Tick(TriggerTestWorld world, DateTime time)
    {
        NanoRuntime.Tick(world.First, time);
        world.PublishPendingStats(world.First);
    }

    static ItemSpell AssertTimedRow(Buff buff, CharacterStat stat, int amount, int count, uint interval)
    {
        var row = buff.SpellList[EventType.OnUse].Single(r => r.FunctionType == 53045 && r.TickInterval != 0
            && r.TryReadInt(0, out int key) && key == (int)stat);
        Assert.AreEqual((count, interval), (row.TickCount, row.TickInterval));
        Assert.IsTrue(row.TryReadInt(1, out int value));
        Assert.AreEqual(amount, value);
        return row;
    }

    static int Bonus(Player actor, CharacterStat stat) => actor.Stats.GetOrZero(stat, StatDetail.Bonus);

    static void AssertShadow(TriggerTestWorld world, int count)
    {
        var actor = world.First;
        // Martial Arts gets five points from the six base abilities and one more from +20 Strength.
        int expected = 2005 + (count > 0 ? 1 : 0) + count * 30;
        Assert.AreEqual(count > 0 ? 1 : 0, actor.UsedNcu);
        Assert.AreEqual(2000, actor.Stats.Get(CharacterStat.MartialArts, StatDetail.Base));
        Assert.AreEqual(expected, actor.Stats.Get(CharacterStat.MartialArts));
        actor.RebaseStats();
        Assert.AreEqual(expected, actor.Stats.Get(CharacterStat.MartialArts));
    }

    static void AssertRemovedOnce(TriggerTestWorld world, int id)
    {
        Assert.IsFalse(world.First.TryGetBuff(id, out _));
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<BuffMessage>()
            .Count(m => m.Action == 0 && m.NanoProgram.Instance == id));
    }
}
