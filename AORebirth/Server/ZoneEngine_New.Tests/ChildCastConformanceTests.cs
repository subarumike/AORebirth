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

[TestClass]
public sealed class ChildCastConformanceTests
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

    static Item Weapon(CharacterStat initiative)
    {
        var item = TestWorld.CreateItem();
        item.Definition.Stats[CharacterStat.InitiativeType] = (int)initiative;
        return item;
    }

    bool Land(Character source, Character recipient, int id, DateTime? now = null)
        => NanoRuntime.TryApplyImmediate(source, recipient, id, items, inventory, now ?? Start);

    [TestMethod]
    [DataRow(210484, CharacterStat.MeleeInit, 13, 43)]
    [DataRow(210484, CharacterStat.PhysicalInit, 13, 43)]
    [DataRow(226911, CharacterStat.RangedInit, 50, 35)]
    [DataRow(210500, CharacterStat.MeleeInit, 15, 100)]
    public void WeaponStyleMustMatchAndRollOnlyOnce(int parent, CharacterStat initiative, int chance, int damage)
    {
        using var world = World();
        var user = world.First;
        var npc = Mob(world);
        Assert.IsTrue(Land(user, user, parent));
        world.PublishPendingStats(user);
        int draws = 0;
        var weapon = Weapon(initiative);
        var wrong = Weapon(initiative == CharacterStat.RangedInit ? CharacterStat.MeleeInit : CharacterStat.RangedInit);
        ProcRules.OnWeaponHit(user, npc, wrong, () => draws++);
        Assert.AreEqual(0, draws);
        ProcRules.OnWeaponHit(user, npc, weapon, () => { draws++; return chance; });
        Assert.AreEqual(1000, npc.Stats.Get(CharacterStat.Health));
        int before = user.Stats.Get(CharacterStat.Health);
        ProcRules.OnWeaponHit(user, npc, weapon, () => { draws++; return chance - 1; });
        Assert.AreEqual(1000 - damage, npc.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(before + (parent == 210500 ? 42 : 0), user.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(2, draws);
        Assert.IsTrue(NanoRuntime.StripBuff(user, parent));
        world.PublishPendingStats(user);
        ProcRules.OnWeaponHit(user, npc, weapon, () => draws++);
        Assert.AreEqual(2, draws);
    }

    [TestMethod]
    public void FearbringerCreditsTheAttackingKeeperOfTheProc()
    {
        using var world = World();
        var npc = Mob(world);
        NpcBrain.Create(npc);
        Assert.IsTrue(Land(world.First, world.First, 226270));
        world.PublishPendingStats(world.First);
        ProcRules.OnWeaponHit(world.First, npc, Weapon(CharacterStat.MeleeInit), () => 0);
        Assert.AreEqual(687f, npc.Brain!.Hate.ThreatOf(world.First.Identity));
        Assert.IsTrue(npc.Brain.Hate.ThreatOf(world.Second.Identity) == 0);
    }

    [TestMethod]
    [DataRow(199, 1)]
    [DataRow(200, 2)]
    [DataRow(201, 3)]
    public void RuinGuardianChecksEachRegistrationBeforeRolling(int level, int expected)
    {
        using var world = World();
        var npc = Mob(world);
        npc.Stats.Set(CharacterStat.Level, level);
        npc.Equipment.Add(0, items.CreateWithNewInstance(268270, 268270, 1, ItemSource.Command));
        int rolls = 0;
        ProcRules.OnWeaponHit(world.First, npc, Weapon(CharacterStat.MeleeInit), () => { rolls++; return 99; });
        Assert.AreEqual(expected, rolls);
    }

    [TestMethod]
    public void MissingChildDoesNotPublishOrPretendToLand()
    {
        using var world = World();
        var row = Catalog.Require(153958).SpellList[EventType.OnWear].Single();
        Assert.IsFalse(NanoCastFunctions.TryExecute(world.First, world.First, row, items, inventory));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        Assert.IsFalse(Land(world.First, world.First, 153958));
    }

    [TestMethod]
    public void RejectedWeakerChildDoesNotSendALandedFinish()
    {
        using var world = World();
        var user = world.First;
        Assert.IsTrue(Land(user, user, 220331));
        Assert.IsFalse(Land(user, user, 151767));
        Assert.IsTrue(user.TryGetBuff(220331, out _));
        Assert.IsFalse(user.TryGetBuff(151767, out _));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any(m => m.NanoId == 151767));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CharacterActionMessage>()
            .Any(m => m.Action == CharacterActionType.FinishNanoCasting && m.Parameter2 == 151767));
    }

    [TestMethod]
    public void SympatheticCocoonPulsesOncePerRecipientAndRefreshesPet()
    {
        using var world = World();
        var user = world.First;
        var pet = Mob(world);
        pet.BindPet(new PetController(user, 1, "pet", 100, null));
        user.OwnedPets.Add(pet);
        Assert.IsTrue(Land(user, user, 154550));
        Assert.IsTrue(pet.TryGetBuff(154535, out var first));
        Assert.AreEqual(user.Identity, first!.Source);
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Count(m => m.NanoId == 154535 && m.Target == user.Identity));
        Assert.AreEqual(Start.AddSeconds(22), first.ExpiresAtUtc);
        NanoRuntime.Tick(user, Start.AddSeconds(20));
        Assert.IsTrue(pet.TryGetBuff(154535, out var refresh));
        Assert.AreNotSame(first, refresh);
        Assert.AreEqual(Start.AddSeconds(42), refresh!.ExpiresAtUtc);
        Assert.IsTrue(NanoRuntime.StripBuff(user, 154550));
        NanoRuntime.Tick(user, Start.AddSeconds(40));
        NanoRuntime.Tick(pet, Start.AddSeconds(42));
        Assert.IsFalse(pet.TryGetBuff(154535, out _));
    }

    [TestMethod]
    public void ControlTowerResistanceRequiresMembershipAndEndsOnDeparture()
    {
        using var world = World();
        foreach (var p in new[] { world.First, world.Second })
            p.Stats.Set(CharacterStat.Clan, 123);
        var source = world.Add(600, IdentityType.Terminal, Catalog.Require(202920), world.Second.Position);
        source.Stats.Set(CharacterStat.Clan, 123);
        source.Stats.Set(CharacterStat.OwnerInstance, world.First.Identity.Instance);
        source.Stats.Set(CharacterStat.VicinityRange, 10);
        world.Triggers.Initialize();
        world.Tick(1);
        Assert.AreEqual(50, world.Second.NanoStrainResistPercent(147));
        world.Second.Stats.Set(CharacterStat.Clan, 124);
        world.Tick(1);
        Assert.AreEqual(0, world.Second.NanoStrainResistPercent(147));
    }

    [TestMethod]
    [DataRow(263361, 263362, 10)]
    [DataRow(267353, 267360, 1)]
    [DataRow(267356, 267355, 1)]
    [DataRow(267367, 267359, 1)]
    public void HostileFlaggedDefensiveBonusStaysOnHolder(int parent, int child, int chance)
    {
        using var world = World();
        var holder = world.First;
        var attacker = Mob(world);
        if (parent == 263361)
            Assert.IsTrue(Land(holder, holder, parent));
        else
            Assert.IsTrue(holder.Inventory.Armor.Add(holder.Inventory.Armor.Offset + (int)ArmorSlots.Head - 1,
                items.CreateWithNewInstance(parent, parent, 300, ItemSource.Command)));
        int draws = 0;
        ProcRules.OnWeaponHit(attacker, holder, null, () => { draws++; return chance; });
        Assert.IsFalse(holder.TryGetBuff(child, out _));
        ProcRules.OnWeaponHit(attacker, holder, null, () => { draws++; return chance - 1; });
        Assert.AreEqual(2, draws);
        Assert.IsTrue(holder.TryGetBuff(child, out var bonus));
        Assert.AreEqual(holder.Identity, bonus!.Source);
        Assert.IsFalse(attacker.TryGetBuff(child, out _));
        NanoRuntime.Tick(holder, bonus.ExpiresAtUtc);
        Assert.IsFalse(holder.TryGetBuff(child, out _));
    }

    [TestMethod]
    public void SeparateInstancesNeverRollAndDoNotShareCasts()
    {
        using var left = World(10);
        using var right = World(11);
        var holder = left.First;
        var target = Mob(right);
        Assert.IsTrue(Land(holder, holder, 210484));
        left.PublishPendingStats(holder);
        ProcRules.OnWeaponHit(holder, target, Weapon(CharacterStat.MeleeInit),
            () => throw new InvalidOperationException("Cross-instance roll"));
        Assert.IsFalse(Land(holder, target, 210478));
        Assert.AreEqual(1000, target.Stats.Get(CharacterStat.Health));
    }

    [TestMethod]
    public void RestorePreservesCadenceAndDoesNotReplayElapsedChildCasts()
    {
        using var world = World();
        var spell = NanoSpell.From(Catalog.Require(154550));
        var landed = DateTime.UtcNow.AddSeconds(-46);
        var expiry = landed.AddMilliseconds(spell.DurationCentiseconds * 10L);
        var restored = Buff.Restore(spell, world.First.Identity, 123, expiry);
        List<ItemSpell> due = [];
        restored.CollectDueTicks(landed.AddSeconds(59), due);
        Assert.AreEqual(0, due.Count);
        restored.CollectDueTicks(landed.AddSeconds(60), due);
        Assert.AreEqual(1, due.Count(x => x.Is(FunctionType.CastOnPets)));
        due.Clear();
        restored.CollectDueTicks(landed.AddSeconds(126), due);
        Assert.AreEqual(1, due.Count(x => x.Is(FunctionType.CastOnPets)));
        due.Clear();
        restored.CollectDueTicks(landed.AddSeconds(127), due);
        Assert.AreEqual(0, due.Count);
        restored.CollectDueTicks(expiry, due);
        Assert.AreEqual(0, due.Count);
    }

    [TestMethod]
    public void LostCasterCannotTurnPeriodicChildIntoOwnerCast()
    {
        using var world = World();
        var spell = NanoSpell.From(Catalog.Require(154550));
        var restored = Buff.Restore(spell, world.Second.Identity, 321, Start.AddHours(1));
        var row = restored.SpellList[EventType.OnUse].First(s => s.Is(FunctionType.TeamCastNano));
        Assert.IsFalse(restored.ExecutePeriodicSpell(world.First, null, row, inventory, items, Start));
        Assert.IsFalse(world.First.TryGetBuff(154535, out _));
        Assert.IsTrue(restored.ExecutePeriodicSpell(world.First, world.Second, row, inventory, items, Start));
        Assert.IsTrue(world.First.TryGetBuff(154535, out var child));
        Assert.AreEqual(world.Second.Identity, child!.Source);
    }

    [TestMethod]
    public void GuaranteedChanceLoopStopsOnStackButSiblingsStillLand()
    {
        using var world = new TriggerTestWorld();
        var user = world.First;
        user.Stats.Set(CharacterStat.Health, 400);
        var trigger = new ItemSpell { FunctionType = (int)FunctionType.CastChance, Target = (int)ItemTarget.Wearer,
            TickCount = 1, Arguments = [70001, 100] };
        var child = TestNanos.Create(70001, durationCentiseconds: 0, modifiers: [trigger]);
        var builder = new StubItemBuilder().Add(child);
        var parent = new ItemTemplate { Id = 70002 };
        parent.SpellList[EventType.OnUse] = [trigger, trigger];
        var criteria = new SpellCriteria { NextRoll = () => throw new InvalidOperationException("Guaranteed chance") };
        Assert.IsTrue(parent.ExecuteOnUseSpells(user, inventory, builder, source: user, criteria: criteria));
        Assert.AreEqual(2, world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Count(m => m.NanoId == child.Id));
    }

    [TestMethod]
    public void SeededProductionRollsCountDrawsDamageResistanceAndNotifications()
    {
        const int attempts = 100_000;
        using var world = World();
        var holder = world.First;
        var mob = Mob(world);
        var blade = Catalog.Require(151903);
        var weapon = Weapon(CharacterStat.MeleeInit);
        Assert.IsTrue(Land(holder, holder, 210484));
        world.PublishPendingStats(holder);
        var weaponRandom = new Random(53089);
        var slotRandom = new Random(53110);
        var strainRandom = new Random(53162);
        int draws = 0, slotDraws = 0, strainDraws = 0;
        var criteria = new SpellCriteria { NextRoll = () => { ++draws; return weaponRandom.Next(1, 101); } };
        int Slot() { ++slotDraws; return slotRandom.Next(100); }
        int Strain() { ++strainDraws; return strainRandom.Next(100); }

        foreach (var p in new[] { holder, world.Second })
            p.Stats.Set(CharacterStat.Clan, 123);
        var source = world.Add(600, IdentityType.Terminal, Catalog.Require(202920), world.Second.Position);
        source.Stats.Set(CharacterStat.Clan, 123);
        source.Stats.Set(CharacterStat.OwnerInstance, holder.Identity.Instance);
        source.Stats.Set(CharacterStat.VicinityRange, 10);
        world.Triggers.Initialize();
        world.Tick(1);
        int chanceHits = 0, procHits = 0, strainResists = 0, observed = 0;
        for (int i = 0; i < attempts; i++)
        {
            world.FirstSession.Sent.Clear();
            world.SecondSession.Sent.Clear();
            mob.Stats.Set(CharacterStat.Health, 1000);
            blade.ExecuteSpells(EventType.OnHit, mob, inventory, items, criteria, source: holder);
            int after = mob.Stats.Get(CharacterStat.Health);
            if (after == 988)
                chanceHits++;
            else if (after != 1000)
                Assert.Fail($"Unexpected weapon child HP {after}");
            ProcRules.OnWeaponHit(holder, mob, weapon, Slot);
            int loss = after - mob.Stats.Get(CharacterStat.Health);
            if (loss == 43)
                procHits++;
            else if (loss != 0)
                Assert.Fail($"Unexpected slot damage {loss}");
            if (world.Second.ResistsNanoStrain(147, Strain))
                strainResists++;
            observed += world.FirstSession.Sent.OfType<CastNanoSpellMessage>()
                .Count(m => m.Target == mob.Identity && m.NanoId is 149782 or 210478);
        }

        Console.WriteLine($"E006 attempts={attempts} chance={draws}/{chanceHits} slot={slotDraws}/{procHits} strain={strainDraws}/{strainResists} messages={observed}");
        Assert.AreEqual(attempts, draws);
        Assert.AreEqual(attempts, slotDraws);
        Assert.AreEqual(attempts, strainDraws);
        Assert.AreEqual(chanceHits + procHits, observed);
        Assert.AreEqual(5000d, chanceHits, 350d);
        Assert.AreEqual(13000d, procHits, 550d);
        Assert.AreEqual(50000d, strainResists, 800d);
    }

    [TestMethod]
    public void SeededDefenseIsSeparateFromPassiveResistance()
    {
        using var world = World();
        var actor = world.First;
        var target = world.Second;
        var spell = TestNanos.Create(70000, flags: NanoFlags.IsHostile);
        spell.Attack.Add(CharacterStat.PsychologicalModification, 100);
        spell.Defend.Add(CharacterStat.NanoAC, 100);
        actor.Stats.Set(CharacterStat.AMSModifier, 0);
        target.Stats.Set(CharacterStat.DMSModifier, 0);
        target.Stats.Set(CharacterStat.NanoAC, 100);
        actor.Stats.Set(CharacterStat.PsychologicalModification, 0);
        Assert.IsFalse(DamageCalculator.ResolveNanoLand(actor, target, spell, out _, out _, out _, () => 0));
        actor.Stats.Set(CharacterStat.PsychologicalModification, 100);
        var rng = new Random(53087);
        int landed = 0, draws = 0;
        double Sample() { draws++; return rng.NextDouble(); }
        for (int i = 0; i < 100_000; i++)
            if (DamageCalculator.ResolveNanoLand(actor, target, spell, out _, out _, out _, Sample))
                landed++;

        Console.WriteLine($"E006 defense draws={draws} landed={landed}");
        Assert.AreEqual(100000, draws);
        Assert.AreEqual(70711d, landed, 800d);
        var noDefense = Catalog.Require(266223);
        Assert.IsTrue(DamageCalculator.ResolveNanoLand(actor, target, noDefense, out _, out _, out _, Sample));
        Assert.AreEqual(100000, draws);
    }

    [TestMethod]
    public void TrainedDisharmonyHealsTheHolderAndStopsWhenRankIsRemoved()
    {
        using var world = World();
        var user = new TrainedResistanceTests().Hydrate(world, Profession.MartialArtist, 300);
        var npc = Mob(world);
        user.Stats.Set(CharacterStat.MaxHealth, 1000);
        user.Stats.Set(CharacterStat.Health, 400);
        npc.Stats.Set(CharacterStat.Health, 500);
        Assert.AreEqual(233816, user.Stats.GetOrZero(CharacterStat.ProcNano1));
        var fists = Weapon(CharacterStat.PhysicalInit);
        ProcRules.OnWeaponHit(user, npc, fists, () => 49);
        Assert.AreEqual(425, user.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(500, npc.Stats.Get(CharacterStat.Health));
        user.LoadTrainedPerks([]);
        user.RebaseStats();
        Assert.AreEqual(0, user.Stats.GetOrZero(CharacterStat.ProcNano1));
        ProcRules.OnWeaponHit(user, npc, fists, () => throw new InvalidOperationException("Untrained rank"));
    }

    [TestMethod]
    [DataRow(267591)]
    [DataRow(275628)]
    [DataRow(285443)]
    public void UnboundInventoryChildNeverPaysOrLocks(int id)
    {
        using var world = World();
        var user = world.First;
        var item = items.CreateWithNewInstance(id, id, 1, ItemSource.Other);
        var bag = user.Inventory.Inventory;
        Assert.IsTrue(bag.Add(bag.Offset, item));
        var slot = new Identity { Type = bag.Identity.Type, Instance = bag.Offset };
        int count = item.StackCount;
        var locks = user.SkillLocks.ActiveUntil(Start);
        Assert.IsFalse(item.ExecuteUse(user, slot, inventory, items));
        Assert.AreSame(item, bag.Content[bag.Offset]);
        Assert.AreEqual(count, item.StackCount);
        CollectionAssert.AreEqual(locks, user.SkillLocks.ActiveUntil(Start));
        Assert.AreEqual(500, user.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(user.IsInNanoRecharge(Start));
        Assert.AreEqual(0, user.Buffs.Count);
    }

    [TestMethod]
    public void CompositeRefreshOwnsOneBonusAndNcuFailureKeepsTheOriginal()
    {
        using var world = World();
        var user = world.First;
        int Stat() => user.Stats.GetOrZero(CharacterStat.MaterialMetamorphosis);
        int baseline = Stat();
        Assert.IsTrue(Land(user, user, 151767));
        world.PublishPendingStats(user);
        Assert.AreEqual(baseline + 25, Stat());
        Assert.IsTrue(Land(user, user, 220331));
        world.PublishPendingStats(user);
        Assert.AreEqual(baseline + 25, Stat());
        Assert.IsFalse(user.TryGetBuff(151767, out _));
        Assert.IsTrue(Land(user, user, 220331, Start.AddMinutes(1)));
        world.PublishPendingStats(user);
        Assert.AreEqual(baseline + 25, Stat());
        Assert.IsTrue(user.TryGetBuff(220331, out var active));
        Assert.AreEqual(Start.AddMinutes(1).AddHours(4), active!.ExpiresAtUtc);
        user.Stats.Set(CharacterStat.MaxNCU, 1);
        world.FirstSession.Sent.Clear();
        Assert.IsFalse(Land(user, user, 220331, Start.AddMinutes(2)));
        Assert.IsTrue(user.TryGetBuff(220331, out var kept));
        Assert.AreSame(active, kept);
        Assert.IsFalse(world.FirstSession.Sent.OfType<CastNanoSpellMessage>().Any());
        NanoRuntime.ClearBuffsOnDeath(user);
        world.PublishPendingStats(user);
        Assert.AreEqual(baseline, Stat());
    }

    [TestMethod]
    public void SeededDefensiveRegistrationDoesNotRerollOnDelivery()
    {
        using var world = World();
        var holder = world.First;
        var mob = Mob(world);
        Assert.IsTrue(Land(holder, holder, 263361));
        var rng = new Random(53224);
        int draws = 0, received = 0;
        int Roll() { draws++; return rng.Next(100); }
        for (int i = 0; i < 100_000; i++)
        {
            world.FirstSession.Sent.Clear();
            world.SecondSession.Sent.Clear();
            ProcRules.OnWeaponHit(mob, holder, null, Roll);
            if (holder.TryGetBuff(263362, out var shield))
            {
                Assert.AreEqual(holder.Identity, shield!.Source);
                Assert.IsTrue(NanoRuntime.StripBuff(holder, shield.Id));
                received++;
            }
        }
        Console.WriteLine($"E006 defensive draws={draws} received={received}");
        Assert.AreEqual(100000, draws);
        Assert.AreEqual(10000d, received, 500d);
        Assert.IsFalse(mob.TryGetBuff(263362, out _));
    }
}
