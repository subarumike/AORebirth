namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;

[TestClass]
public sealed class NanoLineUseTests
{
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    TriggerTestWorld World() => new(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);

    ItemUseService Uses(TriggerTestWorld world) => new(world.Playfield, new StubLogger(),
        world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);

    static void Prepare(Player player)
    {
        player.Stats.Set(CharacterStat.MaxNCU, 2000);
        player.Stats.Set(CharacterStat.MaxHealth, 100);
        player.Stats.Set(CharacterStat.Health, 50);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 100);
        player.Stats.Set(CharacterStat.CurrentNano, 40);
    }

    static void Apply(Player owner, int id)
    {
        var spell = NanoSpell.From(RequirementMaskTests.Catalog.Require(id));
        Assert.AreEqual(BuffApplyDecision.Apply,
            owner.TryApplyBuff(spell, owner.Identity, DateTime.UtcNow, out _, out _));
    }

    [TestMethod]
    [DataRow(218351, 218320, 596, 276079, CharacterStat.Treatment)]
    [DataRow(218822, 291081, 595, 276109, CharacterStat.SpaceTime)]
    public void CoilChecksAlternateLineOnPatientBeforeUseOrSkillLock(
        int id, int blocker, int line, int child, CharacterStat skill)
    {
        using var world = World();
        var uses = Uses(world);
        var actor = world.First;
        var patient = world.Second;
        Prepare(actor);
        Prepare(patient);
        actor.Stats.Set(CharacterStat.Treatment, 100);
        actor.Stats.Set(CharacterStat.SpaceTime, 100);
        patient.Stats.Set(CharacterStat.WaitState, 2);
        patient.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
        actor.SetTarget(patient.Identity);
        var coil = items.CreateWithNewInstance(id, id, 1, ItemSource.Command);
        var bag = actor.Inventory.Inventory;
        var slot = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
        Assert.IsTrue(bag.Add(slot.Instance, coil));
        int count = coil.StackCount;
        Assert.IsFalse(coil.Can(CanFlags.Consume));
        var requirement = coil.Definition.Actions.Single(a => a.ActionType == (int)ActionType.ToUse)
            .Requirements.Single(r => r.Operator == 102);
        Assert.AreEqual(line, requirement.Value);
        var nano = RequirementMaskTests.Catalog.Require(blocker);
        Assert.AreNotEqual(line, nano.Stats[CharacterStat.MetaType]);
        Assert.AreEqual(line, nano.Stats[CharacterStat.StackingLine2]);

        Apply(patient, blocker);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, coil));
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
        Assert.IsFalse(coil.Locked);
        Assert.IsFalse(actor.SkillLocks.IsLocked((int)skill, DateTime.UtcNow));
        Assert.AreEqual(count, coil.StackCount);
        Assert.AreSame(coil, bag.Content[slot.Instance]);
        Assert.AreEqual(blocker, patient.Buffs.Single().Id);
        Assert.AreEqual(50, patient.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(40, patient.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(world.FirstSession.Sent.OfType<TemplateActionMessage>().Any(m => m.Action == TemplateActionType.Use));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m => m.Action == CharacterActionType.SpecialUsed));

        // The same running line on the user cannot block the selected patient.
        Assert.AreEqual(BuffRemovalOutcome.Removed, patient.TryRemoveBuff(blocker, BuffRemovalReason.Expired, out _));
        Apply(actor, blocker);
        Assert.AreEqual(ItemUseStart.Started, uses.TryBegin(actor, slot, coil));
        Assert.IsTrue(coil.Locked);
        Assert.IsFalse(actor.SkillLocks.IsLocked((int)skill, DateTime.UtcNow));
        uses.Tick(1);
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
        Assert.IsFalse(coil.Locked);
        Assert.AreSame(coil, bag.Content[slot.Instance]);
        Assert.AreEqual(count, coil.StackCount);
        Assert.AreEqual(blocker, actor.Buffs.Single().Id);
        Assert.IsTrue(patient.Buffs.Any(b => b.Id == child && b.Source == actor.Identity));
        Assert.AreEqual(50, actor.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(40, actor.Stats.Get(CharacterStat.CurrentNano));
        // The initial Hit is 12. Landing the child also executes its first periodic Hit.
        int health = patient.Stats.Get(CharacterStat.Health);
        Assert.IsTrue(skill == CharacterStat.Treatment ? health is >= 68 and <= 71 : health == 50);
        Assert.AreEqual(skill == CharacterStat.SpaceTime ? 58 : 40, patient.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsTrue(actor.SkillLocks.IsLocked((int)skill, DateTime.UtcNow));
        Assert.IsFalse(patient.SkillLocks.IsLocked((int)skill, DateTime.UtcNow));
        var notice = world.FirstSession.Sent.OfType<CharacterActionMessage>()
            .Single(m => m.Action == CharacterActionType.SpecialUsed);
        Assert.AreEqual((int)skill, notice.Parameter1);
        Assert.AreEqual(15, notice.Parameter2);
        var used = world.FirstSession.Sent.OfType<TemplateActionMessage>().Single(m => m.Action == TemplateActionType.Use);
        Assert.AreEqual(id, used.ItemLowId);
        Assert.AreEqual(actor.Identity, used.Identity);
        Assert.AreEqual(patient.Identity.Instance, used.Unknown4);
        Assert.AreEqual(slot, used.Placement);
    }

    [TestMethod]
    public void StartupCoilSpendsOneChargeOnlyWhenBothNegatedLinesAreAbsent()
    {
        using var world = World();
        var uses = Uses(world);
        var player = world.First;
        Prepare(player);
        player.Stats.Set(CharacterStat.Treatment, 100);
        player.Stats.Set(CharacterStat.SpaceTime, 100);
        player.Stats.Set(CharacterStat.WaitState, 2);
        player.Stats.Set(CharacterStat.ExpansionPlayfield, 1);
        var coil = items.CreateWithNewInstance(215423, 215423, 1, ItemSource.Command);
        var bag = player.Inventory.Inventory;
        var slot = new Identity { Type = IdentityType.Inventory, Instance = bag.Offset };
        Assert.IsTrue(bag.Add(slot.Instance, coil));
        Assert.IsTrue(coil.Can(CanFlags.Consume));
        int full = coil.StackCount;
        Assert.IsTrue(full > 1);
        int UsesSent() => world.FirstSession.Sent.OfType<TemplateActionMessage>()
            .Count(m => m.Action == TemplateActionType.Use && m.ItemLowId == 215423);

        // The primary 595 alone also blocks this control. Successful use reapplies both lines.
        Apply(player, 218320);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, coil));
        Assert.AreEqual(full, coil.StackCount);
        Assert.IsFalse(coil.Locked);
        Assert.IsFalse(player.SkillLocks.IsDirty);
        Assert.AreEqual(0, UsesSent());
        Assert.AreEqual(BuffRemovalOutcome.Removed, player.TryRemoveBuff(218320, BuffRemovalReason.Expired, out _));
        Assert.AreEqual(ItemUseStart.Started, uses.TryBegin(player, slot, coil));
        Assert.IsTrue(coil.Locked);
        Assert.AreEqual(full, coil.StackCount);
        uses.Tick(1);
        Assert.IsFalse(uses.HasPending(player.Identity.Instance));
        Assert.IsFalse(coil.Locked);
        Assert.AreSame(coil, bag.Content[slot.Instance]);
        Assert.AreEqual(full - 1, coil.StackCount);
        Assert.AreEqual(218320, player.Buffs.Single().Id);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(player, slot, coil));
        Assert.AreEqual(full - 1, coil.StackCount);
        Assert.AreEqual(1, UsesSent());
        Assert.IsFalse(player.SkillLocks.IsDirty);
    }

    [TestMethod]
    public void GuardianRequiresMirrorShieldOnPerformerAndKeepsTargetAndLockOwnersSeparate()
    {
        using var world = World();
        var uses = Uses(world);
        string root = GameDataPaths.ResolveRuntimeRoot();
        var session = new RecordingZoneSession { State = SessionState.InPlay };
        var actor = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 10 }, new StubLogger(), items)
        {
            Playfield = world.Playfield,
            PerkCatalog = PerkCatalog.Load(root),
            PerkActionCatalog = PerkActionCatalog.Load(root),
            Session = session
        };
        session.BindPlayer(actor);
        actor.Inventory.Apply(new CharacterHydrationResult(), actor.Identity.Instance, items);
        world.Registry.Register(actor);
        world.Locality.RegisterDynel(actor);
        var target = world.Second;
        Prepare(actor);
        Prepare(target);
        actor.Stats.Set(CharacterStat.Level, 220);
        actor.LoadTrainedPerks(Enumerable.Range(730, 10));
        int hash = PerkActionCatalog.PackHash("ARDI");
        Assert.IsTrue(actor.PerkActions.Any(a => a.Hash == hash && a.ActionTemplateId == 227338));
        actor.SetTarget(target.Identity);
        Apply(target, 70300);
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBeginPerkAction(actor, hash));
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
        Assert.IsFalse(actor.PerkLocks.TryGet(739, out _, out _));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.AreEqual(70300, target.Buffs.Single().Id);
        Assert.IsFalse(session.Sent.OfType<CharacterActionMessage>()
            .Any(m => m.Action is CharacterActionType.QueuePerk or CharacterActionType.PerkUnavailable));
        Assert.IsFalse(session.Sent.OfType<TemplateActionMessage>().Any(m => m.Action == TemplateActionType.PerkAction));

        Apply(actor, 70300); // Total Mirror Shield Mk X has primary 2, alternate 669.
        Assert.AreEqual(ItemUseStart.Started, uses.TryBeginPerkAction(actor, hash));
        Assert.AreEqual(500, session.Sent.OfType<CharacterActionMessage>()
            .Single(m => m.Action == CharacterActionType.QueuePerk).Parameter2);
        uses.Tick(6);
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
        Assert.IsTrue(actor.Buffs.Any(b => b.Id == 227337 && b.Source == actor.Identity));
        Assert.IsTrue(target.Buffs.Any(b => b.Id == 209953 && b.Source == actor.Identity));
        Assert.IsTrue(target.Buffs.Any(b => b.Id == 211374 && b.Source == actor.Identity));
        Assert.IsFalse(target.Buffs.Any(b => b.Id == 227337));
        Assert.AreEqual(40, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.AreEqual(40, target.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsTrue(actor.PerkLocks.TryGet(739, out _, out var duration));
        Assert.AreEqual(TimeSpan.FromSeconds(300), duration);
        Assert.IsFalse(target.PerkLocks.TryGet(739, out _, out _));
        var unavailable = session.Sent.OfType<CharacterActionMessage>().Single(m => m.Action == CharacterActionType.PerkUnavailable);
        Assert.AreEqual(739, unavailable.Parameter1);
        Assert.AreEqual(300, unavailable.Parameter2);
        var used = session.Sent.OfType<TemplateActionMessage>().Single(m => m.Action == TemplateActionType.PerkAction);
        Assert.AreEqual(227338, used.ItemLowId);
        Assert.AreEqual(actor.Identity, used.Identity);
        Assert.AreEqual(target.Identity.Instance, used.Unknown4);
    }

    [TestMethod]
    public void RaceCheckpointConditionsEntryTextAndExitMarkerOnAlternateFlightLine()
    {
        using var world = World();
        var player = world.First;
        Prepare(player);
        var checkpoint = RequirementMaskTests.Catalog.Require(284388);
        var repository = new StubInventoryRepository();
        bool Run(EventType phase) => checkpoint.ExecuteSpells(phase, player, repository, items);
        int Notices() => world.FirstSession.Sent.OfType<ChatTextMessage>().Count(m => m.Text.TrimEnd('\0') == "Checkpoint!");

        Apply(player, 284386); // Phasefront Race
        Assert.IsFalse(Run(EventType.OnEnter));
        Assert.IsFalse(Run(EventType.OnEndCollide));
        Assert.AreEqual(0, Notices());
        Assert.AreEqual(284386, player.Buffs.Single().Id);
        player.Stats.Set(CharacterStat.Level, 100); // Sparrow Flight scales from stored level.
        Apply(player, 82835); // Sparrow Flight has primary 223, alternate 914.
        Assert.IsTrue(Run(EventType.OnEnter));
        Assert.AreEqual(1, Notices());
        Assert.IsFalse(player.Buffs.Any(b => b.Id == 284389));
        Assert.IsTrue(Run(EventType.OnEndCollide));
        Assert.IsTrue(player.Buffs.Any(b => b.Id == 284389 && b.Source == player.Identity));
        Assert.IsFalse(Run(EventType.OnEnter));
        Assert.IsFalse(Run(EventType.OnEndCollide));
        Assert.AreEqual(1, Notices());
        Assert.AreEqual(0, world.Second.Buffs.Count);
    }
}
