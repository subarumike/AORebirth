namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Reflection;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;

[TestClass]
public sealed class PandemoniumCombatRepairTests
{
    const int CompleteHealing = 28650;
    const int NightHeartHealth = 3470000;
    const int NightHeartHealDelta = 1400;
    static readonly ItemBuilder Items = new(RequirementMaskTests.Catalog, new StubInstanceIdAllocator(), new StubLogger());

    static HalloweenActivationTests.World World(int playfield = 4389)
        => new(RequirementMaskTests.Data.RootPath, false, playfield, RequirementMaskTests.Catalog, Items);

    static NpcCharacter Spawn(HalloweenActivationTests.World world, string hash, int level, bool brain = true)
    {
        var position = world.Points.First(p => p.HashText == hash).Source.Position;
        Assert.IsTrue(world.Data.TryResolveMobTemplate(hash, level, out var template));
        return world.Spawns.SpawnMob(template, new(position[0], position[1], position[2]),
            level: level, spawnHash: hash, attachDefaultBrain: brain);
    }

    static int Health(Character actor) => actor.Stats.GetOrZero(CharacterStat.Health);

    static NpcNanoCaster Caster(NpcCharacter npc)
        => (NpcNanoCaster)typeof(NpcBrain).GetField("_nanos", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(npc.Brain)!;

    static Player Attacker(HalloweenActivationTests.World world, NpcCharacter boss, int id)
    {
        Player player = TestWorld.CreatePlayer(id);
        player.Playfield = world.Playfield;
        player.Position = boss.Position;
        player.Stats.Set(CharacterStat.Level, 220);
        player.Stats.Set(CharacterStat.MaxHealth, 100000000);
        player.Stats.Set(CharacterStat.Health, 100000000);
        world.Registry.Register(player);
        world.Locality.RegisterDynel(player);
        return player;
    }

    [TestMethod]
    [DataRow(4329, false)]
    [DataRow(4329, true)]
    [DataRow(4389, false)]
    [DataRow(4389, true)]
    public void NightHeartRecoversOnlyWhileIdle(int playfield, bool inCombat)
    {
        using var world = World(playfield);
        var boss = Spawn(world, "THNI", 285, brain: inCombat);
        Character source = inCombat ? Attacker(world, boss, 7100) : boss;

        Assert.AreEqual(NightHeartHealth, Health(boss));
        Assert.IsFalse(boss.ApplyDamage(source, 650000, HitType.Normal));
        int wounded = NightHeartHealth - 650000;
        Assert.AreEqual(wounded, Health(boss));
        boss.Tick(1);
        boss.Tick(1);
        Assert.AreEqual(wounded, Health(boss));
        boss.Tick(1);
        int firstTick = Health(boss) - wounded;
        for (int second = 3; second < 60; second++)
            boss.Tick(1);

        Console.WriteLine($"The Night Heart in PF{playfield}, combat={inCombat}: {firstTick}/tick, {Health(boss) - wounded}/minute");
        Assert.AreEqual(inCombat, boss.IsInCombat);
        int expected = inCombat ? 0 : NightHeartHealDelta;
        Assert.AreEqual(expected, firstTick);
        Assert.AreEqual(expected * 20, Health(boss) - wounded);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NightHeartDoesNotOfferCompleteHealingToItselfOrItsNeighbors(bool healNeighbor)
    {
        using var world = World();
        var boss = Spawn(world, "THNI", 285);
        var recipient = healNeighbor ? Spawn(world, "RASI", 240, brain: false) : boss;
        recipient.Position = boss.Position;
        var attacker = Attacker(world, boss, 7100);
        boss.ApplyDamage(attacker, healNeighbor ? 1000 : 1000000, HitType.Normal);
        if (healNeighbor)
            recipient.ApplyDamage(attacker, 300000, HitType.Normal);
        int before = Health(recipient);

        var now = DateTime.UtcNow.AddMinutes(1);
        Assert.IsTrue(NanoRuntime.TryGetSpell(boss, CompleteHealing, out var spell));
        var refusal = NanoRuntime.PreviewStartCast(boss, spell!, recipient, now);
        var caster = Caster(boss);
        for (int minute = 0; minute < 3; minute++)
        {
            caster.Tick(now.AddMinutes(minute));
            if (boss.PendingCast is { } cast)
                NanoRuntime.Tick(boss, cast.CompletesAtUtc);
        }

        Console.WriteLine($"Complete Healing uploaded={boss.UploadedNanoIds.Contains(CompleteHealing)}, preview={refusal}, neighbor={healNeighbor}, health restored={Health(recipient) - before}");
        Assert.AreEqual(before, Health(recipient));
        Assert.IsFalse(boss.UploadedNanoIds.Contains(CompleteHealing));
        Assert.IsFalse(boss.Equipment.Content.Values.Any(item => item.LowId == 28763));
        Assert.AreEqual(boss.Identity, boss.Buffs.Single(buff => buff.Id == 205633).Source);
        Assert.IsTrue(boss.Equipment.Content.Values.Any(item => item.LowId == 275628));
        Assert.IsTrue(boss.Weapons.Values.Any(weapon => weapon != null));
    }

    [TestMethod]
    public void CorruptedXanLenCanStillHealAnInjuredNightHeart()
    {
        using var world = World();
        var boss = Spawn(world, "THNI", 285);
        var healer = Spawn(world, "LDOT", 240);
        healer.Position = boss.Position;
        var attacker = Attacker(world, boss, 7100);
        boss.ApplyDamage(attacker, 1100000, HitType.Normal);
        int before = Health(boss);

        var now = DateTime.UtcNow.AddMinutes(1);
        Assert.AreEqual(NanoCastRefusal.None, NanoRuntime.TryStartCast(healer, 246033, boss.Identity, now));
        if (healer.PendingCast is { } cast)
        {
            Assert.AreEqual(boss.Identity, cast.Target);
            NanoRuntime.Tick(healer, cast.CompletesAtUtc);
        }

        Assert.AreEqual(1000000, Health(boss) - before);
        Assert.IsNull(boss.PendingCast);
    }

    [TestMethod]
    public void SixAttackersKillNightHeartWithoutPassiveHealingAndEarnACorpse()
    {
        using var world = World();
        var boss = Spawn(world, "THNI", 285);
        // Persistence is outside this fixture. The NPC death and loot path still sees ordinary player damage.
        boss.WorldKillXpCaptured = true;
        var attackers = Enumerable.Range(7100, 6).Select(id => Attacker(world, boss, id)).ToArray();
        int elapsed = 0, healing = 0;
        while (!boss.IsDead && elapsed < 700)
        {
            foreach (var attacker in attackers)
                if (boss.ApplyDamage(attacker, 1000, HitType.Normal))
                    break;
            if (boss.IsDead)
                break;
            int beforeTick = Health(boss);
            boss.Tick(1);
            healing += Health(boss) - beforeTick;
            elapsed++;
        }

        Console.WriteLine($"The Night Heart after {elapsed}s at 6000 damage/s: remaining HP={Health(boss)}, healing={healing}, dead={boss.IsDead}");
        Assert.IsTrue(boss.IsDead);
        Assert.AreEqual((NightHeartHealth - 1) / (attackers.Length * 1000), elapsed);
        Assert.AreEqual(0, healing);
        Assert.IsTrue(boss.PlayersEarnedSpoils());
        var corpse = world.Spawns.SpawnCorpse(boss, new Random(9));
        Assert.AreEqual(boss.Identity, corpse.Owner);
        Assert.IsTrue(corpse.Loot.Content.Count > 0);
    }
}
