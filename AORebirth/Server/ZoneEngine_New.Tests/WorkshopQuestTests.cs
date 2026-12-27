namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.World.Pathfinding;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Entities;
using Point = System.Numerics.Vector3;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Quests;

[TestClass]
public sealed class WorkshopQuestTests
{
    [TestMethod]
    [DataRow(1002974)]
    [DataRow(1002975)]
    public void SoloRouteUsesTheSameReachableWaypointsForEverySpawnIdentity(int id)
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var escort = f.Quests.InstanceFor(6028)!.Instance!.Rooms.Single(r => r.Kind == "Escort");
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = id }, f.Items);
        var brain = NpcBrain.Create(npc);
        brain.ScriptedMovementOnly = true;
        Assert.IsTrue(NavMeshPathfinder.TryLoad(f.GameData.RootPath, 6028, out var loaded, out var failure), failure);
        using var navigation = loaded!;
        var from = new Point(escort.Position[0], escort.Position[1], escort.Position[2]);
        foreach (var p in escort.Path)
        {
            brain.ScriptMoveTo(new(p[0], p[1], p[2]), escort.Run);
            Assert.IsFalse(brain.ScriptMovesDirect);
            var anchor = brain.ScriptedAnchor!;
            var goal = new Point((float)anchor.x, (float)anchor.y, (float)anchor.z);
            Assert.AreEqual(new Point(p[0], p[1], p[2]), goal);
            var path = new List<Point>();
            Assert.IsTrue(navigation.TryFindPath(from, goal, path) && path.Count != 0
                && Point.Distance(path[^1], goal) < 1f, $"{id} from {from} to {goal}");
            from = path[^1];
        }
    }

    [TestMethod]
    public void PublishedRoomsContactsMissionsAndRewardsResolve()
    {
        using var f = new QuestDungeonDestinationTests.Fixture();
        var service = f.Quests;
        var items = QuestDungeonDestinationTests.RuntimeItems.Value;
        var scripts = new KnubotCatalog(f.GameData, service.Catalog, items, new StubLogger());
        var root = service.InstanceFor(6028)!;
        Assert.AreEqual("8HQ8", root.Hash);
        Assert.AreEqual("15UR", root.NextStep);
        var policy = root.Instance!;
        Assert.AreEqual(31, root.RequiredCount);
        Assert.IsNull(policy.Selected(0));
        Assert.IsNull(policy.Selected(31));
        Assert.AreEqual(policy.Rooms.Length, policy.Rooms.Select(policy.Terminal).Distinct().Count());
        Assert.IsTrue(policy.Rooms.All(r => policy.Selected(policy.Terminal(r)) == null));
        Assert.AreEqual(9, scripts.LoadedScripts().Keys.Count(k => k.Contains("Workshop")),
            string.Join(", ", scripts.LoadedScripts().Keys.Where(k => k.Contains("Workshop"))));
        foreach (var room in policy.Rooms)
        {
            int start = policy.Start(room);
            for (int score = 0; score <= room.Goal; score++)
                Assert.AreSame(room, policy.Selected(start + score));
        }
        var definitions = policy.Rooms.SelectMany(r => new[] { r.Contact, r.Target, r.Enemy, r.Captive, r.Decoy })
            .Concat([policy.Final.Boss, policy.Final.Enemy, policy.Final.Contact]).Where(a => a.Length > 0);
        foreach (string actor in definitions.Distinct())
            foreach (int level in new[] { 1, 100, 220 })
                Assert.IsTrue(f.GameData.TryResolveMobTemplate(actor, level, out _), $"{actor}/{level}");
        Assert.AreEqual(4, policy.Final.Presents.Length);
        CollectionAssert.AreEqual(new[] { 90,80,70,50,30,20,10,5 }, policy.Final.Thresholds);
    }

    [TestMethod]
    public void AdmissionRequiresSeasonAndActiveStepAndTimersUseAbsoluteUtc()
    {
        var now = new DateTime(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc);
        using var f = new QuestDungeonDestinationTests.Fixture(now: () => now);
        var service = f.Quests;
        var player = f.Player;
        var settings = new GameplaySettings { Events = new GameplayEvents {
            Seasonal = new Dictionary<string, SeasonalEvent> { ["christmas_all"] = new()
            { Mode = "manual", Categories = new Dictionary<string, bool> { ["christmas_quests"] = true } } } } };
        bool CanEnter() => service.CanEnterInstance(player, 6028, settings);
        bool Accept(string step) => service.TryAssignTemplate(player, step, out _);
        Assert.IsFalse(CanEnter());
        Assert.IsFalse(Accept("15UR"));
        Assert.IsTrue(Accept("8HQ8"));
        Assert.IsFalse(Accept("8HQ8"));
        Assert.IsTrue(CanEnter());
        Assert.IsFalse(service.CanEnterInstance(player, 6028, new GameplaySettings()));
        Assert.IsFalse(service.TryComplete(player, "8HQ8", out _));
        now = now.AddHours(24);
        Assert.IsFalse(CanEnter());
        Assert.IsTrue(Accept("8HQ8"));
        var log = service.GetLog(player).Quests;
        log["8HQ8"].State = QuestState.Completed;
        log["8HQ8"].RequiredCount = 34;
        log["8HQ8"].Progress = 34;
        log["8HQ8"].LastSavedUtc = now;
        Assert.IsTrue(Accept("15UR"));
        Assert.AreEqual(4, log["15UR"].Progress);
        Assert.IsFalse(log["15UR"].IsRewardPending);
        service.OnInstanceDeparture(player, 6028);
        Assert.AreEqual(now.AddMinutes(10), log["5YOV"].ExpiresAtUtc);
        Assert.IsTrue(CanEnter());
        Assert.IsFalse(service.TryComplete(player, "15UR", out _));
        now = now.AddSeconds(599);
        Assert.IsFalse(Accept("8HQ8"));
        now = now.AddSeconds(1);
        Assert.IsFalse(service.GetLog(player).Quests["5YOV"].IsActive);
        Assert.IsTrue(CanEnter());
        now = now.AddMinutes(50);
        Assert.IsFalse(CanEnter());
        Assert.IsTrue(Accept("8HQ8"));
    }
}
