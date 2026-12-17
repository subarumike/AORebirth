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
public sealed class NanoLineWearTests
{
    const int LeetGrow = 229022;
    const int Glow = 229025;
    const int WaitForAttack = 229035;
    readonly ItemBuilder items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());
    readonly StubInventoryRepository inventory = new();

    [TestMethod]
    public void AllLineGatedWearProgramsApplyTheirControllersToAnUnbuffedNpc()
    {
        int owners = 0, rows = 0;
        var missing = new System.Collections.Generic.List<string>();
        foreach (var template in RequirementMaskTests.Catalog.Templates)
        {
            if (!template.SpellList.TryGetValue(EventType.OnWear, out var wear))
                continue;
            var gated = wear.Where(spell => spell.Requirements.Any(r => r.Operator is 92 or 102)).ToList();
            if (gated.Count == 0)
                continue;
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = ++owners }, items);
            var gear = items.CreateWithNewInstance(template.Id, template.Id, 1, ItemSource.Other);
            Assert.IsTrue(npc.Equipment.Add(0, gear));
            WearCastNano.ApplyItem(npc, gear, includeWield: false, items, inventory);
            foreach (var spell in gated)
            {
                rows++;
                Assert.IsTrue(spell.Is(FunctionType.CastNano));
                Assert.IsTrue(spell.TryReadInt(0, out int child));
                if (!npc.Buffs.Any(buff => buff.Id == child && buff.Source == npc.Identity))
                    missing.Add($"{template.Id}/{child}");
            }
        }
        Assert.AreEqual((54, 90), (owners, rows));
        Assert.AreEqual(0, missing.Count, string.Join(", ", missing));
    }

    [TestMethod]
    public void CorruptedShadowleetEquipmentCastsBothControllersWhenTheirLinesAreAbsent()
    {
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(data.TryResolveMobTemplate("CRSA", 120, out var template));
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 81 }, items)
        {
            MobTemplate = template
        };
        npc.Stats.Set(CharacterStat.Level, 120);
        npc.FillEquipment(data);
        Assert.IsTrue(npc.Equipment.Content.Values.Any(item => item.LowId == LeetGrow));
        Assert.AreEqual(0, npc.Buffs.Count);

        WearCastNano.ApplyContainer(npc, npc.Equipment, includeWield: true, items, inventory);

        Assert.IsTrue(npc.Buffs.Any(b => b.Id == Glow && b.Source == npc.Identity));
        var waiting = npc.Buffs.Single(b => b.Id == WaitForAttack);
        Assert.AreEqual(npc.Identity, waiting.Source);
        Assert.AreEqual(616, waiting.NanoStrain);
        npc.Rebase();
        Assert.AreSame(waiting, npc.Buffs.Single(b => b.Id == WaitForAttack));
    }

    [TestMethod]
    public void LeetGlowUsesTheWearersLineEvenWhenItWasSuppliedByAnotherActor()
    {
        // Exercise the player wear executor with a controlled placement of the NPC item.
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data,
            templates: RequirementMaskTests.Catalog);
        var wearer = world.First;
        var gear = items.CreateWithNewInstance(LeetGrow, LeetGrow, 1, ItemSource.Command);
        Assert.IsTrue(wearer.Inventory.Armor.Add(wearer.Inventory.Armor.Offset + (int)ArmorSlots.Hands - 1, gear));
        var expiry = DateTime.UtcNow.AddSeconds(30);
        var running = wearer.TryRestoreBuff(NanoSpell.From(RequirementMaskTests.Catalog.Require(229027)),
            world.Second.Identity, 41, expiry);
        Assert.IsNotNull(running);
        Assert.AreEqual(603, running.NanoStrain);

        WearCastNano.ApplyItem(wearer, gear, includeWield: false, items, inventory);

        Assert.IsTrue(wearer.Buffs.Any(b => b.Id == WaitForAttack && b.Source == wearer.Identity));
        Assert.IsFalse(wearer.Buffs.Any(b => b.Id == Glow));
        Assert.AreSame(running, wearer.DrainExpiredBuffs(expiry).Single());
        Assert.IsFalse(wearer.Buffs.Any(b => b.Id == Glow));
        WearCastNano.ApplyItem(wearer, gear, includeWield: false, items, inventory);
        Assert.IsTrue(wearer.Buffs.Any(b => b.Id == Glow && b.Source == wearer.Identity));
        Assert.AreEqual(0, world.Second.Buffs.Count);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SecondWearRowReadsTheLineAfterTheFirstRowsDebuffBreak(bool suppressGlow)
    {
        using var world = new TriggerTestWorld(items: items, data: RequirementMaskTests.Data,
            templates: RequirementMaskTests.Catalog);
        var wearer = world.First;
        var gear = items.CreateWithNewInstance(LeetGrow, LeetGrow, 1, ItemSource.Command);
        var expiry = DateTime.UtcNow.AddMinutes(1);
        var wait = wearer.TryRestoreBuff(NanoSpell.From(RequirementMaskTests.Catalog.Require(230533)),
            world.Second.Identity, 41, expiry);
        Assert.IsNotNull(wait);
        Assert.AreEqual(616, wait.NanoStrain);
        Assert.AreEqual(100, wait.Stats[CharacterStat.ChanceOfBreakOnDebuff]);
        if (suppressGlow)
            Assert.IsNotNull(wearer.TryRestoreBuff(NanoSpell.From(RequirementMaskTests.Catalog.Require(229027)),
                world.Second.Identity, 42, expiry.AddMinutes(1)));

        world.FirstSession.Sent.Clear();
        WearCastNano.ApplyItem(wearer, gear, includeWield: false, items, inventory);
        if (suppressGlow)
        {
            Assert.IsTrue(wearer.Buffs.Contains(wait));
            Assert.IsFalse(wearer.Buffs.Any(b => b.Id == Glow || b.Id == WaitForAttack));
            Assert.AreSame(wait, wearer.DrainExpiredBuffs(expiry).Single());
            WearCastNano.ApplyItem(wearer, gear, includeWield: false, items, inventory);
        }
        else
        {
            // Hostile Glow breaks the old wait. The next NOT 616 now succeeds.
            var messages = world.FirstSession.Sent;
            int landed = messages.FindIndex(m => m is CastNanoSpellMessage c && c.NanoId == Glow);
            int clear = messages.FindIndex(m => m is BuffMessage b && b.NanoProgram.Instance == wait.Id);
            int restarted = messages.FindIndex(m => m is CastNanoSpellMessage c && c.NanoId == WaitForAttack);
            Assert.IsTrue(landed >= 0 && landed < clear && clear < restarted);
        }
        Assert.IsFalse(wearer.Buffs.Contains(wait));
        Assert.IsTrue(wearer.Buffs.Any(b => b.Id == WaitForAttack && b.Source == wearer.Identity));
    }

    [TestMethod]
    public void RunningMazeControllerIsNotReplacedOnAnotherWear()
    {
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 82 }, items);
        var gear = items.CreateWithNewInstance(240905, 240905, 1, ItemSource.Other);
        Assert.IsTrue(npc.Equipment.Add(0, gear));
        WearCastNano.ApplyItem(npc, gear, includeWield: false, items, inventory);
        var controller = npc.Buffs.Single(b => b.Id == 240901);
        Assert.AreEqual(782, controller.NanoStrain);

        WearCastNano.ApplyItem(npc, gear, includeWield: false, items, inventory);
        Assert.AreSame(controller, npc.Buffs.Single(b => b.Id == 240901));
    }
}
