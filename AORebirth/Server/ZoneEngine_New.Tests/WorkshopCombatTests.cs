namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Data;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;

[TestClass]
public sealed class WorkshopCombatTests
{
    [TestMethod]
    [DataRow("W6GR", 100, 294062, 294058, 1, 5)]
    [DataRow("W6HG", 220, 294062, 294058, 1, 5)]
    [DataRow("W6WG", 1, 294062, 294058, 1, 5)]
    public void ProcOnlyWeaponsContestSkillsAndLandTheirNativeNano(string hash, int level,
        int weaponId, int nanoId, int minPercent, int maxPercent)
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(data.RootPath, new GameplaySettings(),
            6028, catalog, items, data);
        Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var template));
        Assert.IsTrue(template.Has(NpcFeature.UseOnHitWeaponRatings));
        var npc = world.Spawns.SpawnMob(template, new(162, 1, 39), level: level,
            spawnHash: hash, attachDefaultBrain: false);
        var armed = npc.Weapons.Values.Single(w => w.Item?.LowId == weaponId);
        var item = armed.Item!;
        Assert.IsTrue(npc.Stats.GetOrZero(CharacterStat.MartialArts) > 0);
        Assert.AreEqual(100, item.Definition.Attack[CharacterStat.MartialArts]);
        Assert.AreEqual(100, item.Definition.Defend[CharacterStat.EvadeClsC]);
        Assert.IsTrue(item.SpellList[EventType.OnHit].Any(row => row.Is(FunctionType.CastChance)
            && row.TryReadInt(0, out int id) && id == nanoId && row.TryReadInt(1, out int chance) && chance == 100));

        var target = TestWorld.CreatePlayer(4855);
        target.Playfield = world.Playfield;
        target.Position = npc.Position;
        target.Stats.Set(CharacterStat.MaxHealth, 10000);
        target.Stats.Set(CharacterStat.Health, 10000);
        target.Stats.Set(CharacterStat.AggDef, 0);
        target.Stats.Set(CharacterStat.EvadeClsC, 0);
        world.Registry.Register(target);
        world.Locality.RegisterDynel(target);

        // Native zero-damage weapons contest their own skills and deal no direct damage,
        // even without an actor opt-in. An explicit damage override uses the fallback.
        Assert.IsTrue(data.TryResolveMobTemplate("UKJN", level, out var other));
        npc.MobTemplate = other;
        var native = DamageCalculator.CalculateFromWeapon(npc, target, item);
        Assert.IsTrue(native.IsHit);
        Assert.AreEqual(0, native.Damage);
        Assert.IsFalse(DamageCalculator.CalculateFromWeapon(npc, target, item,
            minDamageOverride: 0, maxDamageOverride: 0).IsHit);
        npc.MobTemplate = template;
        Assert.IsTrue(DamageCalculator.CalculateFromWeapon(npc, target, item,
            minDamageOverride: 0, maxDamageOverride: 0).IsHit);
        target.Stats.Set(CharacterStat.EvadeClsC, 100000);
        target.Stats.Set(CharacterStat.AggDef, -100);
        Assert.IsFalse(DamageCalculator.CalculateFromWeapon(npc, target, item).IsHit);
        target.Stats.Set(CharacterStat.EvadeClsC, 0);
        target.Stats.Set(CharacterStat.AggDef, 0);
        npc.SetFightingTarget(target.Identity);
        Assert.IsTrue(armed.Tick(armed.AttackSpeed));
        int lost = 10000 - target.Stats.GetOrZero(CharacterStat.Health);
        Assert.IsTrue(lost >= minPercent * 100 && lost < (maxPercent + 1) * 100, $"Health loss {lost}");
    }

    [TestMethod]
    public void CountdownBelongsToTheEmitterAndUsesTheNativeArea()
    {
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var items = new ItemBuilder(catalog, new StubInstanceIdAllocator(), new StubLogger());
        using var world = new HalloweenActivationTests.World(data.RootPath, new GameplaySettings(),
            6028, catalog, items, data);
        Assert.IsTrue(data.TryResolveMobTemplate("W6CP", 220, out var definition));
        var emitter = world.Spawns.SpawnMob(definition, new(162, 1, 42), level: 220,
            spawnHash: "W6CP", attachDefaultBrain: false);
        Player Recipient(int id, float x)
        {
            var player = TestWorld.CreatePlayer(id);
            player.Playfield = world.Playfield;
            player.Position = new(x, 1, 42);
            player.Stats.Set(CharacterStat.MaxHealth, 10000);
            player.Stats.Set(CharacterStat.Health, 10000);
            world.Registry.Register(player);
            world.Locality.RegisterDynel(player);
            return player;
        }

        var near = Recipient(4856, 163);
        var far = Recipient(4857, 177);
        var now = DateTime.UtcNow;
        Assert.IsTrue(NanoRuntime.TryApplyImmediate(emitter, emitter, 294052, items,
            new StubInventoryRepository(), now));
        Assert.IsTrue(emitter.TryGetBuff(294052, out _));
        NanoRuntime.Tick(emitter, now.AddSeconds(9));
        Assert.AreEqual(10000, near.Stats.GetOrZero(CharacterStat.Health));
        NanoRuntime.Tick(emitter, now.AddSeconds(11));
        Assert.AreEqual(7500, near.Stats.GetOrZero(CharacterStat.Health));
        Assert.AreEqual(10000, far.Stats.GetOrZero(CharacterStat.Health));
    }

    [TestMethod]
    public void RepeatingActorsGrantNeitherKillXpNorLootAndSortingUsesRecordedHealth()
    {
        var data = RequirementMaskTests.Data;
        var noXp = new NoKillXpFamilyCatalog(data, new GameplaySettings(), new StubLogger());
        foreach (int level in new[] { 1, 100, 220 })
        {
            foreach (string hash in new[] { "W6EG", "W6NG", "W6CP", "W6EW", "W6WG", "W6PG", "W6JA", "W6PR", "W6HG", "W6SC" })
            {
                Assert.IsTrue(data.TryResolveMobTemplate(hash, level, out var actor));
                Assert.IsTrue(actor.Has(NpcFeature.NoKillExperience) || noXp.GivesNoKillXp(actor.Stats[(int)CharacterStat.NPCFamily]), hash);
                Assert.AreEqual(0, actor.Stats[(int)CharacterStat.XP]);
                Assert.AreEqual(0, actor.Stats[(int)CharacterStat.Cash]);
                Assert.AreEqual(0, actor.ItemTable.Count);
                if (hash == "W6PG")
                {
                    if (level == 220)
                    {
                        Assert.AreEqual(7072, actor.Stats[(int)CharacterStat.MaxHealth]);
                        Assert.AreEqual(2000, actor.Stats[(int)CharacterStat.RunSpeed]);
                    }
                    Assert.AreEqual(actor.Stats[(int)CharacterStat.MaxHealth], actor.Stats[(int)CharacterStat.Health]);
                }
            }
        }
    }
}
