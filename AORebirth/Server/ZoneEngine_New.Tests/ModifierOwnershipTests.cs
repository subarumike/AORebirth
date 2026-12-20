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
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class ModifierOwnershipTests
{
    static readonly DateTime Start = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    static Buff Attach(Character actor, int id)
    {
        actor.Stats.Set(CharacterStat.Level, 220);
        actor.Stats.Set(CharacterStat.MaxNCU, 2000);
        Assert.AreEqual(BuffApplyDecision.Apply, actor.TryApplyBuff(NanoSpell.From(Catalog.Require(id)),
            actor.Identity, Start, out var applied, out _));
        return applied!;
    }

    [TestMethod]
    public void ZazenCancelResetsOnlyItsOwner()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        var stance = Attach(player, 287559);
        player.Stats.Set(CharacterStat.CurrentNano, 125);
        world.Second.Stats.Set(CharacterStat.CurrentNano, 83);
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(player, stance.Id));
        Assert.AreEqual(1, player.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(83, world.Second.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void MongoCancelUsesTheAlliedCombatGate(bool fighting)
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        var nano = Attach(player, 95698);
        if (fighting)
            player.SetFightingTarget(world.Second.Identity);
        player.Stats.Set(CharacterStat.Health, 95);
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(player, nano.Id));
        Assert.AreEqual(fighting ? 1 : 95, player.Stats.Get(CharacterStat.Health));
    }

    [TestMethod]
    public void BossEquipmentExecutesItsAssignmentsOnce()
    {
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 44 }, items);
        var item = items.CreateWithNewInstance(164283, 164283, 1, ItemSource.Command);
        npc.Stats.Set(CharacterStat.Aggressiveness, 23);
        WearCastNano.ApplyItem(npc, item, false, items, inventory);
        Assert.AreEqual(100, npc.Stats.Get(CharacterStat.Aggressiveness, StatDetail.Base));
        Assert.AreEqual(100, npc.Stats.Get(CharacterStat.BreedHostility, StatDetail.Base));
        npc.Stats.Set(CharacterStat.Aggressiveness, 45);
        npc.RebaseStats();
        Assert.AreEqual(45, npc.Stats.Get(CharacterStat.Aggressiveness));
    }

    [TestMethod]
    [DataRow(true, 210508, CharacterStat.AttackShield, 1)]
    [DataRow(false, 223307, CharacterStat.SpecialAttackShield, 5)]
    public void WeaponHitSpendsOneOwnedCharge(bool normal, int id, CharacterStat stat, int charges)
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var (attacker, target, weapon) = NanoShieldCombatTests.StartFight(world, normal, 0, 200);
        target.Stats.Set(CharacterStat.MaxHealth, 500);
        target.Stats.Set(CharacterStat.Health, 500);
        var shield = Attach(target, id);
        if (normal)
        {
            Assert.IsTrue(weapon.Tick(weapon.AttackSpeed));
            Assert.AreEqual(0, world.FirstSession.Sent.OfType<AttackInfoMessage>().Single().Unknown1);
        }
        else
        {
            Assert.AreEqual(SpecialAttacks.FireResult.Fired, SpecialAttacks.TryFire(attacker, target, CharacterStat.FastAttack));
            Assert.AreEqual(0, world.FirstSession.Sent.OfType<SpecialAttackInfo>().Single().Unknown2);
        }
        Assert.AreEqual(500, target.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(charges - 1, shield.AbsorbLeft(stat));
        Assert.AreEqual(charges - 1, target.Stats.Get(stat, StatDetail.Base));
        Assert.AreEqual(0, target.TakeOffShields(attacker, 0, (int)CharacterStat.MeleeAC));
        Assert.AreEqual(17, target.TakeOffShields(attacker, 17, (int)CharacterStat.MeleeAC));
        target.RebaseStats();
        Assert.AreEqual(charges - 1, target.Stats.Get(stat));
    }

    static StaticDynel Field(TriggerTestWorld world, int id, int instance, int range)
    {
        var source = world.Add(instance, IdentityType.Terminal, Catalog.Require(id), new Vector3(10, 0, 10));
        source.Stats.Set(CharacterStat.OwnerInstance, world.First.Identity.Instance);
        source.Stats.Set(CharacterStat.Clan, 701);
        source.Stats.Set(CharacterStat.VicinityRange, range);
        return source;
    }

    static void Prepare(TriggerTestWorld world)
    {
        world.First.Position = new Vector3(50, 0, 10);
        world.Second.Position = new Vector3(13, 0, 10);
        foreach (var player in new[] { world.First, world.Second })
        {
            player.Stats.Set(CharacterStat.Breed, (int)Breed.Solitus);
            player.Stats.Set(CharacterStat.Profession, (int)Profession.Agent);
            player.Stats.Set(CharacterStat.Level, 100);
            player.Stats.Set(CharacterStat.Health, 500);
            player.Stats.Set(CharacterStat.Clan, 701);
            player.Stats.Set(CharacterStat.HealDelta, 8);
            player.RebaseStats();
        }
    }

    [TestMethod]
    public void ConductorSeparatesPersonalAndVicinityAndReleasesOnlyItsOwnShare()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        Prepare(world);
        int life = world.First.Stats.Get(CharacterStat.MaxHealth);
        int other = world.Second.Stats.Get(CharacterStat.MaxHealth);
        var a = Field(world, 202944, 2001, 4);
        world.Triggers.Initialize();
        world.Tick(1);
        world.PublishPendingStats(world.First, world.Second);
        Assert.AreEqual(life + 50, world.First.Stats.Get(CharacterStat.MaxHealth));
        Assert.AreEqual(other, world.Second.Stats.Get(CharacterStat.MaxHealth));
        Assert.AreEqual(8, world.First.Stats.Get(CharacterStat.HealDelta));
        Assert.AreEqual(23, world.Second.Stats.Get(CharacterStat.HealDelta));
        world.Tick(1);
        world.PublishPendingStats(world.First, world.Second);
        Assert.AreEqual(23, world.Second.Stats.Get(CharacterStat.HealDelta));
        world.Registry.Unregister(a.Identity);
        world.Tick(1);
        world.PublishPendingStats(world.First, world.Second);
        Assert.AreEqual(8, world.Second.Stats.Get(CharacterStat.HealDelta));
        Assert.AreEqual(life, world.First.Stats.Get(CharacterStat.MaxHealth));
    }

    [TestMethod]
    public void OutlierUsesLowFiveBitsOnlyWithAPresentSubjectStat()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var template = Catalog.Require(118128);
        var row = template.SpellList[EventType.OnUse].Single();
        world.Second.Stats.Set(CharacterStat.MaxHealth, 100);
        Assert.IsTrue(ItemUseFunctions.TryExecute(template.Id, world.Second, world.First, row, inventory, items));
        Assert.AreEqual(524388, world.Second.Stats.Get(CharacterStat.MaxHealth, StatDetail.Base));
    }

    [TestMethod]
    public void ExplicitCancelTicksTenTimesOnlyAndASecondRequestCannotExtendIt()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        var stance = Attach(player, 287559);
        Assert.AreEqual(BuffRemovalOutcome.Removed, NanoRuntime.TryCancelBuff(player, stance.Id, Start));
        Assert.AreEqual(BuffRemovalOutcome.NotFound, NanoRuntime.TryCancelBuff(player, stance.Id, Start));
        for (int i = 1; i <= 10; i++)
        {
            player.Stats.Set(CharacterStat.CurrentNano, 99);
            NanoRuntime.Tick(player, Start.AddSeconds(i).AddTicks(-1));
            Assert.AreEqual(99, player.Stats.Get(CharacterStat.CurrentNano));
            NanoRuntime.Tick(player, Start.AddSeconds(i));
            Assert.AreEqual(i < 10 ? 1 : 99, player.Stats.Get(CharacterStat.CurrentNano));
        }
        Assert.AreEqual(1, world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Count());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExpiryAndDeathLeaveNoCancellationQueue(bool die)
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        var stance = Attach(player, 287559);
        if (die)
        {
            NanoRuntime.TryCancelBuff(player, stance.Id, Start);
            NanoRuntime.ClearBuffsOnDeath(player);
        }
        player.Stats.Set(CharacterStat.CurrentNano, 99);
        NanoRuntime.Tick(player, die ? Start.AddSeconds(1) : stance.ExpiresAtUtc);
        Assert.AreEqual(99, player.Stats.Get(CharacterStat.CurrentNano));
    }

    [TestMethod]
    public void SpentShieldRestoresItsRemainingChargesAndRefreshesAtItsOwnDeadline()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        var shield = Attach(player, 223307);
        const CharacterStat pool = CharacterStat.SpecialAttackShield;
        const int ac = (int)CharacterStat.MeleeAC;
        for (int count = 4; count >= 0; count--)
        {
            Assert.AreEqual(0, player.TakeOffShields(world.Second, 50, ac, pool));
            Assert.AreEqual(count, shield.AbsorbLeft(pool));
        }
        Assert.AreEqual(50, player.TakeOffShields(world.Second, 50, ac, pool));
        NanoRuntime.Tick(player, Start.AddSeconds(50).AddTicks(-1));
        Assert.AreEqual(0, shield.AbsorbLeft(pool));
        NanoRuntime.Tick(player, Start.AddSeconds(50));
        Assert.AreEqual(5, shield.AbsorbLeft(pool));
        Assert.AreEqual(0, player.TakeOffShields(world.Second, 50, ac, pool));
        NanoRuntime.Tick(player, Start.AddSeconds(50));
        Assert.AreEqual(4, shield.AbsorbLeft(pool));
        var restored = world.Second;
        restored.Stats.Set(pool, player.Stats.Get(pool, StatDetail.Base));
        var held = restored.TryRestoreBuff(NanoSpell.From(Catalog.Require(shield.Id)), restored.Identity,
            shield.NanoInstance, DateTime.UtcNow.AddHours(2));
        restored.ReconcileAbsorbs();
        Assert.AreEqual(4, held!.AbsorbLeft(pool));
        Assert.IsTrue(NanoRuntime.StripBuff(player, shield.Id));
        NanoRuntime.Tick(player, Start.AddSeconds(100));
        Assert.AreEqual(0, player.Stats.Get(pool));
        Assert.AreEqual(4, restored.Stats.Get(pool));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void OverlappingFieldsKeepTheOtherSourcesAndIgnoreTeamOrSideAlone(bool reverse)
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        Prepare(world);
        var player = world.Second;
        var a = Field(world, 202944, 2001, 4);
        var b = Field(world, 202944, 2002, 4);
        world.Triggers.Initialize();
        void Check(int expected)
        {
            world.Tick(1);
            world.PublishPendingStats(world.First, player);
            Assert.AreEqual(expected, player.Stats.Get(CharacterStat.HealDelta));
            Assert.AreEqual(8, player.Stats.Get(CharacterStat.HealDelta, StatDetail.Base));
        }
        Check(38);
        player.Position = new Vector3(14, 0, 10);
        Check(38);
        player.Position = new Vector3(14.1, 0, 10);
        Check(8);
        player.Position = new Vector3(13, 0, 10);
        player.Stats.Set(CharacterStat.Clan, 704);
        Check(8);
        player.Stats.Set(CharacterStat.Clan, 701);
        Check(38);
        world.Registry.Unregister((reverse ? b : a).Identity);
        Check(23);
        var last = reverse ? a : b;
        last.Position = new Vector3(40, 0, 10);
        Check(8);
        last.Position = new Vector3(10, 0, 10);
        Check(23);
        last.Stats.Set(CharacterStat.VicinityRange, 0);
        Check(8);
        last.Stats.Set(CharacterStat.VicinityRange, 4);
        Check(23);
        world.Triggers.Dispose();
        Check(8);
    }

    [TestMethod]
    public void OwnershipRequiresCurrentRegisteredCharactersAndNeverCrossesInstances()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data, runtimeInstanceId: 4097);
        using var other = new TriggerTestWorld(data: RequirementMaskTests.Data, runtimeInstanceId: 4098);
        Prepare(world);
        Prepare(other);
        var source = Field(world, 202944, 2001, 4);
        world.Triggers.Initialize();
        void Check(int expected)
        {
            world.Tick(1);
            other.Tick(1);
            world.PublishPendingStats(world.First, world.Second);
            other.PublishPendingStats(other.First, other.Second);
            Assert.AreEqual(expected, world.Second.Stats.Get(CharacterStat.HealDelta));
            Assert.AreEqual(8, other.Second.Stats.Get(CharacterStat.HealDelta));
        }
        Check(23);
        source.Stats.Set(CharacterStat.OwnerInstance, 0);
        Check(8);
        source.Stats.Set(CharacterStat.OwnerInstance, world.First.Identity.Instance);
        Check(23);
        world.Registry.Unregister(world.Second.Identity);
        Check(8);
        world.Registry.Register(world.Second);
        Check(23);
        world.Registry.Unregister(world.First.Identity);
        Check(8);
    }

    [TestMethod]
    public void PulseTurretOverridesOnlyALiveEnemyAndReleasesItWhenCombatStops()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        Prepare(world);
        var target = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 314 }, items)
        {
            Playfield = world.Playfield, Position = new Vector3(13, 0, 10)
        };
        target.Stats.Set(CharacterStat.MaxNCU, 77);
        target.Stats.Set(CharacterStat.Health, 500);
        world.Registry.Register(target);
        world.Locality.RegisterDynel(target);
        Field(world, 203100, 2001, 4);
        world.Triggers.Initialize();
        void Check(int expected)
        {
            world.Tick(1);
            target.RebaseStats();
            Assert.AreEqual(expected, target.Stats.Get(CharacterStat.MaxNCU));
            Assert.AreEqual(77, target.Stats.Get(CharacterStat.MaxNCU, StatDetail.Base));
        }
        Check(77);
        world.First.SetFightingTarget(target.Identity);
        Check(0);
        target.Attackable = false;
        Check(77);
        target.Attackable = true;
        Check(0);
        world.First.SetFightingTarget(Identity.None);
        Check(77);
    }

    [TestMethod]
    public void RawListInvocationCannotReplacePlacementOwnership()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        Prepare(world);
        var template = Catalog.Require(202944);
        int life = world.First.Stats.Get(CharacterStat.MaxHealth);
        Assert.IsFalse(template.ExecuteSpells(EventType.PersonalModifier, world.Second, inventory, items, source: world.First));
        Assert.IsFalse(template.ExecuteSpells(EventType.OnFriendlyInVicinity, world.Second, inventory, items, source: world.First));
        Assert.AreEqual(life, world.First.Stats.Get(CharacterStat.MaxHealth));
        Assert.AreEqual(8, world.First.Stats.Get(CharacterStat.HealDelta));
    }

    [TestMethod]
    [DataRow(-100, 1000, 0)]
    [DataRow(0, 0, 3)]
    [DataRow(150, 500, 0)]
    [DataRow(100, 1000, 3)]
    [DataRow(int.MinValue, 0, 3)]
    public void SignedIntervalsUseOneAttemptPerUpdate(int interval, int delayMilliseconds, int initial)
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var player = world.First;
        player.Stats.Set(CharacterStat.MaxNCU, 2000);
        player.Stats.Set(CharacterStat.HealDelta, 7);
        var row = TestNanos.Modify(CharacterStat.HealDelta, 3);
        row.TickCount = 2;
        row.TickInterval = unchecked((uint)interval);
        var spell = TestNanos.Create(1001, modifiers: [row]);
        Assert.AreEqual(BuffApplyDecision.Apply, player.TryApplyBuff(spell, player.Identity, Start, out _, out _));
        world.PublishPendingStats(player);
        Assert.AreEqual(7 + initial, player.Stats.Get(CharacterStat.HealDelta));
        var next = Start.AddMilliseconds(delayMilliseconds);
        if (delayMilliseconds != 0)
        {
            NanoRuntime.Tick(player, next.AddTicks(-1));
            world.PublishPendingStats(player);
            Assert.AreEqual(7 + initial, player.Stats.Get(CharacterStat.HealDelta));
        }
        NanoRuntime.Tick(player, next);
        world.PublishPendingStats(player);
        Assert.AreEqual(10 + initial, player.Stats.Get(CharacterStat.HealDelta));
        NanoRuntime.Tick(player, next.AddSeconds(3));
        world.PublishPendingStats(player);
        Assert.AreEqual(13, player.Stats.Get(CharacterStat.HealDelta));
        Assert.IsTrue(NanoRuntime.StripBuff(player, spell.Id));
        world.PublishPendingStats(player);
        Assert.AreEqual(7, player.Stats.Get(CharacterStat.HealDelta));
    }

    [TestMethod]
    [DataRow(FunctionType.SetFlag)]
    [DataRow(FunctionType.ClearFlag)]
    [DataRow(FunctionType.ToggleFlag)]
    public void MissingStatIsUnchangedAndSignedBitMutationsUseTheStoredWord(FunctionType operation)
    {
        using var world = new TriggerTestWorld();
        var target = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 44 }, items);
        const CharacterStat stat = CharacterStat.MapsD;
        var row = new ItemSpell { FunctionType = (int)operation, Arguments = [(int)stat, -1], TickCount = 1 };
        bool Apply() => ItemUseFunctions.TryExecute(1, target, world.First, row, inventory, items);
        Assert.IsFalse(Apply());
        Assert.IsFalse(target.Stats.TryGetValue(stat, out _));
        target.Stats.Set(stat, operation == FunctionType.ClearFlag ? int.MinValue + 1 : 1);
        Assert.IsTrue(Apply());
        Assert.AreEqual(operation == FunctionType.ClearFlag ? 1 : int.MinValue + 1, target.Stats.Get(stat));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TowerMembershipIsDistinctFromAGroupAndItsPets(bool raid)
    {
        var teams = new ZoneEngine_New.Core.Teams.TeamService(dispatchOnOwner: (_, action) => action());
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data, teams: teams, trackPlayers: true);
        Prepare(world);
        var owner = world.First;
        var member = world.Second;
        member.Stats.Set(CharacterStat.Clan, 704);
        teams.AttachPlayer(owner);
        teams.AttachPlayer(member);
        teams.TryHandle(owner, new CharacterActionMessage
        {
            Identity = owner.Identity, Action = CharacterActionType.TeamRequestInvite, Target = member.Identity
        });
        teams.TryHandle(member, new CharacterActionMessage
        {
            Identity = member.Identity, Action = CharacterActionType.TeamRequestReply, Target = owner.Identity, Parameter2 = 1
        });
        if (raid)
        {
            Assert.IsTrue(teams.ConvertToRaid(owner));
            Assert.IsTrue(teams.MoveRaidMember(owner, member.Identity.Instance, 1));
        }
        Assert.IsTrue(teams.AreTeammates(owner, member));
        var pet = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 314 }, items)
        {
            Playfield = world.Playfield, Position = member.Position
        };
        pet.BindPet(new ZoneEngine_New.Core.Pets.PetController(member, 1, "synthetic-pet", 60, null));
        pet.Stats.Set(CharacterStat.Health, 500);
        pet.Stats.Set(CharacterStat.MaxNCU, 77);
        world.Registry.Register(pet);
        world.Locality.RegisterDynel(pet);
        Field(world, 202944, 2001, 4);
        Field(world, 203100, 2002, 4);
        world.Triggers.Initialize();
        owner.SetFightingTarget(pet.Identity);
        world.Tick(1);
        world.PublishPendingStats(member);
        pet.RebaseStats();
        Assert.AreEqual(77, pet.Stats.Get(CharacterStat.MaxNCU));
        Assert.AreEqual(8, member.Stats.Get(CharacterStat.HealDelta));
        member.Stats.Set(CharacterStat.Clan, 701);
        world.Tick(1);
        world.PublishPendingStats(member);
        Assert.AreEqual(23, member.Stats.Get(CharacterStat.HealDelta));
    }

    [TestMethod]
    public void BlueNameInitializesTheImplicitNpcFlagsWord()
    {
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 44 }, items);
        var template = Catalog.Require(285728);
        Assert.IsTrue(template.ExecuteOnUseSpells(npc, inventory, items, source: npc));
        Assert.AreEqual(1 << 23, npc.Stats.Get(CharacterStat.Flags, StatDetail.Base));
    }

    [TestMethod]
    public void DecoyKeepsWeaponClassesAndRefreshClocksSeparate()
    {
        using var world = new TriggerTestWorld(data: RequirementMaskTests.Data);
        var actor = world.First;
        var decoy = Attach(actor, 260671);
        const CharacterStat normal = CharacterStat.AttackShield, special = CharacterStat.SpecialAttackShield;
        int Hit(CharacterStat? pool) => actor.TakeOffShields(world.Second, 50, (int)CharacterStat.MeleeAC, pool);
        Assert.AreEqual(50, Hit(null));
        Assert.AreEqual(0, Hit(normal));
        Assert.AreEqual(50, Hit(normal));
        Assert.AreEqual(1, decoy.AbsorbLeft(special));
        Assert.AreEqual(0, Hit(special));
        actor.RebaseStats();
        Assert.AreEqual(50, Hit(special));
        NanoRuntime.Tick(actor, Start.AddSeconds(120));
        Assert.AreEqual(1, decoy.AbsorbLeft(normal));
        Assert.AreEqual(0, decoy.AbsorbLeft(special));
        Assert.AreEqual(0, Hit(normal));
        NanoRuntime.Tick(actor, Start.AddSeconds(150));
        Assert.AreEqual(0, decoy.AbsorbLeft(normal));
        Assert.AreEqual(1, decoy.AbsorbLeft(special));
        NanoRuntime.Tick(actor, decoy.ExpiresAtUtc);
        Assert.AreEqual(50, Hit(special));
        Assert.AreEqual(50, Hit(normal));
    }
}
