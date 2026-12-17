namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class NanoLineCastTests
{
    const int Hatchling = 25994, Pumpkin = 292863, Sabretooth = 85050;
    const int WeakCoil = 218320, Coil = 276096, Treatment = 211387;
    const int Malpractice = 275701, Chill = 230439;
    const int StartingNano = 4000;
    static readonly DateTime Start = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    [DataRow(Pumpkin, 15)]
    [DataRow(Sabretooth, 223)]
    public void HatchlingAcceptsEitherLineSourceAndReplacesItOnce(int source, int primary)
    {
        using var world = World(Hatchling);
        var actor = world.First;
        // Hold MonsterData != 0 to isolate the second arm of (MonsterData == 0 OR line 223).
        // Pumpkin changes the head mesh. It does not supply this MonsterData value.
        actor.Stats.Set(CharacterStat.MonsterData, 30356);
        Refused(world, Hatchling);
        var prior = Land(world, source);
        Assert.AreEqual(primary, prior.NanoStrain);
        if (source == Pumpkin)
        {
            Assert.AreEqual(223, prior.Stats[CharacterStat.StackingLine3]);
            Assert.IsFalse(actor.Buffs.Any(b => b.NanoStrain == 223));
        }
        Assert.AreEqual(30356, actor.Stats.Get(CharacterStat.MonsterData));
        ClearMessages(world);
        DateTime due = Begin(actor, Hatchling, 1423);
        Assert.IsTrue(actor.Buffs.Contains(prior));
        Assert.IsFalse(actor.NanoLineLocks.IsLocked(223, Start));

        NanoRuntime.Tick(actor, due);
        Assert.IsNull(actor.PendingCast);
        Assert.AreEqual(StartingNano - 1423, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsTrue(actor.IsInNanoRecharge(due));
        Assert.AreEqual(TimeSpan.FromSeconds(10), actor.NanoLineLocks.Remaining(223, due));
        Assert.IsFalse(actor.NanoLineLocks.IsLocked(223, due.AddSeconds(10)));
        Assert.AreEqual(53, actor.UsedNcu);
        Assert.IsFalse(actor.TryGetBuff(source, out _));
        var landed = actor.Buffs.Single(b => b.Id == Hatchling);
        Assert.AreEqual(223, landed.NanoStrain);
        Assert.AreEqual(actor.Identity, landed.Source);
        Assert.AreEqual(due.AddHours(4), landed.ExpiresAtUtc);
        Assert.AreEqual(0, world.Second.Buffs.Count);
        foreach (var session in new[] { world.FirstSession, world.SecondSession })
        {
            var cast = session.Sent.OfType<CastNanoSpellMessage>().Single(m => m.NanoId == Hatchling);
            Assert.AreEqual(actor.Identity, cast.Caster);
            Assert.AreEqual(actor.Identity, cast.Target);
            var finish = session.Sent.OfType<CharacterActionMessage>().Single(m =>
                m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == Hatchling);
            Assert.AreEqual(1, finish.Parameter1);
            var removed = session.Sent.OfType<BuffMessage>().Single(m => m.Action == 0 && m.NanoProgram.Instance == source);
            var duration = session.Sent.OfType<CharacterActionMessage>().Single(m =>
                m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == Hatchling);
            Assert.AreEqual(actor.Identity.Instance, duration.Parameter1);
            Assert.AreEqual(1440000, duration.Parameter2);
            Assert.IsTrue(session.Sent.IndexOf(cast) < session.Sent.IndexOf(finish));
            Assert.IsTrue(session.Sent.IndexOf(finish) < session.Sent.IndexOf(removed));
            Assert.IsTrue(session.Sent.IndexOf(removed) < session.Sent.IndexOf(duration));
        }
    }

    [TestMethod]
    public void HatchlingRechecksTheAlternateLineAfterExpiryDuringTheCast()
    {
        using var world = World(Hatchling);
        var actor = world.First;
        actor.Stats.Set(CharacterStat.MonsterData, 30356);
        var prior = Land(world, Pumpkin, Start.AddHours(-4).AddMilliseconds(100));
        ClearMessages(world);
        DateTime due = Begin(actor, Hatchling, 1423);
        Assert.IsTrue(prior.ExpiresAtUtc > Start && prior.ExpiresAtUtc < due);
        NanoRuntime.Tick(actor, prior.ExpiresAtUtc.AddTicks(-1));
        Assert.IsTrue(actor.Buffs.Contains(prior));
        NanoRuntime.Tick(actor, prior.ExpiresAtUtc);
        Assert.IsFalse(actor.TryGetBuff(Pumpkin, out _));
        Assert.IsNotNull(actor.PendingCast);
        NanoRuntime.Tick(actor, due);
        Assert.IsNull(actor.PendingCast);
        Assert.AreEqual(StartingNano - 1423, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(actor.IsInNanoRecharge(due));
        Assert.IsFalse(actor.NanoLineLocks.IsLocked(223, due));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.AreEqual(0, actor.UsedNcu);
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<BuffMessage>()
            .Count(m => m.Action == 0 && m.NanoProgram.Instance == Pumpkin));
        var actions = world.FirstSession.Sent.OfType<CharacterActionMessage>();
        Assert.AreEqual(1, actions.Count(m =>
            m.Action == CharacterActionType.InterruptNanoCasting && m.Parameter1 == Hatchling));
        Assert.IsFalse(actions.Any(m => m.Action is CharacterActionType.FinishNanoCasting
            or CharacterActionType.SetNanoDuration));
        AssertRefusalFeedback(world);
    }

    [TestMethod]
    public void NegatedCoilCheckBlocksAnAlternateLineUntilTheSourceLeaves()
    {
        using var world = World(Coil);
        var actor = world.First;
        var prior = Land(world, WeakCoil);
        Assert.AreEqual(595, prior.NanoStrain);
        Assert.AreEqual(596, prior.Stats[CharacterStat.StackingLine2]);
        actor.Stats.Set(CharacterStat.NumberOfFightingOpponents, 0);
        actor.Stats.Set(CharacterStat.WaitState, 2);
        actor.Stats.Set(CharacterStat.Health, 9900);
        ClearMessages(world);
        Refused(world, Coil);
        Assert.AreEqual(9900, actor.Stats.Get(CharacterStat.Health));
        Assert.IsTrue(actor.Buffs.Contains(prior));

        // Leave the coil's continuation state while stripping, then restore the same cast gates.
        actor.Stats.Set(CharacterStat.WaitState, 0);
        Assert.IsTrue(NanoRuntime.StripBuff(actor, WeakCoil));
        actor.Stats.Set(CharacterStat.WaitState, 2);
        Assert.IsFalse(actor.TryGetBuff(WeakCoil, out _));
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, Coil, actor.Identity, Start));
        Assert.IsNull(actor.PendingCast);
        Assert.AreEqual(596, actor.Buffs.Single(b => b.Id == Coil).NanoStrain);
        Assert.AreEqual(10000, actor.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(StartingNano, actor.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void TreatmentTransferRequiresLine947ToBeAbsentEvenForARefresh()
    {
        using var world = World(Treatment);
        var actor = world.First;
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, Treatment, actor.Identity, Start));
        var first = actor.Buffs.Single(b => b.Id == Treatment);
        Assert.AreEqual(947, first.NanoStrain);
        Assert.AreEqual(Start.AddMinutes(10), first.ExpiresAtUtc);
        Assert.AreEqual(1, actor.UsedNcu);
        ClearMessages(world);
        Refused(world, Treatment, Start.AddMinutes(1));
        Assert.AreSame(first, actor.Buffs.Single());
        NanoRuntime.Tick(actor, first.ExpiresAtUtc);
        Assert.AreEqual(0, actor.UsedNcu);
        Assert.AreEqual(NanoCastRefusal.None,
            NanoRuntime.TryStartCast(actor, Treatment, actor.Identity, first.ExpiresAtUtc));
        Assert.AreNotSame(first, actor.Buffs.Single());
        Assert.AreEqual(1, actor.UsedNcu);
        Assert.AreEqual(StartingNano, actor.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    [DataRow(false, 1000, 2000)]
    [DataRow(true, 2000, 3000)]
    public void MalpracticeSelectsExactlyOneHitAtCompletion(bool addChill, int low, int high)
    {
        using var world = World(Malpractice);
        var actor = world.First;
        actor.Stats.Set(CharacterStat.Profession, (int)Profession.Doctor);
        actor.Stats.Set(CharacterStat.NanoFocusLevel, 64);
        actor.Stats.Set(CharacterStat.BiologicalMetamorphosis, 2043);
        actor.Stats.Set(CharacterStat.MaterialCreation, 1728);
        DateTime due = Begin(actor, Malpractice, 2265);
        if (addChill)
        {
            // Land after admission and before the bar finishes. The next periodic hit is two seconds away.
            var chill = Land(world, Chill, due.AddMilliseconds(-1));
            Assert.AreEqual(186, chill.NanoStrain);
            Assert.AreEqual(582, chill.Stats[CharacterStat.StackingLine2]);
        }
        var rows = RequirementMaskTests.Catalog.Require(Malpractice).SpellList[EventType.OnUse];
        var hit = rows.Single(row => ItemTemplate.MeetsRequirements(row.Requirements,
            stat => actor.Stats.Get(stat), actor.ResolveRequirement));
        Assert.IsTrue(hit.TryReadInt(1, out int minimum));
        Assert.IsTrue(hit.TryReadInt(2, out int maximum));
        Assert.AreEqual((-low, -high), (minimum, maximum));
        int health = actor.Stats.Get(CharacterStat.Health);
        ClearMessages(world);
        NanoRuntime.Tick(actor, due);
        Assert.IsNull(actor.PendingCast);
        int lost = health - actor.Stats.Get(CharacterStat.Health);
        Assert.IsTrue(lost >= low && lost <= high, $"Damage {lost} outside [{low}, {high}]");
        Assert.AreEqual(-lost, world.FirstSession.Sent.OfType<HealthDamageMessage>().Single().Unknown2);
        Assert.AreEqual(StartingNano - 2265, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsTrue(actor.NanoLineLocks.IsLocked(1041, due));
        Assert.IsTrue(actor.IsInNanoRecharge(due));
        Assert.IsFalse(actor.TryGetBuff(Malpractice, out _));
    }

    static TriggerTestWorld World(int nano)
    {
        var world = new TriggerTestWorld(items: new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()),
            data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        var actor = world.First;
        actor.Motor.Vehicle.LandNow(actor.Position.yf);
        // Hostile Hatchling and Chill of Death read the stored level for 53175.
        actor.Stats.Set(CharacterStat.Level, 100);
        actor.Stats.Set(CharacterStat.Health, 10000);
        actor.Stats.Set(CharacterStat.MaxHealth, 10000);
        actor.Stats.Set(CharacterStat.MaxNCU, 1200);
        actor.Stats.Set(CharacterStat.MaxNanoEnergy, StartingNano);
        actor.Stats.Set(CharacterStat.CurrentNano, StartingNano);
        actor.Stats.Set(CharacterStat.Profession, (int)Profession.Adventurer);
        actor.Stats.Set(CharacterStat.VisualProfession, (int)Profession.Adventurer);
        actor.Stats.Set(CharacterStat.BiologicalMetamorphosis, 718);
        actor.Stats.Set(CharacterStat.MaterialMetamorphosis, 643);
        actor.Stats.Set(CharacterStat.SensoryImprovement, 643);
        Assert.IsTrue(actor.TryAddUploadedNano(nano));
        return world;
    }

    static Buff Land(TriggerTestWorld world, int nano, DateTime? when = null)
    {
        var actor = world.First;
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(actor, actor, nano,
            world.Playfield.GetRequiredService<IItemBuilder>(), new StubInventoryRepository(), when ?? Start));
        return actor.Buffs.Single(b => b.Id == nano);
    }

    static DateTime Begin(Player actor, int nano, int cost)
    {
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(actor, nano, actor.Identity, Start));
        var cast = actor.PendingCast;
        Assert.IsNotNull(cast);
        Assert.AreEqual(cost, cast.NanoCost);
        Assert.AreEqual(StartingNano - cost, actor.Stats.Get(CharacterStat.CurrentNano));
        return cast.CompletesAtUtc;
    }

    static void Refused(TriggerTestWorld world, int nano, DateTime? when = null)
    {
        var actor = world.First;
        var ncu = actor.UsedNcu;
        var now = when ?? Start;
        Assert.AreEqual(NanoCastRefusal.RequirementsNotMet, NanoRuntime.TryStartCast(actor, nano, actor.Identity, now));
        Assert.IsNull(actor.PendingCast);
        Assert.AreEqual(StartingNano, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(ncu, actor.UsedNcu);
        Assert.IsFalse(actor.IsInNanoRecharge(now));
        Assert.IsFalse(actor.NanoLineLocks.Active(now).Any());
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        Assert.IsFalse(world.FirstSession.Sent.OfType<BuffMessage>().Any());
        Assert.IsFalse(world.FirstSession.Sent.OfType<CharacterActionMessage>()
            .Any(m => m.Action is CharacterActionType.SetNanoDuration or CharacterActionType.FinishNanoCasting));
        AssertRefusalFeedback(world);
    }

    static void AssertRefusalFeedback(TriggerTestWorld world)
    {
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<FeedbackMessage>()
            .Count(m => m.CategoryId == ClientFeedback.CategoryId && m.MessageId == ClientFeedback.CheckItemRequirements));
        Assert.IsFalse(world.SecondSession.Sent.OfType<FeedbackMessage>()
            .Any(m => m.MessageId == ClientFeedback.CheckItemRequirements));
    }

    static void ClearMessages(TriggerTestWorld world)
    {
        world.FirstSession.Sent.Clear();
        world.SecondSession.Sent.Clear();
    }
}
