namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using Utility.Config;

public sealed partial class AdonisCorpseLootTests
{
    static object? InvokeSpawn(object system, string method, params object[] args)
        => typeof(HashSpawnSystem).GetMethod(method, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(system, args);

    [TestMethod]
    [TestCategory("AdonisSpawnLifecycle")]
    [DataRow("AXIS")] [DataRow("CUSP")] [DataRow("VSSP")] [DataRow("VESI")]
    [DataRow("IQSI")] [DataRow("DQSI")] [DataRow("GHSD")] [DataRow("SGSR")]
    [DataRow("SISD")] [DataRow("TESU")] [DataRow("SNSD")] [DataRow("SFSD")]
    [DataRow("WCSU")] [DataRow("WKSO")]
    public void AuthoredBossesResolveSpawnSleepWakeAndRespectDeathDeadlines(string hash)
    {
        using var world = new World(Before.Value, Items.Value);
        var system = world.HashSpawns();
        var points = (List<HashSpawnPoint>)typeof(HashSpawnSystem)
            .GetField("_allPoints", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(system)!;
        var matches = points.Where(p => p.HashText == hash).ToArray();
        Assert.IsTrue(matches.Length > 0, hash);
        foreach (var point in matches)
        {
            Assert.AreEqual(80, point.RespawnChance, "Preserve the native authored probability.");
            Assert.AreEqual(1500, point.RespawnTimeSeconds);
            Assert.IsFalse(point.IsStatic);
            Assert.IsTrue((bool)InvokeSpawn(system, "ShouldSpawn", point, DateTime.UtcNow)!);
            Assert.IsTrue((bool)InvokeSpawn(system, "TrySpawn", point, false)!, hash);
            Assert.AreEqual(1, point.MemberCount);
            var first = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.IsNotNull(first.Brain, "Exercise normal NPC creation, including its brain.");
            Assert.AreEqual(point.MinLevel, first.Stats.GetOrZero(CharacterStat.Level));
            Assert.IsTrue(system.TryGetSpawnPoint(first, out var owner));
            Assert.AreSame(point, owner);
            AssertCombatSuppressed(first);
            string name = first.Name;
            Assert.IsTrue(hash is not ("AXIS" or "CUSP") || name == "Corrupt Spirit");
            DateTime deadline = point.NextSpawnTime;
            InvokeSpawn(system, "DespawnForSleep", point);
            Assert.AreEqual(0, point.MemberCount);
            Assert.IsNull(first.Playfield);
            Assert.AreEqual(deadline, point.NextSpawnTime, "Sleep is not a death or a new roll.");
            Assert.AreEqual(HashSpawnState.Alive, point.State);
            Assert.IsTrue((bool)InvokeSpawn(system, "TrySpawn", point, false)!);
            var restored = (NpcCharacter)point.MembersSnapshot().Single();
            Assert.AreEqual(name, restored.Name);
            AssertCombatSuppressed(restored);
            Assert.AreEqual(first.Stats.GetOrZero(CharacterStat.Level), restored.Stats.GetOrZero(CharacterStat.Level));

            // Exercise the production death callback without inventing a combat or corpse observation.
            DateTime beforeDeath = DateTime.UtcNow;
            InvokeSpawn(system, "OnSpawnedDied", restored);
            Assert.AreEqual(0, point.MemberCount);
            Assert.IsNull(restored.Playfield);
            Assert.AreEqual(HashSpawnState.Dead, point.State);
            Assert.IsTrue(point.NextSpawnTime >= beforeDeath.AddSeconds(1500));
            Assert.IsFalse((bool)InvokeSpawn(system, "ShouldSpawn", point, beforeDeath.AddSeconds(1499))!);
            Assert.IsTrue((bool)InvokeSpawn(system, "ShouldSpawn", point, point.NextSpawnTime)!);
            point.NextSpawnTime = DateTime.UtcNow.AddMilliseconds(-1);
            DateTime rollStarted = DateTime.UtcNow;
            bool spawned = (bool)InvokeSpawn(system, "TrySpawn", point, false)!;
            Assert.AreEqual(spawned ? 1 : 0, point.MemberCount);
            if (!spawned)
            {
                Assert.AreEqual(HashSpawnState.Dead, point.State);
                Assert.IsTrue(point.NextSpawnTime >= rollStarted.AddSeconds(1500));
            }
            else
            {
                AssertCombatSuppressed((NpcCharacter)point.MembersSnapshot().Single());
                InvokeSpawn(system, "DespawnForSleep", point);
            }

            void AssertCombatSuppressed(NpcCharacter npc)
            {
                npc.SetFightingTarget(world.Player.Identity);
                Assert.IsTrue(npc.SuppressPassiveHealthTick(), hash);
                npc.LeaveCombat();
            }
        }
    }

    [TestMethod]
    [TestCategory("AdonisSpawnLifecycle")]
    public void OutdoorBossCellsActivateOnlyWithLocalHeat()
    {
        var locality = new PlayfieldLocality(4872, Before.Value.GetPlayfieldMetaData(4872));
        var policy = LocalityPolicy.FromConfig(new LocalitySettings { EnableCellHeatScheduling = true });
        var points = Before.Value.GetPlayfieldSpawns(4872).Spawns
            .Where(p => p.HashText is "AXIS" or "CUSP" or "VSSP" or "VESI" or "IQSI" or "DQSI"
                or "GHSD" or "SGSR" or "SISD" or "TESU" or "SNSD" or "SFSD" or "WCSU" or "WKSO").ToArray();
        Assert.IsTrue(points.Length >= 14);
        foreach (var point in points)
        {
            var scheduler = new CellHeatScheduler(4872, locality.Grid, policy);
            Assert.IsTrue(locality.Grid.TryGetCellId(new(point.Position[0], point.Position[1], point.Position[2]), out int cell));
            var ticks = new List<int>();
            scheduler.ConfigureSpawnHooks([cell], _ => { }, ticks.Add, () => Assert.Fail("An outdoor point is not an indoor spawn."));
            scheduler.Tick([], 0.1);
            Assert.IsFalse(ticks.Contains(cell), "An asleep cell deliberately does not spawn.");
            var player = TestWorld.CreatePlayer(900);
            player.Session = new RecordingZoneSession();
            Assert.IsTrue(locality.Grid.TryGetCell(cell, out var occupied));
            player.Cell = occupied; // Supply heat context only; entity ticking belongs to separate combat tests.
            scheduler.Tick([player], 0.1);
            Assert.IsTrue(ticks.Contains(cell), point.HashText);
        }
    }
}
