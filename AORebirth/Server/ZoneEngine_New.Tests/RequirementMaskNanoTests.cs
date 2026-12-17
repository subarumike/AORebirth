namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class RequirementMaskNanoTests
{
    const int GroveCustodian = 229884;
    const int Favor = 254941;
    const int Machine = 274102;
    const int Blessing = 274101;
    const int StartingNano = 4000;

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(5)]
    public void GroveCustodianRejectsIncompleteSpecializationBeforeCharging(int specialization)
    {
        using var world = GroveWorld(specialization);
        AssertRejected(world, GroveCustodian);
    }

    [TestMethod]
    [DataRow(6)]
    [DataRow(7)]
    public void GroveCustodianChargesOnceAndAppliesStrainResistance(int specialization)
    {
        using var world = GroveWorld(specialization);
        Player caster = world.First;
        DateTime completion = BeginGroveCast(caster);
        NanoRuntime.Tick(caster, completion);
        Assert.IsNull(caster.PendingCast);
        Assert.IsTrue(caster.Buffs.Any(b => b.Id == GroveCustodian && b.Source == caster.Identity));
        Assert.AreEqual(51, caster.UsedNcu);
        Assert.AreEqual(100, caster.NanoStrainResistPercent(145));
        Assert.IsTrue(caster.NanoLineLocks.IsLocked(223, completion));
    }

    [TestMethod]
    public void GroveCustodianRechecksSpecializationAtCompletionWithoutASecondCharge()
    {
        using var world = GroveWorld(6);
        Player caster = world.First;
        DateTime completion = BeginGroveCast(caster);
        caster.Stats.Set(CharacterStat.Specialization, 2);
        NanoRuntime.Tick(caster, completion);
        Assert.IsNull(caster.PendingCast);
        Assert.AreEqual(StartingNano - 1780, caster.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(caster.Buffs.Any());
        Assert.AreEqual(0, caster.UsedNcu);
        Assert.IsFalse(caster.IsInNanoRecharge(completion));
        Assert.IsFalse(caster.NanoLineLocks.IsLocked(223, completion));
    }

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(0x11, false)]
    [DataRow(0x21, false)]
    [DataRow(0x30, false)]
    [DataRow(0x31, true)]
    [DataRow(0x33, true)]
    public void FavorGatesItsActiveModifierIndependentlyOfCastAdmission(int missionBits, bool eligible)
    {
        using var world = CastWorld(Favor);
        Player caster = world.First;
        caster.Stats.Set(CharacterStat.MissionBits2, missionBits);
        CastAndComplete(caster, Favor);
        Assert.IsTrue(caster.Buffs.Any(b => b.Id == Favor));
        Assert.AreEqual(1, caster.UsedNcu);
        caster.RebaseStats();
        Assert.AreEqual(eligible ? 20 : 0, caster.Stats.GetOrZero(CharacterStat.AMSModifier, StatDetail.Bonus));

        caster.Stats.Set(CharacterStat.MissionBits2, eligible ? 0x30 : 0x31);
        caster.RebaseStats();
        Assert.AreEqual(eligible ? 0 : 20, caster.Stats.GetOrZero(CharacterStat.AMSModifier, StatDetail.Bonus));
        Assert.IsTrue(caster.Buffs.Any(b => b.Id == Favor));
    }

    [TestMethod]
    public void MachineDistinguishesTheRifleEventAlternativeFromThePistolCastRequirement()
    {
        using var world = CastWorld(Machine);
        var actor = world.First;
        var rifle = RequirementMaskEquipmentTests.Arm(actor, 211280, 4100);
        AssertRejected(world, Machine);
        Assert.AreSame(rifle, actor.Inventory.Equipment.Remove((int)WeaponSlots.Righthand));
        var pistol = RequirementMaskEquipmentTests.Arm(actor, 121567, 1028);
        CastAndComplete(actor, Machine);
        AssertMachineEffects(world, true);
        Assert.AreSame(pistol, actor.Inventory.Equipment.Content[(int)WeaponSlots.Righthand]);
    }

    [TestMethod]
    [DataRow(4)]
    [DataRow(1024)]
    [DataRow(4100)]
    [DataRow(12)]
    [DataRow(20)]
    public void MachineCastRequiresItsOwnWeaponMaskEvenWhenAnEventAlternativeMatches(int weapons)
    {
        using var world = CastWorld(Machine);
        world.First.Stats.Set(CharacterStat.EquippedWeapons, weapons);
        AssertRejected(world, Machine);
    }

    [TestMethod]
    [DataRow(1028, 0, true)]
    [DataRow(1029, 0, true)]
    [DataRow(1028, 1, false)]
    public void MachineCastLandsAndChecksFamilyBeforeCastingBlessing(int weapons, int family, bool blessing)
    {
        using var world = CastWorld(Machine);
        world.First.Stats.Set(CharacterStat.EquippedWeapons, weapons);
        world.First.Stats.Set(CharacterStat.NPCFamily, family);
        CastAndComplete(world.First, Machine);
        AssertMachineEffects(world, blessing);
    }

    [TestMethod]
    [DataRow(4, false)]
    [DataRow(8, false)]
    [DataRow(16, false)]
    [DataRow(1024, false)]
    [DataRow(4096, false)]
    [DataRow(12, true)]
    [DataRow(20, true)]
    [DataRow(1028, true)]
    [DataRow(4100, true)]
    public void MachineImmediateApplicationEvaluatesEachOnUseAlternative(int weapons, bool blessing)
    {
        // A triggered application skips ToUse and still runs the shipped conditional CastNano row.
        using var world = CastWorld(Machine);
        world.First.Stats.Set(CharacterStat.EquippedWeapons, weapons);
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(world.First, world.First, Machine,
            world.Playfield.GetRequiredService<IItemBuilder>(), new StubInventoryRepository(), DateTime.UtcNow));
        AssertMachineEffects(world, blessing);
    }

    static void AssertMachineEffects(TriggerTestWorld world, bool blessing)
    {
        Assert.IsTrue(world.First.Buffs.Any(b => b.Id == Machine));
        Assert.AreEqual(blessing, world.First.Buffs.Any(b => b.Id == Blessing && b.Source == world.First.Identity));
        Assert.IsFalse(world.Second.Buffs.Any());
    }

    static DateTime BeginGroveCast(Player caster)
    {
        Assert.AreEqual(NanoCastRefusal.None,
            NanoRuntime.TryStartCast(caster, GroveCustodian, caster.Identity, DateTime.UtcNow));
        var pending = caster.PendingCast;
        Assert.IsNotNull(pending);
        Assert.AreEqual(StartingNano - 1780, caster.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(0, caster.UsedNcu);
        return pending.CompletesAtUtc;
    }

    static void CastAndComplete(Player caster, int nano)
    {
        Assert.AreEqual(NanoCastRefusal.None,
            NanoRuntime.TryStartCast(caster, nano, caster.Identity, DateTime.UtcNow));
        if (caster.PendingCast is { } cast)
            NanoRuntime.Tick(caster, cast.CompletesAtUtc);
        Assert.IsNull(caster.PendingCast);
    }

    static void AssertRejected(TriggerTestWorld world, int nano)
    {
        Player caster = world.First;
        DateTime now = DateTime.UtcNow;
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(caster, nano, caster.Identity, now));
        Assert.AreEqual(StartingNano, caster.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsNull(caster.PendingCast);
        Assert.AreEqual(0, caster.UsedNcu);
        Assert.IsFalse(caster.Buffs.Any());
        Assert.IsFalse(caster.IsInNanoRecharge(now));
        Assert.IsFalse(caster.NanoLineLocks.IsLocked(223, now));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
    }

    static TriggerTestWorld GroveWorld(int specialization)
    {
        var world = CastWorld(GroveCustodian);
        var stats = world.First.Stats;
        stats.Set(CharacterStat.Profession, (int)Profession.Adventurer);
        stats.Set(CharacterStat.VisualProfession, (int)Profession.Adventurer);
        stats.Set(CharacterStat.Level, 175);
        stats.Set(CharacterStat.BiologicalMetamorphosis, 750);
        stats.Set(CharacterStat.MaterialMetamorphosis, 750);
        stats.Set(CharacterStat.SensoryImprovement, 750);
        stats.Set(CharacterStat.Expansion, 2);
        stats.Set(CharacterStat.Specialization, specialization);
        stats.Set(CharacterStat.MonsterData, 0);
        return world;
    }

    static TriggerTestWorld CastWorld(int nano)
    {
        var world = new TriggerTestWorld(items: new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()),
            data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        Player caster = world.First;
        caster.Motor.Vehicle.LandNow(caster.Position.yf);
        caster.Stats.Set(CharacterStat.MaxHealth, 100);
        caster.Stats.Set(CharacterStat.Health, 100);
        caster.Stats.Set(CharacterStat.MaxNCU, 100);
        caster.Stats.Set(CharacterStat.MaxNanoEnergy, StartingNano);
        caster.Stats.Set(CharacterStat.CurrentNano, StartingNano);
        caster.Stats.Set(CharacterStat.NPCFamily, 0);
        Assert.IsTrue(caster.TryAddUploadedNano(nano));
        return world;
    }
}
