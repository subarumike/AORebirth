namespace ZoneEngine_New.Tests;

using System;
using System.Linq;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Pets;

[TestClass]
public sealed class HecklerCalmTests
{
    [TestMethod]
    [DataRow(4872, "MLOE")]
    [DataRow(4872, "MSOR")]
    [DataRow(4543, "MSOL")]
    [DataRow(4311, "MLOF")]
    [DataRow(4605, "HLOH")]
    [DataRow(4320, "MEOH", 220)]
    [DataRow(4320, "MOOH", 230)]
    public void HecklerWearNanoTransitionsDoNotBreakGlitteringPlaything(int playfield, string hash, int spawnLevel = 0)
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        var inventory = new StubInventoryRepository();
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false,
            playfield, catalog, items);
        var point = world.Points.First(p => p.HashText == hash);
        int level = spawnLevel == 0 ? point.Source.MinLevel : spawnLevel;
        Assert.IsTrue(world.Data.TryResolveMobTemplate(hash, level, out var template));
        var pos = point.Source.Position;
        var heckler = world.Spawns.SpawnMob(template, new(pos[0], pos[1], pos[2]), level: level, spawnHash: hash);
        Assert.IsTrue(heckler.Equipment.Content.Values.Any(item => item.LowId == 230789));
        Assert.IsTrue(heckler.Buffs.Any(b => b.Id == 230785), "The actual spawn must run the equipment's OnWear nano.");
        var trader = TestWorld.CreatePlayer(1);
        trader.Playfield = world.Playfield;
        world.Registry.Register(trader);
        var secondPlayer = TestWorld.CreatePlayer(2);
        secondPlayer.Playfield = world.Playfield;
        world.Registry.Register(secondPlayer);
        DateTime now = DateTime.UtcNow;

        Calm(trader, now);
        // Landing a hostile calm removes the waiting nano and fires its authored combat-state child.
        Buff fighting = heckler.Buffs.Single(b => b.Id == 230786);
        Assert.AreEqual(heckler.Identity, fighting.Source);
        Assert.IsTrue(heckler.IsPacified);
        Assert.AreEqual(Identity.None, heckler.FightingTarget);

        NanoRuntime.Tick(heckler, fighting.ExpiresAtUtc);
        Assert.IsTrue(heckler.Buffs.Any(b => b.Id == 230785), "The normal self-nano transition must still run.");
        Assert.IsTrue(heckler.IsPacified);
        Calm(secondPlayer, fighting.ExpiresAtUtc);
        Buff renewed = heckler.Buffs.Single(b => b.Id == 100435);
        Assert.AreEqual(secondPlayer.Identity, renewed.Source);
        NanoRuntime.Tick(heckler, renewed.ExpiresAtUtc);
        Assert.IsFalse(heckler.IsPacified, "The calm expires normally.");

        Calm(trader, renewed.ExpiresAtUtc);
        heckler.RollBuffBreaks(BuffBreakCause.Attack, secondPlayer);
        Assert.IsFalse(heckler.IsPacified, "A connecting attack by another character still breaks this calm.");

        Calm(trader, renewed.ExpiresAtUtc);
        var pet = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 3 }, items)
        {
            Playfield = world.Playfield,
            Attackable = true
        };
        pet.BindPet(new PetController(secondPlayer, PetTypes.Attack, "TEST", level, expiresUtc: null));
        world.Registry.Register(pet);
        var hit = new ItemSpell
        {
            FunctionType = (int)FunctionType.Hit,
            Arguments = [(int)CharacterStat.Health, -1, -1]
        };
        int health = heckler.Stats.GetOrZero(CharacterStat.Health);
        ItemUseFunctions.TryExecute(0, heckler, pet, hit, inventory, items);
        Assert.IsTrue(heckler.Stats.GetOrZero(CharacterStat.Health) < health);
        Assert.IsFalse(heckler.IsPacified, "Hostile damage from a pet still breaks this calm.");

        void Calm(Player caster, DateTime at)
            => Assert.IsTrue(NanoRuntime.TryApplyImmediate(caster, heckler, 100435, items, inventory, at));
    }
}
