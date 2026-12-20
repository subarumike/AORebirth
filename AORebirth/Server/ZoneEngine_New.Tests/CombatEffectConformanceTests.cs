namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class CombatEffectConformanceTests
{
    static readonly DateTime Start = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    TriggerTestWorld World(int instance = 10)
    {
        var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: Catalog,
            runtimeInstanceId: instance);
        foreach (Player p in new[] { world.First, world.Second })
        {
            p.Stats.Set(CharacterStat.Level, 220);
            p.Stats.Set(CharacterStat.Health, 400);
            p.Stats.Set(CharacterStat.MaxHealth, 1000);
            p.Stats.Set(CharacterStat.MaxNCU, 2000);
            p.Stats.Set(CharacterStat.CurrentNano, 500);
        }
        return world;
    }

    NpcCharacter Mob(TriggerTestWorld world, int id = 333)
    {
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = id }, items)
            { Playfield = world.Playfield, Position = world.First.Position, Attackable = true };
        npc.Stats.Set(CharacterStat.Health, 1000);
        npc.Stats.Set(CharacterStat.MaxHealth, 1000);
        npc.Stats.Set(CharacterStat.Level, 100);
        world.Registry.Register(npc);
        world.Locality.RegisterDynel(npc);
        return npc;
    }

    bool Land(Character source, Character recipient, int id, DateTime? now = null)
        => NanoRuntime.TryApplyImmediate(source, recipient, id, items, inventory, now ?? Start);


    static int Hp(Character target) => target.Stats.GetOrZero(CharacterStat.Health);

    bool Execute(Character source, Character target, int id, FunctionType function, int index = 0)
    {
        var template = Catalog.Require(id);
        var row = template.SpellList[EventType.OnUse].Where(x => x.Is(function)).ElementAt(index);
        return ItemUseFunctions.TryExecute(id, target, source, row, inventory, items, sourceTemplate: template);
    }

    [TestMethod]
    public void PerkDrainUsesActualLossEvenAboveOneHundredPercent()
    {
        using var world = World();
        var npc = Mob(world);
        var user = world.First;
        user.Stats.Set(CharacterStat.HealMultiplier, 100);
        user.Stats.Set(CharacterStat.HealReactivity, 80);
        Assert.IsTrue(Execute(user, npc, 239839, FunctionType.DrainHit));
        Assert.AreEqual(850, Hp(npc));
        Assert.AreEqual(655, Hp(user));
    }

    [TestMethod]
    public void SiphonVitalityDrainsPercentOfMaximum()
    {
        using var world = World();
        var npc = Mob(world);
        Assert.IsTrue(Execute(world.First, npc, 303331, FunctionType.DrainHit));
        Assert.AreEqual(950, Hp(npc));
        Assert.AreEqual(450, Hp(world.First));
    }

    [TestMethod]
    public void SiphonPulsesBelongToOriginalCaster()
    {
        using var world = World();
        var npc = Mob(world);
        Assert.IsTrue(Land(world.First, npc, 293941));
        Assert.AreEqual(890, Hp(npc));
        Assert.AreEqual(620, Hp(world.First));
        NanoRuntime.Tick(npc, Start.AddSeconds(2));
        Assert.AreEqual(780, Hp(npc));
        Assert.AreEqual(840, Hp(world.First));
        world.Registry.Unregister(world.First.Identity);
        NanoRuntime.Tick(npc, Start.AddSeconds(4));
        Assert.AreEqual(780, Hp(npc));
        Assert.AreEqual(840, Hp(world.First));
    }

    [TestMethod]
    [DataRow(225272, 58)]
    [DataRow(161689, 150)]
    public void RepeatedDamageHasOneOpeningHitAndStopsOnRemoval(int id, int damage)
    {
        using var world = World();
        var npc = Mob(world);
        Assert.IsTrue(Land(npc, world.First, id));
        Assert.AreEqual(400 - damage, Hp(world.First));
        NanoRuntime.Tick(world.First, Start.AddMilliseconds(1999));
        Assert.AreEqual(400 - damage, Hp(world.First));
        NanoRuntime.Tick(world.First, Start.AddSeconds(2));
        Assert.AreEqual(400 - damage * 2, Hp(world.First));
        Assert.IsTrue(NanoRuntime.StripBuff(world.First, id));
        NanoRuntime.Tick(world.First, Start.AddSeconds(4));
        Assert.AreEqual(400 - damage * 2, Hp(world.First));
    }

    [TestMethod]
    [DataRow(0, false)]
    [DataRow(42, true)]
    public void MesmericGazeSeparatesRootAndStun(int family, bool stun)
    {
        using var world = World();
        var npc = Mob(world);
        var target = family == 0 ? (Character)world.First : npc;
        target.Stats.Set(CharacterStat.NPCFamily, family);
        Assert.IsTrue(Land(family == 0 ? npc : world.First, target, 233826));
        Assert.IsTrue(target.IsRooted);
        Assert.AreEqual(stun, target.IsStunned);
        NanoRuntime.Tick(target, Start.AddMilliseconds(11999));
        Assert.IsTrue(target.IsRooted);
        NanoRuntime.Tick(target, Start.AddSeconds(12));
        Assert.IsFalse(target.IsRooted);
        Assert.IsFalse(target.IsStunned);
    }

    [TestMethod]
    [DataRow(77, false)]
    [DataRow(78, true)]
    [DataRow(132, true)]
    [DataRow(133, false)]
    public void MomentaryDazeChecksBothLevelBounds(int level, bool root)
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.Level, level);
        npc.Stats.Set((CharacterStat)520, 0);
        Assert.IsTrue(Land(world.First, npc, 224115));
        Assert.AreEqual(root, npc.IsRooted);
        Assert.IsFalse(npc.IsStunned);
        NanoRuntime.Tick(npc, Start.AddSeconds(17));
        Assert.IsFalse(npc.IsRooted);
    }

    [TestMethod]
    [DataRow(42, true)]
    [DataRow(94, false)]
    [DataRow(98, false)]
    public void FearRespectsExcludedFamilies(int family, bool admitted)
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.NPCFamily, family);
        Assert.IsTrue(Land(world.First, npc, 121132));
        Assert.AreEqual(admitted, npc.IsAiControlled);
        NanoRuntime.Tick(npc, Start.AddSeconds(20));
        Assert.IsFalse(npc.IsAiControlled);
    }

    [TestMethod]
    public void NonAttackableTargetKeepsItsAbsorb()
    {
        using var world = World();
        var target = Mob(world);
        target.Attackable = false;
        target.Stats.Set(CharacterStat.AbsorbChemicalAC, 60);
        Execute(world.First, target, 202270, FunctionType.Hit);
        Assert.AreEqual(1000, Hp(target));
        Assert.AreEqual(60, target.Stats.GetOrZero(CharacterStat.AbsorbChemicalAC));
    }

    [TestMethod]
    public void FearDrivesAwayThenReleasesTheBrain()
    {
        using var world = World();
        var target = Mob(world);
        using var geometry = PlayfieldWorldSimulation.Create(1, new PlayfieldGeometryData(), null,
            new DestinationsCatalog(), RequirementMaskTests.Data, new StubLogger());
        world.Playfield.WorldAccess.Instance = geometry;
        target.Position = new AORebirth.Core.Vector.Vector3(world.First.Position.x + 4,
            world.First.Position.y, world.First.Position.z);
        target.Stats.Set(CharacterStat.NPCFamily, 42);
        NpcBrain.Create(target);
        Assert.IsTrue(Land(world.First, target, 121132));
        target.Brain!.Tick(1);
        Assert.IsTrue(target.Motor.HasPath);
        Assert.AreEqual(0, target.FightingTarget.Instance);
        Assert.IsTrue(NanoRuntime.StripBuff(target, 121132));
        Assert.IsFalse(target.IsAiControlled);
    }

    [TestMethod]
    public void EquippedHealthPulseStopsOnRemoval()
    {
        using var world = World();
        var owner = world.First;
        var armor = owner.Inventory.Armor;
        var item = items.CreateWithNewInstance(206064, 206064, 1, ItemSource.Command);
        int slot = armor.Offset + (int)ArmorSlots.Neck - 1;
        Assert.IsTrue(armor.Add(slot, item));
        owner.RebaseStats();
        owner.Stats.Set(CharacterStat.MaxHealth, 1000);
        owner.Stats.Set(CharacterStat.Health, 400);
        owner.TickPerkPulses(Start);
        Assert.AreEqual(420, Hp(owner));
        owner.TickPerkPulses(Start.AddSeconds(9));
        Assert.AreEqual(420, Hp(owner));
        owner.TickPerkPulses(Start.AddSeconds(10));
        Assert.AreEqual(440, Hp(owner));
        Assert.AreSame(item, armor.Remove(slot));
        owner.TickPerkPulses(Start.AddSeconds(20));
        Assert.AreEqual(440, Hp(owner));
    }

    [TestMethod]
    public void HealthAndNanoSpindleCompletesItsSecondPulseOnlyOnce()
    {
        using var world = World();
        var owner = world.First;
        owner.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        var spindle = Catalog.Require(291040);
        Assert.IsTrue(spindle.ExecuteOnUseSpells(owner, inventory, items, source: owner, effectUtc: Start));
        Assert.AreEqual(410, Hp(owner));
        Assert.AreEqual(510, owner.Stats.GetOrZero(CharacterStat.CurrentNano));
        NanoRuntime.Tick(owner, Start.AddMilliseconds(1999));
        Assert.AreEqual(410, Hp(owner));
        NanoRuntime.Tick(owner, Start.AddSeconds(2));
        NanoRuntime.Tick(owner, Start.AddSeconds(5));
        Assert.AreEqual(420, Hp(owner));
        Assert.AreEqual(520, owner.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void BlindReducesActualWeaponDamageAndRecovers()
    {
        using var world = World();
        var user = world.First;
        var npc = Mob(world);
        var weapon = items.CreateWithNewInstance(156771, 156771, 80, ItemSource.Command);
        user.Stats.Set((CharacterStat)112, 400);
        user.Stats.Set(CharacterStat.AMSModifier, 0);
        npc.Stats.Set((CharacterStat)97, 10000);
        int Shot() => DamageCalculator.CalculateFromWeapon(user, npc, weapon, alwaysHits: true, canCrit: false).Damage;
        int before = Shot();
        Assert.IsTrue(Land(npc, user, 83944));
        world.PublishPendingStats(user);
        Assert.AreEqual(-20, user.Stats.GetOrZero(CharacterStat.AMSModifier));
        int blinded = Shot();
        Assert.AreEqual(130, before);
        Assert.AreEqual(126, blinded);
        NanoRuntime.Tick(user, Start.AddSeconds(10));
        world.PublishPendingStats(user);
        Assert.AreEqual(before, Shot());
    }

    [TestMethod]
    public void HealthDamageCarriesTheRealCasterAndNetResourceChange()
    {
        using var world = World();
        var source = Mob(world);
        var holder = world.First;
        source.Stats.Set(CharacterStat.NanoDamageMultiplier, 50);
        source.Stats.Set(CharacterStat.ChemicalDamageModifier, 10);
        holder.Stats.Set(CharacterStat.AbsorbChemicalAC, 30);
        Assert.IsTrue(DamageCalculator.TryGetReflectStats(93, out var reflect, out var cap));
        holder.Stats.Set(reflect, 25);
        holder.Stats.Set(cap, 15);
        Assert.IsTrue(Execute(source, holder, 202270, FunctionType.Hit));
        Assert.AreEqual(310, Hp(holder));
        Assert.AreEqual(985, Hp(source));
        Assert.AreEqual(0, holder.Stats.GetOrZero(CharacterStat.AbsorbChemicalAC));
        Assert.IsTrue(world.FirstSession.Sent.OfType<HealthDamageMessage>().Any(m =>
            m.Target == source.Identity && m.Identity == holder.Identity && m.Unknown1 == 310
            && m.Unknown2 == -90 && m.Unknown3 == 93));
        source.Stats.Set(CharacterStat.HealMultiplier, 25);
        holder.Stats.Set(CharacterStat.HealReactivity, 20);
        Assert.IsTrue(Catalog.Require(28886).ExecuteOnUseSpells(holder, inventory, items, source: source));
        Assert.AreEqual(885, Hp(source));
        Assert.AreEqual(460, Hp(holder));
        Assert.IsTrue(world.FirstSession.Sent.OfType<HealthDamageMessage>().Any(m =>
            m.Target == source.Identity && m.Unknown1 == 460 && m.Unknown2 == 150 && m.Unknown3 == 0));
        Assert.AreEqual(400, Hp(world.Second));
    }

    [TestMethod]
    public void NanoDrainCannotMintTheUnpaidPart()
    {
        using var world = World();
        var source = world.First;
        var target = Mob(world);
        source.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        target.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        target.Stats.Set(CharacterStat.CurrentNano, 9);
        Assert.IsTrue(Execute(source, target, 210383, FunctionType.DrainHit));
        Assert.AreEqual(0, target.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(506, source.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.IsTrue(Execute(source, target, 210383, FunctionType.DrainHit));
        Assert.AreEqual(506, source.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void PetAttackBreaksCalmAndReopensThreat()
    {
        using var world = World();
        var pet = Mob(world, 501);
        pet.BindPet(new PetController(world.First, 1, "pet", 100, null));
        var victim = Mob(world);
        var brain = NpcBrain.Create(victim);
        Assert.IsTrue(Land(world.First, victim, 100429));
        Assert.IsTrue(victim.IsPacified);
        brain.Tick(1);
        Assert.IsTrue(brain.Hate.IsEmpty);
        Assert.IsTrue(Execute(pet, victim, 202270, FunctionType.Hit));
        Assert.IsFalse(victim.IsPacified);
        Assert.AreEqual(900, Hp(victim));
        Assert.IsTrue(brain.Hate.ThreatOf(pet.Identity) > 0);
    }

    [TestMethod]
    public void AreaBlastHonoursRangeInstanceAndFriendlyBystander()
    {
        using var world = World();
        using var other = World(11);
        var center = Mob(world);
        var neighbour = Mob(world, 444);
        var distant = Mob(world, 445);
        var foreign = Mob(other);
        distant.Position = new AORebirth.Core.Vector.Vector3(center.Position.x + 4, center.Position.y, center.Position.z);
        Assert.IsFalse(Execute(world.First, foreign, 129650, FunctionType.AreaHit));
        Assert.IsFalse(Execute(world.First, foreign, 239839, FunctionType.DrainHit));
        Assert.IsTrue(Execute(world.First, center, 129650, FunctionType.AreaHit));
        Assert.IsTrue(Hp(center) is >= 859 and <= 960);
        Assert.IsTrue(Hp(neighbour) is >= 859 and <= 960);
        Assert.AreEqual(1000, Hp(distant));
        Assert.AreEqual(1000, Hp(foreign));
        Assert.AreEqual(400, Hp(world.Second));
        Assert.AreEqual(400, Hp(world.First));
    }

    [TestMethod]
    public void LethalTapOnlyPaysActualLossAndCannotRevive()
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.Health, 11);
        Assert.IsTrue(Execute(world.First, npc, 239839, FunctionType.DrainHit));
        Assert.IsTrue(npc.IsDead);
        Assert.AreEqual(418, Hp(world.First));
        Assert.IsFalse(Execute(world.First, npc, 28886, FunctionType.Hit, 1));
        Assert.AreEqual(0, Hp(npc));
        Assert.IsFalse(Execute(world.First, npc, 239839, FunctionType.DrainHit));
        Assert.AreEqual(418, Hp(world.First));
    }

    [TestMethod]
    public void RestoredDamageSkipsElapsedAttempts()
    {
        using var world = World();
        var npc = Mob(world);
        var spell = NanoSpell.From(Catalog.Require(161689));
        DateTime now = DateTime.UtcNow;
        var buff = world.First.TryRestoreBuff(spell, npc.Identity, 77, now.AddSeconds(7));
        Assert.IsNotNull(buff);
        NanoRuntime.Tick(world.First, now.AddSeconds(1));
        Assert.AreEqual(250, Hp(world.First));
        world.Registry.Unregister(npc.Identity);
        NanoRuntime.Tick(world.First, now.AddSeconds(3));
        Assert.AreEqual(250, Hp(world.First));
        NanoRuntime.Tick(world.First, now.AddSeconds(7));
        Assert.IsFalse(world.First.TryGetBuff(161689, out _));
    }

    [TestMethod]
    [DataRow(BuffBreakCause.Attack, 35)]
    [DataRow(BuffBreakCause.SpellAttack, 42)]
    [DataRow(BuffBreakCause.Debuff, 9)]
    public void RootBreakUsesTheCorrectChance(BuffBreakCause cause, int chance)
    {
        using var world = World();
        var npc = Mob(world);
        Assert.IsTrue(Land(world.First, npc, 56216));
        Assert.IsTrue(npc.IsRooted);
        npc.RollBuffBreaks(cause, world.First, null, () => chance);
        Assert.IsTrue(npc.IsRooted);
        npc.RollBuffBreaks(cause, world.First, null, () => chance - 1);
        Assert.IsFalse(npc.IsRooted);
    }

    [TestMethod]
    public void SeededProductionRollsUseSignedDefenceAndInclusiveAmounts()
    {
        using var world = World();
        var user = world.First;
        var npc = Mob(world);
        var pistol = items.CreateWithNewInstance(156771, 156771, 80, ItemSource.Command);
        var blind = Catalog.Require(83944);
        user.Stats.Set((CharacterStat)112, 100);
        user.Stats.Set((CharacterStat)129, 100);
        user.Stats.Set((CharacterStat)122, 100);
        user.Stats.Set(CharacterStat.AMSModifier, 0);
        user.Stats.Set(CharacterStat.CriticalIncrease, 25);
        npc.Stats.Set((CharacterStat)154, 120);
        npc.Stats.Set((CharacterStat)168, 127);
        npc.Stats.Set(CharacterStat.DMSModifier, -20);
        npc.Stats.Set(CharacterStat.AggDef, -100);
        const int attempts = 100_000;
        var rng = new Random(7107);
        int low = 0, high = 0, hits = 0, crits = 0, lands = 0, breaks = 0, min = 0, max = 0;
        var multipliers = new int[32];
        var root = RequirementMaskTests.Data.RootPath;
        Func<int> percent = () => rng.Next(100);
        Func<double> sample = rng.NextDouble;
        for (int j = 0; j < attempts; j++)
        {
            var value = DamageCalculator.RollHit(-40, -141, rng);
            if (value == -141) low++;
            if (value == -40) high++;
            if (value is < -141 or > -40) Assert.Fail();
            if (DamageCalculator.CalculateFromWeapon(user, npc, pistol, random: rng).IsHit) hits++;
            var shot = DamageCalculator.CalculateFromWeapon(user, npc, pistol, alwaysHits: true, random: rng);
            if (shot.HitType == HitType.Critical) crits++;
            var burst = DamageCalculator.CalculateFromWeapon(user, npc, pistol, CharacterStat.Burst,
                alwaysHits: true, random: rng);
            if (burst.HitType == HitType.Critical) Assert.Fail();
            if (burst.Damage == 81) min++;
            if (burst.Damage == 178) max++;
            if (DamageCalculator.ResolveNanoLand(user, npc, blind, out _, out _, out _, sample)) lands++;
            if (ProcRules.RollPercent(42, percent)) breaks++;
            multipliers[StealthMultiplierTable.Roll(root, 1000, rng.NextDouble())]++;
        }
        Console.WriteLine($"rolls {attempts} low/high {low}/{high} weapon {hits} crit {crits} burst {min}/{max} "
            + $"nano {lands} break {breaks} stealth {string.Join(',', multipliers)}");
        Assert.IsTrue(low > 0 && high > 0 && min > 0 && max > 0);
        Assert.IsTrue(hits is > 50000 and < 51500);
        Assert.IsTrue(crits is > 24000 and < 26000);
        Assert.IsTrue(lands is > 69700 and < 71700);
        Assert.IsTrue(breaks is > 41000 and < 43000);
        Assert.AreEqual(int.MaxValue, DamageCalculator.RollHit(int.MaxValue, int.MaxValue));
        Assert.IsTrue(DamageCalculator.RollHit(int.MaxValue - 1, int.MaxValue, rng) >= int.MaxValue - 1);
    }

    [TestMethod]
    public void PvpEligibilityPrecedesAnyAbsorption()
    {
        using var world = World();
        var source = world.First;
        var target = world.Second;
        target.Stats.Set(CharacterStat.AbsorbChemicalAC, 10);
        Assert.IsFalse(Execute(source, target, 202270, FunctionType.Hit));
        Assert.AreEqual(10, target.Stats.GetOrZero(CharacterStat.AbsorbChemicalAC));
        Assert.AreEqual(400, Hp(target));
        Assert.IsTrue(Land(target, target, 214879));
        world.PublishPendingStats(target);
        Assert.IsTrue(CombatRules.CanAttack(source, target));
        int before = Hp(target);
        Assert.IsTrue(Execute(source, target, 202270, FunctionType.Hit));
        Assert.AreEqual(before - 90, Hp(target));
    }

    [TestMethod]
    public void SpawnEquipmentAppliesBothHealthRowsOnce()
    {
        using var world = World();
        var npc = Mob(world);
        var item = items.CreateWithNewInstance(164283, 164283, 1, ItemSource.Command);
        npc.Equipment.Add(0, item);
        WearCastNano.ApplyItem(npc, item, false, items, inventory);
        Assert.AreEqual(1145, npc.Stats.GetOrZero(CharacterStat.MaxHealth));
        Assert.AreEqual(1145, Hp(npc));
        npc.RebaseStats();
        npc.RebaseStats();
        Assert.AreEqual(1145, npc.Stats.GetOrZero(CharacterStat.MaxHealth));
        Assert.AreEqual(1145, Hp(npc));
    }

    [TestMethod]
    public void EscrowRetainsTheOriginalVictimWithoutAReplacementCaster()
    {
        using var world = World();
        var npc = Mob(world);
        var caster = world.First;
        npc.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        npc.Stats.Set(CharacterStat.CurrentNano, 1000);
        caster.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        caster.SetFightingTarget(npc.Identity);
        Assert.IsTrue(Land(caster, npc, 266914));
        Assert.AreEqual(867, npc.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(600, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.IsTrue(world.Registry.UnregisterExact(caster));
        NanoRuntime.Tick(npc, Start.AddSeconds(5));
        Assert.AreEqual(734, npc.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(600, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        world.Registry.Register(caster);
        caster.SetFightingTarget(Identity.None);
        NanoRuntime.Tick(npc, Start.AddSeconds(10));
        Assert.AreEqual(601, npc.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(700, caster.Stats.GetOrZero(CharacterStat.CurrentNano));
        Assert.AreEqual(500, world.Second.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void SpindleDoesNotCrossAnInstanceBoundary()
    {
        using var world = World();
        using var next = World(20);
        var target = world.Second;
        target.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        Assert.IsTrue(Catalog.Require(291040).ExecuteOnUseSpells(target, inventory, items, source: world.First, effectUtc: Start));
        Assert.AreEqual(410, Hp(target));
        target.Playfield = next.Playfield;
        NanoRuntime.Tick(target, Start.AddSeconds(2));
        Assert.AreEqual(410, Hp(target));
        Assert.AreEqual(510, target.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void UnsealedBlightRetainsOnlyTheAdmittedAlternative()
    {
        using var world = World();
        var user = world.First;
        var npc = Mob(world);
        user.Stats.Set(CharacterStat.MaxNanoEnergy, 1000);
        Assert.IsTrue(Land(npc, user, 225460));
        Assert.AreEqual(306, Hp(user));
        Assert.AreEqual(400, user.Stats.GetOrZero(CharacterStat.CurrentNano));
        NanoRuntime.Tick(user, Start.AddSeconds(5));
        Assert.AreEqual(212, Hp(user));
        Assert.AreEqual(300, user.Stats.GetOrZero(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void ReapplicationReplacesOldDeadlineWithoutReplayingItsTicks()
    {
        using var world = World();
        var npc = Mob(world);
        Assert.IsTrue(Land(world.First, npc, 161689));
        Assert.IsTrue(Land(world.First, npc, 161689, Start.AddSeconds(1)));
        NanoRuntime.Tick(npc, Start.AddSeconds(2));
        Assert.AreEqual(700, Hp(npc));
        NanoRuntime.Tick(npc, Start.AddSeconds(3));
        Assert.AreEqual(550, Hp(npc));
        Assert.AreEqual(1, npc.Buffs.Count);
    }

    [TestMethod]
    public void SelfRenewingTerminationCannotRollPermanentMaximumHealth()
    {
        using var world = World();
        var npc = Mob(world);
        var spell = NanoSpell.From(Catalog.Require(290411));
        for (int i = 0; i < 10; i++)
            spell.ExecuteTerminateSpells(npc, inventory, items, npc);
        Assert.AreEqual(1000, npc.Stats.GetOrZero(CharacterStat.MaxHealth, StatDetail.Base));
    }

    [TestMethod]
    public void AStunRefusesFightStartUntilItEndsButARootDoesNot()
    {
        using var world = World();
        var npc = Mob(world);
        var actor = world.First;
        var handler = new ZoneEngine_New.Core.MessageHandlers.AttackMessageHandler();
        var request = new AttackMessage { Target = npc.Identity };
        Assert.IsTrue(Land(npc, actor, 28625));
        handler.Handle(request, world.FirstSession);
        Assert.AreEqual(0, actor.FightingTarget.Instance);
        Assert.IsTrue(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.StartingAttackFailed));
        Assert.IsTrue(NanoRuntime.StripBuff(actor, 28625));
        Assert.IsTrue(Land(npc, actor, 56216));
        Assert.IsTrue(actor.IsRooted);
        Assert.IsFalse(actor.IsStunned);
        handler.Handle(request, world.FirstSession);
        Assert.AreEqual(npc.Identity, actor.FightingTarget);
    }

    [TestMethod]
    public void ActiveTowerRestrictionReleasesOnlyItsOwnMask()
    {
        using var world = World();
        var target = world.First;
        Assert.IsTrue(Land(target, target, 202732));
        world.PublishPendingStats(target);
        Assert.IsTrue(CombatRules.IsPvpEnabled(target));
        Assert.IsTrue(Land(target, target, 214936));
        world.PublishPendingStats(target);
        Assert.IsFalse(CombatRules.IsPvpEnabled(target));
        NanoRuntime.Tick(target, Start.AddMilliseconds(500));
        world.PublishPendingStats(target);
        Assert.IsTrue(CombatRules.IsPvpEnabled(target));
    }

    [TestMethod]
    public void FailedRootPredicateKeepsSeparateSnareUntilExpiry()
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.Level, 133);
        npc.Stats.Set(CharacterStat.RunSpeed, 500);
        Assert.IsTrue(Land(world.First, npc, 224115));
        npc.RebaseStats();
        Assert.IsFalse(npc.IsRooted);
        Assert.AreEqual(380, npc.Stats.GetOrZero(CharacterStat.RunSpeed));
        NanoRuntime.Tick(npc, Start.AddSeconds(17));
        npc.RebaseStats();
        Assert.AreEqual(500, npc.Stats.GetOrZero(CharacterStat.RunSpeed));
    }

    [TestMethod]
    public void NanoDamageSpendsOnlyItsOwnLayer()
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.AbsorbNanoAC, 900);
        npc.Stats.Set(CharacterStat.AbsorbColdAC, 500);
        Assert.IsTrue(Execute(npc, npc, 231237, FunctionType.Hit));
        Assert.AreEqual(400, Hp(npc));
        Assert.AreEqual(0, npc.Stats.GetOrZero(CharacterStat.AbsorbNanoAC));
        Assert.AreEqual(500, npc.Stats.GetOrZero(CharacterStat.AbsorbColdAC));
    }
}
