namespace ZoneEngine_New.Tests;

using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;

[TestClass]
public sealed class PenumbraKillXpTests
{
    // Solo player at 180, no rate or side bonuses. The final authored kill component is
    // 204137. The NPC's own XP and the 2.5% per-level factor still increase above 220.
    [TestMethod]
    [DataRow("MEOH", 220, 137162, 682598)]
    [DataRow("MOOH", 230, 158411, 815733)]
    public void HarmonyKeepsLevelAwardAndActualLevelScaling(string hash, int level, int intrinsic, int expected)
    {
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(RequirementMaskTests.Data.RootPath, false, 4320, catalog, items);
        Assert.IsTrue(world.Data.TryResolveMobTemplate(hash, level, out var template));
        var player = TestWorld.CreatePlayer(1);
        player.Playfield = world.Playfield;
        var point = world.Points.First(p => p.HashText == hash);
        var position = point.Source.Position;
        player.Position = new(position[0], position[1], position[2]);
        player.Stats.Set(CharacterStat.Level, 180);
        world.Registry.Register(player);
        var mob = world.Spawns.SpawnMob(template, player.Position, level: level, spawnHash: hash);
        Assert.AreEqual(intrinsic, mob.Stats.GetOrZero(CharacterStat.XP));
        mob.ApplyDamage(player, 1, HitType.Normal);
        var award = mob.CaptureKillXpAttribution(world.Playfield).Plan(_ => null).Awards.Single();
        Assert.AreSame(player, award.Player);
        Assert.AreEqual(expected, award.Grants.Single(g => !g.Alien).Amount);
    }
}
