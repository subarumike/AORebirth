namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AORebirth.Enums;
using Vector3 = AORebirth.Core.Vector.Vector3;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class NerkoHazardTests
{
    static ItemTemplateCatalog Catalog => RequirementMaskTests.Catalog;
    readonly ItemBuilder items = new(Catalog, new StubInstanceIdAllocator(), new StubLogger());

    TriggerTestWorld World() => new(items: items, playfieldId: 6015, data: RequirementMaskTests.Data, templates: Catalog);

    [TestMethod]
    [DataRow(281112, 281109, 281111, 281108)]
    [DataRow(281113, 281108, 281110, 281109)]
    public void EnterRequiresMatchingRunningProgramAndLiveSource(int source, int required, int replacement, int other)
    {
        using var world = World();
        var player = world.First;
        var item = items.CreateTemplate(source, source, 1);
        var point = new Vector3(40, 30, 40);
        var placed = world.Add(901, IdentityType.Terminal, item, point);
        Assert.IsTrue(world.World.RegisterVicinityDynel(placed.Identity, item, 40, 30, 40));
        Assert.IsFalse(world.World.RegisterVicinityDynel(placed.Identity, item, 40, 30, 40));
        void Step(Vector3 to)
        {
            player.Position = to;
            world.World.TickSoftTriggers(world.Playfield, 0.1);
        }
        var outside = new Vector3(10, 30, 40);
        Step(outside);
        var deadline = DateTime.UtcNow.AddMinutes(1);
        Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(Catalog.Require(other)), player.Identity, 801, deadline));
        Step(point);
        Assert.IsFalse(player.TryGetBuff(replacement, out _));
        Step(outside);
        Assert.IsNotNull(player.TryRestoreBuff(NanoSpell.From(Catalog.Require(required)), player.Identity, 802, deadline));
        Step(point);
        Assert.IsFalse(player.TryGetBuff(required, out _));
        Assert.IsTrue(player.TryGetBuff(other, out _));
        var saved = player.Buffs.Single(x => x.Id == replacement);
        Assert.AreEqual(6000, saved.DurationCentiseconds);
        Assert.IsFalse(world.Second.TryGetBuff(replacement, out _));
        Step(point);
        Assert.AreSame(saved, player.Buffs.Single(x => x.Id == replacement));

        world.Registry.Unregister(placed.Identity);
        world.Second.Position = outside;
        world.World.TickSoftTriggers(world.Playfield, 0.1);
        Assert.IsNotNull(world.Second.TryRestoreBuff(NanoSpell.From(Catalog.Require(required)), world.Second.Identity, 803, deadline));
        world.Second.Position = point;
        world.World.TickSoftTriggers(world.Playfield, 0.1);
        Assert.IsFalse(world.Second.TryGetBuff(replacement, out _));
        world.World.UnregisterVicinityDynel(placed.Identity);
    }

    [TestMethod]
    public void EquippedMistUsesOneDelayedControllerAndRetainsItsDeadline()
    {
        using var world = World();
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(data.TryResolveMobTemplate("SRMS", 300, out var mob));
        var inventory = new StubInventoryRepository();
        NpcCharacter Mist(int id)
        {
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = id }, items)
            {
                MobTemplate = mob, SpawnSource = SpawnSource.HashSpawn,
                Playfield = world.Playfield, Position = new Vector3(110, 30, 110)
            };
            npc.Stats.Set(CharacterStat.Level, 300);
            npc.Stats.Set(CharacterStat.NPCFamily, 219);
            npc.Stats.Set(CharacterStat.MaxHealth, 466667);
            npc.Stats.Set(CharacterStat.Health, 466667);
            npc.FillEquipment(data);
            world.Registry.Register(npc);
            return npc;
        }

        var mist = Mist(88);
        WearCastNano.ApplyContainer(mist, mist.Equipment, true, items, inventory);
        WearCastNano.ApplyContainer(mist, mist.Equipment, true, items, inventory);
        Assert.IsFalse(mist.TryGetBuff(281332, out _));
        var now = DateTime.UtcNow.AddMilliseconds(100);
        NanoRuntime.Tick(mist, now);
        var active = mist.Buffs.Single(x => x.Id == 281332);
        Assert.AreEqual(mist.Identity, active.Source);
        Assert.AreEqual(now.AddMinutes(10), active.ExpiresAtUtc);
        var due = new List<ItemSpell>();
        active.CollectDueTicks(now.AddMilliseconds(2999), due);
        Assert.AreEqual(0, due.Count);
        active.CollectDueTicks(now.AddMilliseconds(3000), due);
        var pulse = due.Single();
        Assert.IsTrue(pulse.TryReadInt(0, out int effect) && effect == 281333);
        Assert.IsTrue(pulse.TryReadInt(1, out int radius) && radius == 20);
        var hit = NanoSpell.From(items.CreateTemplate(effect, effect, 1));
        Assert.IsTrue(hit.CheckAreaRecipient);
        Assert.IsTrue(hit.MeetsRecipientRequirements(mist, world.First));
        world.Second.Stats.Set(CharacterStat.NPCFamily, 97);
        Assert.IsFalse(NanoCastFunctions.AcceptsRecipient(mist, world.Second, hit, area: true));
        Assert.IsFalse(world.First.TryGetBuff(effect, out _));

        var next = Mist(89);
        WearCastNano.ApplyContainer(next, next.Equipment, true, items, inventory, mist.HoldSpawnWearRestrictions());
        Assert.AreEqual(active.ExpiresAtUtc, next.Buffs.Single(x => x.Id == 281332).ExpiresAtUtc);
        next.DrainExpiredBuffs(active.ExpiresAtUtc.AddSeconds(1));
        var expired = Mist(90);
        WearCastNano.ApplyContainer(expired, expired.Equipment, true, items, inventory, next.HoldSpawnWearRestrictions());
        NanoRuntime.Tick(expired, now.AddSeconds(1));
        Assert.IsFalse(expired.TryGetBuff(281332, out _));
    }

    [TestMethod]
    public void CrossWiredProgramsAreRejected()
    {
        var templates = new[] { 281112, 281108, 281111, 281331, 281332, 281333 }
            .ToDictionary(id => id, id => Catalog.Require(id));
        Assert.ThrowsExactly<InvalidDataException>(() => new ContactReplacement(281112, 281108, 281111).Bind(templates));
        Assert.ThrowsExactly<InvalidDataException>(() => new NpcSpawnAura(281331, 281332, 281111).Bind(templates));
        Assert.IsNull(Catalog.Require(275628).SpawnAura);
        Assert.IsFalse(Catalog.Require(287653).ReplacesNanoOnEntry);
    }
}
