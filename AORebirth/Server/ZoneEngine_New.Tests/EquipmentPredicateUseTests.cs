namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Trade;

[TestClass]
public sealed class EquipmentPredicateUseTests
{
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    [TestMethod]
    public void OfabAccessoriesUsesEachStockedBracersOwnCriterionAndPublishedPair()
    {
        var catalog = RequirementMaskTests.Catalog;
        var stock = new ShopStock();
        stock.EnsureFreshFromShopInventory(catalog.Require(273554).ShopInventory,
            new HashItemMinter(RequirementMaskTests.Data, catalog, items), new Random(4));
        var bracers = stock.Slots.Where(s => catalog.Require(s.LowId).Actions.Any(a =>
            a.ActionType == (int)ActionType.ToUse && a.Requirements.Any(r => r.Operator == 31))).ToArray();
        Assert.AreEqual(32, bracers.Length);
        int lowMatches = 0, highOnlyMatches = 0;
        foreach (var line in bracers)
        {
            using var world = World();
            var actor = world.First;
            var bracer = items.CreateWithNewInstance(line.LowId, line.HighId, line.Quality, ItemSource.Command);
            var program = bracer.Definition.Actions.Single(a => a.ActionType == (int)ActionType.ToUse);
            var gate = program.Requirements.Single(r => r.Operator == 31);
            Assert.AreNotEqual(line.LowId, line.HighId);
            Assert.AreEqual(line.Quality == 100 ? line.LowId : line.HighId, gate.Value);
            foreach (var row in program.Requirements)
            {
                if (row.Operator == (int)Operator.GreaterThan)
                    actor.Stats.Set((CharacterStat)row.StatNumber, row.Value + 1);
                if (row.Operator == (int)Operator.BitAnd)
                    actor.Stats.Set((CharacterStat)row.StatNumber, row.Value);
            }
            var slot = Put(actor.Inventory.Armor, 28, bracer);
            if (bracer.CanBeginUse(actor, actor, slot))
            {
                if (gate.Value == line.LowId) lowMatches++;
                else highOnlyMatches++;
            }
        }
        Assert.AreEqual((16, 0), (lowMatches, highOnlyMatches));
    }

    [TestMethod]
    [DataRow(154, 272536)]
    [DataRow(155, 272537)]
    [DataRow(156, 272537)]
    public void EquipmentOperandRoundsFromTheLowerWordAtHalfQuality(int quality, int expected)
    {
        var definition = items.CreateTemplate(272536, 272537, quality);
        var gate = definition.Actions.Single(a => a.ActionType == (int)ActionType.ToUse)
            .Requirements.Single(r => r.Operator == 31);
        Assert.AreEqual(expected, gate.Value);
    }

    [TestMethod]
    [DataRow(272536, 272537, 210, 0, 0)]
    [DataRow(272536, 272537, 155, 0, 0)]
    [DataRow(272536, 272537, 100, 272579, 272590)]
    [DataRow(272537, 272537, 210, 272647, 272658)]
    public void BracerUseChecksTheOccupiedWordBeforeCasting(int low, int high, int quality, int debuff, int child)
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.Level, 210);
        actor.Stats.Set(CharacterStat.Intelligence, 700);
        actor.Stats.Set(CharacterStat.Psychic, 700);
        actor.Stats.Set(CharacterStat.PlayfieldType, 2);
        var target = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 11 }, items)
        {
            Playfield = world.Playfield, Attackable = true
        };
        target.Stats.Set(CharacterStat.MaxHealth, 5000);
        target.Stats.Set(CharacterStat.Health, 5000);
        target.Stats.Set(CharacterStat.MaxNCU, 500);
        world.Registry.Register(target);
        world.Locality.RegisterDynel(target);
        actor.SetTarget(target.Identity);
        var bracer = items.CreateWithNewInstance(low, high, quality, ItemSource.Command);
        var slot = Put(actor.Inventory.Armor, 28, bracer);
        var uses = Uses(world);
        if (debuff == 0)
        {
            Denied(world, uses, slot, bracer);
            Assert.AreEqual(0, target.Buffs.Count);
            Assert.AreEqual(5000, target.Stats.Get(CharacterStat.Health));
            return;
        }

        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, bracer));
        uses.Tick(61);
        Assert.IsTrue(actor.Buffs.Any(b => b.Id == child));
        var actions = world.FirstSession.Sent.OfType<CharacterActionMessage>();
        Assert.IsTrue(actions.Any(m => m.Action == CharacterActionType.FinishNanoCasting &&
            m.Parameter1 == 1 && m.Parameter2 == debuff));
        Assert.IsTrue(actions.Any(m => m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == child));
        Assert.AreSame(bracer, actor.Inventory.Armor.Content[slot.Instance]);
        Assert.AreEqual(1, UsesSent(world));
        Assert.IsFalse(bracer.Locked);
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
    }

    [TestMethod]
    public void FlurryUsesEitherAuthoredIdOnceAndHonorsTheSkillLock()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.FastAttack, 1000);
        actor.Stats.Set(CharacterStat.EquippedWeapons, 2);
        var flurry = items.CreateWithNewInstance(85907, 85908, 95, ItemSource.Command);
        var bag = actor.Inventory.Inventory;
        var slot = Put(bag, bag.Offset, flurry);
        var uses = Uses(world);
        Denied(world, uses, slot, flurry);
        Assert.AreSame(flurry, bag.Remove(slot.Instance));
        slot = Put(actor.Inventory.Equipment, (int)WeaponSlots.Util1, flurry);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, flurry));
        uses.Tick(61);
        Assert.AreEqual(1, UsesSent(world));
        Assert.IsTrue(actor.SkillLocks.IsLocked((int)CharacterStat.AggDef, DateTime.UtcNow));
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, flurry));
        Assert.AreEqual(1, UsesSent(world));
        Assert.AreSame(flurry, actor.Inventory.Equipment.Content[slot.Instance]);
        Assert.IsFalse(flurry.Locked);
    }

    [TestMethod]
    public void BootsDoNotGrantUseFromAnImplantOrCosmeticSlot()
    {
        using var world = World();
        var actor = world.First;
        var boots = items.CreateWithNewInstance(305995, 305995, 1, ItemSource.Command);
        var uses = Uses(world);
        foreach (var page in new[] { actor.Inventory.Implant, actor.Inventory.Social, actor.Inventory.Equipment })
        {
            var slot = Put(page, page.Offset, boots);
            Denied(world, uses, slot, boots);
            Assert.AreSame(boots, page.Remove(slot.Instance));
        }
        var feet = Put(actor.Inventory.Armor, 30, boots);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(actor, feet, boots));
        uses.Tick(61);
        Assert.IsTrue(actor.SkillLocks.IsLocked((int)CharacterStat.RunSpeed, DateTime.UtcNow));
        Assert.IsTrue(actor.Buffs.Any(b => b.Id == 305996));
        Assert.IsTrue(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action == CharacterActionType.SetNanoDuration && m.Target.Instance == 305996));
        Assert.AreEqual(1, UsesSent(world));
        Assert.AreSame(boots, actor.Inventory.Armor.Content[feet.Instance]);
    }

    [TestMethod]
    public void WenWenTargetAndWearerRequireSeparateInventoryBindings()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.Profession, 3);
        var device = items.CreateWithNewInstance(260669, 260669, 205, ItemSource.Command);
        var slot = Put(actor.Inventory.Equipment, (int)WeaponSlots.Util1, device);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 11 }, items)
        {
            Playfield = world.Playfield, Attackable = true
        };
        npc.Stats.Set(CharacterStat.MaxHealth, 5000);
        npc.Stats.Set(CharacterStat.Health, 5000);
        world.Registry.Register(npc);
        world.Locality.RegisterDynel(npc);
        actor.SetTarget(npc.Identity);

        // OnUse[0] checks the target. The two remaining rows check the wearer.
        Assert.IsTrue(device.CanBeginUse(actor, world.Second, slot));
        Assert.IsFalse(device.CanBeginUse(actor, npc, slot));
        Denied(world, Uses(world), slot, device);
        Assert.AreEqual(0, npc.Buffs.Count);
        Assert.AreEqual(5000, npc.Stats.Get(CharacterStat.Health));
    }

    [TestMethod]
    public void WenWenSelectsCastOrWarningByWieldedLowId()
    {
        using var world = World();
        var actor = world.First;
        actor.Stats.Set(CharacterStat.Profession, 9);
        var device = items.CreateWithNewInstance(260670, 260670, 205, ItemSource.Command);
        var bag = actor.Inventory.Inventory;
        var equipment = actor.Inventory.Equipment;
        var slot = Put(bag, bag.Offset, device);
        const int utility = (int)WeaponSlots.Util1;
        var highOnly = items.CreateWithNewInstance(260669, 260670, 205, ItemSource.Command);
        Put(equipment, utility, highOnly);
        var uses = Uses(world);

        // ToUse admits the request. Each OnUse row then evaluates independently.
        var text = device.SpellList[EventType.OnUse].Single(row => row.Is(FunctionType.SystemText));
        Assert.IsTrue(text.TryReadString(0, out string warning));
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, device));
        uses.Tick(61);
        Assert.IsTrue(world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Any(m =>
            m.FormattedMessage.Contains(warning, StringComparison.Ordinal)));
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.IsFalse(actor.SkillLocks.IsDirty);
        Assert.AreEqual(0, actor.UsedNcu);
        Assert.AreEqual(900, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(device.Locked);
        Assert.AreSame(device, bag.Remove(bag.Offset));
        Assert.AreSame(highOnly, equipment.Remove(utility));
        world.FirstSession.Sent.Clear();
        slot = Put(equipment, utility, device);
        Assert.AreNotEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, device));
        uses.Tick(61);
        Assert.IsTrue(actor.Buffs.Any(b => b.Id == 260666));
        Assert.IsTrue(actor.Buffs.Any(b => b.Id == 260665));
        Assert.AreEqual(1, UsesSent(world));
        Assert.IsFalse(world.FirstSession.Sent.OfType<FormatFeedbackMessage>().Any(m =>
            m.FormattedMessage.Contains(warning, StringComparison.Ordinal)));
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, device));
        Assert.AreEqual(1, UsesSent(world));
        Assert.AreSame(device, equipment.Content[utility]);
    }

    TriggerTestWorld World()
    {
        var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data, templates: RequirementMaskTests.Catalog);
        var player = world.First;
        player.Stats.Set(CharacterStat.MaxHealth, 1200);
        player.Stats.Set(CharacterStat.Health, 1200);
        player.Stats.Set(CharacterStat.MaxNanoEnergy, 900);
        player.Stats.Set(CharacterStat.CurrentNano, 900);
        player.Stats.Set(CharacterStat.MaxNCU, 500);
        return world;
    }

    ItemUseService Uses(TriggerTestWorld world) => new(world.Playfield, new StubLogger(),
        world.Playfield.GetRequiredService<InventoryMoveService>(), new StubInventoryRepository(), items);

    static Identity Put(Container page, int slot, Item item)
    {
        Assert.IsTrue(page.Add(slot, item));
        return new Identity { Type = page.Identity.Type, Instance = slot };
    }

    static int UsesSent(TriggerTestWorld world) => world.FirstSession.Sent.OfType<TemplateActionMessage>()
        .Count(m => m.Action == TemplateActionType.Use);

    static void Denied(TriggerTestWorld world, ItemUseService uses, Identity slot, Item item)
    {
        var actor = world.First;
        int charges = item.StackCount;
        Assert.AreEqual(ItemUseStart.Rejected, uses.TryBegin(actor, slot, item));
        Assert.IsFalse(uses.HasPending(actor.Identity.Instance));
        Assert.IsFalse(item.Locked);
        Assert.IsTrue(actor.Inventory.TryGetUseItem(slot, out var held));
        Assert.AreSame(item, held);
        Assert.AreEqual(charges, item.StackCount);
        Assert.IsFalse(actor.SkillLocks.IsDirty);
        Assert.AreEqual(0, actor.Buffs.Count);
        Assert.AreEqual(0, actor.UsedNcu);
        Assert.AreEqual(1200, actor.Stats.Get(CharacterStat.Health));
        Assert.AreEqual(900, actor.Stats.Get(CharacterStat.CurrentNano));
        Assert.IsFalse(world.FirstSession.Sent.OfType<CharacterActionMessage>().Any(m =>
            m.Action is CharacterActionType.SetNanoDuration or CharacterActionType.FinishNanoCasting));
        Assert.AreEqual(0, UsesSent(world));
    }
}
